using System.Globalization;
using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Lead;

public sealed record RetentionResult(int LeadAnonimizzati, int ConsensiAnonimizzati);

/// <summary>Applica i tempi di conservazione configurati per finalità, anonimizzando i dati personali scaduti.</summary>
public sealed class LeadPrivacyRetentionService(AppDbContext db)
{
    private const string TitoloAnonimo = "Lead anonimizzato";

    /// <summary>
    /// Campi del record lead che restano dopo l'anonimizzazione. Tutti gli altri (dati personali e campi personalizzati non core)
    /// vengono rimossi.
    /// </summary>
    private static readonly HashSet<string> CampiConservati = new(StringComparer.OrdinalIgnoreCase)
    {
        "fonte", "moduloWeb", "punteggio", "motivazionePunteggio", "avvisoBlackList", "stato", "convertitoIl",
    };

    public async Task<RetentionResult> AnonimizzaScadutiAsync(CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var consensi = await db.Consensi.Include(x => x.FinalitaTrattamento).Where(x => x.AnonimizzatoIl == null && x.FinalitaTrattamento!.ConservazioneGiorni > 0).ToListAsync(ct);
        var emailScadenze = consensi.Where(x => !string.IsNullOrWhiteSpace(x.EmailNormalizzata))
            .GroupBy(x => x.EmailNormalizzata!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.Key, x => x.Max(c => c.RegistratoIl.AddDays(c.FinalitaTrattamento!.ConservazioneGiorni)), StringComparer.OrdinalIgnoreCase);
        // Il campo «anonimizzatoIl» e l'email vivono nel JSON dei CustomFields: il filtro si fa in memoria sui record del lead.
        var oggettoId = await db.OggettiCustom.Where(x => x.Codice == LeadRecordService.Oggetto).Select(x => x.Id).FirstOrDefaultAsync(ct);
        var leads = await db.RecordOggetto.Where(x => x.OggettoCustomId == oggettoId).ToListAsync(ct);
        var ora = new DateTimeOffset(now, TimeSpan.Zero).ToString("O", CultureInfo.InvariantCulture);
        var leadCount = 0;
        foreach (var record in leads)
        {
            var campi = LeadRecordService.CampiDi(record);
            if (LeadRecordService.Testo(campi, "anonimizzatoIl") is not null) continue;
            if (LeadRecordService.Testo(campi, "email") is not { Length: > 0 } email) continue;
            if (!emailScadenze.TryGetValue(email, out var scadenza) || record.CreatedAt >= scadenza || scadenza > now) continue;
            Anonimizza(record, ora);
            leadCount++;
        }
        var consensoCount = 0;
        foreach (var consenso in consensi)
        {
            var scadenza = consenso.RegistratoIl.AddDays(consenso.FinalitaTrattamento!.ConservazioneGiorni);
            if (scadenza > now) continue;
            consenso.Soggetto = "anonimo"; consenso.EmailNormalizzata = null; consenso.IndirizzoIp = null; consenso.UserAgent = null;
            consenso.Prova = null; consenso.TokenRevocaHash = null; consenso.TokenRevocaScadenza = null; consenso.TokenOptInHash = null;
            consenso.TokenOptInScadenza = null; consenso.AnonimizzatoIl = now;
            consensoCount++;
        }
        if (consensoCount > 0)
        {
            var ids = consensi.Where(x => x.AnonimizzatoIl == now).Select(x => x.Id).ToArray();
            var campiPersonali = new[]
            {
                nameof(Consenso.Soggetto), nameof(Consenso.EmailNormalizzata), nameof(Consenso.IndirizzoIp),
                nameof(Consenso.UserAgent), nameof(Consenso.Prova), nameof(Consenso.TokenRevocaHash), nameof(Consenso.TokenOptInHash),
            };
            await db.Storico.Where(x => x.Entita == nameof(Consenso) && ids.Contains(x.EntitaId) && campiPersonali.Contains(x.Campo))
                .ExecuteUpdateAsync(u => u
                    .SetProperty(x => x.ValoreVecchio, x => x.ValoreVecchio == null ? null : "[redatto]")
                    .SetProperty(x => x.ValoreNuovo, x => x.ValoreNuovo == null ? null : "[redatto]"), ct);
        }
        // Il Version è incrementato dall'audit a ogni modifica del record: nessun controllo di versione qui.
        if (leadCount > 0 || consensoCount > 0) await db.SaveChangesAsync(ct);
        return new RetentionResult(leadCount, consensoCount);
    }

    /// <summary>Rimuove i dati personali dal record lead: resta la struttura (campi core non personali) per l'audit.</summary>
    private static void Anonimizza(RecordOggetto record, string ora)
    {
        var campi = LeadRecordService.CampiDi(record)
            .Where(x => CampiConservati.Contains(x.Key))
            .ToDictionary(x => x.Key, x => (object?)x.Value);
        campi["name"] = TitoloAnonimo;
        campi["anonimizzatoIl"] = ora;
        record.CustomFields = JsonSerializer.Serialize(campi);
        record.Titolo = TitoloAnonimo;
    }
}

public sealed class LeadPrivacyRetentionWorker(IServiceScopeFactory scopes, ILogger<LeadPrivacyRetentionWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken).ConfigureAwait(false);
        using var timer = new PeriodicTimer(TimeSpan.FromHours(24));
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var result = await scope.ServiceProvider.GetRequiredService<LeadPrivacyRetentionService>().AnonimizzaScadutiAsync(stoppingToken);
                logger.LogInformation("Retention Lead eseguita: {Lead} lead e {Consensi} consensi anonimizzati", result.LeadAnonimizzati, result.ConsensiAnonimizzati);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogError("Errore nell'esecuzione della retention Lead: {Tipo}", ex.GetType().Name); }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
