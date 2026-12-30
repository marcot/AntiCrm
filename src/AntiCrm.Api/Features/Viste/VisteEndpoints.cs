using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Query;
using AntiCrm.Api.Features.Recenti;
using AntiCrm.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Viste;

public sealed record VistaRequest(EntitaTipo Entita, string Nome, bool Condivisa, EntityQuery Definizione);

public sealed record VistaDto(int Id, EntitaTipo Entita, string Nome, bool Condivisa, string OwnerId, bool Mia, EntityQuery Definizione,
    DateTime UpdatedAt, bool Sistema = false);

public static class VisteEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static EntityQuery Definizione(Vista v) =>
        JsonSerializer.Deserialize<EntityQuery>(v.Definizione, Json) ?? new EntityQuery();

    private static VistaDto Dto(Vista v, string me) =>
        new(v.Id, v.Entita, v.Nome, v.Condivisa, v.OwnerId, v.OwnerId == me, Definizione(v), v.UpdatedAt);

    private static VistaDto SistemaModificati(EntitaTipo entita) =>
        new(-1, entita, "Modificati di recente", false, "", false,
            new EntityQuery { Sort = [new Ordinamento("updatedAt", true)] }, DateTime.UnixEpoch, true);

    private static VistaDto SistemaVisti(EntitaTipo entita) =>
        new(0, entita, "Visti di recente", false, "", false,
            new EntityQuery { Recenti = true }, DateTime.UnixEpoch, true);

    public static void MapViste(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/viste").RequireAuthorization();

        g.MapGet("", async (EntitaTipo? entita, HttpContext ctx, AppDbContext db, CancellationToken ct) =>
        {
            var me = ctx.User.Id();
            var q = db.Viste.Where(v => v.OwnerId == me || v.Condivisa);
            if (entita is { } e) q = q.Where(v => v.Entita == e);
            var list = await q.OrderBy(v => v.Nome).ToListAsync(ct);
            var risultato = list.Select(v => Dto(v, me));
            return Results.Ok(entita is { } tipo
                ? risultato.Prepend(SistemaVisti(tipo)).Prepend(SistemaModificati(tipo))
                : risultato);
        });

        g.MapGet("/{id:int}", async (int id, HttpContext ctx, AppDbContext db, CancellationToken ct) =>
        {
            var me = ctx.User.Id();
            var v = await db.Viste.FirstOrDefaultAsync(x => x.Id == id && (x.OwnerId == me || x.Condivisa), ct);
            return v is null ? Errore.NotFound() : Results.Ok(Dto(v, me));
        });

        g.MapPost("", async (VistaRequest r, HttpContext ctx, AppDbContext db, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(r.Nome)) return Errore.Bad("Il nome della vista è obbligatorio");
            var v = new Vista
            {
                Entita = r.Entita, Nome = r.Nome.Trim(), Condivisa = r.Condivisa, OwnerId = ctx.User.Id(),
                Definizione = JsonSerializer.Serialize(Pulita(r.Definizione), Json),
            };
            db.Viste.Add(v);
            await db.SaveChangesAsync(ct);
            return Results.Ok(Dto(v, v.OwnerId));
        });

        g.MapPut("/{id:int}", async (int id, VistaRequest r, HttpContext ctx, AppDbContext db, CancellationToken ct) =>
        {
            var me = ctx.User.Id();
            var v = await db.Viste.FindAsync([id], ct);
            if (v is null) return Errore.NotFound();
            if (v.OwnerId != me) return Errore.Forbidden("Puoi modificare solo le tue viste");
            if (string.IsNullOrWhiteSpace(r.Nome)) return Errore.Bad("Il nome della vista è obbligatorio");
            v.Nome = r.Nome.Trim();
            v.Condivisa = r.Condivisa;
            v.Definizione = JsonSerializer.Serialize(Pulita(r.Definizione), Json);
            await db.SaveChangesAsync(ct);
            return Results.Ok(Dto(v, me));
        });

        g.MapDelete("/{id:int}", async (int id, HttpContext ctx, AppDbContext db, CancellationToken ct) =>
        {
            var v = await db.Viste.FindAsync([id], ct);
            if (v is null) return Errore.NotFound();
            if (v.OwnerId != ctx.User.Id()) return Errore.Forbidden("Puoi eliminare solo le tue viste");
            db.Viste.Remove(v);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });
    }

    /// <summary>Una vista salva la query, non la pagina né una selezione di id.</summary>
    private static EntityQuery Pulita(EntityQuery q) => q with { Page = 1, Ids = null, Recenti = false };
}
