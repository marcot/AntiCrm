using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Query;
using AntiCrm.Api.Infrastructure;

namespace AntiCrm.Api.Features.AggiornamentiMassivi;

/// <summary>Conteggio di un filtro su un bersaglio: il query è quello del costruttore di filtri.</summary>
public sealed record ConteggioRequest(string Entita, int? OggettoCustomId, EntityQuery Query);

public static class AggiornamentoMassivoEndpoints
{
    private const int RigheAnteprima = 200;

    public static void MapAggiornamentiMassivi(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/aggiornamenti-massivi").RequireAuthorization();

        // Campi che l'interfaccia può assegnare, con l'etichetta del catalogo (le formule valgono anche per i calcolati, non qui).
        g.MapGet("/campi/{entita}", async (string entita, int? oggettoId, AppDbContext db, AggiornamentoMassivoService svc, CancellationToken ct) =>
        {
            try
            {
                var b = await Bersaglio.DaAsync(db, entita, oggettoId, ct);
                var scrivibili = await svc.CampiScrivibiliAsync(b, ct);
                return Results.Ok(await svc.EtichetteAsync(b, scrivibili, ct));
            }
            catch (AggiornamentoException ex)
            {
                return Errore.Bad(ex.Message);
            }
        });

        g.MapGet("/", async (string entita, int? oggettoId, AppDbContext db, AggiornamentoMassivoService svc, HttpContext ctx, CancellationToken ct) =>
        {
            try
            {
                var lotti = await svc.ListaAsync(await Bersaglio.DaAsync(db, entita, oggettoId, ct), ctx.User.Id(), ctx.User.IsAdmin(), ct);
                return Results.Ok(lotti.Select(AggiornamentoMassivoService.Dto));
            }
            catch (AggiornamentoException ex)
            {
                return Errore.Bad(ex.Message);
            }
        });

        // Colonne filtrabili di un bersaglio qualsiasi (azienda, contatto, lead, opportunità, oggetto custom).
        g.MapGet("/filtri/{entita}", async (string entita, int? oggettoId, AppDbContext db, AggiornamentoMassivoService svc, CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await svc.FiltriAsync(await Bersaglio.DaAsync(db, entita, oggettoId, ct), ct));
            }
            catch (AggiornamentoException ex)
            {
                return Errore.Bad(ex.Message);
            }
        });

        g.MapPost("/conteggio", async (ConteggioRequest req, AppDbContext db, AggiornamentoMassivoService svc, HttpContext ctx, CancellationToken ct) =>
        {
            try
            {
                var b = await Bersaglio.DaAsync(db, req.Entita, req.OggettoCustomId, ct);
                return Results.Ok(new { total = await svc.ContaAsync(b, req.Query, ctx.User.Id(), ct) });
            }
            catch (Exception ex) when (ex is AggiornamentoException or QueryException)
            {
                return Errore.Bad(ex.Message);
            }
        });

        g.MapPost("/anteprima", async (AnteprimaRequest req, AggiornamentoMassivoService svc, HttpContext ctx, CancellationToken ct) =>
        {
            try
            {
                var batch = await svc.AnteprimaAsync(req, ctx.User.Id(), ct);
                return Results.Ok(await Dettaglio(batch, svc, ct));
            }
            catch (Exception ex) when (ex is AggiornamentoException or QueryException)
            {
                return Errore.Bad(ex.Message);
            }
        });

        g.MapGet("/{id:int}", async (int id, AggiornamentoMassivoService svc, HttpContext ctx, CancellationToken ct) =>
        {
            if (await svc.CaricaAsync(id, ct) is not { } batch) return Errore.NotFound();
            if (!PuoVedere(batch, ctx)) return Errore.Forbidden();
            return Results.Ok(await Dettaglio(batch, svc, ct));
        });

        g.MapGet("/{id:int}/righe", async (int id, string? esito, int? pagina, int? dimensione,
            AggiornamentoMassivoService svc, HttpContext ctx, CancellationToken ct) =>
        {
            if (await svc.CaricaAsync(id, ct) is not { } batch) return Errore.NotFound();
            if (!PuoVedere(batch, ctx)) return Errore.Forbidden();
            EsitoAggiornamento? filtro = null;
            if (esito is not null)
            {
                if (!Enum.TryParse<EsitoAggiornamento>(esito, true, out var e)) return Errore.Bad($"Esito sconosciuto: {esito}");
                filtro = e;
            }
            return Results.Ok(await svc.RigheAsync(id, filtro, pagina ?? 1, Math.Clamp(dimensione ?? 100, 1, 500), ct));
        });

        g.MapPost("/{id:int}/applica", async (int id, AggiornamentoMassivoService svc, HttpContext ctx, CancellationToken ct) =>
        {
            if (await svc.CaricaAsync(id, ct, conRighe: true) is not { } batch) return Errore.NotFound();
            if (!PuoGestire(batch, ctx)) return Errore.Forbidden();
            try
            {
                // Una scrittura massiva non si interrompe perché il browser si chiude: finisce comunque, a blocchi.
                await svc.ApplicaAsync(batch, ctx.User.Id(), CancellationToken.None);
                return Results.Ok(await Dettaglio(batch, svc, ct));
            }
            catch (AggiornamentoException ex)
            {
                return Errore.Conflict(ex.Message);
            }
        });

        g.MapPost("/{id:int}/annulla", async (int id, AggiornamentoMassivoService svc, HttpContext ctx, CancellationToken ct) =>
        {
            if (await svc.CaricaAsync(id, ct) is not { } batch) return Errore.NotFound();
            if (!PuoGestire(batch, ctx)) return Errore.Forbidden();
            try
            {
                await svc.AnnullaAsync(batch, ct);
                return Results.Ok(await Dettaglio(batch, svc, ct));
            }
            catch (AggiornamentoException ex)
            {
                return Errore.Conflict(ex.Message);
            }
        });

        g.MapPost("/{id:int}/ripristina", async (int id, AggiornamentoMassivoService svc, HttpContext ctx, CancellationToken ct) =>
        {
            if (await svc.CaricaAsync(id, ct, conRighe: true) is not { } batch) return Errore.NotFound();
            if (!PuoGestire(batch, ctx)) return Errore.Forbidden();
            try
            {
                await svc.RipristinaAsync(batch, ctx.User.Id(), ct);
                return Results.Ok(await Dettaglio(batch, svc, ct));
            }
            catch (AggiornamentoException ex)
            {
                return Errore.Conflict(ex.Message);
            }
        });
    }

    /// <summary>Lo stesso utente che ha creato l'anteprima, o un Admin, vede e gestisce un lotto.</summary>
    private static bool PuoVedere(AggiornamentoMassivo b, HttpContext ctx) => b.UtenteId == ctx.User.Id() || ctx.User.IsAdmin();
    private static bool PuoGestire(AggiornamentoMassivo b, HttpContext ctx) => PuoVedere(b, ctx);

    private static async Task<object> Dettaglio(AggiornamentoMassivo batch, AggiornamentoMassivoService svc, CancellationToken ct)
    {
        var righe = await svc.RigheAsync(batch.Id, null, 1, RigheAnteprima, ct);
        return new { testata = AggiornamentoMassivoService.Dto(batch), righe };
    }
}
