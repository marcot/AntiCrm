using System.Security.Claims;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Mcp;
using AntiCrm.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Auth;

/// <summary>Autenticazione dedicata al solo endpoint /mcp.</summary>
public sealed class McpTokenMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext ctx, AppDbContext db, IAuditContext audit)
    {
        var token = McpTokenService.DaHeader(ctx.Request.Headers.Authorization);
        // Tutto ciò che sta sotto /mcp (anche /mcp/ o rotte aggiunte dalla libreria) passa da qui: un confronto esatto
        // lasciava entrare la sola sessione del browser su /mcp/.
        var suMcp = ctx.Request.Path.StartsWithSegments("/mcp", StringComparison.OrdinalIgnoreCase);
        var suApi = ctx.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase);
        if (token is null)
        {
            if (suMcp)
            {
                await Rifiuta(ctx, "Token MCP mancante o non valido");
                return;
            }
            await next(ctx);
            return;
        }
        if (!suMcp || suApi)
        {
            await Rifiuta(ctx, "I token MCP valgono solo sulla rotta /mcp");
            return;
        }

        var verificata = await McpTokenService.VerificaAsync(db, token, DateTime.UtcNow, ctx.RequestAborted);
        if (verificata is not { } v)
        {
            await Rifiuta(ctx, "Token MCP non valido o disattivato");
            return;
        }
        var ruoli = await db.UserRoles.AsNoTracking().Where(x => x.UserId == v.Utente.Id)
            .Join(db.Roles.AsNoTracking(), x => x.RoleId, x => x.Id, (_, role) => role.Name!)
            .ToListAsync(ctx.RequestAborted);
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, v.Utente.Id),
            new(ClaimTypes.Name, v.Utente.Email ?? v.Utente.UserName ?? v.Utente.Id),
            new("mcp_token", v.Chiave.Id.ToString()),
            new("mcp_read_only", v.Chiave.SolaLettura ? "true" : "false"),
        };
        claims.AddRange(ruoli.Select(role => new Claim(ClaimTypes.Role, role)));
        ctx.User = new ClaimsPrincipal(new ClaimsIdentity(claims, "McpToken", ClaimTypes.Name, ClaimTypes.Role));
        audit.Imposta(v.Utente.Id, Origine.Mcp, v.Chiave.Id);
        var ora = DateTime.UtcNow;
        if (v.Chiave.UltimoUso is null || ora - v.Chiave.UltimoUso > TimeSpan.FromMinutes(5))
            await db.ChiaviMcp.Where(x => x.Id == v.Chiave.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.UltimoUso, ora), ctx.RequestAborted);
        await next(ctx);
    }

    private static async Task Rifiuta(HttpContext ctx, string message)
    {
        ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
        ctx.Response.Headers.WWWAuthenticate = "Bearer realm=AntiCRM-MCP";
        await ctx.Response.WriteAsJsonAsync(new { message });
    }
}
