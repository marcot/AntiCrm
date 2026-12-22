using AntiCrm.Api.Features.Query;
using System.Text.Json;
using System.Text.Json.Nodes;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Dashboard;
using AntiCrm.Api.Features.Entita;
using AntiCrm.Api.Features.Report;
using AntiCrm.Api.Infrastructure;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Admin;

/// <summary>Quanto perde l'Admin eliminando un oggetto custom: conteggi e report che lo usano.</summary>
public sealed record ImpattoOggetto(int Record, int Campi, int Relazioni, int CollegamentiRecord, int Viste, int Regole, int Azioni,
    int CampiCalcolati, IReadOnlyList<string> Report, IReadOnlyList<string> Dashboard);

/// <summary>Quanto perde l'Admin eliminando un campo: valori già scritti e usi che resterebbero in errore.</summary>
public sealed record ImpattoCampo(string Name, string Origine, int Valori, IReadOnlyList<string> Dipendenze, bool Bloccato, string? Motivo);

/// <summary>
/// Eliminazione di oggetti e campi custom. L'Admin vede l'impatto e conferma digitando il
/// Developer Name. Eliminare un campo cancella anche i suoi valori; gli usi che restano (formule, viste, report)
/// finiscono in errore e sono elencati nell'impatto. I campi core e quelli di sistema non si eliminano.
/// </summary>
public static class ObjectManagerEliminazione
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Proprietario e chiave di catalogo di un campo standard: il nome nudo se è una colonna del catalogo, altrimenti custom.&lt;nome&gt;.</summary>
    private static async Task<(Dipendenze.Proprietario, string)> ChiaveStandardAsync(AppDbContext db, EntitaTipo entita, string campo, CancellationToken ct)
    {
        var proprietario = Dipendenze.Proprietario.Di(entita, null);
        if (CampiCore.Per(entita).ContainsKey(campo)) return (proprietario, campo);
        var catalogo = await CatalogoBuilder.BuildAsync(db, entita, ct);
        var nudo = catalogo.Colonne.Any(c => c.Key == campo && !c.Key.StartsWith("custom.", StringComparison.Ordinal));
        return (proprietario, nudo ? campo : $"custom.{campo}");
    }

    public static void Map(RouteGroupBuilder g)
    {
        g.MapGet("/oggetti/{name}/impatto", async (string name, AppDbContext db, CancellationToken ct) =>
        {
            var risolto = await ObjectManagerEndpoints.RisolviAsync(name, db, ct);
            if (risolto is null) return Errore.NotFound("Oggetto non trovato");
            if (risolto.Value.Oggetto is not { } o) return Errore.Bad("Gli oggetti standard non si eliminano");
            return Results.Ok(await ImpattoOggettoAsync(db, o, ct));
        });

        g.MapGet("/oggetti/{name}/campi/{campo}/impatto", async (string name, string campo, AppDbContext db, CancellationToken ct) =>
        {
            var risolto = await ObjectManagerEndpoints.RisolviAsync(name, db, ct);
            if (risolto is null) return Errore.NotFound("Oggetto non trovato");
            var impatto = await ImpattoCampoAsync(db, risolto.Value, campo, ct);
            return impatto is null ? Errore.NotFound("Campo non trovato") : Results.Ok(impatto);
        });

        g.MapGet("/oggetti/{name}/campi/{campo}/uso", async (string name, string campo, AppDbContext db, CancellationToken ct) =>
        {
            var risolto = await ObjectManagerEndpoints.RisolviAsync(name, db, ct);
            if (risolto is null) return Errore.NotFound("Oggetto non trovato");
            // Sui campi standard la chiave di catalogo è il nome stesso; sugli altri è custom.<nome>.
            // Anche le colonne calcolate di sistema (es. stato marketing) hanno il nome nudo nel catalogo: si cercano lì.
            var (proprietario, chiave) = risolto.Value.Oggetto is { } o
                ? (Dipendenze.Proprietario.Di(EntitaTipo.Azienda, o.Id), $"custom.{campo}")
                : await ChiaveStandardAsync(db, risolto.Value.Entita!.Value, campo, ct);
            var usi = await Dipendenze.UsiCampoAsync(db, proprietario, chiave, null, ct);
            return Results.Ok(new { campo, usi = usi.Select(u => new { u.Tipo, u.Nome, u.Descrizione }) });
        });

        g.MapDelete("/oggetti/{name}", async (string name, string? conferma, HttpContext ctx, AppDbContext db, CancellationToken ct) =>
        {
            var risolto = await ObjectManagerEndpoints.RisolviAsync(name, db, ct);
            if (risolto is null) return Errore.NotFound("Oggetto non trovato");
            if (risolto.Value.Oggetto is not { } o) return Errore.Bad("Gli oggetti standard non si eliminano");
            if (o.Sistema) return Errore.Conflict("Un oggetto di sistema non si elimina");
            if (conferma != name) return Errore.Bad("Per eliminare l'oggetto digita il suo Developer Name");
            // Report e dashboard che lo usano bloccano l'eliminazione: vanno rivisti o cancellati prima.
            var impatto = await ImpattoOggettoAsync(db, o, ct);
            if (impatto.Report.Count > 0 || impatto.Dashboard.Count > 0)
                return Results.Json(new
                {
                    message = "L'oggetto è usato da report o dashboard: rivedili o eliminali prima di cancellare l'oggetto",
                    report = impatto.Report, dashboard = impatto.Dashboard,
                }, statusCode: StatusCodes.Status409Conflict);
            await ObjectManagerCestino.MettiInCestinoOggettoAsync(db, o, ctx.User.Id(), ct);
            return Results.NoContent();
        });

        g.MapDelete("/oggetti/{name}/campi/{campo}", async (string name, string campo, string? conferma, HttpContext ctx, AppDbContext db, CancellationToken ct) =>
        {
            var risolto = await ObjectManagerEndpoints.RisolviAsync(name, db, ct);
            if (risolto is null) return Errore.NotFound("Oggetto non trovato");
            if (conferma != campo) return Errore.Bad("Per eliminare il campo digita il suo Developer Name");
            var esito = await EliminaCampoAsync(db, risolto.Value, campo, ctx.User.Id(), ct);
            return esito ?? Results.NoContent();
        });
    }

    public static async Task<ImpattoOggetto> ImpattoOggettoAsync(AppDbContext db, OggettoCustom o, CancellationToken ct)
    {
        var recordIds = await db.RecordOggetto.Where(x => x.OggettoCustomId == o.Id).Select(x => x.Id).ToListAsync(ct);
        var relazioniIds = await db.DefinizioniRelazione
            .Where(x => x.SorgenteOggettoId == o.Id || x.DestinazioneOggettoId == o.Id).Select(x => x.Id).ToListAsync(ct);
        var collegamenti = await CollegamentiAsync(db, recordIds, relazioniIds, ct);
        return new ImpattoOggetto(
            Record: recordIds.Count,
            Campi: await db.CampiOggetto.CountAsync(x => x.OggettoCustomId == o.Id, ct),
            Relazioni: relazioniIds.Count,
            CollegamentiRecord: collegamenti.Count,
            Viste: await db.VisteOggetto.CountAsync(x => x.OggettoCustomId == o.Id, ct),
            Regole: await db.RegoleValidazione.CountAsync(x => x.OggettoCustomId == o.Id, ct),
            Azioni: await db.Azioni.CountAsync(x => x.SorgenteOggettoId == o.Id || x.DestinazioneOggettoId == o.Id, ct),
            CampiCalcolati: await db.CampiCalcolati.CountAsync(x => x.OggettoCustomId == o.Id, ct),
            Report: await ReportCheUsanoAsync(db, o.Id, relazioniIds, ct),
            Dashboard: await DashboardCheUsanoAsync(db, o.Id, ct));
    }

    /// <summary>Null se il campo non esiste. Per i campi di Azienda e Contatto e per quelli di un oggetto.</summary>
    public static async Task<ImpattoCampo?> ImpattoCampoAsync(AppDbContext db, (EntitaTipo? Entita, OggettoCustom? Oggetto) risolto, string campo, CancellationToken ct)
    {
        if (risolto.Oggetto is { } o)
        {
            var definizione = await db.CampiOggetto.FirstOrDefaultAsync(x => x.OggettoCustomId == o.Id && x.Chiave == campo, ct);
            if (definizione is null) return null;
            var json = await db.RecordOggetto.Where(x => x.OggettoCustomId == o.Id).Select(x => x.CustomFields).ToListAsync(ct);
            return new ImpattoCampo(campo, definizione.Sistema ? "sistema" : "custom", ContaValori(json, campo),
                await Dipendenze.DiCampoAsync(db, Dipendenze.Proprietario.Di(EntitaTipo.Azienda, o.Id), campo, null, ct),
                definizione.Sistema, definizione.Sistema ? "Campo di sistema: non si elimina" : null);
        }
        var entita = risolto.Entita!.Value;
        var custom = await db.CampiCustom.FirstOrDefaultAsync(x => x.Entita == entita && x.Chiave == campo, ct);
        if (custom is null) return null;
        var valori = entita == EntitaTipo.Azienda
            ? await db.Aziende.Select(x => x.CustomFields).ToListAsync(ct)
            : await db.Contatti.Select(x => x.CustomFields).ToListAsync(ct);
        var protetto = CampiSistema.Protetto(entita, campo);
        return new ImpattoCampo(campo, protetto ? "sistema" : "custom", ContaValori(valori, campo),
            await Dipendenze.DiCampoAsync(db, Dipendenze.Proprietario.Di(entita, null), campo, null, ct),
            protetto, protetto ? CampiSistema.MessaggioProtetto : null);
    }

    /// <summary>Mette il campo nel cestino (campo di oggetto o campo standard). Null = fatto, altrimenti la risposta di errore.</summary>
    private static async Task<IResult?> EliminaCampoAsync(AppDbContext db, (EntitaTipo? Entita, OggettoCustom? Oggetto) risolto, string campo, string utente, CancellationToken ct)
    {
        if (risolto.Oggetto is { } o)
        {
            var definizione = await db.CampiOggetto.FirstOrDefaultAsync(x => x.OggettoCustomId == o.Id && x.Chiave == campo, ct);
            if (definizione is null) return Errore.NotFound("Campo non trovato");
            if (definizione.Sistema) return Errore.Conflict("Campo di sistema: non si elimina");
            await ObjectManagerCestino.MettiInCestinoCampoOggettoAsync(db, definizione, utente, ct);
            return null;
        }
        var entita = risolto.Entita!.Value;
        var custom = await db.CampiCustom.FirstOrDefaultAsync(x => x.Entita == entita && x.Chiave == campo, ct);
        if (custom is null) return Errore.NotFound("Campo non trovato");
        if (CampiSistema.Protetto(entita, campo)) return Errore.Conflict(CampiSistema.MessaggioProtetto);
        await ObjectManagerCestino.MettiInCestinoCampoCustomAsync(db, custom, utente, ct);
        return null;
    }

    private static async Task<List<RelazioneOggetto>> CollegamentiAsync(AppDbContext db, List<int> recordIds, List<int> relazioniIds, CancellationToken ct) =>
        await db.RelazioniOggetto.Where(x => relazioniIds.Contains(x.DefinizioneRelazioneId)
            || (x.SorgenteRecordId != null && recordIds.Contains(x.SorgenteRecordId.Value))
            || (x.DestinazioneRecordId != null && recordIds.Contains(x.DestinazioneRecordId.Value))).ToListAsync(ct);

    /// <summary>Report che partono dall'oggetto o attraversano una sua relazione. Un JSON non leggibile si salta.</summary>
    private static async Task<IReadOnlyList<string>> ReportCheUsanoAsync(AppDbContext db, int oggettoId, List<int> relazioniIds, CancellationToken ct)
    {
        var usati = new List<string>();
        foreach (var r in await db.ReportSalvati.AsNoTracking().ToListAsync(ct))
        {
            DefinizioneReport? spec;
            try { spec = JsonSerializer.Deserialize<DefinizioneReport>(r.Definizione, Json); }
            catch (JsonException) { continue; }
            if (spec is null) continue;
            var parteDalOggetto = spec.Radice.Tipo == "oggetto" && spec.Radice.OggettoId == oggettoId;
            var attraversa = spec.Join.Any(j => j.RelazioneId is { } rid && relazioniIds.Contains(rid));
            if (parteDalOggetto || attraversa) usati.Add(r.Nome);
        }
        return usati;
    }

    /// <summary>Dashboard che contengono un componente sull'oggetto. Un JSON non leggibile si salta.</summary>
    private static async Task<IReadOnlyList<string>> DashboardCheUsanoAsync(AppDbContext db, int oggettoId, CancellationToken ct)
    {
        var usate = new List<string>();
        foreach (var d in await db.Dashboards.AsNoTracking().ToListAsync(ct))
        {
            DefinizioneDashboard? def;
            try { def = JsonSerializer.Deserialize<DefinizioneDashboard>(d.Definizione, Json); }
            catch (JsonException) { continue; }
            if (def is null) continue;
            var usa = def.Righe.SelectMany(r => r).Any(c =>
                string.Equals(c.Entita, "Oggetto", StringComparison.OrdinalIgnoreCase) && c.OggettoId == oggettoId);
            if (usa) usate.Add(d.Nome);
        }
        return usate;
    }

    private static int ContaValori(IEnumerable<string> jsonRecord, string chiave) =>
        jsonRecord.Count(json => ValorePresente(json, chiave));

    private static bool ValorePresente(string json, string chiave)
    {
        var nodo = (JsonNode.Parse(json) as JsonObject)?[chiave];
        return nodo is not null && nodo.ToJsonString() is not ("null" or "\"\"");
    }

    /// <summary>Il JSON senza la chiave, o null se la chiave non c'è (nessuna modifica da salvare).</summary>
    internal static string? RimuoviChiave(string json, string chiave)
    {
        if (JsonNode.Parse(json) is not JsonObject oggetto || !oggetto.ContainsKey(chiave)) return null;
        oggetto.Remove(chiave);
        return oggetto.ToJsonString();
    }
}
