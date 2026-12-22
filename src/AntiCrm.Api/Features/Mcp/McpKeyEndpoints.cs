using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Mcp;

public sealed record NuovaChiaveMcpRequest(string Nome, string UtenteId, bool SoloLettura, string Durata = McpTokenService.DurataDefault);
public sealed record AggiornaChiaveMcpRequest(bool Attiva);
public sealed record ChiaveMcpDto(int Id, string Nome, string UtenteId, string UtenteEmail, bool SoloLettura, bool Attiva,
    string Prefisso, DateTime CreatedAt, DateTime? ScadeIl, DateTime? UltimoUso, DateTime? DisattivataIl);

/// <summary>Gestione Admin dei token MCP: il token completo è restituito soltanto alla creazione.</summary>
public static class McpKeyEndpoints
{
    public static void MapMcpKeyEndpoints(this IEndpointRouteBuilder app)
    {
        var admin = app.MapGroup("/api/admin/chiavi-mcp").RequireAuthorization(p => p.RequireRole(Ruoli.Admin));
        admin.MapGet("", async (AppDbContext db, CancellationToken ct) =>
        {
            var keys = await db.ChiaviMcp.AsNoTracking().OrderBy(x => x.Nome)
                .Select(x => new { Key = x, Email = db.Users.Where(u => u.Id == x.UtenteId).Select(u => u.Email).FirstOrDefault() })
                .ToListAsync(ct);
            return Results.Ok(keys.Select(x => Dto(x.Key, x.Email ?? "")));
        });
        admin.MapPost("", async (NuovaChiaveMcpRequest request, AppDbContext db, HttpContext ctx, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.Nome) || request.Nome.Trim().Length > 80)
                return Errore.Bad("Il nome è obbligatorio (massimo 80 caratteri)");
            if (!McpTokenService.TryCalcolaScadenza(request.Durata, DateTime.UtcNow, out _))
                return Errore.Bad("Durata token MCP non valida");
            var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == request.UtenteId, ct);
            if (user is null || !user.Attivo) return Errore.Bad("Utente inesistente o disattivato");
            var created = McpTokenService.Genera(request.Nome.Trim(), request.UtenteId, request.SoloLettura, request.Durata, ctx.User.Id(), DateTime.UtcNow);
            db.ChiaviMcp.Add(created.Chiave);
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { chiave = Dto(created.Chiave, user.Email ?? ""), token = created.Token });
        });
        admin.MapPut("/{id:int}", async (int id, AggiornaChiaveMcpRequest request, AppDbContext db, CancellationToken ct) =>
        {
            var key = await db.ChiaviMcp.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (key is null) return Errore.NotFound();
            if (key.Attiva != request.Attiva)
            {
                key.Attiva = request.Attiva;
                key.DisattivataIl = request.Attiva ? null : DateTime.UtcNow;
                await db.SaveChangesAsync(ct);
            }
            return Results.Ok(Dto(key, await EmailDi(db, key.UtenteId, ct)));
        });
        admin.MapDelete("/{id:int}", async (int id, AppDbContext db, CancellationToken ct) =>
        {
            var deleted = await db.ChiaviMcp.Where(x => x.Id == id).ExecuteDeleteAsync(ct);
            return deleted == 0 ? Errore.NotFound() : Results.NoContent();
        });
    }

    private static async Task<string> EmailDi(AppDbContext db, string userId, CancellationToken ct) =>
        await db.Users.AsNoTracking().Where(x => x.Id == userId).Select(x => x.Email).FirstOrDefaultAsync(ct) ?? "";

    private static ChiaveMcpDto Dto(ChiaveMcp key, string email) =>
        new(key.Id, key.Nome, key.UtenteId, email, key.SolaLettura, key.Attiva, key.Prefisso, key.CreatedAt, key.ScadeIl, key.UltimoUso, key.DisattivataIl);
}
