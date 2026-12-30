using System.Globalization;
using System.Security.Claims;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Infrastructure;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;

namespace AntiCrm.Api.Auth;

public sealed record UtenteOriginaleDto(string Id, string Email, string Nome);
public sealed record ImpersonazioneDto(UtenteOriginaleDto UtenteOriginale, DateTimeOffset ScadeAlle);

/// <summary>
/// Impersonazione: un Admin entra nella sessione di un utente per vedere cosa vedrebbe con i suoi permessi.
/// La sessione è il normale cookie Identity, con due claim firmati dal server (il client non può fabbricarli):
/// «act» con l'id dell'Admin originale e «imp_scad» con la scadenza assoluta (senza rinnovo).
/// </summary>
public static class ImpersonazioneEndpoints
{
    public const string ClaimAdmin = "act";
    public const string ClaimScadenza = "imp_scad";
    /// <summary>Stamp di sicurezza dell'Admin al momento dell'avvio: se cambia (password, revoca sessioni), l'impersonazione decade.</summary>
    public const string ClaimStampAdmin = "imp_admin_stamp";
    public static readonly TimeSpan Durata = TimeSpan.FromMinutes(60);

    public static string? AdminOriginale(ClaimsPrincipal utente) => utente.FindFirstValue(ClaimAdmin);

    public static DateTimeOffset? Scadenza(ClaimsPrincipal utente) =>
        DateTimeOffset.TryParse(utente.FindFirstValue(ClaimScadenza), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var d)
            ? d : null;

    /// <summary>Descrizione dell'impersonazione per il frontend, o null se la sessione è normale.</summary>
    public static async Task<ImpersonazioneDto?> DescrizioneAsync(ClaimsPrincipal sessione, UserManager<AppUser> users)
    {
        if (AdminOriginale(sessione) is not { } adminId || Scadenza(sessione) is not { } scadenza) return null;
        var admin = await users.FindByIdAsync(adminId);
        if (admin is null) return null;
        var nome = string.IsNullOrWhiteSpace(admin.NomeVisualizzato) ? admin.Email! : admin.NomeVisualizzato;
        return new ImpersonazioneDto(new UtenteOriginaleDto(admin.Id, admin.Email!, nome), scadenza);
    }

    /// <summary>Principal della sessione impersonata: ruoli e stamp del target, più i claim di impersonazione.</summary>
    public static async Task<ClaimsPrincipal> PrincipalImpersonatoAsync(AppUser target, AppUser admin, UserManager<AppUser> users, SignInManager<AppUser> signIn)
    {
        var principal = await signIn.CreateUserPrincipalAsync(target);
        var scadenza = DateTimeOffset.UtcNow.Add(Durata);
        principal.Identities.First().AddClaims(
        [
            new Claim(ClaimAdmin, admin.Id),
            new Claim(ClaimStampAdmin, await users.GetSecurityStampAsync(admin) ?? ""),
            new Claim(ClaimScadenza, scadenza.ToString("o", CultureInfo.InvariantCulture)),
        ]);
        return principal;
    }

    /// <summary>L'Admin originale è ancora attivo, Admin, e con lo stesso stamp di quando l'impersonazione è iniziata.</summary>
    public static async Task<bool> AdminAncoraValidoAsync(UserManager<AppUser> users, AppUser admin, ClaimsPrincipal sessione)
    {
        if (!admin.Attivo || !await users.IsInRoleAsync(admin, Ruoli.Admin)) return false;
        var stamp = sessione.FindFirstValue(ClaimStampAdmin);
        return !string.IsNullOrEmpty(stamp) && stamp == await users.GetSecurityStampAsync(admin);
    }

