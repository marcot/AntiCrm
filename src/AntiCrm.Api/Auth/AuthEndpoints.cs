using System.Security.Claims;
using System.Text;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Admin;
using AntiCrm.Api.Features.Arricchimento;
using AntiCrm.Api.Infrastructure;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Auth;

public sealed record LoginRequest(string Email, string Password, bool Ricordami);
public sealed record ForgotRequest(string Email);
public sealed record ResetRequest(string Email, string Token, string Password);
public sealed record ChangePasswordRequest(string Attuale, string Nuova);
public sealed record CookieLinkedInRequest(string? CookieLinkedIn, bool CancellaCookie);
public sealed record PreferenzeRequest(string? Lingua);
public sealed record MeDto(string Id, string Email, string Nome, string[] Ruoli, bool IsAdmin, string? Lingua,
    ImpersonazioneDto? Impersonazione = null);
public sealed record UserDto(string Id, string Email, string Nome, string Ruolo, bool Attivo, bool PasswordImpostata, DateTimeOffset? BloccatoFino);
public sealed record CreaUtenteRequest(string Email, string Nome, string Ruolo);
public sealed record ModificaUtenteRequest(string Nome, string Ruolo, bool Attivo);

public static class AuthEndpoints
{
    public const string LoginPolicy = "login";

