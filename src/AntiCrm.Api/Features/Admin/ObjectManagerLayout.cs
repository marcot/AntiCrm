using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Query;
using AntiCrm.Api.Features.Sicurezza;
using AntiCrm.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Admin;

/// <summary>Una sezione del layout: titolo, una o due colonne, campi nell'ordine di visualizzazione.</summary>
public sealed record SezioneLayoutDto(string Id, string Titolo, int Colonne, List<string> Campi);

public sealed record RelazioneLayoutDto(string Chiave, string Presentazione);

public sealed record LayoutRequest(List<SezioneLayoutDto> Sezioni, List<RelazioneLayoutDto>? Relazioni = null);

public sealed record LayoutDto(List<SezioneLayoutDto> Sezioni, List<RelazioneLayoutDto> Relazioni);

/// <summary>
/// Layout per chi legge: le sezioni senza i campi nascosti per il suo ruolo, e l'elenco di quei campi, così il form
/// li toglie anche quando non c'è un layout salvato.
/// </summary>
public sealed record LayoutUtenteDto(List<SezioneLayoutDto> Sezioni, List<string> Nascosti, List<RelazioneLayoutDto> Relazioni);

/// <summary>
/// Layout di pagina (Object Manager, fase 7, punto 4). Un layout per oggetto, non per ruolo. L'Admin lo scrive; la scheda
/// di chi legge lo riceve filtrato dai permessi di campo: i campi nascosti per il suo ruolo non compaiono.
/// </summary>
public static class ObjectManagerLayout
{
    public const int MaxSezioni = 20;

    /// <summary>Admin: il layout salvato (vuoto = default). Scrittura con validazione; una lista vuota torna al default.</summary>
    public static void Map(RouteGroupBuilder g)
    {
        g.MapGet("/oggetti/{name}/layout", async (string name, AppDbContext db, CancellationToken ct) =>
        {
            var risolto = await ObjectManagerEndpoints.RisolviAsync(name, db, ct);
            if (risolto is null) return Errore.NotFound("Oggetto non trovato");
            var (scope, _) = Ambito(risolto.Value);
            var riga = await db.LayoutOggetti.AsNoTracking().FirstOrDefaultAsync(x => x.Oggetto == scope, ct);
            var relazioni = await RelazioniAmmesseAsync(db, risolto.Value, ct);
            var layout = Leggi(riga);
            return Results.Ok(new LayoutDto(layout.Sezioni, NormalizzaRelazioni(layout.Relazioni, relazioni)));
        });

        g.MapPut("/oggetti/{name}/layout", async (string name, LayoutRequest r, AppDbContext db, CancellationToken ct) =>
        {
            var risolto = await ObjectManagerEndpoints.RisolviAsync(name, db, ct);
            if (risolto is null) return Errore.NotFound("Oggetto non trovato");
            var (scope, _) = Ambito(risolto.Value);
            var ammesse = await CampiAmmessiAsync(db, risolto.Value, ct);
            if (Valida(r.Sezioni, ammesse) is { } errore) return Errore.Bad(errore);
            var relazioniAmmesse = await RelazioniAmmesseAsync(db, risolto.Value, ct);
            var layoutEsistente = await db.LayoutOggetti.AsNoTracking().FirstOrDefaultAsync(x => x.Oggetto == scope, ct);
            var relazioniSalvate = r.Relazioni ?? Leggi(layoutEsistente).Relazioni;
            if (ValidaRelazioni(relazioniSalvate, relazioniAmmesse) is { } erroreRelazioni)
                return Errore.Bad(erroreRelazioni);

            var riga = await db.LayoutOggetti.FirstOrDefaultAsync(x => x.Oggetto == scope, ct);
            if (r.Sezioni.Count == 0 && relazioniSalvate.Count == 0)
            {
                if (riga is not null) db.LayoutOggetti.Remove(riga);
            }
            else if (riga is null)
                db.LayoutOggetti.Add(new LayoutOggetto { Oggetto = scope, Sezioni = JsonSerializer.Serialize(new LayoutPersistito(r.Sezioni, relazioniSalvate)) });
            else riga.Sezioni = JsonSerializer.Serialize(new LayoutPersistito(r.Sezioni, relazioniSalvate));
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });
    }

