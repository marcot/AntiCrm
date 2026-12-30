using AntiCrm.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.BlackList;

/// <summary>Rende inattive le sole proiezioni GDPR scadute; le esclusioni business non vengono mai toccate.</summary>
public sealed class GdprRetentionService(AppDbContext db)
{
    public async Task<int> RimuoviScaduteAsync(CancellationToken ct = default)
    {
        var ora = DateTime.UtcNow;
        var scadute = await db.EsclusioniGdpr.Where(x => x.RimossaIl == null && x.ScadeIl <= ora).ToListAsync(ct);
        foreach (var proiezione in scadute)
        {
            proiezione.RimossaIl = ora;
            proiezione.RimossaDa = "retention GDPR";
            proiezione.MotivoRimozione = "Scadenza a tre anni di calendario";
        }
        if (scadute.Count > 0) await db.SaveChangesAsync(ct);
        return scadute.Count;
    }
}

public sealed class GdprRetentionWorker(IServiceScopeFactory scopes, ILogger<GdprRetentionWorker> logger) : BackgroundService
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
                var count = await scope.ServiceProvider.GetRequiredService<GdprRetentionService>().RimuoviScaduteAsync(stoppingToken);
                if (count > 0) logger.LogInformation("Retention GDPR: {Count} proiezioni scadute rese inattive", count);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogError(ex, "Errore nella retention delle proiezioni GDPR"); }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
