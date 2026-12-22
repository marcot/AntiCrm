using AntiCrm.Api.Features.Admin;
using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Azioni;

public static class AzioneEndpoints
{
    public static void MapAzioni(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/azioni").RequireAuthorization();
        var admin = app.MapGroup("/api/admin/azioni").RequireAuthorization(p => p.RequireRole(Ruoli.Admin));

        admin.MapGet("", async (AppDbContext db, CancellationToken ct) =>
        {
            var oggetti = await db.OggettiCustom.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Nome, ct);
            var azioni = await db.Azioni.AsNoTracking().OrderBy(x => x.SorgenteTipo).ThenBy(x => x.SorgenteOggettoId).ThenBy(x => x.Ordine).ThenBy(x => x.Id).ToListAsync(ct);
            return Results.Ok(azioni.Select(x => Dto(x, oggetti)));
        });

        admin.MapGet("/campi", async (string tipo, int? oggettoId, bool? destinazione, AzioneService service, CancellationToken ct) =>
            Results.Ok(await service.CatalogoCampiAsync(tipo, oggettoId, destinazione == true, ct)));

        admin.MapPost("", async (AzioneRequest r, AppDbContext db, AzioneService service, CancellationToken ct) =>
        {
            if (await service.ValidaAsync(r, null, ct) is { } errore) return Errore.Bad(errore);
            var action = Da(r);
            db.Azioni.Add(action);
            await db.SaveChangesAsync(ct);
            return Results.Ok(Dto(action, new Dictionary<int, string>()));
        });

        admin.MapGet("/{id:int}", async (int id, AppDbContext db, CancellationToken ct) =>
        {
            var action = await db.Azioni.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
            if (action is null) return Errore.NotFound();
            var result = Dto(action, new Dictionary<int, string>());
            return Results.Ok(new { result, mappature = JsonSerializer.Deserialize<ConfigurazioneCreateRecord>(action.Configurazione, JsonSerializerOptions.Web)?.Mappature ?? [] });
        });

        admin.MapPut("/{id:int}", async (int id, AzioneRequest r, AppDbContext db, AzioneService service, CancellationToken ct) =>
        {
            var action = await db.Azioni.FindAsync([id], ct);
            if (action is null) return Errore.NotFound();
            if (await service.ValidaAsync(r, id, ct) is { } errore) return Errore.Bad(errore);
            action.Etichetta = r.Etichetta.Trim(); action.Tipo = r.Tipo; action.Ordine = r.Ordine; action.Attiva = r.Attiva;
            action.SorgenteTipo = r.SorgenteTipo; action.SorgenteOggettoId = r.SorgenteOggettoId;
            action.DestinazioneTipo = r.DestinazioneTipo; action.DestinazioneOggettoId = r.DestinazioneOggettoId;
            action.Configurazione = Config(r);
            await db.SaveChangesAsync(ct);
            return Results.Ok(Dto(action, new Dictionary<int, string>()));
        });

        admin.MapDelete("/{id:int}", async (int id, HttpContext ctx, AppDbContext db, CancellationToken ct) =>
        {
            var action = await db.Azioni.FindAsync([id], ct);
            if (action is null) return Errore.NotFound();
            await ObjectManagerCestino.MettiInCestinoAsync(db, action, ctx.User.Id(), ct);
            return Results.NoContent();
        });

        api.MapGet("", async (string tipo, int? oggettoId, AzioneService service, CancellationToken ct) =>
            Results.Ok(await service.ElencoAsync(tipo, oggettoId, ct)));

        api.MapPost("/{id:int}/prepara/{recordId:int}", async (int id, int recordId, AzioneService service, CancellationToken ct) =>
        {
            var prepared = await service.PreparaAsync(id, recordId, ct);
            return prepared is null ? Errore.NotFound() : Results.Ok(prepared);
        });
    }

    private static Azione Da(AzioneRequest r) => new()
    {
        Etichetta = r.Etichetta.Trim(), Tipo = r.Tipo, SorgenteTipo = r.SorgenteTipo,
        SorgenteOggettoId = r.SorgenteOggettoId, DestinazioneTipo = r.DestinazioneTipo,
        DestinazioneOggettoId = r.DestinazioneOggettoId, Ordine = r.Ordine, Attiva = r.Attiva,
        Configurazione = Config(r),
    };

    private static string Config(AzioneRequest r) => JsonSerializer.Serialize(new ConfigurazioneCreateRecord(1, r.Mappature ?? [], r.AziendaContattoId), JsonSerializerOptions.Web);

    private static object Dto(Azione a, IReadOnlyDictionary<int, string> oggetti) => new
    {
        a.Id, a.Etichetta, Tipo = a.Tipo.ToString(), a.SorgenteTipo, a.SorgenteOggettoId,
        sorgenteNome = a.SorgenteTipo == "oggetto" && a.SorgenteOggettoId is { } sid ? oggetti.GetValueOrDefault(sid) : a.SorgenteTipo switch
        {
            "azienda" => "Azienda",
            "contatto" => "Contatto",
            _ => null,
        },
        a.DestinazioneTipo, a.DestinazioneOggettoId,
        destinazioneNome = a.DestinazioneTipo == "oggetto" && a.DestinazioneOggettoId is { } did ? oggetti.GetValueOrDefault(did) : a.DestinazioneTipo switch
        {
            "azienda" => "Azienda",
            "contatto" => "Contatto",
            _ => null,
        },
        a.Ordine, a.Attiva,
    };
}
