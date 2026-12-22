using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.AggiornamentiMassivi;

/// <summary>
/// Conservazione dei lotti di aggiornamento massivo:
/// – le anteprime non applicate (in attesa o annullate) vengono eliminate dopo 90 giorni dalla creazione;
/// – i lotti applicati o ripristinati vengono eliminati dopo N giorni dall'ultima applicazione o ripristino,
///   con N configurabile dall'Admin (predefinito 90). Le righe escono con il lotto; lo storico resta.
/// </summary>
public static class AnteprimeMassiveRetention
{
    public const string ChiaveGiorniApplicati = "massivi.conservazione.giorniApplicati";
    public const int GiorniPredefiniti = 90;
    public const int GiorniMin = 1;
    public const int GiorniMax = 3650;
    public static readonly TimeSpan ConservazioneAnteprime = TimeSpan.FromDays(90);

    public static async Task<int> GiorniApplicatiAsync(AppDbContext db, CancellationToken ct)
    {
        var valore = await db.Impostazioni.AsNoTracking().Where(x => x.Chiave == ChiaveGiorniApplicati)
            .Select(x => x.Valore).FirstOrDefaultAsync(ct);
        return int.TryParse(valore, out var giorni) && giorni is >= GiorniMin and <= GiorniMax ? giorni : GiorniPredefiniti;
    }

    public static async Task<int> PulisciAsync(AppDbContext db, DateTime ora, CancellationToken ct)
    {
        var limiteAnteprime = ora - ConservazioneAnteprime;
        var eliminateAnteprime = await db.AggiornamentiMassivi
            .Where(x => (x.Stato == StatoAggiornamento.Anteprima || x.Stato == StatoAggiornamento.Annullato) && x.CreatoIl < limiteAnteprime)
            .ExecuteDeleteAsync(ct);

        var limiteApplicati = ora.AddDays(-await GiorniApplicatiAsync(db, ct));
        var eliminateApplicati = await db.AggiornamentiMassivi
            .Where(x => (x.Stato == StatoAggiornamento.Applicato || x.Stato == StatoAggiornamento.Ripristinato)
                && (x.RipristinatoIl ?? x.ApplicatoIl ?? x.CreatoIl) < limiteApplicati)
            .ExecuteDeleteAsync(ct);

        return eliminateAnteprime + eliminateApplicati;
    }

    public static void MapConservazioneMassivi(this IEndpointRouteBuilder app)
    {
        var admin = app.MapGroup("/api/admin/aggiornamenti-massivi/conservazione").RequireAuthorization(p => p.RequireRole(Ruoli.Admin));

        admin.MapGet("", async (AppDbContext db, CancellationToken ct) =>
            Results.Ok(new { giorniApplicati = await GiorniApplicatiAsync(db, ct), predefinito = GiorniPredefiniti }));

        admin.MapPut("", async (ConservazioneMassiviRequest req, AppDbContext db, CancellationToken ct) =>
        {
            if (req.GiorniApplicati is < GiorniMin or > GiorniMax)
                return Results.BadRequest(new { message = $"La conservazione deve essere tra {GiorniMin} e {GiorniMax} giorni" });
            var i = await db.Impostazioni.FindAsync([ChiaveGiorniApplicati], ct);
            if (i is null) db.Impostazioni.Add(new Impostazione { Chiave = ChiaveGiorniApplicati, Valore = req.GiorniApplicati.ToString() });
            else i.Valore = req.GiorniApplicati.ToString();
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });
    }
}

public sealed record ConservazioneMassiviRequest(int GiorniApplicati);

/// <summary>Esegue la pulizia dei lotti massivi una volta l'ora.</summary>
public sealed class AnteprimeMassiveRetentionWorker(IServiceScopeFactory scopes, ILogger<AnteprimeMassiveRetentionWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var eliminati = await AnteprimeMassiveRetention.PulisciAsync(db, DateTime.UtcNow, stoppingToken);
                if (eliminati > 0) log.LogInformation("Eliminati {Totale} lotti di aggiornamento massivo oltre la conservazione", eliminati);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { log.LogError(ex, "Pulizia dei lotti di aggiornamento massivo non riuscita"); }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
