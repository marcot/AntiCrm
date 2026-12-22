using System.Globalization;
using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Entita;
using AntiCrm.Api.Features.Query;
using AntiCrm.Api.Features.SharePoint;
using AntiCrm.Api.Features.Viste;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Arricchimento;

public sealed record EsitoAvvioPianificazione(Job? Job, string? Errore = null, bool Conflitto = false, bool NonTrovata = false);

/// <summary>Avvia una vista salvata; la transazione serializza avvii manuali e giro automatico.</summary>
public sealed class EsecuzionePianificazioni(AppDbContext db, QueryService query, RegistroArricchimenti registro, IServiceProvider servizi,
    ImpostazioniArricchimento imp)
{
    public async Task<EsitoAvvioPianificazione> AvviaAsync(int id, string utenteId, bool automatica, CancellationToken ct)
    {
        // SQLite acquisisce il lock di scrittura all'inizio della transazione: due richieste non creano due job.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var p = await db.Pianificazioni.FindAsync([id], ct);
        if (p is null) return new(null, "Pianificazione inesistente", NonTrovata: true);
        // Le pianificazioni già salvate prima del blocco non devono continuare a partire dal timer.
        // L'arricchimento resta invece disponibile per i job manuali.
        if (!PoliticaPianificazioni.Pianificabile(p.Tipo))
            return new(null, "Questo arricchimento non è disponibile nelle pianificazioni");
        if (automatica && (!p.Attiva || p.UltimaEsecuzione is { } ultima && ultima.AddDays(p.FrequenzaGiorni) > DateTime.UtcNow))
            return new(null);

        var inCorso = await db.Jobs.AnyAsync(j => j.PianificazioneId == id &&
            (j.Stato == StatoJob.InCoda || j.Stato == StatoJob.InCorso || j.Stato == StatoJob.InPausa), ct);
        if (inCorso) return new(null, "Questa verifica è già in coda, in esecuzione o in pausa", Conflitto: true);

        var arr = registro.Trova(p.Tipo);
        if (arr is null) return new(null, "Arricchimento sconosciuto");
        if (p.Tipo == MonitorConsegnaOutlook.TipoJob && p.OggettoCustomId is null)
            return new(null, "Questa pianificazione richiede una vista dell'oggetto Attività");
        if (p.OggettoCustomId is not null && p.Tipo != MonitorConsegnaOutlook.TipoJob)
            return new(null, "Questa pianificazione richiede una vista Aziende o Contatti");
        // Una pianificazione gira fuori da una richiesta HTTP: per LinkedIn il controllo deve usare
        // l'identità che verrà salvata nel Job, non un eventuale cookie condiviso o l'assenza di HttpContext.
        var motivoDisponibilita = arr.Risorsa == Risorse.LinkedIn
            ? await LinkedInServizio.CookieMancanteAsync(servizi, ct, utenteId)
            : await arr.NonDisponibileAsync(servizi, ct);
        if (motivoDisponibilita is { } motivo) return new(null, motivo);
        // Il limite giornaliero LinkedIn blocca solo l'avvio manuale: un giro automatico parte lo stesso e il worker
        // metterà in pausa i job appena il contatore raggiunge il limite (poi li riprende alla mezzanotte UTC).
        if (!automatica && await ArricchimentoEndpoints.MotivoLimiteLinkedInAsync(db, arr, imp, utenteId, ct) is { } motivoLimite)
            return new(null, motivoLimite, Conflitto: true);

        List<int> ids;
        IReadOnlyCollection<(int EntitaId, string? Parametri)> items;
        if (p.OggettoCustomId is { } oggettoId)
        {
            if (!await db.OggettiCustom.AnyAsync(o => o.Id == oggettoId && o.Codice == "attivita" && o.Attivo, ct))
                return new(null, "L'oggetto Attività della pianificazione non è disponibile");
            var vistaAttivita = await db.VisteOggetto.FirstOrDefaultAsync(v => v.Id == p.VistaId && v.OggettoCustomId == oggettoId
                && (v.OwnerId == utenteId || v.Condivisa), ct);
            if (vistaAttivita is null) return new(null, "La vista Attività della pianificazione non è più disponibile");
            ids = await query.IdsOggettoAsync(oggettoId, VisteOggettoEndpoints.Definizione(vistaAttivita) with { Ids = null }, ct);
            if (ids.Count > 20000) return new(null, "Troppi record in un solo job (massimo 20.000)");
            items = await PreparaControlliConsegnaAsync(oggettoId, ids, ct);
        }
        else
        {
            var vista = await db.Viste.FindAsync([p.VistaId], ct);
            if (vista is null || vista.Entita != arr.Entita) return new(null, "La vista della verifica non è più disponibile");
            ids = await query.IdsAsync(arr.Entita, VisteEndpoints.Definizione(vista) with { Ids = null }, ct);
            if (ids.Count > 20000) return new(null, "Troppi record in un solo job (massimo 20.000)");
            items = ids.Select(id => (id, (string?)null)).ToArray();
        }
        if (items.Count == 0)
        {
            // Un giro automatico senza record idonei non deve riprovare ogni dieci minuti.
            if (automatica)
            {
                p.UltimaEsecuzione = DateTime.UtcNow;
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            }
            return new(null, p.OggettoCustomId is null ? "Nessun record nella vista" : "Nessuna email inviata da controllare nella vista");
        }

        p.UltimaEsecuzione = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        var entita = p.OggettoCustomId is not null
            ? "email"
            : arr.Entita == EntitaTipo.Azienda
                ? (items.Count == 1 ? "azienda" : "aziende")
                : (items.Count == 1 ? "contatto" : "contatti");
        var descrizione = $"{arr.Nome} su {items.Count} {entita}";
        var job = await ArricchimentoEndpoints.CreaJobConItemAsync(db, arr, items, utenteId, descrizione, p.Id, null, ct);
        await tx.CommitAsync(ct);
        return new(job);
    }

    private async Task<IReadOnlyCollection<(int EntitaId, string? Parametri)>> PreparaControlliConsegnaAsync(int oggettoId,
        IReadOnlyCollection<int> attivitaIds, CancellationToken ct)
    {
        if (attivitaIds.Count == 0) return [];
        var definizioneContattoId = await db.DefinizioniRelazione
            .Where(r => r.SorgenteTipo == "oggetto" && r.SorgenteOggettoId == oggettoId && r.Chiave == "contatto" && r.Attiva)
            .Select(r => (int?)r.Id).FirstOrDefaultAsync(ct);
        if (definizioneContattoId is null) return [];

        var relazioni = await db.RelazioniOggetto.AsNoTracking()
            .Where(r => r.DefinizioneRelazioneId == definizioneContattoId && r.SorgenteRecordId != null
                && attivitaIds.Contains(r.SorgenteRecordId.Value) && r.DestinazioneContattoId != null)
            .Select(r => new { AttivitaId = r.SorgenteRecordId!.Value, ContattoId = r.DestinazioneContattoId!.Value })
            .ToListAsync(ct);
        var contattoPerAttivita = relazioni.GroupBy(r => r.AttivitaId).ToDictionary(g => g.Key, g => g.First().ContattoId);
        var record = await db.RecordOggetto.AsNoTracking()
            .Where(r => r.OggettoCustomId == oggettoId && attivitaIds.Contains(r.Id))
            .Select(r => new { r.Id, r.CustomFields, r.ProprietarioId, r.UpdatedAt })
            .ToListAsync(ct);
        var attivi = await db.JobItems.AsNoTracking()
            .Where(i => i.Parametri != null && (i.Stato == StatoItem.InCoda || i.Stato == StatoItem.InCorso)
                && db.Jobs.Any(j => j.Id == i.JobId && j.Tipo == MonitorConsegnaOutlook.TipoJob
                    && (j.Stato == StatoJob.InCoda || j.Stato == StatoJob.InCorso || j.Stato == StatoJob.InPausa)))
            .Select(i => i.Parametri!)
            .ToListAsync(ct);
        var attivitaAttive = attivi.Select(DeserializzaParametri).Where(p => p?.AttivitaId is not null)
            .Select(p => p!.AttivitaId!.Value).ToHashSet();
        var contattiId = contattoPerAttivita.Values.Distinct().ToList();
        var contattiIdValidi = await db.Contatti.AsNoTracking()
            .Where(c => contattiId.Contains(c.Id) && c.CancellazioneGdprIl == null)
            .Select(c => c.Id).ToHashSetAsync(ct);

        var items = new List<(int EntitaId, string? Parametri)>();
        foreach (var attivita in record)
        {
            if (!contattoPerAttivita.TryGetValue(attivita.Id, out var contattoId) || !contattiIdValidi.Contains(contattoId)
                || attivita.ProprietarioId is not { Length: > 0 } proprietarioId || attivitaAttive.Contains(attivita.Id)) continue;
            if (!LeggiCampiAttivita(attivita.CustomFields, out var destinatario, out var oggetto, out var inviataIl, out var controllata)
                || controllata || string.IsNullOrWhiteSpace(destinatario)) continue;
            var email = KeyNormalizer.Email(destinatario);
            if (email is null) continue;
            var dataInvio = !string.IsNullOrWhiteSpace(inviataIl)
                && DateTime.TryParse(inviataIl, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed)
                    ? parsed : attivita.UpdatedAt;
            if (dataInvio.Kind == DateTimeKind.Unspecified) dataInvio = DateTime.SpecifyKind(dataInvio, DateTimeKind.Utc);
            var parametri = JsonSerializer.Serialize(new ParametriMonitorConsegnaOutlook(email, oggetto, dataInvio, attivita.Id, proprietarioId),
                ProposteService.Json);
            items.Add((contattoId, parametri));
        }
        return items;
    }

    private static ParametriMonitorConsegnaOutlook? DeserializzaParametri(string json)
    {
        try { return JsonSerializer.Deserialize<ParametriMonitorConsegnaOutlook>(json, ProposteService.Json); }
        catch (JsonException) { return null; }
    }

    private static bool LeggiCampiAttivita(string json, out string destinatario, out string oggetto, out string? inviataIl, out bool controllata)
    {
        destinatario = "";
        oggetto = "";
        inviataIl = null;
        controllata = false;
        try
        {
            using var document = JsonDocument.Parse(json);
            var campi = document.RootElement;
            if (!campi.TryGetProperty("tipo", out var tipo) || tipo.GetString() != "Email"
                || !campi.TryGetProperty("stato", out var stato) || stato.GetString() != EmailAttivitaService.StatoInviata
                || !campi.TryGetProperty("destinatario", out var email) || email.ValueKind != JsonValueKind.String) return false;
            destinatario = email.GetString() ?? "";
            oggetto = campi.TryGetProperty("oggettoEmail", out var titolo) && titolo.ValueKind == JsonValueKind.String
                ? titolo.GetString() ?? "" : "";
            inviataIl = campi.TryGetProperty("inviataIl", out var data) && data.ValueKind == JsonValueKind.String ? data.GetString() : null;
            controllata = campi.TryGetProperty("consegnaControllata", out var done) && done.ValueKind == JsonValueKind.True;
            return true;
        }
        catch (JsonException) { return false; }
    }
}
