using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Sicurezza;
using AntiCrm.Api.Features.Entita;
using AntiCrm.Api.Features.Query;
using AntiCrm.Api.Infrastructure;
using System.Text.Json;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Admin;

/// <summary>Una voce del cestino: un oggetto, un campo, un campo calcolato, una regola, una Action, una vista o una relazione eliminati.</summary>
public sealed record VoceCestino(string Tipo, int Id, string Name, string Etichetta, DateTime EliminatoIl, string? EliminatoDa,
    DateTime ScadeIl, string Contesto, int Record);

/// <summary>
/// Cestino di oggetti e campi custom. L'eliminazione è soft: si imposta EliminatoIl, e tutto ciò
/// che appartiene all'oggetto viene messo nel cestino con lo stesso istante. Il ripristino riporta indietro gli
/// elementi con quell'istante. Dopo 15 giorni il purge cancella definitivamente i dati (record, valori, definizioni).
/// </summary>
public static class ObjectManagerCestino
{
    public const int GiorniConservazione = 15;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static DateTime ScadenzaDi(DateTime eliminatoIl) => eliminatoIl.AddDays(GiorniConservazione);

    /// <summary>Corpo opzionale del ripristino: un nuovo nome quando quello vecchio è stato riusato.</summary>
    public sealed record RipristinoRichiesta(string? NuovoNome);

    /// <summary>409 «nome in uso»: il front-end riconosce il codice e chiede un nuovo nome.</summary>
    private static IResult NomeInUso(string message) =>
        Results.Json(new { message, codice = "nomeInUso" }, statusCode: StatusCodes.Status409Conflict);

    /// <summary>Nome da usare al ripristino: quello dell'elemento, oppure il nuovo se indicato (già normalizzato e valido).</summary>
    private static (string? Nome, IResult? Errore) NomeRipristino(string attuale, RipristinoRichiesta? r)
    {
        if (string.IsNullOrWhiteSpace(r?.NuovoNome)) return (attuale, null);
        var nome = r.NuovoNome.Trim().ToLowerInvariant();
        return CatalogoBuilder.ChiaveSicura().IsMatch(nome)
            ? (nome, null)
            : (null, Errore.Bad("Il Developer Name ammette solo a-z, 0-9 e _ (massimo 64 caratteri)"));
    }

    public static void Map(RouteGroupBuilder g)
    {
        g.MapGet("/cestino", async (AppDbContext db, CancellationToken ct) => Results.Ok(await ElencaAsync(db, ct)));

        g.MapPost("/cestino/oggetti/{id:int}/ripristina", async (int id, RipristinoRichiesta? r, AppDbContext db, CancellationToken ct) =>
        {
            var o = await db.OggettiCustom.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == id && x.EliminatoIl != null, ct);
            if (o is null) return Errore.NotFound("Oggetto non presente nel cestino");
            var (nome, errore) = NomeRipristino(o.Codice, r);
            if (errore is not null) return errore;
            if (nome is "azienda" or "contatto" || Seeder.NomiSistema.Contains(nome))
                return Errore.Bad($"Il Developer Name «{nome}» è riservato all'oggetto standard");
            if (await db.OggettiCustom.AnyAsync(x => x.Codice == nome, ct))
                return NomeInUso($"Esiste già un oggetto con il Developer Name «{nome}»: scegline un altro");
            var stamp = o.EliminatoIl!.Value;
            var definizioni = await db.DefinizioniRelazione.IgnoreQueryFilters()
                .Where(x => x.EliminatoIl == stamp && (x.SorgenteOggettoId == o.Id || x.DestinazioneOggettoId == o.Id)).ToListAsync(ct);
            foreach (var d in definizioni)
            {
                var conflitto = await db.DefinizioniRelazione.AnyAsync(x => x.SorgenteTipo == d.SorgenteTipo && x.SorgenteOggettoId == d.SorgenteOggettoId && x.Chiave == d.Chiave, ct);
                if (conflitto) return Errore.Conflict($"Esiste già una relazione «{d.Chiave}» su questo oggetto: non si può ripristinare questo");
            }
            o.Codice = nome!;
            await RipristinaOggettoAsync(db, o, stamp, definizioni, ct);
            return Results.NoContent();
        });