    public static void MapAuth(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/auth");

        g.MapGet("/csrf", (HttpContext ctx, IAntiforgery af, IWebHostEnvironment environment) =>
        {
            var tokens = af.GetAndStoreTokens(ctx);
            ctx.Response.Cookies.Append("XSRF-TOKEN", tokens.RequestToken!, new CookieOptions
            {
                HttpOnly = false, SameSite = SameSiteMode.Strict,
                Secure = ctx.Request.IsHttps || (!environment.IsDevelopment() && !environment.IsEnvironment("Testing")), Path = "/",
            });
            return Results.NoContent();
        });

        g.MapPost("/login", async (LoginRequest req, HttpContext ctx, UserManager<AppUser> users,
            SignInManager<AppUser> signIn, RegistroLogSistema registro) =>
        {
            const string generico = "Email o password non corretti";
            var email = req.Email?.Trim() ?? "";
            var user = await users.FindByEmailAsync(email);
            if (user is null)
            {
                await registro.SicurezzaAsync(ctx, "auth.login.fallito", "Accesso negato: credenziali non valide", utenteEmail: email);
                return Errore.Unauthorized(generico);
            }
            if (!user.Attivo)
            {
                await registro.SicurezzaAsync(ctx, "auth.login.fallito", "Accesso negato: account disattivato", user.Id, user.Email);
                return Errore.Unauthorized("Account disattivato: contatta un amministratore");
            }
            var res = await signIn.CheckPasswordSignInAsync(user, req.Password ?? "", lockoutOnFailure: true);
            if (res.IsLockedOut)
            {
                await registro.SicurezzaAsync(ctx, "auth.login.bloccato", "Accesso negato: account bloccato dopo troppi tentativi", user.Id, user.Email);
                return Errore.Unauthorized("Troppi tentativi falliti: account bloccato per 15 minuti");
            }
            if (!res.Succeeded)
            {
                await registro.SicurezzaAsync(ctx, "auth.login.fallito", "Accesso negato: credenziali non valide", user.Id, user.Email);
                return Errore.Unauthorized(generico);
            }
            var proprieta = new AuthenticationProperties { IsPersistent = req.Ricordami };
            if (req.Ricordami)
                proprieta.ExpiresUtc = DateTimeOffset.UtcNow.AddDays(30);
            await signIn.SignInAsync(user, proprieta);
            await registro.SicurezzaAsync(ctx, "auth.login.riuscito", "Accesso riuscito", user.Id, user.Email);
            return Results.Ok(await MeAsync(user, users));
        }).RequireRateLimiting(LoginPolicy);

        g.MapPost("/logout", async (HttpContext ctx, SignInManager<AppUser> signIn, RegistroLogSistema registro) =>
        {
            await registro.SicurezzaAsync(ctx, "auth.logout", "Disconnessione eseguita");
            await signIn.SignOutAsync();
            return Results.NoContent();
        });

        g.MapGet("/me", async (HttpContext ctx, UserManager<AppUser> users) =>
        {
            var user = await users.GetUserAsync(ctx.User);
            return user is null || !user.Attivo ? Results.Unauthorized() : Results.Ok(await MeAsync(user, users, ctx.User));
        }).RequireAuthorization();

        g.MapPut("/preferences", async (PreferenzeRequest req, HttpContext ctx, UserManager<AppUser> users, AppDbContext db) =>
        {
            var user = await users.GetUserAsync(ctx.User);
            if (user is null || !user.Attivo) return Results.Unauthorized();
            if (req.Lingua is not null && (!CatalogoTraduzioni.Valida(req.Lingua) || req.Lingua.Equals("auto", StringComparison.OrdinalIgnoreCase)))
                return Errore.Bad("Lingua non valida");
            var lingua = req.Lingua is null ? null : CatalogoTraduzioni.Normalizza(req.Lingua);
            if (lingua is not null && !(await CatalogoTraduzioni.LingueAsync(db, CancellationToken.None)).Contains(lingua, StringComparer.OrdinalIgnoreCase))
                return Errore.Bad("Lingua non disponibile");
            user.Lingua = lingua;
            var result = await users.UpdateAsync(user);
            if (!result.Succeeded) return Errore.Bad(string.Join(" ", result.Errors.Select(e => e.Description)));
            return Results.Ok(await MeAsync(user, users, ctx.User));
        }).RequireAuthorization();

        g.MapPost("/forgot-password", async (ForgotRequest req, HttpContext ctx, UserManager<AppUser> users,
            IMailSender mail, AppSettings settings, RegistroLogSistema registro) =>
        {
            var email = req.Email?.Trim() ?? "";
            var user = await users.FindByEmailAsync(email);
            if (user is { Attivo: true })
                await InviaLinkPasswordAsync(user, users, mail, settings, invito: false);
            await registro.SicurezzaAsync(ctx, "auth.password.reset-richiesto", "Richiesto il collegamento per reimpostare la password",
                user?.Id, email);
            // Risposta identica che l'utente esista o no.
            return Results.Ok(new { message = "Se l'indirizzo è registrato, riceverai un'email con le istruzioni." });
        }).RequireRateLimiting(LoginPolicy);

        g.MapPost("/reset-password", async (ResetRequest req, HttpContext ctx, UserManager<AppUser> users,
            RegistroLogSistema registro) =>
        {
            var email = req.Email?.Trim() ?? "";
            var user = await users.FindByEmailAsync(email);
            const string invalido = "Link non valido o scaduto: richiedine uno nuovo";
            if (user is null || !user.Attivo)
            {
                await registro.SicurezzaAsync(ctx, "auth.password.reset-fallito", "Reimpostazione password negata: utente non valido", user?.Id, email);
                return Errore.Bad(invalido);
            }
            string token;
            try { token = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(req.Token ?? "")); }
            catch (FormatException)
            {
                await registro.SicurezzaAsync(ctx, "auth.password.reset-fallito", "Reimpostazione password negata: collegamento non valido", user.Id, user.Email);
                return Errore.Bad(invalido);
            }
            var res = await users.ResetPasswordAsync(user, token, req.Password ?? "");
            if (!res.Succeeded)
            {
                await registro.SicurezzaAsync(ctx, "auth.password.reset-fallito", "Reimpostazione password non riuscita", user.Id, user.Email);
                var tokenErr = res.Errors.Any(e => e.Code == "InvalidToken");
                return Errore.Bad(tokenErr ? invalido : string.Join(" ", res.Errors.Select(e => e.Description)));
            }
            await users.SetLockoutEndDateAsync(user, null);
            await users.ResetAccessFailedCountAsync(user);
            await registro.SicurezzaAsync(ctx, "auth.password.reset-riuscito", "Password reimpostata", user.Id, user.Email);
            return Results.Ok(new { message = "Password impostata: ora puoi accedere." });
        }).RequireRateLimiting(LoginPolicy);

