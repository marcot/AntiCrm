using System.Text.RegularExpressions;

namespace AntiCrm.Api.Infrastructure;

/// <summary>
/// Header di sicurezza delle pagine dell'app (`/app`). La CSP limita da dove l'app carica script, stili, font e immagini:
/// le immagini esterne, che partono da sole, sono il canale con cui un HTML o un testo del modello porterebbe fuori i dati
/// negli URL. Il sito pubblico (build Astro) e l'API restano fuori: hanno esigenze diverse.
/// </summary>
public static partial class SicurezzaHeaders
{
    /// <summary>Host-source CSP accettato: schema http(s) facoltativo, host con eventuale «*.» iniziale, porta facoltativa.</summary>
    [GeneratedRegex(@"^(https?://)?(\*\.)?[a-z0-9-]+(\.[a-z0-9-]+)+(:\d{1,5})?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HostValido();

    /// <summary>
    /// Host ammessi per le immagini da ANTICRM_CSP_IMG_HOSTS (separati da virgole o spazi). Senza schema si intende https.
    /// Le voci non valide, o troppo larghe come «*» e «https:», si scartano: renderebbero inutile la policy.
    /// </summary>
    public static IReadOnlyList<string> HostImmagini(string? valore) =>
        (valore ?? "").Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(h => HostValido().IsMatch(h))
            .Select(h => h.Contains("://", StringComparison.Ordinal) ? h.ToLowerInvariant() : "https://" + h.ToLowerInvariant())
            .Distinct()
            .ToList();

    public static string Policy(IReadOnlyList<string> hostImmagini) => string.Join("; ",
        "default-src 'self'",
        "script-src 'self'",
        // Radix, sonner e gli stili inline delle email (attributi style) richiedono 'unsafe-inline' per gli stili.
        "style-src 'self' 'unsafe-inline' https://fonts.googleapis.com",
        "font-src 'self' data: https://fonts.gstatic.com",
        string.Join(' ', new[] { "img-src 'self' data: blob:" }.Concat(hostImmagini)),
        "connect-src 'self'",
        "worker-src 'self' blob:",
        "frame-src 'self'",
        "object-src 'none'",
        "base-uri 'self'",
        "form-action 'self'",
        "frame-ancestors 'none'");
}

/// <summary>Applica la CSP e gli header di base alle risposte sotto `/app`.</summary>
public sealed class SicurezzaHeadersMiddleware(RequestDelegate next, AppSettings settings)
{
    private readonly string _policy = SicurezzaHeaders.Policy(settings.CspHostImmagini);

    public Task InvokeAsync(HttpContext ctx)
    {
        if (ctx.Request.Path.StartsWithSegments("/app"))
        {
            var h = ctx.Response.Headers;
            h.ContentSecurityPolicy = _policy;
            h.XContentTypeOptions = "nosniff";
            h["Referrer-Policy"] = "strict-origin-when-cross-origin";
        }
        return next(ctx);
    }
}
