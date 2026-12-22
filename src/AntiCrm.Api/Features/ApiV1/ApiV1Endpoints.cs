using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Entita;
using AntiCrm.Api.Features.Azioni;
using AntiCrm.Api.Features.Query;
using AntiCrm.Api.Features.Recenti;
using AntiCrm.Api.Infrastructure;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.ApiV1;

/// <summary>
/// Superficie pubblica per servizi esterni (piano, Fase 4). È versionata nel percorso (/api/v1) e documentata da OpenAPI.
/// Riusa gli stessi servizi dell'interfaccia web, quindi visibilità e permessi per record si applicano uguali.
/// Le modifiche non compatibili vanno in /api/v2: la v1 non cambia forma.
/// </summary>
public static class ApiV1Endpoints
{
    public const string Documento = "v1";

    public static void MapApiV1(this WebApplication app)
    {
        var v1 = app.MapGroup("/api/v1").RequireAuthorization();

        // ---- Aziende
        v1.MapPost("/aziende/query", async (EntityQuery q, QueryService qs, CancellationToken ct) =>
            TypedResults.Ok(await qs.EseguiAsync(EntitaTipo.Azienda, q, ct)))
            .WithName("listCompanies").WithTags("Aziende")
            .WithSummary("Cerca e filtra le aziende visibili")
            .Produces<QueryResult>(StatusCodes.Status200OK, "application/json")
            .Produces<ApiError>(StatusCodes.Status400BadRequest, "application/json")
            .Produces<ApiError>(StatusCodes.Status401Unauthorized, "application/json")
            .Produces<ApiError>(StatusCodes.Status403Forbidden, "application/json");

        v1.MapGet("/aziende/{id:int}", async (int id, EntitaService s, CancellationToken ct) =>
        {
            var dettaglio = await s.DettaglioAziendaAsync(id, ct);
            return dettaglio is null ? Errore.NotFound() : Results.Ok(dettaglio);
        }).WithName("getCompany").WithTags("Aziende")
            .WithSummary("Dettaglio di un'azienda visibile")
            .Produces<AziendaDettaglio>(StatusCodes.Status200OK, "application/json")
            .Produces<ApiError>(StatusCodes.Status401Unauthorized, "application/json")
            .Produces<ApiError>(StatusCodes.Status403Forbidden, "application/json")
            .Produces<ApiError>(StatusCodes.Status404NotFound, "application/json");

        v1.MapPost("/aziende", async (ModificaRequest req, AppDbContext db, EntitaService s, AzioneService azioni, CancellationToken ct) =>
        {
            var rif = await Riferimenti.LoadAsync(db, ct);
            var a = new Azienda();
            await s.ApplicaAziendaAsync(a, req.Campi, rif, ct);
            await azioni.ApplicaOrigineAsync(req.AzioneContesto, "azienda", null, ct);
            db.Aziende.Add(a);
            await db.SaveChangesAsync(ct);
            return Results.Ok(await s.DettaglioAziendaAsync(a.Id, ct));
        }).WithName("createCompany").WithTags("Aziende")
            .WithSummary("Crea un'azienda: il proprietario è l'utente della chiave")
            .Produces<AziendaDettaglio>(StatusCodes.Status200OK, "application/json")
            .Produces<ApiError>(StatusCodes.Status400BadRequest, "application/json")
            .Produces<ApiError>(StatusCodes.Status401Unauthorized, "application/json")
            .Produces<ApiError>(StatusCodes.Status403Forbidden, "application/json")
            .Produces<ApiError>(StatusCodes.Status409Conflict, "application/json");

        v1.MapPut("/aziende/{id:int}", async (int id, ModificaRequest req, AppDbContext db, EntitaService s, IVisibilitaContext vis, CancellationToken ct) =>
        {
            var a = await s.CaricaAziendaAsync(id, ct);
            if (a is null) return Errore.NotFound();
            if (!await PermessiModifica.PuoModificareAsync(db, vis, EntitaCondivisibili.Azienda, id, ct)) return Errore.Forbidden();
            if (req.Version is not { } v) return Errore.Bad("Versione mancante");
            db.Entry(a).Property(x => x.Version).OriginalValue = v;
            var rif = await Riferimenti.LoadAsync(db, ct);
            await s.ApplicaAziendaAsync(a, req.Campi, rif, ct);
            await db.SaveChangesAsync(ct);
            return Results.Ok(await s.DettaglioAziendaAsync(id, ct));
        }).WithName("updateCompany").WithTags("Aziende")
            .WithSummary("Modifica un'azienda; richiede la versione letta (409 se cambiata nel frattempo)")
            .Produces<AziendaDettaglio>(StatusCodes.Status200OK, "application/json")
            .Produces<ApiError>(StatusCodes.Status400BadRequest, "application/json")
            .Produces<ApiError>(StatusCodes.Status401Unauthorized, "application/json")
            .Produces<ApiError>(StatusCodes.Status403Forbidden, "application/json")
            .Produces<ApiError>(StatusCodes.Status404NotFound, "application/json")
            .Produces<ApiError>(StatusCodes.Status409Conflict, "application/json");

        // ---- Contatti
        v1.MapPost("/contatti/query", async (EntityQuery q, QueryService qs, CancellationToken ct) =>
            TypedResults.Ok(await qs.EseguiAsync(EntitaTipo.Contatto, q, ct)))
            .WithName("listContacts").WithTags("Contatti")
            .WithSummary("Cerca e filtra i contatti visibili (seguono la visibilità dell'azienda)")
            .Produces<QueryResult>(StatusCodes.Status200OK, "application/json")
            .Produces<ApiError>(StatusCodes.Status400BadRequest, "application/json")
            .Produces<ApiError>(StatusCodes.Status401Unauthorized, "application/json")
            .Produces<ApiError>(StatusCodes.Status403Forbidden, "application/json");

        v1.MapGet("/contatti/{id:int}", async (int id, EntitaService s, CancellationToken ct) =>
        {
            var dettaglio = await s.DettaglioContattoAsync(id, ct);
            return dettaglio is null ? Errore.NotFound() : Results.Ok(dettaglio);
        }).WithName("getContact").WithTags("Contatti")
            .WithSummary("Dettaglio di un contatto visibile")
            .Produces<ContattoDettaglio>(StatusCodes.Status200OK, "application/json")
            .Produces<ApiError>(StatusCodes.Status401Unauthorized, "application/json")
            .Produces<ApiError>(StatusCodes.Status403Forbidden, "application/json")
            .Produces<ApiError>(StatusCodes.Status404NotFound, "application/json");

        // Come le altre operazioni v1 risponde 200 con un corpo JSON (non 204): i client generati da OpenAPI lo richiedono.
        v1.MapDelete("/contatti/{id:int}", async (int id, AppDbContext db, VisualizzazioniRecentiService recenti, IVisibilitaContext vis, CancellationToken ct) =>
        {
            var esito = await EntitaEndpoints.CancellaContattoAsync(id, db, recenti, vis, ct);
            return esito is NoContent ? Results.Ok(new ContattoCancellato(id, true)) : esito;
        })
            .WithName("deleteContact").WithTags("Contatti")
            .WithSummary("Cancella un contatto e i record che puntano a lui (attività, opportunità, lead); 403 se uno non è modificabile")
            .Produces<ContattoCancellato>(StatusCodes.Status200OK, "application/json")
            .Produces<ApiError>(StatusCodes.Status401Unauthorized, "application/json")
            .Produces<ApiError>(StatusCodes.Status403Forbidden, "application/json")
            .Produces<ApiError>(StatusCodes.Status404NotFound, "application/json")
            .Produces<ApiError>(StatusCodes.Status409Conflict, "application/json");

        // ---- Oggetti custom (solo lettura per ora)
        v1.MapPost("/oggetti/{tipo:int}/query", async (int tipo, EntityQuery q, QueryService qs, CancellationToken ct) =>
            TypedResults.Ok(await qs.EseguiCustomAsync(tipo, q, ct)))
            .WithName("queryCustomObjectRecords").WithTags("Oggetti")
            .WithSummary("Cerca e filtra i record di un oggetto custom visibili")
            .Produces<QueryResult>(StatusCodes.Status200OK, "application/json")
            .Produces<ApiError>(StatusCodes.Status400BadRequest, "application/json")
            .Produces<ApiError>(StatusCodes.Status401Unauthorized, "application/json")
            .Produces<ApiError>(StatusCodes.Status403Forbidden, "application/json");
    }
}

/// <summary>Esito di <c>DELETE /api/v1/contatti/{id}</c>.</summary>
public sealed record ContattoCancellato(int Id, bool Cancellato);
