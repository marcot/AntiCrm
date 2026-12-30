using AntiCrm.Api.Features.Sicurezza;
using AntiCrm.Api.Features.Admin;
using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Entita;
using AntiCrm.Api.Features.Import;
using AntiCrm.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Query;

public sealed record CampoCalcolatoRequest(EntitaTipo Entita, string Name, string Etichetta, TipoCampoCalcolato Tipo,
    string Espressione, int Ordine, bool VisibileInLista, bool Attivo, int? OggettoCustomId = null, string? Colore = null, string? ColoreSeValore = null);

public sealed record ValidaCalcolatoRequest(EntitaTipo Entita, string Name, string Etichetta, TipoCampoCalcolato Tipo,
    string Espressione, int Ordine, bool VisibileInLista, bool Attivo, int? Id, int? OggettoCustomId = null, string? Colore = null, string? ColoreSeValore = null);

/// <summary>Compilazione di una bozza (import): solo entità, tipo del risultato ed espressione.</summary>
public sealed record CompilaRequest(EntitaTipo Entita, TipoCampoCalcolato Tipo, string Espressione);

/// <summary>Esito della validazione: il messaggio e se è un conflitto (409) invece di una richiesta non valida (400).</summary>
public sealed record ErroreValidazione(string Messaggio, bool Conflitto = false);

/// <summary>
/// Campi calcolati: definizione dall'Admin, valore valutato al momento della lettura.
/// Non hanno un valore memorizzato, quindi non si scrivono, non si importano e non entrano nello storico.
/// </summary>
public static class CampiCalcolatiEndpoints
{
    public const string Gruppo = "Campi calcolati";

    public static void MapCampiCalcolati(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();

        // Valori del record per la scheda (sola lettura)
        api.MapGet("/aziende/{id:int}/campi-calcolati", (int id, QueryService qs, CancellationToken ct) => ValoriAsync(EntitaTipo.Azienda, id, qs, ct));
        api.MapGet("/contatti/{id:int}/campi-calcolati", (int id, QueryService qs, CancellationToken ct) => ValoriAsync(EntitaTipo.Contatto, id, qs, ct));
        api.MapGet("/oggetti/{tipo:int}/records/{id:int}/campi-calcolati", async (int tipo, int id, AppDbContext db, QueryService qs, CancellationToken ct) =>
        {
            if (!await db.RecordOggetto.AnyAsync(x => x.Id == id && x.OggettoCustomId == tipo, ct)) return Errore.NotFound();
            var cat = await CatalogoBuilder.BuildCustomAsync(db, tipo, qs.Visibilita, ct: ct);
            var keys = cat.Colonne.Where(x => x.Calcolata).Select(x => x.Key).ToList();
            if (keys.Count == 0) return Results.Ok(new { totale = 0, righe = Array.Empty<object>() });
            var result = await qs.EseguiCustomAsync(cat, tipo, new EntityQuery { Ids = [id], Columns = keys, PageSize = 1 }, ct);
            var row = result.Rows.First();
            return Results.Ok(new { totale = keys.Count, righe = keys.Select(k => new { chiave = k, etichetta = cat.Trova(k)!.Label,
                tipo = cat.Trova(k)!.Tipo.ToString(), evidenza = cat.Trova(k)!.EvidenzaPer(row.GetValueOrDefault(k)), valore = row.GetValueOrDefault(k) }) });
        });
        api.MapGet("/campi-calcolati/funzioni", () => Results.Ok(new
        {
            funzioni = Espressione.Funzioni.Select(f => new { f.Nome, f.Firma, f.Descrizione }),
            nonSupportate = Espressione.FunzioniEscluse,
            esempi = Esempi,
        }));

        // Compila una bozza senza controlli di chiave (il campo nasce solo con l'import):
        // alimenta «Verifica» nell'import, dove l'etichetta e la chiave non sono ancora definitive.
        api.MapPost("/campi-calcolati/compila", async (CompilaRequest r, AppDbContext db, IVisibilitaContext vis, QueryService qs, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(r.Espressione)) return Errore.Bad("L'espressione è obbligatoria");
            var chiave = $"bozza_compila_{Guid.NewGuid():N}";
            var catalogo = await CatalogoConCandidatiAsync(db, vis, r.Entita, null,
                [(null, chiave, r.Tipo, r.Espressione, "Bozza")], ct);
            if (catalogo.ErroriCalcolati.FirstOrDefault(e => string.Equals(e.Chiave, chiave, StringComparison.OrdinalIgnoreCase)) is { } errore)
                return Errore.Bad(errore.Messaggio);
            return Results.Ok(new { anteprima = await AnteprimaAsync(db, qs, r.Entita, null, catalogo, chiave, ct) });
        });