        g.MapPost("/cestino/campi-custom/{id:int}/ripristina", async (int id, RipristinoRichiesta? r, AppDbContext db, CancellationToken ct) =>
        {
            var c = await db.CampiCustom.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == id && x.EliminatoIl != null, ct);
            if (c is null) return Errore.NotFound("Campo non presente nel cestino");
            var (chiave, errore) = NomeRipristino(c.Chiave, r);
            if (errore is not null) return errore;
            if (await db.CampiCustom.AnyAsync(x => x.Entita == c.Entita && x.Chiave == chiave, ct)
                || await db.CampiCalcolati.AnyAsync(x => x.Entita == c.Entita && x.OggettoCustomId == null && x.Chiave == chiave, ct))
                return NomeInUso($"Esiste già un campo «{chiave}» su questo tipo di record: scegli un altro Developer Name");
            await RipristinaValoriAsync(db, c.Entita, false, null, chiave!, c.ValoriCestino, ct);
            c.Chiave = chiave!; c.ValoriCestino = null; c.EliminatoIl = null; c.EliminatoDa = null;
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        g.MapPost("/cestino/campi-oggetto/{id:int}/ripristina", async (int id, RipristinoRichiesta? r, AppDbContext db, CancellationToken ct) =>
        {
            var c = await db.CampiOggetto.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == id && x.EliminatoIl != null, ct);
            if (c is null) return Errore.NotFound("Campo non presente nel cestino");
            if (!await db.OggettiCustom.AnyAsync(x => x.Id == c.OggettoCustomId, ct))
                return Errore.Conflict("L'oggetto del campo è nel cestino: ripristina prima l'oggetto");
            var (chiave, errore) = NomeRipristino(c.Chiave, r);
            if (errore is not null) return errore;
            if (chiave is "name" or "nome") return Errore.Bad("Name è un campo di sistema: scegli un altro Developer Name");
            if (await db.CampiOggetto.AnyAsync(x => x.OggettoCustomId == c.OggettoCustomId && x.Chiave == chiave, ct)
                || await db.CampiCalcolati.AnyAsync(x => x.OggettoCustomId == c.OggettoCustomId && x.Chiave == chiave, ct))
                return NomeInUso($"Esiste già un campo «{chiave}» su questo oggetto: scegli un altro Developer Name");
            await RipristinaValoriAsync(db, null, true, c.OggettoCustomId, chiave!, c.ValoriCestino, ct);
            c.Chiave = chiave!; c.ValoriCestino = null; c.EliminatoIl = null; c.EliminatoDa = null;
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        g.MapPost("/cestino/campi-calcolati/{id:int}/ripristina", async (int id, RipristinoRichiesta? r, AppDbContext db, CancellationToken ct) =>
        {
            var c = await db.CampiCalcolati.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == id && x.EliminatoIl != null, ct);
            if (c is null) return Errore.NotFound("Campo calcolato non presente nel cestino");
            if (c.OggettoCustomId is { } oid && !await db.OggettiCustom.AnyAsync(x => x.Id == oid, ct))
                return Errore.Conflict("L'oggetto del campo è nel cestino: ripristina prima l'oggetto");
            var (chiave, errore) = NomeRipristino(c.Chiave, r);
            if (errore is not null) return errore;
            var uso = c.OggettoCustomId is { } oggetto
                ? await db.CampiOggetto.AnyAsync(x => x.OggettoCustomId == oggetto && x.Chiave == chiave, ct)
                    || await db.CampiCalcolati.AnyAsync(x => x.OggettoCustomId == oggetto && x.Chiave == chiave, ct)
                : await db.CampiCustom.AnyAsync(x => x.Entita == c.Entita && x.Chiave == chiave, ct)
                    || await db.CampiCalcolati.AnyAsync(x => x.OggettoCustomId == null && x.Entita == c.Entita && x.Chiave == chiave, ct);
            if (uso) return NomeInUso($"Esiste già un campo «{chiave}» su questa entità: scegli un altro Developer Name");
            c.Chiave = chiave!; Ripristina(c);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        g.MapPost("/cestino/regole/{id:int}/ripristina", async (int id, RipristinoRichiesta? r, AppDbContext db, CancellationToken ct) =>
        {
            var x = await db.RegoleValidazione.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == id && x.EliminatoIl != null, ct);
            if (x is null) return Errore.NotFound("Regola non presente nel cestino");
            if (x.OggettoCustomId is { } oid && !await db.OggettiCustom.AnyAsync(o => o.Id == oid, ct))
                return Errore.Conflict("L'oggetto della regola è nel cestino: ripristina prima l'oggetto");
            // Il nome di una regola è un testo libero: il nuovo nome si accetta così com'è.
            var nome = string.IsNullOrWhiteSpace(r?.NuovoNome) ? x.Nome : r.NuovoNome.Trim();
            if (nome.Length > 120) return Errore.Bad("Il nome della regola può avere al massimo 120 caratteri");
            if (await db.RegoleValidazione.AnyAsync(y => y.Entita == x.Entita && y.OggettoCustomId == x.OggettoCustomId && y.Nome == nome, ct))
                return NomeInUso($"Esiste già una regola «{nome}»: scegli un altro nome");
            x.Nome = nome; Ripristina(x);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        g.MapPost("/cestino/azioni/{id:int}/ripristina", async (int id, AppDbContext db, CancellationToken ct) =>
        {
            var x = await db.Azioni.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == id && x.EliminatoIl != null, ct);
            if (x is null) return Errore.NotFound("Action non presente nel cestino");
            if (!await OggettiAttiviAsync(db, [x.SorgenteOggettoId, x.DestinazioneOggettoId], ct))
                return Errore.Conflict("Un oggetto collegato all'Action è nel cestino: ripristina prima l'oggetto");
            Ripristina(x);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        g.MapPost("/cestino/viste-oggetto/{id:int}/ripristina", async (int id, AppDbContext db, CancellationToken ct) =>
        {
            var x = await db.VisteOggetto.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == id && x.EliminatoIl != null, ct);
            if (x is null) return Errore.NotFound("Vista non presente nel cestino");
            if (!await OggettiAttiviAsync(db, [x.OggettoCustomId], ct))
                return Errore.Conflict("L'oggetto della vista è nel cestino: ripristina prima l'oggetto");
            Ripristina(x);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        g.MapPost("/cestino/relazioni/{id:int}/ripristina", async (int id, AppDbContext db, CancellationToken ct) =>
        {
            var d = await db.DefinizioniRelazione.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == id && x.EliminatoIl != null, ct);
            if (d is null) return Errore.NotFound("Relazione non presente nel cestino");
            if (!await OggettiAttiviAsync(db, [d.SorgenteOggettoId, d.DestinazioneOggettoId], ct))
                return Errore.Conflict("Un oggetto della relazione è nel cestino: ripristina prima l'oggetto");
            if (await db.DefinizioniRelazione.AnyAsync(x => x.SorgenteTipo == d.SorgenteTipo && x.SorgenteOggettoId == d.SorgenteOggettoId && x.Chiave == d.Chiave, ct))
                return Errore.Conflict($"Esiste già una relazione «{d.Chiave}» su questo oggetto: non si può ripristinare questa");
            Ripristina(d);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });
    }

    /// <summary>True se tutti gli oggetti indicati (quelli non nulli) sono attivi, cioè fuori dal cestino.</summary>
    private static async Task<bool> OggettiAttiviAsync(AppDbContext db, IEnumerable<int?> ids, CancellationToken ct)
    {
        var richiesti = ids.Where(x => x != null).Select(x => x!.Value).Distinct().ToList();
        return richiesti.Count == 0 || await db.OggettiCustom.CountAsync(x => richiesti.Contains(x.Id), ct) == richiesti.Count;
    }

    /// <summary>Oggetti, campi, campi calcolati, regole, Action, viste e relazioni nel cestino. Quelli di un oggetto nel cestino seguono l'oggetto.</summary>
    public static async Task<List<VoceCestino>> ElencaAsync(AppDbContext db, CancellationToken ct)
    {
        var voci = new List<VoceCestino>();
        var oggetti = await db.OggettiCustom.IgnoreQueryFilters().Where(x => x.EliminatoIl != null).ToListAsync(ct);
        var record = await db.RecordOggetto.IgnoreQueryFilters().GroupBy(x => x.OggettoCustomId).Select(x => new { Id = x.Key, N = x.Count() })
            .ToDictionaryAsync(x => x.Id, x => x.N, ct);
        foreach (var o in oggetti)
            voci.Add(new("oggetto", o.Id, o.Codice, o.Plurale, o.EliminatoIl!.Value, o.EliminatoDa, ScadenzaDi(o.EliminatoIl!.Value), "Oggetto custom", record.GetValueOrDefault(o.Id)));

        foreach (var c in await db.CampiCustom.IgnoreQueryFilters().Where(x => x.EliminatoIl != null).ToListAsync(ct))
            voci.Add(new("campo-custom", c.Id, c.Chiave, c.Etichetta, c.EliminatoIl!.Value, c.EliminatoDa, ScadenzaDi(c.EliminatoIl!.Value),
                c.Entita == EntitaTipo.Azienda ? "Azienda" : "Contatto", 0));

        var attivi = await db.OggettiCustom.ToDictionaryAsync(x => x.Id, x => x.Plurale, ct);
        string Dove(int? oggettoId, EntitaTipo entita) =>
            oggettoId is { } i ? attivi.GetValueOrDefault(i, "Oggetto custom") : entita == EntitaTipo.Azienda ? "Azienda" : "Contatto";
        bool Attivo(int? oggettoId) => oggettoId is null || attivi.ContainsKey(oggettoId.Value);
        VoceCestino Voce(string tipo, int id, string name, string etichetta, ICestinabile x, string contesto) =>
            new(tipo, id, name, etichetta, x.EliminatoIl!.Value, x.EliminatoDa, ScadenzaDi(x.EliminatoIl!.Value), contesto, 0);

        foreach (var c in await db.CampiOggetto.IgnoreQueryFilters().Where(x => x.EliminatoIl != null && attivi.Keys.Contains(x.OggettoCustomId)).ToListAsync(ct))
            voci.Add(Voce("campo-oggetto", c.Id, c.Chiave, c.Etichetta, c, attivi[c.OggettoCustomId]));

        foreach (var c in await db.CampiCalcolati.IgnoreQueryFilters().Where(x => x.EliminatoIl != null).ToListAsync(ct))
            if (Attivo(c.OggettoCustomId)) voci.Add(Voce("campo-calcolato", c.Id, c.Chiave, c.Etichetta, c, Dove(c.OggettoCustomId, c.Entita)));

        foreach (var x in await db.RegoleValidazione.IgnoreQueryFilters().Where(x => x.EliminatoIl != null).ToListAsync(ct))
            if (Attivo(x.OggettoCustomId)) voci.Add(Voce("regola", x.Id, x.Nome, x.Nome, x, Dove(x.OggettoCustomId, x.Entita)));

        foreach (var x in await db.Azioni.IgnoreQueryFilters().Where(x => x.EliminatoIl != null).ToListAsync(ct))
            if (Attivo(x.SorgenteOggettoId) && Attivo(x.DestinazioneOggettoId))
                voci.Add(Voce("azione", x.Id, x.Etichetta, x.Etichetta, x, Dove(x.SorgenteOggettoId, x.SorgenteTipo == "azienda" ? EntitaTipo.Azienda : EntitaTipo.Contatto)));

        foreach (var x in await db.VisteOggetto.IgnoreQueryFilters().Where(x => x.EliminatoIl != null && attivi.Keys.Contains(x.OggettoCustomId)).ToListAsync(ct))
            voci.Add(Voce("vista-oggetto", x.Id, x.Nome, x.Nome, x, attivi[x.OggettoCustomId]));

        foreach (var x in await db.DefinizioniRelazione.IgnoreQueryFilters().Where(x => x.EliminatoIl != null).ToListAsync(ct))
            if (Attivo(x.SorgenteOggettoId) && Attivo(x.DestinazioneOggettoId))
                voci.Add(Voce("relazione", x.Id, x.Chiave, x.Etichetta, x,
                    Dove(x.SorgenteOggettoId, x.SorgenteTipo == "azienda" ? EntitaTipo.Azienda : EntitaTipo.Contatto)));

        return voci.OrderByDescending(v => v.EliminatoIl).ToList();
    }

    /// <summary>Mette l'oggetto nel cestino con tutto ciò che gli appartiene. I record e i valori restano in tabella.</summary>
    public static async Task MettiInCestinoOggettoAsync(AppDbContext db, OggettoCustom o, string utente, CancellationToken ct)
    {
        var ora = DateTime.UtcNow;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        o.EliminatoIl = ora; o.EliminatoDa = utente;
        foreach (var d in await db.DefinizioniRelazione.Where(x => x.SorgenteOggettoId == o.Id || x.DestinazioneOggettoId == o.Id).ToListAsync(ct))
            Segna(d, ora, utente);
        foreach (var x in await db.CampiOggetto.Where(x => x.OggettoCustomId == o.Id).ToListAsync(ct)) Segna(x, ora, utente);
        foreach (var x in await db.CampiCalcolati.Where(x => x.OggettoCustomId == o.Id).ToListAsync(ct)) Segna(x, ora, utente);
        foreach (var x in await db.VisteOggetto.Where(x => x.OggettoCustomId == o.Id).ToListAsync(ct)) Segna(x, ora, utente);
        foreach (var x in await db.RegoleValidazione.Where(x => x.OggettoCustomId == o.Id).ToListAsync(ct)) Segna(x, ora, utente);
        foreach (var x in await db.Azioni.Where(x => x.SorgenteOggettoId == o.Id || x.DestinazioneOggettoId == o.Id).ToListAsync(ct)) Segna(x, ora, utente);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>Mette nel cestino la definizione di un campo. I valori già scritti restano sui record.</summary>
    /// <summary>
    /// Campo di oggetto nel cestino: i suoi valori escono dai record (così non compaiono più) e si conservano sulla
    /// definizione, per il ripristino.
    /// </summary>
    public static async Task MettiInCestinoCampoOggettoAsync(AppDbContext db, CampoOggetto c, string utente, CancellationToken ct)
    {
        var valori = new Dictionary<int, JsonElement>();
        foreach (var r in await db.RecordOggetto.IgnoreQueryFilters().Where(x => x.OggettoCustomId == c.OggettoCustomId && x.CustomFields.Contains(c.Chiave)).ToListAsync(ct))
            if (SfilaValore(r, c.Chiave) is { } v) valori[r.Id] = v;
        c.ValoriCestino = valori.Count == 0 ? null : JsonSerializer.Serialize(valori, Json);
        Segna(c, DateTime.UtcNow, utente);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Campo standard nel cestino: come sopra, sui record di Azienda o Contatto.</summary>
    public static async Task MettiInCestinoCampoCustomAsync(AppDbContext db, CampoCustom c, string utente, CancellationToken ct)
    {
        var valori = new Dictionary<int, JsonElement>();
        if (c.Entita == EntitaTipo.Azienda)
        {
            foreach (var a in await db.Aziende.IgnoreQueryFilters().Where(x => x.CustomFields.Contains(c.Chiave)).ToListAsync(ct))
                if (SfilaValore(a, c.Chiave) is { } v) valori[a.Id] = v;
        }
        else
        {
            foreach (var k in await db.Contatti.IgnoreQueryFilters().Where(x => x.CustomFields.Contains(c.Chiave)).ToListAsync(ct))
                if (SfilaValore(k, c.Chiave) is { } v) valori[k.Id] = v;
        }
        c.ValoriCestino = valori.Count == 0 ? null : JsonSerializer.Serialize(valori, Json);
        Segna(c, DateTime.UtcNow, utente);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Rimette il valore del campo sui record e toglie la copia dal cestino.</summary>
    private static async Task RipristinaValoriAsync(AppDbContext db, EntitaTipo? entita, bool campoDiOggetto, int? oggettoId, string chiave, string? valoriJson, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(valoriJson)) return;
        var valori = JsonSerializer.Deserialize<Dictionary<int, JsonElement>>(valoriJson, Json) ?? [];
        if (campoDiOggetto)
        {
            foreach (var r in await db.RecordOggetto.IgnoreQueryFilters().Where(x => x.OggettoCustomId == oggettoId && valori.Keys.Contains(x.Id)).ToListAsync(ct))
                Aggiungi(r, chiave, valori[r.Id]);
        }
        else if (entita == EntitaTipo.Azienda)
        {
            foreach (var a in await db.Aziende.IgnoreQueryFilters().Where(x => valori.Keys.Contains(x.Id)).ToListAsync(ct))
                Aggiungi(a, chiave, valori[a.Id]);
        }
        else
        {
            foreach (var k in await db.Contatti.IgnoreQueryFilters().Where(x => valori.Keys.Contains(x.Id)).ToListAsync(ct))
                Aggiungi(k, chiave, valori[k.Id]);
        }
    }

    /// <summary>Toglie il valore dal JSON del record e lo restituisce, se c'era.</summary>
    private static JsonElement? SfilaValore(IHasCustomFields e, string chiave)
    {
        var dict = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(e.CustomFields, Json) ?? [];
        if (!dict.Remove(chiave, out var v)) return null;
        e.CustomFields = JsonSerializer.Serialize(dict, Json);
        return v;
    }

    private static void Aggiungi(IHasCustomFields e, string chiave, JsonElement v)
    {
        var dict = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(e.CustomFields, Json) ?? [];
        dict[chiave] = v;
        e.CustomFields = JsonSerializer.Serialize(dict, Json);
    }

    /// <summary>Mette nel cestino un singolo elemento (regola, Action, vista, campo calcolato).</summary>
    public static async Task MettiInCestinoAsync(AppDbContext db, ICestinabile x, string utente, CancellationToken ct)
    {
        Segna(x, DateTime.UtcNow, utente);
        await db.SaveChangesAsync(ct);
    }

    private static void Segna(ICestinabile x, DateTime ora, string utente)
    {
        x.EliminatoIl = ora;
        x.EliminatoDa = utente;
    }

    private static async Task RipristinaOggettoAsync(AppDbContext db, OggettoCustom o, DateTime stamp, List<DefinizioneRelazione> definizioni, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        Ripristina(o);
        foreach (var d in definizioni) Ripristina(d);
        foreach (var x in await db.CampiOggetto.IgnoreQueryFilters().Where(x => x.OggettoCustomId == o.Id && x.EliminatoIl == stamp).ToListAsync(ct)) Ripristina(x);
        foreach (var x in await db.CampiCalcolati.IgnoreQueryFilters().Where(x => x.OggettoCustomId == o.Id && x.EliminatoIl == stamp).ToListAsync(ct)) Ripristina(x);
        foreach (var x in await db.VisteOggetto.IgnoreQueryFilters().Where(x => x.OggettoCustomId == o.Id && x.EliminatoIl == stamp).ToListAsync(ct)) Ripristina(x);
        foreach (var x in await db.RegoleValidazione.IgnoreQueryFilters().Where(x => x.OggettoCustomId == o.Id && x.EliminatoIl == stamp).ToListAsync(ct)) Ripristina(x);
        foreach (var x in await db.Azioni.IgnoreQueryFilters().Where(x => (x.SorgenteOggettoId == o.Id || x.DestinazioneOggettoId == o.Id) && x.EliminatoIl == stamp).ToListAsync(ct)) Ripristina(x);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private static void Ripristina(ICestinabile x)
    {
        x.EliminatoIl = null;
        x.EliminatoDa = null;
    }
}

/// <summary>Purge: cancella definitivamente ciò che è nel cestino da più di 15 giorni.</summary>
public sealed class CestinoPurgeService(AppDbContext db)
{
    /// <summary>Restituisce quanti oggetti, campi e altri elementi (campi calcolati, regole, Action, viste, relazioni) sono stati cancellati definitivamente.</summary>
    public async Task<(int Oggetti, int Campi, int Altri)> PurgaScadutiAsync(DateTime ora, CancellationToken ct)
    {
        var soglia = ora.AddDays(-ObjectManagerCestino.GiorniConservazione);
        var oggetti = 0;
        foreach (var o in await db.OggettiCustom.IgnoreQueryFilters().Where(x => x.EliminatoIl != null && x.EliminatoIl < soglia).ToListAsync(ct))
        {
            await PurgaOggettoAsync(o, ct);
            oggetti++;
        }

        var campi = 0;
        foreach (var c in await db.CampiCustom.IgnoreQueryFilters().Where(x => x.EliminatoIl != null && x.EliminatoIl < soglia).ToListAsync(ct))
        {
            // Solo la tabella dell'entità del campo: lo stesso nome su un'altra entità è un dato diverso.
            if (c.Entita == EntitaTipo.Azienda)
            {
                foreach (var a in await db.Aziende.IgnoreQueryFilters().Where(x => x.CustomFields.Contains(c.Chiave)).ToListAsync(ct))
                    if (ObjectManagerEliminazione.RimuoviChiave(a.CustomFields, c.Chiave) is { } nuovo) a.CustomFields = nuovo;
            }
            else
            {
                foreach (var k in await db.Contatti.IgnoreQueryFilters().Where(x => x.CustomFields.Contains(c.Chiave)).ToListAsync(ct))
                    if (ObjectManagerEliminazione.RimuoviChiave(k.CustomFields, c.Chiave) is { } nuovo) k.CustomFields = nuovo;
            }
            db.CampiCustom.Remove(c);
            campi++;
        }

        foreach (var c in await db.CampiOggetto.IgnoreQueryFilters().Where(x => x.EliminatoIl != null && x.EliminatoIl < soglia).ToListAsync(ct))
        {
            foreach (var r in await db.RecordOggetto.IgnoreQueryFilters().Where(x => x.OggettoCustomId == c.OggettoCustomId && x.CustomFields.Contains(c.Chiave)).ToListAsync(ct))
                if (ObjectManagerEliminazione.RimuoviChiave(r.CustomFields, c.Chiave) is { } nuovo) r.CustomFields = nuovo;
            db.CampiOggetto.Remove(c);
            campi++;
        }
        await db.SaveChangesAsync(ct);

        var altri = 0;
        var calcolati = await db.CampiCalcolati.IgnoreQueryFilters().Where(x => x.EliminatoIl != null && x.EliminatoIl < soglia).ToListAsync(ct);
        db.CampiCalcolati.RemoveRange(calcolati); altri += calcolati.Count;
        var regole = await db.RegoleValidazione.IgnoreQueryFilters().Where(x => x.EliminatoIl != null && x.EliminatoIl < soglia).ToListAsync(ct);
        db.RegoleValidazione.RemoveRange(regole); altri += regole.Count;
        var azioni = await db.Azioni.IgnoreQueryFilters().Where(x => x.EliminatoIl != null && x.EliminatoIl < soglia).ToListAsync(ct);
        db.Azioni.RemoveRange(azioni); altri += azioni.Count;
        var viste = await db.VisteOggetto.IgnoreQueryFilters().Where(x => x.EliminatoIl != null && x.EliminatoIl < soglia).ToListAsync(ct);
        db.VisteOggetto.RemoveRange(viste); altri += viste.Count;
        var relazioni = await db.DefinizioniRelazione.IgnoreQueryFilters().Where(x => x.EliminatoIl != null && x.EliminatoIl < soglia).ToListAsync(ct);
        if (relazioni.Count > 0)
        {
            var ids = relazioni.Select(x => x.Id).ToList();
            db.RelazioniOggetto.RemoveRange(await db.RelazioniOggetto.Where(x => ids.Contains(x.DefinizioneRelazioneId)).ToListAsync(ct));
            await db.SaveChangesAsync(ct);
            db.DefinizioniRelazione.RemoveRange(relazioni); altri += relazioni.Count;
        }
        await db.SaveChangesAsync(ct);
        altri += await Cestino.CestinoRecordService.PurgaScaduteAsync(db, ora, ct);
        return (oggetti, campi, altri);
    }

    /// <summary>Cancella l'oggetto e tutto ciò che gli appartiene, nell'ordine che rispetta le chiavi esterne.</summary>
    private async Task PurgaOggettoAsync(OggettoCustom o, CancellationToken ct)
    {
        var recordIds = await db.RecordOggetto.IgnoreQueryFilters().Where(x => x.OggettoCustomId == o.Id).Select(x => x.Id).ToListAsync(ct);
        var relazioniIds = await db.DefinizioniRelazione.IgnoreQueryFilters()
            .Where(x => x.SorgenteOggettoId == o.Id || x.DestinazioneOggettoId == o.Id).Select(x => x.Id).ToListAsync(ct);
        var collegamenti = await db.RelazioniOggetto.Where(x => relazioniIds.Contains(x.DefinizioneRelazioneId)
            || (x.SorgenteRecordId != null && recordIds.Contains(x.SorgenteRecordId.Value))
            || (x.DestinazioneRecordId != null && recordIds.Contains(x.DestinazioneRecordId.Value))).ToListAsync(ct);
        db.RelazioniOggetto.RemoveRange(collegamenti);
        await db.SaveChangesAsync(ct);

        db.DefinizioniRelazione.RemoveRange(await db.DefinizioniRelazione.IgnoreQueryFilters().Where(x => relazioniIds.Contains(x.Id)).ToListAsync(ct));
        db.RecordOggetto.RemoveRange(await db.RecordOggetto.IgnoreQueryFilters().Where(x => x.OggettoCustomId == o.Id).ToListAsync(ct));
        // I permessi di campo di un oggetto eliminato definitivamente non servono più (fase 7, punto 3).
        db.PermessiCampo.RemoveRange(await db.PermessiCampo.Where(p => p.Oggetto == LivelliCampi.ScopeOggetto(o.Id)).ToListAsync(ct));
        db.VisteOggetto.RemoveRange(await db.VisteOggetto.IgnoreQueryFilters().Where(x => x.OggettoCustomId == o.Id).ToListAsync(ct));
        db.RegoleValidazione.RemoveRange(await db.RegoleValidazione.IgnoreQueryFilters().Where(x => x.OggettoCustomId == o.Id).ToListAsync(ct));
        db.Azioni.RemoveRange(await db.Azioni.IgnoreQueryFilters().Where(x => x.SorgenteOggettoId == o.Id || x.DestinazioneOggettoId == o.Id).ToListAsync(ct));
        db.CampiCalcolati.RemoveRange(await db.CampiCalcolati.IgnoreQueryFilters().Where(x => x.OggettoCustomId == o.Id).ToListAsync(ct));
        await db.SaveChangesAsync(ct);

        db.CampiOggetto.RemoveRange(await db.CampiOggetto.IgnoreQueryFilters().Where(x => x.OggettoCustomId == o.Id).ToListAsync(ct));
        db.OggettiCustom.Remove(o);
        await db.SaveChangesAsync(ct);
    }
}

/// <summary>Esegue il purge una volta al giorno, come gli altri worker di conservazione.</summary>
public sealed class CestinoPurgeWorker(IServiceScopeFactory scopes, ILogger<CestinoPurgeWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken).ConfigureAwait(false);
        using var timer = new PeriodicTimer(TimeSpan.FromHours(24));
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var (oggetti, campi, altri) = await scope.ServiceProvider.GetRequiredService<CestinoPurgeService>().PurgaScadutiAsync(DateTime.UtcNow, stoppingToken);
                if (oggetti + campi + altri > 0)
                    logger.LogInformation("Cestino: eliminati definitivamente {Oggetti} oggetti, {Campi} campi e {Altri} altri elementi scaduti", oggetti, campi, altri);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogError(ex, "Errore nel purge del cestino"); }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