    /// <summary>Chi legge una scheda: il layout dell'oggetto, senza i campi che il suo ruolo non può leggere.</summary>
    public static void MapUtente(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/layout/{name}", async (string name, AppDbContext db, IVisibilitaContext vis, CancellationToken ct) =>
        {
            var risolto = await ObjectManagerEndpoints.RisolviAsync(name, db, ct);
            if (risolto is null) return Errore.NotFound("Oggetto non trovato");
            var (scope, custom) = Ambito(risolto.Value);
            var riga = await db.LayoutOggetti.AsNoTracking().FirstOrDefaultAsync(x => x.Oggetto == scope, ct);
            var livelli = await LivelliCampi.PerUtenteAsync(db, vis, ct);
            bool Leggibile(string chiave) => livelli.Leggibile(scope, custom ? LivelliCampi.ChiaveCampoOggetto(chiave) : chiave);
            var relazioniAmmesse = await RelazioniAmmesseAsync(db, risolto.Value, ct);
            var layout = Leggi(riga);
            var visibili = layout.Sezioni
                .Select(s => s with { Campi = s.Campi.Where(Leggibile).ToList() })
                .Where(s => s.Campi.Count > 0)
                .ToList();
            var nascosti = (await CampiAmmessiAsync(db, risolto.Value, ct)).Where(k => !Leggibile(k)).OrderBy(k => k, StringComparer.Ordinal).ToList();
            return Results.Ok(new LayoutUtenteDto(visibili, nascosti, NormalizzaRelazioni(layout.Relazioni, relazioniAmmesse)));
        }).RequireAuthorization();
    }

    /// <summary>Errore di validazione del layout, o null. Un campo sta in una sola sezione; le colonne sono una o due.</summary>
    internal static string? Valida(List<SezioneLayoutDto> sezioni, IReadOnlySet<string> ammesse)
    {
        if (sezioni.Count > MaxSezioni) return $"Al massimo {MaxSezioni} sezioni";
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var campi = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in sezioni)
        {
            if (string.IsNullOrWhiteSpace(s.Id) || !ids.Add(s.Id)) return "Una sezione ha un identificativo mancante o ripetuto";
            if (string.IsNullOrWhiteSpace(s.Titolo) || s.Titolo.Trim().Length > 80) return "Ogni sezione ha un titolo di al massimo 80 caratteri";
            if (s.Colonne is not (1 or 2)) return $"La sezione «{s.Titolo}» può avere una o due colonne";
            foreach (var c in s.Campi)
            {
                if (!ammesse.Contains(c)) return $"Il campo «{c}» non fa parte di questo oggetto";
                if (!campi.Add(c)) return $"Il campo «{c}» è in più di una sezione";
            }
        }
        return null;
    }

    internal static string? ValidaRelazioni(IReadOnlyList<RelazioneLayoutDto> relazioni, IReadOnlySet<string> ammesse)
    {
        var chiavi = new HashSet<string>(StringComparer.Ordinal);
        foreach (var relazione in relazioni)
        {
            if (string.IsNullOrWhiteSpace(relazione.Chiave) || !ammesse.Contains(relazione.Chiave))
                return $"La relazione «{relazione.Chiave}» non fa parte di questo oggetto";
            if (!chiavi.Add(relazione.Chiave)) return $"La relazione «{relazione.Chiave}» è ripetuta";
            if (relazione.Presentazione is not ("tab" or "scheda"))
                return $"La presentazione della relazione «{relazione.Chiave}» non è valida";
        }
        return null;
    }

    private static (string Scope, bool Custom) Ambito((EntitaTipo? Entita, OggettoCustom? Oggetto) risolto) =>
        risolto.Entita is { } entita
            ? (entita == EntitaTipo.Azienda ? LivelliCampi.Azienda : LivelliCampi.Contatto, false)
            : (LivelliCampi.ScopeOggetto(risolto.Oggetto!.Id), true);

    /// <summary>Chiavi che il layout può usare: quelle del form (catalogo per Azienda e Contatto, Developer Name per gli oggetti custom).</summary>
    private static async Task<IReadOnlySet<string>> CampiAmmessiAsync(AppDbContext db,
        (EntitaTipo? Entita, OggettoCustom? Oggetto) risolto, CancellationToken ct)
    {
        if (risolto.Entita is { } entita)
        {
            var cat = await CatalogoBuilder.BuildAsync(db, entita, ct);
            return cat.Colonne.Select(c => c.Key)
                .Where(k => !k.StartsWith("azienda.", StringComparison.Ordinal) || entita == EntitaTipo.Azienda)
                .ToHashSet(StringComparer.Ordinal);
        }
        var chiavi = await db.CampiOggetto.Where(x => x.OggettoCustomId == risolto.Oggetto!.Id && x.Attivo).Select(x => x.Chiave).ToListAsync(ct);
        return chiavi.ToHashSet(StringComparer.Ordinal);
    }

    private static async Task<IReadOnlySet<string>> RelazioniAmmesseAsync(AppDbContext db,
        (EntitaTipo? Entita, OggettoCustom? Oggetto) risolto, CancellationToken ct)
    {
        var tipo = risolto.Entita switch
        {
            EntitaTipo.Azienda => "azienda",
            EntitaTipo.Contatto => "contatto",
            _ => "oggetto",
        };
        var oggettoId = risolto.Oggetto?.Id;
        var chiavi = await db.DefinizioniRelazione.AsNoTracking()
            .Where(x => x.Attiva && x.DestinazioneTipo == tipo && x.DestinazioneOggettoId == oggettoId)
            .Select(x => new { x.SorgenteTipo, x.SorgenteOggettoId })
            .ToListAsync(ct);
        return chiavi
            .Select(x => ChiaveRelazione(x.SorgenteTipo, x.SorgenteOggettoId))
            .ToHashSet(StringComparer.Ordinal);
    }

    private static string ChiaveRelazione(string sorgenteTipo, int? sorgenteOggettoId) =>
        $"relazione-{sorgenteTipo}:{sorgenteOggettoId?.ToString() ?? string.Empty}";

    private static List<RelazioneLayoutDto> NormalizzaRelazioni(IEnumerable<RelazioneLayoutDto> salvate,
        IReadOnlySet<string> ammesse)
    {
        var perChiave = salvate
            .Where(x => ammesse.Contains(x.Chiave))
            .GroupBy(x => x.Chiave, StringComparer.Ordinal)
            .ToDictionary(x => x.Key, x => x.Last().Presentazione, StringComparer.Ordinal);
        return ammesse.OrderBy(x => x, StringComparer.Ordinal)
            .Select(x => new RelazioneLayoutDto(x, perChiave.GetValueOrDefault(x, "tab")))
            .ToList();
    }

    private sealed record LayoutPersistito(List<SezioneLayoutDto> Sezioni, List<RelazioneLayoutDto> Relazioni);

    private static (List<SezioneLayoutDto> Sezioni, List<RelazioneLayoutDto> Relazioni) Leggi(LayoutOggetto? riga)
    {
        if (riga is null) return ([], []);
        using var documento = JsonDocument.Parse(riga.Sezioni);
        if (documento.RootElement.ValueKind == JsonValueKind.Array)
            return (JsonSerializer.Deserialize<List<SezioneLayoutDto>>(riga.Sezioni) ?? [], []);
        var layout = JsonSerializer.Deserialize<LayoutPersistito>(riga.Sezioni);
        return (layout?.Sezioni ?? [], layout?.Relazioni ?? []);
    }
}