        var admin = app.MapGroup("/api/admin").RequireAuthorization(p => p.RequireRole(Ruoli.Admin));

        admin.MapGet("/campi-calcolati", async (AppDbContext db, QueryService qs, CancellationToken ct) =>
        {
            var definizioni = await db.CampiCalcolati.OrderBy(c => c.Entita).ThenBy(c => c.Ordine).ThenBy(c => c.Id).ToListAsync(ct);
            var errori = new Dictionary<(int?, EntitaTipo, string), string>();
            foreach (var entita in new[] { EntitaTipo.Azienda, EntitaTipo.Contatto })
                foreach (var e in (await qs.CatalogoSistemaAsync(entita, ct)).ErroriCalcolati)
                    errori[(null, entita, e.Chiave)] = e.Messaggio;
            foreach (var objectId in definizioni.Where(c => c.OggettoCustomId is not null).Select(c => c.OggettoCustomId!.Value).Distinct())
                foreach (var e in (await CatalogoBuilder.BuildCustomSenzaRestrizioniAsync(db, objectId, qs.Visibilita, ct: ct)).ErroriCalcolati)
                    errori[(objectId, EntitaTipo.Azienda, e.Chiave)] = e.Messaggio;
            return Results.Ok(definizioni.Select(c => Dto(c, errori.GetValueOrDefault((c.OggettoCustomId, c.OggettoCustomId is null ? c.Entita : EntitaTipo.Azienda, c.Chiave)))));
        });

        admin.MapPost("/campi-calcolati", async (CampoCalcolatoRequest r, AppDbContext db, QueryService qs, CancellationToken ct) =>
        {
            if (await ValidaAsync(r, null, db, qs, ct) is { } errore) return ErroreDa(errore);
            var c = new CampoCalcolato { Entita = r.Entita, OggettoCustomId = r.OggettoCustomId, Chiave = Norm(r.Name) };
            Applica(c, r);
            db.CampiCalcolati.Add(c);
            await db.SaveChangesAsync(ct);
            return Results.Ok(Dto(c, null));
        });

        admin.MapPut("/campi-calcolati/{id:int}", async (int id, CampoCalcolatoRequest r, bool? conferma, AppDbContext db, QueryService qs, CancellationToken ct) =>
        {
            var c = await db.CampiCalcolati.FindAsync([id], ct);
            if (c is null) return Errore.NotFound();
            if (c.Attivo && !r.Attivo && Dipendenze.Blocco(await Dipendenze.DiCampoAsync(db,
                    Dipendenze.Proprietario.Di(c.Entita, c.OggettoCustomId), c.Chiave, c.Id, ct), conferma == true) is { } usato)
                return usato;
            if (await ValidaAsync(r with { Entita = c.Entita, OggettoCustomId = c.OggettoCustomId }, id, db, qs, ct) is { } errore) return ErroreDa(errore);
            Applica(c, r);
            await db.SaveChangesAsync(ct);
            return Results.Ok(Dto(c, null));
        });

        admin.MapDelete("/campi-calcolati/{id:int}", async (int id, bool? conferma, HttpContext ctx, AppDbContext db, CancellationToken ct) =>
        {
            var c = await db.CampiCalcolati.FindAsync([id], ct);
            if (c is null) return Errore.NotFound();
            // Nessun valore da proteggere, ma chi lo usa resterebbe con un errore: si avvisa e si chiede conferma.
            if (Dipendenze.Blocco(await Dipendenze.DiCampoAsync(db,
                    Dipendenze.Proprietario.Di(c.Entita, c.OggettoCustomId), c.Chiave, c.Id, ct), conferma == true) is { } usato)
                return usato;
            await ObjectManagerCestino.MettiInCestinoAsync(db, c, ctx.User.Id(), ct);
            return Results.NoContent();
        });

