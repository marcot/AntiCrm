using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Entita;
using AntiCrm.Enrichment.LinkedIn;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Arricchimento;

/// <summary>Campi speciali delle Proposte (oltre ai campi core, custom.* e chiave.*).</summary>
public static class CampiSpeciali
{
    /// <summary>Tipo tecnico della decisione manuale che esclude un'email dalle proposte future.</summary>
    public const string TipoEsclusioneEmailManuale = "email.esclusa-manuale";
    /// <summary>Aggancio LinkedIn: JSON { url, profileId, headline, localita }.</summary>
    public const string AggancioLinkedIn = "aggancio-linkedin";
    /// <summary>Nuovo Contatto per un'Azienda: JSON dei campi.</summary>
    public const string NuovoContatto = "nuovo-contatto";
    /// <summary>Esperienze LinkedIn: JSON della lista.</summary>
    public const string Esperienze = "esperienze";
    /// <summary>Sostituire il Contatto principale con questo Contatto ("true"): uno solo per Azienda.</summary>
    public const string Principale = "principale";
    /// <summary>Proposta informativa che richiede la revisione di un NDR Outlook non riconducibile a casella inesistente.</summary>
    public const string MancataConsegnaEmail = "mancata-consegna-email";
}

public sealed record AggancioLinkedIn(string Url, string? ProfileId, string? Headline, string? Localita, string? Nome = null);

public sealed record EsperienzaInput(string Azienda, string? AziendaLinkedInUrl, string? Ruolo, string? Inizio, string? Fine, bool Attuale);

