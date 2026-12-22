using System.Security.Claims;
using AntiCrm.Api.Features.Entita;
using Microsoft.AspNetCore.Antiforgery;

namespace AntiCrm.Api.Infrastructure;

/// <summary>Forma documentabile e comune delle risposte di errore: { message, errors? }.</summary>
public sealed record ApiError(string Message, Dictionary<string, string[]>? Errors = null);

public static class Errore
{
    public static IResult Bad(string message, IDictionary<string, string[]>? errors = null) =>
        Results.Json(new { message, errors }, statusCode: StatusCodes.Status400BadRequest);

    public static IResult NotFound(string message = "Elemento non trovato") =>
        Results.Json(new { message }, statusCode: StatusCodes.Status404NotFound);

    public static IResult Conflict(string message) =>
        Results.Json(new { message }, statusCode: StatusCodes.Status409Conflict);

    public static IResult Conflict(string message, IDictionary<string, string[]> errors,
        IDictionary<string, RecordInConflitto> conflitti) =>
        Results.Json(new { message, errors, conflitti }, statusCode: StatusCodes.Status409Conflict);

    public static IResult Forbidden(string message = "Operazione non consentita") =>
        Results.Json(new { message }, statusCode: StatusCodes.Status403Forbidden);

    public static IResult Unauthorized(string message) =>
        Results.Json(new { message }, statusCode: StatusCodes.Status401Unauthorized);
}

public static class ClaimsExtensions
{
    public static string Id(this ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";
    public static bool IsAdmin(this ClaimsPrincipal user) => user.IsInRole(Domain.Ruoli.Admin);
}

/// <summary>
/// Valida il token antiforgery (header X-XSRF-TOKEN) su ogni richiesta /api che modifica dati.
/// Il token arriva al client con GET /api/auth/csrf nel cookie leggibile XSRF-TOKEN.
/// </summary>
public sealed class AntiforgeryMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext ctx, IAntiforgery antiforgery)
    {
        var m = ctx.Request.Method;
        // L'iscrizione alla beta è pubblica (nessuna sessione, quindi nessun token CSRF): si difende con la sfida firmata, il campo trappola e il limite di frequenza.
        var pubblica = ctx.Request.Path.Equals("/api/beta", StringComparison.OrdinalIgnoreCase)
            || ctx.Request.Path.StartsWithSegments("/api/public/consensi")
            || ctx.Request.Path.StartsWithSegments("/api/public/moduli-web")
            || ctx.Request.Path.StartsWithSegments("/api/public/privacy-requests")
            // Il bridge WhatsApp non ha sessione a cookie: si autentica con il segreto condiviso (X-Bridge-Token), verificato dagli endpoint.
            || ctx.Request.Path.StartsWithSegments("/api/internal/whatsapp");
        // Con chiave API non c'è sessione a cookie: il token CSRF non si applica.
        var conChiave = AntiCrm.Api.Features.ChiaviApi.ChiaveApiService.DaHeader(ctx.Request.Headers.Authorization) is not null;
        if (!pubblica && !conChiave && ctx.Request.Path.StartsWithSegments("/api") && !HttpMethods.IsGet(m) && !HttpMethods.IsHead(m) && !HttpMethods.IsOptions(m))
        {
            try
            {
                await antiforgery.ValidateRequestAsync(ctx);
            }
            catch (AntiforgeryValidationException)
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { message = "Token di sicurezza mancante o scaduto: ricarica la pagina" });
                return;
            }
        }
        await next(ctx);
    }
}