        // Compila l'espressione senza salvarla e mostra il valore su un record: alimenta l'editor.
        admin.MapPost("/campi-calcolati/valida", async (ValidaCalcolatoRequest r, AppDbContext db, IVisibilitaContext vis, QueryService qs, CancellationToken ct) =>
        {
            var chiave = Norm(r.Name);
            var richiesta = new CampoCalcolatoRequest(r.Entita, r.Name, r.Etichetta, r.Tipo, r.Espressione, r.Ordine, r.VisibileInLista, r.Attivo, r.OggettoCustomId, r.Colore, r.ColoreSeValore);
            if (await ValidaAsync(richiesta, r.Id, db, qs, ct) is { } errore) return ErroreDa(errore);
            var catalogo = await CatalogoConCandidatiAsync(db, vis, r.Entita, r.OggettoCustomId, [(r.Id, chiave, r.Tipo, r.Espressione, r.Etichetta)], ct, senzaRestrizioni: true);
            return Results.Ok(new { anteprima = await AnteprimaAsync(db, qs, r.Entita, r.OggettoCustomId, catalogo, chiave, ct) });
        });
    }

    private static readonly object[] Esempi =
    [
        new { Titolo = "Fatturato per dipendente", Tipo = "Numero", Entita = "Azienda", Espressione = "IF(OR(ISBLANK([custom.dipendenti]); [custom.dipendenti] = 0); \"\"; [fatturato] / [custom.dipendenti])" },
        new { Titolo = "Referente completo", Tipo = "Testo", Entita = "Contatto", Espressione = "TRIM([nome] & \" \" & [cognome])" },
        new { Titolo = "Da ricontattare", Tipo = "Booleano", Entita = "Azienda", Espressione = "AND([qualifica] = \"Contattato via email\"; [linkedInAzienda] <> \"\")" },
        new { Titolo = "Sito con protocollo", Tipo = "Testo", Entita = "Azienda", Espressione = "IF(ISBLANK([sito]); \"\"; IF(LEFT([sito]; 4) = \"http\"; [sito]; \"https://\" & [sito]))" },
        new { Titolo = "Mesi dall'inserimento", Tipo = "Numero", Entita = "Azienda", Espressione = "ROUND((TODAY() - [createdAt]) / 30; 0)" },
    ];

    private static string Norm(string chiave) => (chiave ?? "").Trim().ToLowerInvariant();

    private static void Applica(CampoCalcolato c, CampoCalcolatoRequest r)
    {
        c.Etichetta = r.Etichetta.Trim();
        c.Tipo = r.Tipo;
        c.Espressione = r.Espressione.Trim();
        c.Ordine = r.Ordine;
        c.VisibileInLista = r.VisibileInLista;
        c.Attivo = r.Attivo;
        c.Colore = ColoriEvidenza.Normalizza(r.Colore);
        c.ColoreSeValore = c.Colore is null || string.IsNullOrWhiteSpace(r.ColoreSeValore) ? null : r.ColoreSeValore.Trim();
    }

    private static object Dto(CampoCalcolato c, string? errore) => new
    {
        c.Id,
        Entita = c.Entita.ToString(),
        c.OggettoCustomId,
        Name = c.Chiave,
        c.Etichetta,
        Tipo = c.Tipo.ToString(),
        c.Espressione,
        c.Colore,
        c.ColoreSeValore,
        c.Ordine,
        c.VisibileInLista,
        c.Attivo,
        errore,
        Riferimenti = Espressione.Riferimenti(c.Espressione),
    };

    private static IResult ErroreDa(ErroreValidazione e) => e.Conflitto ? Errore.Conflict(e.Messaggio) : Errore.Bad(e.Messaggio);

    /// <summary>Valida una proposta dell'assistente con le stesse regole dell'editor Admin, senza salvarla.</summary>
    public static Task<ErroreValidazione?> ValidaPerAssistenteAsync(CampoCalcolatoRequest richiesta, AppDbContext db,
        QueryService qs, CancellationToken ct) => ValidaAsync(richiesta, null, db, qs, ct);

    /// <summary>Crea un campo già confermato dall'Admin riusando validazione e normalizzazione canoniche.</summary>
    public static async Task<object> CreaPerAssistenteAsync(CampoCalcolatoRequest richiesta, AppDbContext db,
        QueryService qs, CancellationToken ct)
    {
        if (await ValidaAsync(richiesta, null, db, qs, ct) is { } errore)
            throw new QueryException(errore.Messaggio);
        var campo = new CampoCalcolato
        {
            Entita = richiesta.Entita,
            OggettoCustomId = richiesta.OggettoCustomId,
            Chiave = Norm(richiesta.Name),
        };
        Applica(campo, richiesta);
        db.CampiCalcolati.Add(campo);
        await db.SaveChangesAsync(ct);
        return Dto(campo, null);
    }

    private static async Task<ErroreValidazione?> ValidaAsync(CampoCalcolatoRequest r, int? id, AppDbContext db, QueryService qs, CancellationToken ct)
    {
        var chiave = Norm(r.Name);
        if (!CatalogoBuilder.ChiaveSicura().IsMatch(chiave)) return new ErroreValidazione("Developer Name non valido: usa lettere minuscole, cifre e _");
        if (string.IsNullOrWhiteSpace(r.Etichetta)) return new ErroreValidazione("L'etichetta è obbligatoria");
        if (string.IsNullOrWhiteSpace(r.Espressione)) return new ErroreValidazione("L'espressione è obbligatoria");
        if (!ColoriEvidenza.Valido(r.Colore)) return new ErroreValidazione("Colore di evidenza non valido");
        if (Espressione.Riferimenti(r.Espressione).Any(x => string.Equals(x, chiave, StringComparison.OrdinalIgnoreCase)))
            return new ErroreValidazione("Un campo calcolato non può riferirsi a se stesso");
        // La chiave vive nello stesso spazio dei campi custom: due colonne con la stessa chiave romperebbero il catalogo.
        if (r.OggettoCustomId is { } objectId && !await db.OggettiCustom.AnyAsync(x => x.Id == objectId && x.Attivo, ct))
            return new ErroreValidazione("Oggetto custom inesistente o inattivo");
        if (r.OggettoCustomId is { } oggettoId
            ? await db.CampiOggetto.AnyAsync(x => x.OggettoCustomId == oggettoId && x.Chiave == chiave, ct)
            : await db.CampiCustom.AnyAsync(x => x.Entita == r.Entita && x.Chiave == chiave, ct))
            return new ErroreValidazione($"Esiste già un campo «custom.{chiave}» su questa entità", true);
        if (await db.CampiCalcolati.AnyAsync(x => x.OggettoCustomId == r.OggettoCustomId &&
            (r.OggettoCustomId != null || x.Entita == r.Entita) && x.Chiave == chiave && x.Id != (id ?? 0), ct))
            return new ErroreValidazione($"Esiste già un campo calcolato «{chiave}» su questa entità", true);
        var catalogo = await CatalogoConCandidatiAsync(db, qs.Visibilita, r.Entita, r.OggettoCustomId, [(id, chiave, r.Tipo, r.Espressione, r.Etichetta)], ct, senzaRestrizioni: true);
        if (catalogo.ErroriCalcolati.FirstOrDefault(e => string.Equals(e.Chiave, chiave, StringComparison.OrdinalIgnoreCase)) is { } errore)
            return new ErroreValidazione(errore.Messaggio);
        return null;
    }

    /// <summary>
    /// Crea o aggiorna i campi calcolati definiti nel mapping dell'import (colonne con formula).
    /// Restituisce il motivo dell'errore, oppure null: il chiamante salva nella propria transazione.
    /// </summary>
    public static async Task<string?> CreaDaImportAsync(AppDbContext db, QueryService qs, IReadOnlyList<CampoDaCreare> richiesti, CancellationToken ct)
    {
        if (await ValidaDaImportAsync(db, qs, richiesti, ct) is { } errore) return errore;
        foreach (var r in richiesti)
        {
            var chiave = Norm(r.Chiave);
            var c = await db.CampiCalcolati.FirstOrDefaultAsync(x => x.OggettoCustomId == null && x.Entita == r.Entita && x.Chiave == chiave, ct);
            if (c is null)
            {
                c = new CampoCalcolato { Entita = r.Entita, Chiave = chiave };
                db.CampiCalcolati.Add(c);
            }
            c.Etichetta = r.Etichetta.Trim();
            c.Tipo = r.Tipo;
            c.Espressione = r.Espressione.Trim();
            c.Attivo = true;
            if (r.VisibileInLista) c.VisibileInLista = true;
        }
        return null;
    }

    /// <summary>Solo i controlli dei campi calcolati del mapping, senza scrivere: li usa il dry-run dell'import.</summary>
    public static async Task<string?> ValidaDaImportAsync(AppDbContext db, QueryService qs, IReadOnlyList<CampoDaCreare> richiesti, CancellationToken ct)
    {
        if (richiesti.Count == 0) return null;
        foreach (var r in richiesti)
        {
            if (!CatalogoBuilder.ChiaveSicura().IsMatch(Norm(r.Chiave)))
                return $"Developer Name non valido per «{r.Etichetta}»: usa lettere minuscole, cifre e _";
            if (string.IsNullOrWhiteSpace(r.Etichetta)) return "Ogni colonna con formula diventata campo calcolato deve avere un'etichetta";
            // La bozza nasce senza espressione quando la traduzione della formula fallisce: senza questo controllo
            // l'analisi restituirebbe il messaggio generico dell'analizzatore («Espressione vuota»), che non aiuta.
            if (string.IsNullOrWhiteSpace(r.Espressione))
                return $"Espressione mancante per «{r.Etichetta}»: completa la formula del campo calcolato nel mapping o rimuovilo";
        }
        var doppioni = richiesti.GroupBy(x => (x.Entita, Norm(x.Chiave))).FirstOrDefault(g => g.Count() > 1);
        if (doppioni is not null)
            return $"Due colonne con formula puntano allo stesso campo calcolato «{doppioni.Key.Item2}»";
        foreach (var r in richiesti)
            if (await db.CampiCustom.AnyAsync(x => x.Entita == r.Entita && x.Chiave == Norm(r.Chiave), ct))
                return $"Esiste già un campo «custom.{Norm(r.Chiave)}» su questa entità";
        foreach (var entita in richiesti.Select(x => x.Entita).Distinct())
        {
            var candidati = richiesti.Where(x => x.Entita == entita)
                .Select(x => ((int?)null, Norm(x.Chiave), x.Tipo, x.Espressione, x.Etichetta)).ToList();
            var catalogo = await CatalogoConCandidatiAsync(db, qs.Visibilita, entita, null, candidati, ct, senzaRestrizioni: true);
            foreach (var c in candidati)
                if (catalogo.ErroriCalcolati.FirstOrDefault(e => string.Equals(e.Chiave, c.Item2, StringComparison.OrdinalIgnoreCase)) is { } errore)
                    return errore.Messaggio;
        }
        return null;
    }

    /// <summary>
    /// Catalogo dell'entità con le definizioni in corso di modifica al posto di quelle salvate.
    /// Chi scrive la formula (anche un utente) la compila sul catalogo del suo ruolo: un campo nascosto non compila
    /// e la sua anteprima non esce. Solo le rotte di configurazione dell'Admin passano <paramref name="senzaRestrizioni"/>.
    /// </summary>
    private static async Task<Catalogo> CatalogoConCandidatiAsync(AppDbContext db, IVisibilitaContext vis, EntitaTipo entita, int? oggettoId,
        IReadOnlyList<(int? Id, string Chiave, TipoCampoCalcolato Tipo, string Espressione, string Etichetta)> candidati, CancellationToken ct, bool senzaRestrizioni = false)
    {
        var definizioni = await db.CampiCalcolati.Where(c => c.Attivo && c.OggettoCustomId == oggettoId &&
            (oggettoId != null || c.Entita == entita)).ToListAsync(ct);
        foreach (var c in candidati)
        {
            definizioni.RemoveAll(x => (c.Id is { } id && x.Id == id) || string.Equals(x.Chiave, c.Chiave, StringComparison.OrdinalIgnoreCase));
            definizioni.Add(new CampoCalcolato { Entita = entita, OggettoCustomId = oggettoId, Chiave = c.Chiave, Etichetta = "(bozza)", Tipo = c.Tipo, Espressione = c.Espressione, Attivo = true });
        }
        var livelli = senzaRestrizioni ? LivelliCampi.Liberi : await LivelliCampi.PerUtenteAsync(db, vis, ct);
        return oggettoId is { } id ? await CatalogoBuilder.BuildCustomCoreAsync(db, id, vis, livelli, definizioni, ct)
            : await CatalogoBuilder.BuildAsync(db, entita, livelli, definizioni, ct);
    }

    /// <summary>Valore dell'espressione sul record più recente: serve a mostrare subito se la formula ha senso.</summary>
    private static async Task<object?> AnteprimaAsync(AppDbContext db, QueryService qs, EntitaTipo entita, int? oggettoId, Catalogo catalogo, string chiave, CancellationToken ct)
    {
        var id = oggettoId is { } objectId
            ? await db.RecordOggetto.Where(x => x.OggettoCustomId == objectId).OrderByDescending(x => x.UpdatedAt).Select(x => (int?)x.Id).FirstOrDefaultAsync(ct)
            : entita == EntitaTipo.Azienda
                ? await db.Aziende.OrderByDescending(x => x.UpdatedAt).Select(x => (int?)x.Id).FirstOrDefaultAsync(ct)
                : await db.Contatti.OrderByDescending(x => x.UpdatedAt).Select(x => (int?)x.Id).FirstOrDefaultAsync(ct);
        if (id is null) return null;
        var query = new EntityQuery { Ids = [id.Value], Columns = [$"custom.{chiave}"], PageSize = 1 };
        var esito = oggettoId is { } oid ? await qs.EseguiCustomAsync(catalogo, oid, query, ct) : await qs.EseguiAsync(catalogo, entita, query, ct);
        var riga = esito.Rows.FirstOrDefault();
        if (riga is null) return null;
        var valore = riga.GetValueOrDefault($"custom.{chiave}");
        var etichetta = oggettoId is not null
            ? await db.RecordOggetto.Where(x => x.Id == id).Select(x => x.Titolo).FirstAsync(ct)
            : entita == EntitaTipo.Azienda
                ? await db.Aziende.Where(x => x.Id == id).Select(x => x.RagioneSociale).FirstAsync(ct)
                : await db.Contatti.Where(x => x.Id == id).Select(x => x.Nome + " " + (x.Cognome ?? "")).FirstAsync(ct);
        return new { record = etichetta, valore, tipo = catalogo.Trova($"custom.{chiave}")?.Tipo.ToString() };
    }

    /// <summary>Valori dei campi calcolati di un record: la scheda li mostra in sola lettura.</summary>
    private static async Task<IResult> ValoriAsync(EntitaTipo entita, int id, QueryService qs, CancellationToken ct)
    {
        var catalogo = await qs.CatalogoAsync(entita, ct);
        var chiavi = catalogo.Colonne.Where(c => c.Calcolata && !CatalogoBuilder.ChiaviEmailEscluse.Contains(c.Key)).Select(c => c.Key).ToList();
        if (chiavi.Count == 0) return Results.Ok(new { totale = 0, righe = Array.Empty<object>() });
        var esito = await qs.EseguiAsync(entita, new EntityQuery { Ids = [id], Columns = chiavi, PageSize = 1 }, ct);
        if (esito.Rows.FirstOrDefault() is not { } riga) return Errore.NotFound();
        return Results.Ok(new
        {
            totale = chiavi.Count,
            righe = chiavi.Select(k => new
            {
                chiave = k,
                etichetta = catalogo.Trova(k)!.Label,
                tipo = catalogo.Trova(k)!.Tipo.ToString(),
                evidenza = catalogo.Trova(k)!.EvidenzaPer(riga.GetValueOrDefault(k)),
                valore = riga.GetValueOrDefault(k),
            }),
        });
    }
}
