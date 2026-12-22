using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.ChiaviApi;

public sealed record NuovaChiaveRequest(string Nome, string UtenteId, bool SoloLettura);

public sealed record AggiornaChiaveRequest(bool Attiva);

public sealed record ChiaveApiDto(int Id, string Nome, string UtenteId, string UtenteEmail, bool SoloLettura, bool Attiva,
    string Prefisso, DateTime CreatedAt, DateTime? UltimoUso, DateTime? DisattivataIl);

/// <summary>Creazione e gestione delle chiavi API, riservate all'Admin. Il token completo esce solo alla creazione.</summary>
public static class ChiaviApiEndpoints
{
    public static void MapChiaviApi(this WebApplication app)
    {
        var admin = app.MapGroup("/api/admin/chiavi-api").RequireAuthorization(p => p.RequireRole(Ruoli.Admin));

        admin.MapGet("", async (AppDbContext db, CancellationToken ct) =>
        {
            var chiavi = await db.ChiaviApi.AsNoTracking().OrderBy(c => c.Nome)
                .Select(c => new { c, Email = db.Users.Where(u => u.Id == c.UtenteId).Select(u => u.Email).FirstOrDefault() })
                .ToListAsync(ct);
            return Results.Ok(chiavi.Select(x => Dto(x.c, x.Email ?? "")));
        });

        admin.MapPost("", async (NuovaChiaveRequest r, AppDbContext db, HttpContext ctx, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(r.Nome) || r.Nome.Trim().Length > 80) return Errore.Bad("Il nome è obbligatorio (massimo 80 caratteri)");
            var utente = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == r.UtenteId, ct);
            if (utente is null || !utente.Attivo) return Errore.Bad("Utente inesistente o disattivato");
            var creata = ChiaveApiService.Genera(r.Nome.Trim(), r.UtenteId, r.SoloLettura, ctx.User.Id(), DateTime.UtcNow);
            db.ChiaviApi.Add(creata.Chiave);
            await db.SaveChangesAsync(ct);
            // Il token completo viene restituito solo questa volta: nel database resta solo l'hash.
            return Results.Ok(new { chiave = Dto(creata.Chiave, utente.Email ?? ""), token = creata.Token });
        });

        admin.MapPut("/{id:int}", async (int id, AggiornaChiaveRequest r, AppDbContext db, CancellationToken ct) =>
        {
            var chiave = await db.ChiaviApi.FirstOrDefaultAsync(c => c.Id == id, ct);
            if (chiave is null) return Errore.NotFound();
            if (chiave.Attiva != r.Attiva)
            {
                chiave.Attiva = r.Attiva;
                chiave.DisattivataIl = r.Attiva ? null : DateTime.UtcNow;
                await db.SaveChangesAsync(ct);
            }
            return Results.Ok(Dto(chiave, await EmailDi(db, chiave.UtenteId, ct)));
        });

        admin.MapDelete("/{id:int}", async (int id, AppDbContext db, CancellationToken ct) =>
        {
            var n = await db.ChiaviApi.Where(c => c.Id == id).ExecuteDeleteAsync(ct);
            return n == 0 ? Errore.NotFound() : Results.NoContent();
        });
    }

    private static async Task<string> EmailDi(AppDbContext db, string utenteId, CancellationToken ct) =>
        await db.Users.AsNoTracking().Where(u => u.Id == utenteId).Select(u => u.Email).FirstOrDefaultAsync(ct) ?? "";

    private static ChiaveApiDto Dto(ChiaveApi c, string email) =>
        new(c.Id, c.Nome, c.UtenteId, email, c.SolaLettura, c.Attiva, c.Prefisso, c.CreatedAt, c.UltimoUso, c.DisattivataIl);
}