/// <summary>
/// Crea, applica e rifiuta le Proposte. L'applicazione passa dal ChangeTracker: lo storico registra
/// Origine = Arricchimento, OrigineId = job.
/// </summary>
public sealed class ProposteService(AppDbContext db, EntitaService entita, ImpostazioniArricchimento impostazioni, IVisibilitaContext vis,
    IServiceProvider services)
{
    private const int PenalitaRifiutoPercentuale = 60;
    private const string NotaCampoValorizzato = "Il campo contiene già un valore: non è stato sovrascritto in automatico, da confermare.";
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly Regex ConteggioProposte = new(
        @"(?<prefisso>·\s*)\d+\s+proposte\s+\(\d+\s+applicate\)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>
    /// Registra le proposte di un item: chiude come Superate quelle aperte sullo stesso campo, salta quelle
    /// uguali al valore attuale e applica subito quelle sopra soglia (del job, o del tipo indicato dalla proposta). Un valore già rifiutato per lo stesso
    /// record e campo perde il 60% della confidenza e richiede sempre una nuova decisione manuale.
    /// </summary>
    public async Task<(int Create, int Applicate)> RegistraAsync(Job job, JobItem item, IEnumerable<PropostaNuova> nuove, Riferimenti rif,
        CancellationToken ct)
    {
        var soglie = await impostazioni.SoglieAsync(ct);
        int create = 0, applicate = 0;
        foreach (var n in nuove)
        {
            var ent = n.Entita ?? job.Entita;
            var id = n.EntitaId ?? item.EntitaId;
            var attuale = n.ValoreAttuale ?? await ValoreAttualeAsync(ent, id, n.Campo, rif, ct);
            if (n.Campo != CampiSpeciali.NuovoContatto && Norm(attuale) == Norm(n.ValoreProposto)) continue;
            if (n.Campo == "email" && await EmailEsclusaManualmenteAsync(ent, id, n.ValoreProposto, ct)) continue;
            // Un Contatto cancellato su richiesta dell'interessato non riceve più dati di contatto, nemmeno come proposta.
            if (ent == EntitaTipo.Contatto && EntityWriter.CampiPersonaliContatto.Contains(n.Campo)
                && await db.Contatti.AnyAsync(x => x.Id == id && x.CancellazioneGdprIl != null, ct)) continue;

            var giaRifiutata = await GiaRifiutataAsync(ent, id, n.Campo, n.ValoreProposto, ct);
            var confidenza = Math.Clamp(n.Confidenza, 0, 100);
            var evidenze = n.Evidenze;
            if (giaRifiutata)
            {
                var originale = confidenza;
                confidenza = confidenza * (100 - PenalitaRifiutoPercentuale) / 100;
                var motivo = $"Confidenza ridotta del {PenalitaRifiutoPercentuale}% ({originale} → {confidenza}): valore già rifiutato per questo record.";
                evidenze = string.IsNullOrWhiteSpace(evidenze) ? motivo : $"{evidenze}\n{motivo}";
            }

            var aziendaId = await AziendaIdAsync(ent, id, ct);
            if (n.Campo == CampiSpeciali.Principale && ent == EntitaTipo.Contatto)
                // Il principale è uno per Azienda: la nuova proposta sostituisce quelle aperte su qualunque suo Contatto.
                await db.Proposte.Where(p => p.Entita == EntitaTipo.Contatto && p.AziendaId == aziendaId && p.Campo == n.Campo && p.Stato == StatoProposta.InAttesa)
                    .ExecuteUpdateAsync(u => u.SetProperty(p => p.Stato, StatoProposta.Superata).SetProperty(p => p.DecisaIl, DateTime.UtcNow), ct);
            else if (n.Campo != CampiSpeciali.NuovoContatto)
                await db.Proposte.Where(p => p.Entita == ent && p.EntitaId == id && p.Campo == n.Campo && p.Stato == StatoProposta.InAttesa)
                    .ExecuteUpdateAsync(u => u.SetProperty(p => p.Stato, StatoProposta.Superata).SetProperty(p => p.DecisaIl, DateTime.UtcNow), ct);

            var p = new Proposta
            {
                Entita = ent, EntitaId = id, AziendaId = aziendaId, Tipo = job.Tipo, Campo = n.Campo,
                ValoreAttuale = attuale, ValoreProposto = n.ValoreProposto, Confidenza = confidenza,
                Evidenze = evidenze, JobItemId = item.Id, JobId = job.Id, Stato = StatoProposta.InAttesa, CreataIl = DateTime.UtcNow,
            };
            db.Proposte.Add(p);
            await db.SaveChangesAsync(ct);
            create++;
            var soglia = soglie.GetValueOrDefault(n.SogliaDi ?? job.Tipo);
            if (!giaRifiutata && soglia is { } s && p.Confidenza >= s)
            {
                if (n.SoloSeVuoto && !string.IsNullOrWhiteSpace(attuale))
                {
                    // Sopra soglia, ma il campo ha già un valore: non si sovrascrive da soli, decide una persona.
                    p.Evidenze = string.IsNullOrWhiteSpace(p.Evidenze) ? NotaCampoValorizzato : $"{p.Evidenze}\n{NotaCampoValorizzato}";
                    await db.SaveChangesAsync(ct);
                }
                else if (await ApplicaAsync(p, job.UtenteId, rif, ct) is null) applicate++;
            }
        }
        return (create, applicate);
    }

    /// <summary>
    /// Una email personale ha preso il posto di una generica: la generica si marca come esclusa (come
    /// <see cref="EntitaService.EscludiEmailAsync"/>) perché nessun arricchimento la riproponga, e gli esiti di
    /// verifica, che riguardavano la vecchia email, si azzerano.
    /// </summary>
    private void SostituisciEmailGenerica(Contatto c, Proposta p, string utenteId)
    {
        c.TipoEmail = null;
        c.EsitoVerificaEmail = null;
        c.ConfidenzaEmail = null;
        c.EmailVerificataIl = null;
        if (string.IsNullOrWhiteSpace(p.ValoreAttuale)) return;
        db.Proposte.Add(new Proposta
        {
            Entita = EntitaTipo.Contatto, EntitaId = c.Id, AziendaId = c.AziendaId,
            Tipo = CampiSpeciali.TipoEsclusioneEmailManuale, Campo = "email", ValoreAttuale = p.ValoreAttuale,
            ValoreProposto = p.ValoreAttuale, Confidenza = 0,
            Evidenze = $"Sostituita dall'email personale {p.ValoreProposto}",
            Stato = StatoProposta.Rifiutata, CreataIl = DateTime.UtcNow, DecisaIl = DateTime.UtcNow, DecisaDa = utenteId,
        });
    }

    private static string? Norm(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim().ToLowerInvariant();

    private async Task<bool> GiaRifiutataAsync(EntitaTipo entita, int id, string campo, string? valore, CancellationToken ct)
    {
        // Il rifiuto riguarda il dato del record, non il job, il tipo di arricchimento o l'utente successivo.
        // Le Proposte restano anche quando il job di origine viene eliminato: sono la memoria della decisione.
        var valori = await db.Proposte.AsNoTracking()
            .Where(p => p.Entita == entita && p.EntitaId == id && p.Campo == campo && p.Stato == StatoProposta.Rifiutata)
            .Select(p => p.ValoreProposto).ToListAsync(ct);
        return valori.Any(precedente => StessoValore(campo, precedente, valore));
    }

    private async Task<bool> EmailEsclusaManualmenteAsync(EntitaTipo entita, int id, string? valore, CancellationToken ct)
    {
        if (entita != EntitaTipo.Contatto || Norm(valore) is not { } email) return false;
        var escluse = await db.Proposte.AsNoTracking()
            .Where(p => p.Entita == entita && p.EntitaId == id && p.Campo == "email"
                && p.Tipo == CampiSpeciali.TipoEsclusioneEmailManuale && p.Stato == StatoProposta.Rifiutata)
            .Select(p => p.ValoreProposto).ToListAsync(ct);
        return escluse.Any(x => Norm(x) == email);
    }

    private static bool StessoValore(string campo, string? precedente, string? nuovo)
    {
        if (Norm(precedente) == Norm(nuovo)) return true;
        if (precedente is null || nuovo is null
            || campo is not (CampiSpeciali.AggancioLinkedIn or CampiSpeciali.NuovoContatto or CampiSpeciali.Esperienze)) return false;
        try
        {
            // Headline, località, ruolo e ordine delle proprietà JSON possono cambiare senza cambiare la persona rifiutata.
            var profiloPrecedente = ProfiloProposto(campo, precedente);
            var profiloNuovo = ProfiloProposto(campo, nuovo);
            if (profiloPrecedente is not null && profiloNuovo is not null) return profiloPrecedente == profiloNuovo;
            return JsonNode.DeepEquals(JsonNode.Parse(precedente), JsonNode.Parse(nuovo));
        }
        catch (JsonException)
        {
            // Un vecchio payload non valido non deve impedire gli arricchimenti successivi.
            return false;
        }
    }

    private static string? ProfiloProposto(string campo, string valore)
    {
        if (campo == CampiSpeciali.AggancioLinkedIn)
        {
            var aggancio = JsonSerializer.Deserialize<AggancioLinkedIn>(valore, Json);
            return Norm(PersonFinder.ProfileIdDaUrl(aggancio?.Url) ?? aggancio?.ProfileId);
        }
        if (campo == CampiSpeciali.NuovoContatto)
        {
            var campi = JsonSerializer.Deserialize<Dictionary<string, string?>>(valore, Json);
            return Norm(PersonFinder.ProfileIdDaUrl(campi?.GetValueOrDefault("linkedIn")));
        }
        return null;
    }

    private async Task<int?> AziendaIdAsync(EntitaTipo e, int id, CancellationToken ct) =>
        e == EntitaTipo.Azienda ? id : await db.Contatti.Where(c => c.Id == id).Select(c => (int?)c.AziendaId).FirstOrDefaultAsync(ct);

    public async Task<string?> ValoreAttualeAsync(EntitaTipo e, int id, string campo, Riferimenti rif, CancellationToken ct)
    {
        if (e == EntitaTipo.Azienda)
        {
            var a = await db.Aziende.AsNoTracking().Include(x => x.ChiaviEsterne).FirstOrDefaultAsync(x => x.Id == id, ct);
            if (a is null) return null;
            if (campo.StartsWith("chiave.") && rif.Tipi.TryGetValue(campo[7..], out var t))
                return a.ChiaviEsterne.FirstOrDefault(k => k.TipoId == t.Id)?.Valore;
            return EntityWriter.LeggiAzienda(a, campo, rif);
        }
        var c = await db.Contatti.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return null;
        return campo switch
        {
            CampiSpeciali.AggancioLinkedIn => c.LinkedIn,
            CampiSpeciali.Esperienze => null,
            _ => EntityWriter.LeggiContatto(c, campo),
        };
    }

    /// <summary>Applica una Proposta. Restituisce null se riuscita, altrimenti il motivo.</summary>
    public async Task<string?> ApplicaAsync(Proposta p, string utenteId, Riferimenti rif, CancellationToken ct)
    {
        if (p.Stato != StatoProposta.InAttesa) return "La proposta non è più in attesa";
        // Una proposta non si applica a un record che l'utente può solo leggere.
        var tipo = p.Entita == EntitaTipo.Azienda ? EntitaCondivisibili.Azienda : p.Entita == EntitaTipo.Contatto ? "contatto" : EntitaCondivisibili.Oggetto;
        if (!await PermessiModifica.PuoModificareSorgenteAsync(db, vis, tipo, p.EntitaId, ct)) return "Record condiviso in sola lettura";
        await using var tx = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        if (p.Campo == "email" && await EmailEsclusaManualmenteAsync(p.Entita, p.EntitaId, p.ValoreProposto, ct))
        {
            p.Stato = StatoProposta.Superata;
            p.DecisaIl = DateTime.UtcNow;
            p.DecisaDa = utenteId;
            await db.SaveChangesAsync(ct);
            if (tx is not null) await tx.CommitAsync(ct);
            return "Email esclusa dalle proposte future";
        }
        db.Audit.Imposta(utenteId, Origine.Arricchimento, p.JobId);
        try
        {
            if (p.Entita == EntitaTipo.Azienda)
            {
                var a = await entita.CaricaAziendaAsync(p.EntitaId, ct);
                if (a is null) return "Azienda inesistente";
                if (p.Campo == CampiSpeciali.NuovoContatto)
                {
                    var campi = JsonSerializer.Deserialize<Dictionary<string, string?>>(p.ValoreProposto ?? "{}", Json) ?? [];
                    var c = new Contatto { AziendaId = a.Id };
                    await entita.ApplicaContattoAsync(c, campi, rif, ct);
                    c.Principale = !await db.Contatti.AnyAsync(x => x.AziendaId == a.Id, ct);
                    db.Contatti.Add(c);
                }
                else
                {
                    var campi = new Dictionary<string, string?> { [p.Campo] = p.ValoreProposto };
                    await entita.ApplicaAziendaAsync(a, campi, rif, ct);
                }
            }
            else
            {
                var c = await db.Contatti.Include(x => x.Esperienze).FirstOrDefaultAsync(x => x.Id == p.EntitaId, ct);
                if (c is null) return "Contatto inesistente";
                switch (p.Campo)
                {
                    case CampiSpeciali.AggancioLinkedIn:
                        var ag = JsonSerializer.Deserialize<AggancioLinkedIn>(p.ValoreProposto ?? "{}", Json)!;
                        c.LinkedIn = ag.Url;
                        c.LinkedInProfileId = ag.ProfileId;
                        c.LinkedInHeadline = ag.Headline ?? c.LinkedInHeadline;
                        c.LinkedInLocalita = ag.Localita ?? c.LinkedInLocalita;
                        c.LinkedInAgganciatoIl = DateTime.UtcNow;
                        break;
                    case CampiSpeciali.Esperienze:
                        var esp = JsonSerializer.Deserialize<List<EsperienzaInput>>(p.ValoreProposto ?? "[]", Json) ?? [];
                        db.Esperienze.RemoveRange(c.Esperienze);
                        foreach (var e in esp)
                            c.Esperienze.Add(new EsperienzaLinkedIn
                            {
                                Azienda = e.Azienda, AziendaLinkedInUrl = e.AziendaLinkedInUrl, Ruolo = e.Ruolo, Inizio = e.Inizio, Fine = e.Fine, Attuale = e.Attuale,
                            });
                        c.ProfiloImportatoIl = DateTime.UtcNow;
                        break;
                    case CampiSpeciali.Principale:
                        // Toglie il flag al principale attuale e chiude le altre proposte di principale dell'Azienda.
                        await entita.ImpostaPrincipaleAsync(c, ct);
                        break;
                    case CampiSpeciali.MancataConsegnaEmail:
                        // L'utente conferma che l'email non è stata consegnata: si comporta come una casella inesistente.
                        // Si esclude solo l'indirizzo citato nel rapporto, se è ancora quello del contatto.
                        var emailRespinta = KeyNormalizer.Email(c.Email) is { } emailContatto
                            && ((p.ValoreProposto ?? "").Contains(emailContatto, StringComparison.OrdinalIgnoreCase)
                                || (p.Evidenze ?? "").Contains($"per {emailContatto}.", StringComparison.OrdinalIgnoreCase))
                            ? emailContatto : null;
                        if (emailRespinta is not null)
                        {
                            await MancataConsegnaOutlook.GestisciCasellaInesistenteAsync(db, services, c.Id, utenteId, emailRespinta,
                                p.ValoreProposto ?? "", ct);
                            // Accodando «Indovina email» il contesto viene svuotato: la proposta va riagganciata per salvarne lo stato.
                            if (db.Entry(p).State == EntityState.Detached) db.Proposte.Attach(p);
                        }
                        break;
                    default:
                        await entita.ApplicaContattoAsync(c, new() { [p.Campo] = p.ValoreProposto }, rif, ct);
                        if (p.Campo == "email" && p.Tipo == EmailPersonaleReferente.TipoJob)
                            SostituisciEmailGenerica(c, p, utenteId);
                        break;
                }
            }
            p.Stato = StatoProposta.Applicata;
            p.DecisaIl = DateTime.UtcNow;
            p.DecisaDa = utenteId;
            await AggiornaRiepilogoJobItemAsync(p, ct);
            await db.SaveChangesAsync(ct);
            if (tx is not null) await tx.CommitAsync(ct);
            return null;
        }
        catch (ValidazioneException ex)
        {
            db.ChangeTracker.Clear();
            return ex.Message;
        }
        catch (DbUpdateException ex)
        {
            db.ChangeTracker.Clear();
            return "Conflitto con un altro record: " + (ex.InnerException?.Message ?? ex.Message);
        }
    }

    /// <summary>Aggiorna il conteggio delle proposte nel risultato già scritto dal worker per l'item.</summary>
    private async Task AggiornaRiepilogoJobItemAsync(Proposta proposta, CancellationToken ct)
    {
        if (proposta.JobItemId is not { } jobItemId) return;
        var item = await db.JobItems.FindAsync([jobItemId], ct);
        if (item?.Risultato is not { Length: > 0 } risultato) return;

        try
        {
            var json = JsonNode.Parse(risultato) as JsonObject;
            if (json is null || !json.TryGetPropertyValue("riepilogo", out var nodoRiepilogo)
                || nodoRiepilogo is not JsonValue valoreRiepilogo
                || !valoreRiepilogo.TryGetValue<string>(out var riepilogo)) return;

            var totale = await db.Proposte.CountAsync(x => x.JobItemId == jobItemId, ct);
            var applicate = await db.Proposte.CountAsync(
                x => x.JobItemId == jobItemId && x.Stato == StatoProposta.Applicata, ct);
            // La proposta corrente è nello ChangeTracker e non ancora nel database: il conteggio SQL non la vede.
            if (proposta.Stato == StatoProposta.Applicata) applicate++;

            var riepilogoAggiornato = ConteggioProposte.Replace(
                riepilogo, m => $"{m.Groups["prefisso"].Value}{totale} proposte ({applicate} applicate)", 1);
            if (riepilogoAggiornato == riepilogo) return;

            json["riepilogo"] = riepilogoAggiornato;
            item.Risultato = json.ToJsonString(Json);
        }
        catch (JsonException)
        {
            // Un risultato storico non valido non deve impedire l'approvazione della proposta.
        }
    }

    public async Task RifiutaAsync(Proposta p, string utenteId, CancellationToken ct)
    {
        p.Stato = StatoProposta.Rifiutata;
        p.DecisaIl = DateTime.UtcNow;
        p.DecisaDa = utenteId;
        await db.SaveChangesAsync(ct);
    }
}
