using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Entita;
using AntiCrm.Api.Features.Query;
using AntiCrm.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;
using AntiCrm.Api.Data;

namespace AntiCrm.Api.Features.Admin;

public sealed record RegolaValidazioneRequest(EntitaTipo Entita, int? OggettoCustomId, string Nome, string Messaggio,
    string Espressione, PosizioneMessaggio PosizioneMessaggio, string? CampoMessaggio, int Ordine, bool Attiva);

public static class RegoleValidazioneEndpoints
{
    public static void MapRegoleValidazione(this IEndpointRouteBuilder app)
    {
        var admin = app.MapGroup("/api/admin/regole-validazione").RequireAuthorization(p => p.RequireRole(Ruoli.Admin));

        admin.MapGet("", async (AppDbContext db, CancellationToken ct) =>
        {
            var oggetti = await db.OggettiCustom.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Nome, ct);
            var righe = await db.RegoleValidazione.AsNoTracking().OrderBy(x => x.Entita).ThenBy(x => x.OggettoCustomId).ThenBy(x => x.Ordine).ThenBy(x => x.Id).ToListAsync(ct);
            return Results.Ok(righe.Select(x => Dto(x, x.OggettoCustomId is { } id ? oggetti.GetValueOrDefault(id) : null)));
        });

        admin.MapGet("/catalogo", async (EntitaTipo entita, int? oggettoId, AppDbContext db, IVisibilitaContext vis, CancellationToken ct) =>
        {
            if (oggettoId is { } id && !await db.OggettiCustom.AnyAsync(x => x.Id == id && x.Attivo, ct)) return Errore.NotFound();
            var cat = oggettoId is { } objectId
                ? await CatalogoBuilder.BuildCustomSenzaRestrizioniAsync(db, objectId, vis, ct: ct)
                : await CatalogoBuilder.BuildAsync(db, entita, ct);
            return Results.Ok(cat.Colonne.Where(x => !x.Calcolata && x.Gruppo != "Relazioni")
                .Select(x => new { x.Key, x.Label, tipo = x.Tipo.ToString(), x.Opzioni }));
        });

        admin.MapGet("/funzioni", () => Results.Ok(new
        {
            funzioni = Espressione.Funzioni.Select(x => new { nome = x.Nome, firma = x.Firma, descrizione = x.Descrizione }),
            nonSupportate = Espressione.FunzioniEscluse,
        }));

        admin.MapPost("/valida", async (RegolaValidazioneRequest r, RegoleValidazioneService service, CancellationToken ct) =>
        {
            var errore = await service.ValidaAsync(r.Entita, r.OggettoCustomId, r.Espressione, r.CampoMessaggio, r.PosizioneMessaggio, ct);
            return errore is null ? Results.Ok(new { valida = true }) : Errore.Bad(errore);
        });

        admin.MapPost("", async (RegolaValidazioneRequest r, AppDbContext db, RegoleValidazioneService service, CancellationToken ct) =>
        {
            if (await ErroreRichiestaAsync(r, null, db, service, ct) is { } errore) return Errore.Bad(errore);
            var regola = new RegolaValidazione
            {
                Entita = r.Entita, OggettoCustomId = r.OggettoCustomId, Nome = r.Nome.Trim(), Messaggio = r.Messaggio.Trim(),
                Espressione = r.Espressione.Trim(), PosizioneMessaggio = r.PosizioneMessaggio, CampoMessaggio = NormalizzaCampo(r.CampoMessaggio),
                Ordine = r.Ordine, Attiva = r.Attiva,
            };
            db.RegoleValidazione.Add(regola);
            await db.SaveChangesAsync(ct);
            return Results.Ok(Dto(regola, null));
        });

        admin.MapPut("/{id:int}", async (int id, RegolaValidazioneRequest r, AppDbContext db, RegoleValidazioneService service, CancellationToken ct) =>
        {
            var regola = await db.RegoleValidazione.FindAsync([id], ct);
            if (regola is null) return Errore.NotFound();
            var richiesta = r with { Entita = regola.Entita, OggettoCustomId = regola.OggettoCustomId };
            if (await ErroreRichiestaAsync(richiesta, id, db, service, ct) is { } errore) return Errore.Bad(errore);
            regola.Nome = r.Nome.Trim(); regola.Messaggio = r.Messaggio.Trim(); regola.Espressione = r.Espressione.Trim();
            regola.PosizioneMessaggio = r.PosizioneMessaggio; regola.CampoMessaggio = NormalizzaCampo(r.CampoMessaggio);
            regola.Ordine = r.Ordine; regola.Attiva = r.Attiva;
            await db.SaveChangesAsync(ct);
            return Results.Ok(Dto(regola, null));
        });

        admin.MapDelete("/{id:int}", async (int id, HttpContext ctx, AppDbContext db, CancellationToken ct) =>
        {
            var regola = await db.RegoleValidazione.FindAsync([id], ct);
            if (regola is null) return Errore.NotFound();
            await ObjectManagerCestino.MettiInCestinoAsync(db, regola, ctx.User.Id(), ct);
            return Results.NoContent();
        });
    }

    private static async Task<string?> ErroreRichiestaAsync(RegolaValidazioneRequest r, int? id, AppDbContext db,
        RegoleValidazioneService service, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Nome) || r.Nome.Trim().Length > 120) return "Il nome è obbligatorio (massimo 120 caratteri)";
        if (string.IsNullOrWhiteSpace(r.Messaggio) || r.Messaggio.Trim().Length > 1000) return "Il messaggio è obbligatorio (massimo 1000 caratteri)";
        if (r.OggettoCustomId is not null && r.Entita != EntitaTipo.Azienda) return "Per gli oggetti custom l'entità è Azienda";
        if (r.OggettoCustomId is { } objectId && !await db.OggettiCustom.AnyAsync(x => x.Id == objectId && x.Attivo, ct)) return "Oggetto custom inesistente o inattivo";
        if (await db.RegoleValidazione.AnyAsync(x => x.Entita == r.Entita && x.OggettoCustomId == r.OggettoCustomId && x.Id != (id ?? 0) && x.Nome == r.Nome.Trim(), ct))
            return "Esiste già una regola con questo nome per l'oggetto";
        return await service.ValidaAsync(r.Entita, r.OggettoCustomId, r.Espressione, r.CampoMessaggio, r.PosizioneMessaggio, ct);
    }

    private static string? NormalizzaCampo(string? campo) => string.IsNullOrWhiteSpace(campo) ? null : campo.Trim();

    private static object Dto(RegolaValidazione r, string? oggetto) => new
    {
        r.Id, Entita = r.Entita.ToString(), r.OggettoCustomId, oggetto, r.Nome, r.Messaggio,
        r.Espressione, PosizioneMessaggio = r.PosizioneMessaggio.ToString(), r.CampoMessaggio, r.Ordine, r.Attiva,
        Riferimenti = Espressione.Riferimenti(r.Espressione),
    };
}