    /// <summary>
    /// Il validatore dello stamp ricostruisce il principal dal database a ogni intervallo: senza questo, dopo un minuto
    /// l'impersonazione cadrebbe in silenzio (scritture riabilitate, banner e scadenza persi). I claim si ricopiano dal principal corrente.
    /// Se mancano, la sessione risulta scaduta e il middleware ripristina l'Admin: si chiude in sicurezza.
    /// </summary>
    public static Task PreservaSuRefresh(SecurityStampRefreshingPrincipalContext contesto)
    {
        var act = contesto.CurrentPrincipal?.FindFirst(ClaimAdmin);
        var scadenza = contesto.CurrentPrincipal?.FindFirst(ClaimScadenza);
        if (act is not null && scadenza is not null && contesto.NewPrincipal?.Identity is ClaimsIdentity identita)
            identita.AddClaims([new Claim(ClaimAdmin, act.Value), new Claim(ClaimScadenza, scadenza.Value)]);
        return Task.CompletedTask;
    }

    public static void MapImpersonazione(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/auth/impersona");

        // Avvio: solo un Admin attivo, mai su sé stesso né su un altro Admin. Durante un'impersonazione la sessione
        // non ha il ruolo Admin, quindi l'annidamento è già escluso dall'autorizzazione.
        g.MapPost("/{userId}", async (string userId, HttpContext ctx, UserManager<AppUser> users, SignInManager<AppUser> signIn,
            RegistroLogSistema registro) =>
        {
            var admin = await users.GetUserAsync(ctx.User);
            if (admin is null || !admin.Attivo) return Results.Unauthorized();
            if (userId == admin.Id) return Errore.Bad("Non puoi impersonare te stesso");
            var target = await users.FindByIdAsync(userId);
            if (target is null) return Errore.NotFound("Utente inesistente");
            if (!target.Attivo) return Errore.Bad("L'utente è disattivato: non può essere impersonato");
            if (await users.IsInRoleAsync(target, Ruoli.Admin)) return Errore.Forbidden("Non puoi impersonare un altro amministratore");

            await registro.SicurezzaAsync(ctx, "auth.impersonazione.avviata",
                $"Impersonazione avviata: {admin.Email} entra come {target.Email}", admin.Id, admin.Email);
            var principal = await PrincipalImpersonatoAsync(target, admin, users, signIn);
            // Cookie di sessione, senza rinnovo: non può superare la scadenza dell'impersonazione.
            var proprieta = new AuthenticationProperties { IsPersistent = false, AllowRefresh = false, ExpiresUtc = Scadenza(principal) };
            await ctx.SignInAsync(IdentityConstants.ApplicationScheme, principal, proprieta);
            return Results.Ok(await AuthEndpoints.MeAsync(target, users, principal));
        }).RequireAuthorization(p => p.RequireRole(Ruoli.Admin));

        // Ritorno: non chiede la password. Il cookie firmato dal server dice chi è l'Admin originale,
        // che viene ricontrollato prima di ripristinarne la sessione.
        g.MapPost("/termina", async (HttpContext ctx, UserManager<AppUser> users, SignInManager<AppUser> signIn,
            RegistroLogSistema registro) =>
        {
            if (AdminOriginale(ctx.User) is not { } adminId) return Errore.Bad("Nessuna impersonazione in corso");
            var admin = await users.FindByIdAsync(adminId);
            if (admin is null || !await AdminAncoraValidoAsync(users, admin, ctx.User))
            {
                await signIn.SignOutAsync();
                return Errore.Unauthorized("Sessione non più valida: accedi di nuovo");
            }
            var target = await users.GetUserAsync(ctx.User);
            await registro.SicurezzaAsync(ctx, "auth.impersonazione.terminata",
                $"Impersonazione terminata: {admin.Email} torna alla propria sessione da {target?.Email}", admin.Id, admin.Email);
            var principal = await signIn.CreateUserPrincipalAsync(admin);
            await ctx.SignInAsync(IdentityConstants.ApplicationScheme, principal);
            return Results.Ok(await AuthEndpoints.MeAsync(admin, users, principal));
        }).RequireAuthorization();
    }
}