        g.MapPost("/change-password", async (ChangePasswordRequest req, HttpContext ctx, UserManager<AppUser> users,
            SignInManager<AppUser> signIn, RegistroLogSistema registro) =>
        {
            var user = await users.GetUserAsync(ctx.User);
            if (user is null)
            {
                await registro.SicurezzaAsync(ctx, "auth.password.cambio-fallito", "Cambio password negato: sessione non valida");
                return Results.Unauthorized();
            }
            var res = await users.ChangePasswordAsync(user, req.Attuale ?? "", req.Nuova ?? "");
            if (!res.Succeeded)
            {
                await registro.SicurezzaAsync(ctx, "auth.password.cambio-fallito", "Cambio password non riuscito", user.Id, user.Email);
                return Errore.Bad(string.Join(" ", res.Errors.Select(e => e.Description)));
            }
            await signIn.RefreshSignInAsync(user);
            await registro.SicurezzaAsync(ctx, "auth.password.cambio-riuscito", "Password cambiata", user.Id, user.Email);
            return Results.Ok(new { message = "Password aggiornata." });
        }).RequireAuthorization();

        // Sessione LinkedIn dell'utente (Setup › LinkedIn): il cookie li_at è un'impostazione personale.
        g.MapGet("/linkedin", async (HttpContext ctx, AppDbContext db, ImpostazioniArricchimento imp, CancellationToken ct) =>
        {
            var utenteId = ctx.User.Id();
            var adesso = DateTime.UtcNow;
            var limiti = await imp.LimitiAsync(ct);
            var consumo = await BudgetLinkedIn.OggiAsync(db, utenteId, ct, adesso);
            var (cookie, origine) = await imp.CookieUtenteAsync(utenteId, ct);
            var date = await db.Users.AsNoTracking().Where(u => u.Id == utenteId)
                .Select(u => new { u.LiAtAggiornatoIl, u.LiAtScadeIl }).FirstOrDefaultAsync(ct);
            return Results.Ok(new
            {
                cookie, origine, aggiornatoIl = cookie is null ? null : date?.LiAtAggiornatoIl, scadeIl = cookie is null ? null : date?.LiAtScadeIl,
                consumo = BudgetLinkedIn.Riepilogo(consumo, limiti, adesso),
                problema = await imp.StatoLinkedInAsync(utenteId, ct),
                motivo = cookie is null ? await imp.MotivoCookieMancanteAsync(utenteId, ct) : null,
            });
        }).RequireAuthorization();

        g.MapPut("/linkedin", async (CookieLinkedInRequest req, HttpContext ctx, ImpostazioniArricchimento imp, CancellationToken ct) =>
        {
            if (!req.CancellaCookie && string.IsNullOrWhiteSpace(req.CookieLinkedIn)) return Errore.Bad("Cookie mancante");
            await imp.SalvaCookieUtenteAsync(ctx.User.Id(), req.CancellaCookie ? null : req.CookieLinkedIn, ct);
            return Results.NoContent();
        }).RequireAuthorization();

