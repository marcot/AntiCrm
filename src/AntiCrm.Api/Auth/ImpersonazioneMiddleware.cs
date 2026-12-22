using AntiCrm.Api.Domain;
using AntiCrm.Api.Infrastructure;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;

namespace AntiCrm.Api.Auth;

/// <summary>
/// Sessione impersonata: sola lettura, scadenza assoluta, Admin originale ricontrollato a ogni richiesta.
/// - Admin originale non più valido (disattivato, declassato, password cambiata): la sessione viene chiusa.
/// - Scadenza raggiunta: si ripristina la sessione dell'Admin originale e si registra.
/// - Scritture (qualsiasi metodo diverso da GET/HEAD/OPTIONS): rifiutate, tranne ritorno e logout.
/// - GET: solo le rotte di lettura del workspace. Quelle che usano credenziali esterne personali (Odoo, LinkedIn,
///   Office365, SharePoint, diagnostica) o l'area amministrativa restano chiuse anche se il prefisso è consentito.
/// </summary>
public sealed class ImpersonazioneMiddleware(RequestDelegate next)
{
    private static readonly string[] Consentite = ["/api/auth/impersona/termina", "/api/auth/logout"];

    /// <summary>Prefissi di lettura consentiti in impersonazione. Non includere rotte che chiamano servizi esterni.</summary>
    private static readonly string[] LettureConsentite =
    [
        "/api/auth/me", "/api/auth/csrf", "/api/users/lookup",
        "/api/aziende", "/api/contatti", "/api/oggetti", "/api/relazioni", "/api/report", "/api/viste",
        "/api/feed", "/api/dashboard", "/api/cruscotto", "/api/layout", "/api/qualifiche", "/api/catalogo",
        "/api/campi-custom", "/api/default-campi", "/api/campi-calcolati", "/api/proposte", "/api/azioni",
        "/api/condivisione", "/api/black-list", "/api/recenti", "/api/jobs", "/api/import", "/api/tipi-chiave",
        "/api/arricchimenti/tipi", "/api/arricchimenti/ruoli", "/api/aggiornamenti-massivi",
    ];

    /// <summary>Segmenti che portano a servizi esterni con credenziali personali: esclusi anche sotto un prefisso consentito.</summary>
    private static readonly string[] SegmentiEsclusi = ["/odoo", "/linkedin", "/office365", "/sharepoint", "/diagnostica", "/admin"];

    public async Task InvokeAsync(HttpContext ctx, UserManager<AppUser> users, SignInManager<AppUser> signIn, RegistroLogSistema registro)
    {
        if (ImpersonazioneEndpoints.AdminOriginale(ctx.User) is not { } adminId || ctx.User.Identity?.IsAuthenticated != true)
        {
            await next(ctx);
            return;
        }

        var admin = await users.FindByIdAsync(adminId);
        if (admin is null || !await ImpersonazioneEndpoints.AdminAncoraValidoAsync(users, admin, ctx.User))
        {
            await registro.SicurezzaAsync(ctx, "auth.impersonazione.revocata",
                "Impersonazione revocata: l'Admin originale non è più valido (disattivato, declassato o con credenziali cambiate)", adminId);
            await signIn.SignOutAsync();
            await Rifiuta(ctx, StatusCodes.Status401Unauthorized, "Sessione non più valida: accedi di nuovo");
            return;
        }

        var scadenza = ImpersonazioneEndpoints.Scadenza(ctx.User);
        if (scadenza is null || scadenza <= DateTimeOffset.UtcNow)
        {
            await registro.SicurezzaAsync(ctx, "auth.impersonazione.scaduta",
                $"Impersonazione scaduta: torna la sessione di {admin.Email}", admin.Id, admin.Email);
            var principal = await signIn.CreateUserPrincipalAsync(admin);
            await ctx.SignInAsync(IdentityConstants.ApplicationScheme, principal);
            ctx.User = principal;
            await next(ctx);
            return;
        }

        var percorso = ctx.Request.Path.Value ?? "";
        var scrittura = !HttpMethods.IsGet(ctx.Request.Method) && !HttpMethods.IsHead(ctx.Request.Method)
            && !HttpMethods.IsOptions(ctx.Request.Method);
        if (scrittura)
        {
            if (!Consentite.Contains(percorso, StringComparer.OrdinalIgnoreCase))
            {
                await Rifiuta(ctx, StatusCodes.Status403Forbidden, "In impersonazione i dati sono in sola lettura");
                return;
            }
        }
        else if (!LetturaConsentita(percorso))
        {
            await Rifiuta(ctx, StatusCodes.Status403Forbidden, "Questa sezione non è disponibile in impersonazione");
            return;
        }

        await next(ctx);
    }

    private static bool LetturaConsentita(string percorso)
    {
        if (!LettureConsentite.Any(p => percorso.Equals(p, StringComparison.OrdinalIgnoreCase)
                || percorso.StartsWith(p + "/", StringComparison.OrdinalIgnoreCase)))
            return false;
        return !SegmentiEsclusi.Any(s => percorso.Contains(s, StringComparison.OrdinalIgnoreCase));
    }

    private static Task Rifiuta(HttpContext ctx, int stato, string messaggio)
    {
        ctx.Response.StatusCode = stato;
        return ctx.Response.WriteAsJsonAsync(new { message = messaggio });
    }
}
