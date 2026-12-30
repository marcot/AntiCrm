using System.Net;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Entita;
using AntiCrm.Enrichment.Email;
using AntiCrm.Enrichment.Http;
using AntiCrm.Enrichment.LinkedIn;
using AntiCrm.Enrichment.Reportaziende;
using AntiCrm.Enrichment.Text;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Arricchimento;

/// <summary>
/// Accesso a reportaziende.it per gli arricchimenti. L'account viene da REPORTAZIENDE_USERNAME e
/// REPORTAZIENDE_PASSWORD; il proxy dal pool pubblico della verifica email (stessa logica di rotazione). È un
/// abbonamento condiviso: un solo accesso alla volta, come impone la risorsa «reportaziende».
/// </summary>
public sealed class ReportAziendeServizio(IConfiguration config, IEmailProxyPool pool) : IDisposable
{
    /// <summary>Codice della chiave esterna con il link alla scheda (ImportEndpoints, Seeder).</summary>
    public const string ChiaveTipo = "reportaziende_url";

    private readonly object _lock = new();
    private ClientReportaziende? _client;

    /// <summary>Motivo per cui mancano le credenziali, o null se sono configurate.</summary>
    public string? MotivoCredenziali() =>
        string.IsNullOrWhiteSpace(config["REPORTAZIENDE_USERNAME"]) || string.IsNullOrWhiteSpace(config["REPORTAZIENDE_PASSWORD"])
            ? "Credenziali reportaziende.it non configurate: imposta REPORTAZIENDE_USERNAME e REPORTAZIENDE_PASSWORD"
            : null;

    public ClientReportaziende Client()
    {
        lock (_lock)
        {
            return _client ??= new ClientReportaziende(pool, proxy => new SessioneReportaziende(
                new CurlWebFetcher(new CookieContainer(), new Uri(proxy)),
                config["REPORTAZIENDE_USERNAME"]!, config["REPORTAZIENDE_PASSWORD"]!));
        }
    }

    public void Dispose()
    {
        lock (_lock) _client?.Dispose();
    }
}

/// <summary>
/// azienda.sito-e-contatto-reportaziende: apre la scheda reportaziende.it dell'Azienda (via proxy) e ne legge il sito
/// dichiarato e il referente con la carica legale, di solito il CEO. Il sito, fonte affidabile, va direttamente nel
/// campo Sito. Il referente diventa Contatto: principale se è l'unico, altrimenti vale la regola del principale.
/// </summary>
public sealed class SitoEContattoReportaziende(ReportAziendeServizio rs) : IArricchimento
{
    public string Tipo => "azienda.sito-e-contatto-reportaziende";
    public EntitaTipo Entita => EntitaTipo.Azienda;
    public string Nome => "Sito e Contatto Principale con Reportaziende";
    public string Descrizione => "Apre la scheda reportaziende.it dell'Azienda tramite proxy: scrive il sito dichiarato direttamente nel campo Sito e aggiunge come Contatto il referente con la carica legale (di solito il CEO). È principale se è l'unico, altrimenti vale la regola del principale.";
    public string Risorsa => Risorse.Reportaziende;
    public double SecondiStimati => 15;
    public async Task<string?> NonDisponibileAsync(IServiceProvider sp, CancellationToken ct)
    {
        if (rs.MotivoCredenziali() is { } manca) return manca;
        await using var scope = sp.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ImpostazioniArricchimento>().ProxyEmailPubbliciAsync(ct)
            ? null
            : "Attiva «Usa proxy pubblici SOCKS5» in Impostazioni › Arricchimenti: reportaziende.it si legge solo via proxy";
    }

