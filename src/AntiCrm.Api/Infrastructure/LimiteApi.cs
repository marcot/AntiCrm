using System.Collections.Concurrent;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Http;

namespace AntiCrm.Api.Infrastructure;

/// <summary>
/// Limitatore a finestra fissa partizionato per chiave (es. utente autenticato o IP): una
/// <see cref="FixedWindowRateLimiter"/> per partizione, senza coda (oltre il tetto → rifiuto immediato).
/// Le partizioni sono poche (gli utenti, più l'IP del proxy per gli anonimi) e restano in memoria.
/// </summary>
public sealed class FinestraPerPartizione(
    Func<HttpContext, string> chiave,
    int permessi,
    TimeSpan finestra,
    Func<HttpContext, bool>? esente = null) : PartitionedRateLimiter<HttpContext>
{
    private static readonly RateLimiter NessunLimite = RateLimitPartition.GetNoLimiter<string>("esente").Factory("esente");
    private readonly ConcurrentDictionary<string, FixedWindowRateLimiter> _finestre = new();

    private bool Esente(HttpContext ctx) => esente?.Invoke(ctx) == true;

    private FixedWindowRateLimiter Finestra(HttpContext ctx)
    {
        var limite = _finestre.GetOrAdd(chiave(ctx), _ => new FixedWindowRateLimiter(new FixedWindowRateLimiterOptions
        {
            PermitLimit = permessi,
            Window = finestra,
            QueueLimit = 0,
            AutoReplenishment = false,
        }));
        // Senza timer interno, il rinnovo va richiesto esplicitamente: la prima richiesta
        // dopo la scadenza apre la nuova finestra e ripristina tutti i permessi.
        limite.TryReplenish();
        return limite;
    }

    protected override RateLimitLease AttemptAcquireCore(HttpContext ctx, int permitCount) =>
        (Esente(ctx) ? NessunLimite : Finestra(ctx)).AttemptAcquire(permitCount);

    protected override ValueTask<RateLimitLease> AcquireAsyncCore(HttpContext ctx, int permitCount, CancellationToken ct) =>
        (Esente(ctx) ? NessunLimite : Finestra(ctx)).AcquireAsync(permitCount, ct);

    public override RateLimiterStatistics? GetStatistics(HttpContext ctx) =>
        (Esente(ctx) ? NessunLimite : Finestra(ctx)).GetStatistics();
}