        MapUsers(app);
    }

    private static void MapUsers(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/users").RequireAuthorization();

        // Elenco minimo per mostrare i nomi negli audit (tutti gli utenti autenticati).
        g.MapGet("/lookup", async (UserManager<AppUser> users) =>
            Results.Ok(await users.Users.OrderBy(u => u.NomeVisualizzato)
                .Select(u => new { u.Id, Nome = u.NomeVisualizzato == "" ? u.Email : u.NomeVisualizzato }).ToListAsync()));

        var admin = g.MapGroup("").RequireAuthorization(p => p.RequireRole(Ruoli.Admin));

        admin.MapGet("", async (UserManager<AppUser> users) =>
        {
            var list = await users.Users.OrderBy(u => u.Email).ToListAsync();
            var result = new List<UserDto>();
            foreach (var u in list) result.Add(await ToDtoAsync(u, users));
            return Results.Ok(result);
        });

        admin.MapPost("", async (CreaUtenteRequest req, UserManager<AppUser> users, IMailSender mail, AppSettings settings) =>
        {
            var email = req.Email?.Trim() ?? "";
            if (!email.Contains('@')) return Errore.Bad("Email non valida");
            if (req.Ruolo is not (Ruoli.Admin or Ruoli.User)) return Errore.Bad("Ruolo non valido");
            if (await users.FindByEmailAsync(email) is not null) return Errore.Conflict("Esiste già un utente con questa email");
            var user = new AppUser { UserName = email, Email = email, EmailConfirmed = true, NomeVisualizzato = req.Nome?.Trim() ?? "" };
            var res = await users.CreateAsync(user);
            if (!res.Succeeded) return Errore.Bad(string.Join(" ", res.Errors.Select(e => e.Description)));
            await users.AddToRoleAsync(user, req.Ruolo);
            await InviaLinkPasswordAsync(user, users, mail, settings, invito: true);
            return Results.Ok(await ToDtoAsync(user, users));
        });

        admin.MapPut("/{id}", async (string id, ModificaUtenteRequest req, HttpContext ctx, UserManager<AppUser> users) =>
        {
            var user = await users.FindByIdAsync(id);
            if (user is null) return Errore.NotFound();
            if (req.Ruolo is not (Ruoli.Admin or Ruoli.User)) return Errore.Bad("Ruolo non valido");
            var eraAdmin = await users.IsInRoleAsync(user, Ruoli.Admin);
            var restaAdmin = req.Ruolo == Ruoli.Admin && req.Attivo;
            if (eraAdmin && !restaAdmin)
            {
                var adminAttivi = (await users.GetUsersInRoleAsync(Ruoli.Admin)).Count(u => u.Attivo);
                if (adminAttivi <= 1) return Errore.Conflict("Deve restare almeno un amministratore attivo");
            }
            user.NomeVisualizzato = req.Nome?.Trim() ?? "";
            user.Attivo = req.Attivo;
            await users.UpdateAsync(user);
            var ruoli = await users.GetRolesAsync(user);
            if (!ruoli.Contains(req.Ruolo))
            {
                await users.RemoveFromRolesAsync(user, ruoli);
                await users.AddToRoleAsync(user, req.Ruolo);
            }
            if (!req.Attivo) await users.UpdateSecurityStampAsync(user); // invalida le sessioni aperte
            return Results.Ok(await ToDtoAsync(user, users));
        });

        admin.MapPost("/{id}/invito", async (string id, UserManager<AppUser> users, IMailSender mail, AppSettings settings) =>
        {
            var user = await users.FindByIdAsync(id);
            if (user is null) return Errore.NotFound();
            await InviaLinkPasswordAsync(user, users, mail, settings, invito: !await users.HasPasswordAsync(user));
            return Results.Ok(new { message = "Email inviata." });
        });
    }

    private static async Task InviaLinkPasswordAsync(AppUser user, UserManager<AppUser> users, IMailSender mail, AppSettings settings, bool invito)
    {
        var token = await users.GeneratePasswordResetTokenAsync(user);
        var encoded = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));
        var link = $"{settings.AppBaseUrl}/app/reset-password?email={Uri.EscapeDataString(user.Email!)}&token={encoded}{(invito ? "&invito=1" : "")}";
        var nome = string.IsNullOrWhiteSpace(user.NomeVisualizzato) ? user.Email! : user.NomeVisualizzato;
        await mail.SendAsync(MailTemplates.ImpostaPassword(user.Email!, nome, link, invito));
    }

    internal static async Task<MeDto> MeAsync(AppUser user, UserManager<AppUser> users, ClaimsPrincipal? sessione = null)
    {
        var ruoli = (await users.GetRolesAsync(user)).ToArray();
        var impersonazione = sessione is null ? null : await ImpersonazioneEndpoints.DescrizioneAsync(sessione, users);
        return new MeDto(user.Id, user.Email!, string.IsNullOrWhiteSpace(user.NomeVisualizzato) ? user.Email! : user.NomeVisualizzato,
            ruoli, ruoli.Contains(Ruoli.Admin), user.Lingua, impersonazione);
    }

    private static async Task<UserDto> ToDtoAsync(AppUser u, UserManager<AppUser> users)
    {
        var ruoli = await users.GetRolesAsync(u);
        return new UserDto(u.Id, u.Email!, u.NomeVisualizzato, ruoli.Contains(Ruoli.Admin) ? Ruoli.Admin : Ruoli.User, u.Attivo,
            u.PasswordHash is not null, u.LockoutEnd > DateTimeOffset.UtcNow ? u.LockoutEnd : null);
    }
}