    public async Task<EsitoArricchimento> EseguiAsync(ContestoItem ctx, CancellationToken ct)
    {
        if (await NonDisponibileAsync(ctx.Services, ct) is { } motivo) throw new ArricchimentoException(TipoErrore.NonValido, motivo);
        var a = await AiutiAzienda.AziendaAsync(ctx, ctx.EntitaId, ct);
        var chiave = await ctx.Db.ChiaviEsterne.AsNoTracking()
            .Where(k => k.AziendaId == a.Id && k.Tipo!.Codice == ReportAziendeServizio.ChiaveTipo)
            .Select(k => k.Valore).FirstOrDefaultAsync(ct);
        if (string.IsNullOrWhiteSpace(chiave))
            return EsitoArricchimento.Saltato("Manca la chiave «Scheda reportaziende.it»: importa l'elenco con il link alla scheda o aggiungila a mano", EsitiItem.PrerequisitoMancante);

        var url = chiave.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? chiave : "https://" + chiave;
        var lettura = await rs.Client().LeggiAsync(url, ct);
        switch (lettura.Stato)
        {
            case StatoLetturaReportaziende.NonAutenticato:
                throw new ArricchimentoException(TipoErrore.BloccoRisorsa, "Login a reportaziende.it non riuscito: verifica REPORTAZIENDE_USERNAME e REPORTAZIENDE_PASSWORD");
            case StatoLetturaReportaziende.NessunProxy:
                throw new ArricchimentoException(TipoErrore.Transitorio, "Nessun proxy pubblico disponibile per reportaziende.it: il pool è vuoto o i proxy sono in quarantena");
            case StatoLetturaReportaziende.NonRaggiungibile:
            case StatoLetturaReportaziende.Bloccato:
                throw new ArricchimentoException(TipoErrore.Transitorio, "reportaziende.it non risponde tramite i proxy disponibili");
            case StatoLetturaReportaziende.Paywall:
                return EsitoArricchimento.Saltato("La scheda reportaziende.it resta chiusa: il piano dell'abbonamento non include sito e cariche", EsitiItem.NonTrovato);
        }

        var dati = SchedaReportaziende.Parse(lettura.Html);
        var sito = dati.SitiCandidati.FirstOrDefault();
        // Un sito già confermato dalla P.IVA («match»/«corrected») non si sovrascrive con quello della scheda,
        // che non è verificato: il dato di Reportaziende resta nell'anomalia, per un controllo a mano.
        var statoSito = EntityWriter.LeggiAzienda(a, "custom.stato_verifica_sito", ctx.Rif);
        var sitoConfermato = statoSito is "match" or "corrected" && !string.IsNullOrWhiteSpace(a.Sito);
        var sitoCambia = sito is not null && !sitoConfermato && Domini.Registrabile(sito) != Domini.Registrabile(a.Sito);

        var ordine = (await RuoliCercati.InOrdineAsync(ctx.Db, ct)).ToList();
        int? PrioritaRuolo(CaricaLegale c) => RuoliCercati.Di(c.Carica) is { } categoria && ordine.IndexOf(categoria) is var i and >= 0 ? i + 1 : null;
        var referente = SchedaReportaziende.Referente(dati.Cariche, PrioritaRuolo);

        var entita = ctx.Services.GetRequiredService<EntitaService>();
        var anomalie = new List<string>();
        Contatto? nuovo = null;
        var giaPresente = false;
        if (referente is not null)
        {
            var chiaveNome = PersonFinder.NormalizzaPersona(referente.Nome);
            var contatti = await ctx.Db.Contatti.AsNoTracking().Where(c => c.AziendaId == a.Id).Select(c => new { c.Nome, c.Cognome }).ToListAsync(ct);
            giaPresente = contatti.Any(c => PersonFinder.NormalizzaPersona($"{c.Nome} {c.Cognome}") == chiaveNome);
            if (!giaPresente)
            {
                var c = new Contatto { AziendaId = a.Id };
                try
                {
                    await entita.ApplicaContattoAsync(c, new Dictionary<string, string?> { ["nomeCompleto"] = referente.Nome, ["ruolo"] = referente.Carica }, ctx.Rif, ct);
                    ctx.Db.Contatti.Add(c);
                    await ctx.Db.SaveChangesAsync(ct);
                    nuovo = c;
                }
                catch (ValidazioneException ex)
                {
                    anomalie.Add($"{referente.Nome} non importato ({string.Join("; ", ex.Errori.Values.SelectMany(x => x))})");
                }
            }
        }
        else anomalie.Add("La scheda non riporta cariche legali");

        // Il contatto è l'unico dell'Azienda: diventa il principale. Altrimenti vale la regola condivisa.
        string? promosso = null, proposto = null;
        PropostaNuova? sostituzione = null;
        if (nuovo is not null)
        {
            var totale = await ctx.Db.Contatti.CountAsync(c => c.AziendaId == a.Id, ct);
            if (totale == 1)
            {
                await entita.ImpostaPrincipaleAsync(nuovo, ct);
                promosso = nuovo.NomeCompleto;
            }
            else
            {
                var regola = await PrincipaleAzienda.RegolaAsync(ctx, a.Id, ct);
                promosso = regola.Promosso;
                sostituzione = regola.Sostituzione;
                proposto = regola.Proposto;
            }
        }

        if (sito is not null && sitoConfermato && Domini.Registrabile(sito) != Domini.Registrabile(a.Sito))
            anomalie.Add($"La scheda dichiara {sito}, ma il sito attuale ({a.Sito}) è già confermato dalla P.IVA: non sostituito");
        if (dati.SitiCandidati.Count > 1)
            anomalie.Add($"La scheda dichiara più siti: scritto il primo ({sito}); gli altri: {string.Join(", ", dati.SitiCandidati.Skip(1))}");

        var modificato = sitoCambia || nuovo is not null || promosso is not null || sostituzione is not null;
        var esito = new EsitoArricchimento
        {
            Codice = modificato ? EsitiItem.Elaborato : sito is null && referente is null ? EsitiItem.NonTrovato : EsitiItem.GiaAggiornato,
            Riepilogo = $"Sito: {sito ?? "non dichiarato"}{(sitoCambia ? " (scritto nel campo Sito)" : "")}; "
                + (referente is null ? "nessuna carica legale"
                    : $"referente: {referente.Nome} ({referente.Carica}){(nuovo is not null ? ", aggiunto come contatto" : giaPresente ? ", già presente" : "")}")
                + (promosso is not null ? $"; principale: {promosso}" : sostituzione is not null ? $"; proposto come principale: {proposto}" : ""),
            Grezzo = new { Sito = sito, SitiDichiarati = dati.SitiCandidati, Cariche = dati.Cariche, Referente = referente },
            Anomalia = anomalie.Count > 0 ? string.Join(". ", anomalie) : null,
        };
        if (sostituzione is not null) esito.Proposte.Add(sostituzione);
        if (sitoCambia)
        {
            // Fonte affidabile: il sito dichiarato dalla scheda va direttamente nel campo Sito, senza proposta.
            esito.AggiornamentiDiretti = (db, rif) =>
            {
                var t = db.Aziende.First(x => x.Id == a.Id);
                EntityWriter.ImpostaAzienda(t, "sito", sito, rif, new ErroriValidazione());
            };
        }
        return esito;
    }
}
