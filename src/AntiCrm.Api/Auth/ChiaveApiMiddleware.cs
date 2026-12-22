using System.Security.Claims;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.ChiaviApi;
using AntiCrm.Api.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Auth;

/// <summary>
/// Autenticazione con chiave API (piano): solo su /api/v1, solo con Authorization: Bearer ak_…
/// Imposta l'identità dell'utente collegato, così visibilità, ruoli e audit funzionano come per la sessione.
/// </summary>
public sealed class ChiaveApiMiddleware(RequestDelegate next)
{
    public const string PrefissoPubblico = "/api/v1";

    public async Task InvokeAsync(HttpContext ctx, AppDbContext db, IAuditContext audit)
    {
        var token = ChiaveApiService.DaHeader(ctx.Request.Headers.Authorization);
        if (token is null)
        {
            await next(ctx);
            return;
        }
        if (!ctx.Request.Path.StartsWithSegments(PrefissoPubblico, StringComparison.OrdinalIgnoreCase))
        {
            await Rifiuta(ctx, StatusCodes.Status401Unauthorized, "Le chiavi API valgono solo sulle rotte /api/v1");
            return;
        }
        var ora = DateTime.UtcNow;
        var verificata = await ChiaveApiService.VerificaAsync(db, token, ora, ctx.RequestAborted);
        if (verificata is not { } v)
        {
            await Rifiuta(ctx, StatusCodes.Status401Unauthorized, "Chiave API non valida o disattivata");
            return;
        }
        var (chiave, utente) = v;
        if (chiave.SolaLettura && !HttpMethods.IsGet(ctx.Request.Method) && !HttpMethods.IsHead(ctx.Request.Method))
        {
            await Rifiuta(ctx, StatusCodes.Status403Forbidden, "Questa chiave è di sola lettura");
            return;
        }

        var ruoli = await db.UserRoles.AsNoTracking().Where(ur => ur.UserId == utente.Id)
            .Join(db.Roles.AsNoTracking(), ur => ur.RoleId, r => r.Id, (ur, r) => r.Name!)
            .ToListAsync(ctx.RequestAborted);
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, utente.Id),
            new(ClaimTypes.Name, utente.Email ?? utente.UserName ?? utente.Id),
            new("chiave_api", chiave.Id.ToString()),
        };
        claims.AddRange(ruoli.Select(r => new Claim(ClaimTypes.Role, r)));
        ctx.User = new ClaimsPrincipal(new ClaimsIdentity(claims, "ChiaveApi", ClaimTypes.Name, ClaimTypes.Role));

        // Lo storico registra la chiave: si vede quale servizio ha modificato il dato.
        audit.Imposta(utente.Id, Origine.Api, chiave.Id);
        if (chiave.UltimoUso is null || ora - chiave.UltimoUso > TimeSpan.FromMinutes(5))
            await db.ChiaviApi.Where(c => c.Id == chiave.Id).ExecuteUpdateAsync(u => u.SetProperty(c => c.UltimoUso, ora), ctx.RequestAborted);

        await next(ctx);
    }

    private static Task Rifiuta(HttpContext ctx, int stato, string messaggio)
    {
        ctx.Response.StatusCode = stato;
        return ctx.Response.WriteAsJsonAsync(new { message = messaggio });
    }
}
