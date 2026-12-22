using AntiCrm.Api.Features.Admin;
using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Query;
using AntiCrm.Api.Infrastructure;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Entita;

public sealed record VistaOggettoRequest(string Nome, bool Condivisa, EntityQuery Definizione);

/// <summary>Viste per una lista custom: stesso contratto delle viste core, senza mescolarle ai Job su Aziende/Contatti.</summary>
public static class VisteOggettoEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static EntityQuery Definizione(VistaOggetto v) =>
        JsonSerializer.Deserialize<EntityQuery>(v.Definizione, Json) ?? new EntityQuery();

    private static object Dto(VistaOggetto v, string utente) => new
    {
        v.Id, v.OggettoCustomId, v.Nome, v.Condivisa, v.OwnerId, mia = v.OwnerId == utente,
        definizione = Definizione(v), v.UpdatedAt, sistema = false,
    };

    private static object SistemaModificati(int tipo) => new
    {
        id = -1, oggettoCustomId = tipo, nome = "Modificati di recente", condivisa = false, ownerId = "", mia = false,
        definizione = new EntityQuery { Sort = [new Ordinamento("updatedAt", true)] }, updatedAt = DateTime.UnixEpoch, sistema = true,
    };

    private static object SistemaVisti(int tipo) => new
    {
        id = 0, oggettoCustomId = tipo, nome = "Visti di recente", condivisa = false, ownerId = "", mia = false,
        definizione = new EntityQuery { Sort = [new Ordinamento("titolo", false)], Recenti = true }, updatedAt = DateTime.UnixEpoch, sistema = true,
    };

    public static void MapVisteOggetto(this RouteGroupBuilder g)
    {
        g.MapGet("/{tipo:int}/viste", async (int tipo, HttpContext ctx, AppDbContext db, CancellationToken ct) =>
        {
            if (!await EsisteAsync(db, tipo, ct)) return Errore.NotFound();
            var me = ctx.User.Id();
            var viste = await db.VisteOggetto.Where(v => v.OggettoCustomId == tipo && (v.OwnerId == me || v.Condivisa))
                .OrderBy(v => v.Nome).ToListAsync(ct);
            return Results.Ok(viste.Select(v => (object)Dto(v, me))
                .Prepend(SistemaVisti(tipo)).Prepend(SistemaModificati(tipo)));
        });

        g.MapGet("/{tipo:int}/viste/{id:int}", async (int tipo, int id, HttpContext ctx, AppDbContext db, CancellationToken ct) =>
        {
            if (!await EsisteAsync(db, tipo, ct)) return Errore.NotFound();
            var me = ctx.User.Id();
            var vista = await db.VisteOggetto.FirstOrDefaultAsync(v => v.Id == id && v.OggettoCustomId == tipo && (v.OwnerId == me || v.Condivisa), ct);
            return vista is null ? Errore.NotFound() : Results.Ok(Dto(vista, me));
        });

        g.MapPost("/{tipo:int}/viste", async (int tipo, VistaOggettoRequest r, HttpContext ctx, AppDbContext db, QueryService qs, CancellationToken ct) =>
        {
            if (!await EsisteAsync(db, tipo, ct)) return Errore.NotFound();
            if (!Valida(r)) return Errore.Bad("Nome e definizione della vista sono obbligatori (massimo 100 caratteri)");
            var definizione = Pulita(r.Definizione);
            if (await ValidaDefinizioneAsync(db, qs, tipo, definizione, ct) is { } errore) return Errore.Bad(errore);
            var vista = new VistaOggetto
            {
                OggettoCustomId = tipo, Nome = r.Nome.Trim(), Condivisa = r.Condivisa,
                OwnerId = ctx.User.Id(), Definizione = JsonSerializer.Serialize(definizione, Json),
            };
            db.VisteOggetto.Add(vista);
            await db.SaveChangesAsync(ct);
            return Results.Ok(Dto(vista, vista.OwnerId));
        });

        g.MapPut("/{tipo:int}/viste/{id:int}", async (int tipo, int id, VistaOggettoRequest r, HttpContext ctx, AppDbContext db, QueryService qs, CancellationToken ct) =>
        {
            if (!await EsisteAsync(db, tipo, ct)) return Errore.NotFound();
            var vista = await db.VisteOggetto.FirstOrDefaultAsync(v => v.Id == id && v.OggettoCustomId == tipo, ct);
            if (vista is null) return Errore.NotFound();
            if (vista.OwnerId != ctx.User.Id()) return Errore.Forbidden("Puoi modificare solo le tue viste");
            if (!Valida(r)) return Errore.Bad("Nome e definizione della vista sono obbligatori (massimo 100 caratteri)");
            var definizione = Pulita(r.Definizione);
            if (await ValidaDefinizioneAsync(db, qs, tipo, definizione, ct) is { } errore) return Errore.Bad(errore);
            vista.Nome = r.Nome.Trim();
            vista.Condivisa = r.Condivisa;
            vista.Definizione = JsonSerializer.Serialize(definizione, Json);
            await db.SaveChangesAsync(ct);
            return Results.Ok(Dto(vista, vista.OwnerId));
        });

        g.MapDelete("/{tipo:int}/viste/{id:int}", async (int tipo, int id, HttpContext ctx, AppDbContext db, CancellationToken ct) =>
        {
            if (!await EsisteAsync(db, tipo, ct)) return Errore.NotFound();
            var vista = await db.VisteOggetto.FirstOrDefaultAsync(v => v.Id == id && v.OggettoCustomId == tipo, ct);
            if (vista is null) return Errore.NotFound();
            if (vista.OwnerId != ctx.User.Id()) return Errore.Forbidden("Puoi eliminare solo le tue viste");
            await ObjectManagerCestino.MettiInCestinoAsync(db, vista, ctx.User.Id(), ct);
            return Results.NoContent();
        });
    }

    private static Task<bool> EsisteAsync(AppDbContext db, int tipo, CancellationToken ct) =>
        db.OggettiCustom.AnyAsync(o => o.Id == tipo && o.Attivo, ct);

    private static bool Valida(VistaOggettoRequest r) => r is { Nome: { Length: > 0 }, Definizione: not null }
        && !string.IsNullOrWhiteSpace(r.Nome) && r.Nome.Trim().Length <= 100
        && r.Definizione.Filters is not null && r.Definizione.Sort is not null && r.Definizione.Columns is not null;

    private static EntityQuery Pulita(EntityQuery q) => q with { Page = 1, PageSize = 50, Ids = null, Recenti = false };

    private static async Task<string?> ValidaDefinizioneAsync(AppDbContext db, QueryService qs, int tipo, EntityQuery q, CancellationToken ct)
    {
        var catalogo = await CatalogoBuilder.BuildCustomAsync(db, tipo, qs.Visibilita, ct: ct);
        if (q.Columns.Any(c => catalogo.Trova(c) is null)) return "La vista contiene colonne non disponibili per questo oggetto";
        await qs.EseguiCustomAsync(catalogo, tipo, q with { PageSize = 1 }, ct);
        return null;
    }
}
