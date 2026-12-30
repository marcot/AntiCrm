using System.Security.Claims;
using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.BlackList;
using AntiCrm.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Cestino;

/// <summary>Voce del cestino dei record così come esce dall'API: mai il contenuto dell'istantanea né i valori dei campi.</summary>
public sealed record VoceCestinoRecord(int Id, string Tipo, int? OggettoId, int RecordId, string Titolo, string Contesto,
    DateTime EliminatoIl, string EliminatoDa, DateTime ScadeIl, int NContatti, int NCorrelati, bool Ripristinabile);

/// <summary>
/// Cestino dei record, per tutti gli utenti. L'Admin vede e ripristina tutto. Gli altri vedono solo le voci che hanno
/// eliminato loro o di cui sono proprietari, mai le Aziende (le elimina solo l'Admin) e mai i valori dei campi.
/// Una voce che l'utente non può vedere risponde 404, come per un record non visibile.
/// </summary>
public static class CestinoRecordEndpoints
{
    private const string MessaggioConflitto =
        "Non si può ripristinare: esiste già un record con la stessa chiave (codice CRM, partita IVA o email) oppure un dato collegato non c'è più";

    public static void MapCestinoRecord(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/cestino").RequireAuthorization();

        g.MapGet("", async (HttpContext ctx, AppDbContext db, CancellationToken ct) => Results.Ok(await ElencaAsync(db, ctx.User, ct)));

        g.MapPost("/{id:int}/ripristina", async (int id, HttpContext ctx, AppDbContext db, IVisibilitaContext vis, ChiaveBlackList hasher, CancellationToken ct) =>
            await RipristinaAsync(db, vis, hasher, ctx.User, id, ct));

        g.MapDelete("/{id:int}", async (int id, HttpContext ctx, AppDbContext db, CancellationToken ct) =>
        {
            var voce = await Visibili(db, ctx.User).FirstOrDefaultAsync(x => x.Id == id, ct);
            if (voce is null) return Errore.NotFound("Elemento non presente nel cestino");
            db.RecordNelCestino.Remove(voce);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        g.MapDelete("", async (HttpContext ctx, AppDbContext db, CancellationToken ct) =>
            Results.Ok(new { eliminati = await Visibili(db, ctx.User).ExecuteDeleteAsync(ct) }));
    }

    /// <summary>Voci che l'utente può vedere: tutte per l'Admin; per gli altri le proprie, senza Aziende.</summary>
    private static IQueryable<CestinoRecord> Visibili(AppDbContext db, ClaimsPrincipal user)
    {
        if (user.IsAdmin()) return db.RecordNelCestino;
        var uid = user.Id();
        return db.RecordNelCestino.Where(x => x.Tipo != "azienda" && (x.EliminatoDa == uid || x.ProprietarioId == uid));
    }

    private static async Task<List<VoceCestinoRecord>> ElencaAsync(AppDbContext db, ClaimsPrincipal user, CancellationToken ct)
    {
        var admin = user.IsAdmin();
        var voci = await Visibili(db, user).AsNoTracking().OrderByDescending(x => x.EliminatoIl)
            .Select(x => new { x.Id, x.Tipo, x.OggettoCustomId, x.RecordId, x.Titolo, x.EliminatoIl, x.EliminatoDa, x.NContatti, x.NCorrelati }).ToListAsync(ct);
        var oggetti = await db.OggettiCustom.IgnoreQueryFilters().ToDictionaryAsync(o => o.Id, o => o.Plurale, ct);
        var utenti = await db.Users.Where(u => voci.Select(v => v.EliminatoDa).Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.NomeVisualizzato, ct);
        return voci.Select(v => new VoceCestinoRecord(v.Id, v.Tipo, v.OggettoCustomId, v.RecordId, v.Titolo,
            v.Tipo switch
            {
                "azienda" => "Azienda",
                "contatto" => "Contatto",
                _ => v.OggettoCustomId is { } o ? oggetti.GetValueOrDefault(o, "Oggetto custom") : "Oggetto custom",
            },
            v.EliminatoIl, string.IsNullOrWhiteSpace(utenti.GetValueOrDefault(v.EliminatoDa)) ? v.EliminatoDa : utenti[v.EliminatoDa],
            v.EliminatoIl.AddDays(CestinoRecordService.GiorniConservazione), v.NContatti, v.NCorrelati, admin || v.Tipo != "azienda")).ToList();
    }

    private static async Task<IResult> RipristinaAsync(AppDbContext db, IVisibilitaContext vis, ChiaveBlackList hasher, ClaimsPrincipal user, int id, CancellationToken ct)
    {
        var voce = await Visibili(db, user).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (voce is null) return Errore.NotFound("Elemento non presente nel cestino");
        Istantanea i;
        try { i = JsonSerializer.Deserialize<Istantanea>(voce.Payload, CestinoRecordService.Json) ?? new(); }
        catch (JsonException) { return Errore.Conflict("L'istantanea non è leggibile: non si può ripristinare"); }

        // Precondizioni: le stesse persone che potevano eliminare, e un contesto in cui il record può tornare.
        if (voce.Tipo == "contatto")
        {
            var aziendaId = i.Contatti.Single().AziendaId;
            if (!await db.Aziende.IgnoreQueryFilters().AnyAsync(a => a.Id == aziendaId, ct))
                return Errore.Conflict("L'azienda del contatto non c'è più: ripristina prima l'azienda dal cestino");
            if (!await PermessiModifica.PuoModificareAsync(db, vis, EntitaCondivisibili.Azienda, aziendaId, ct)) return Errore.Forbidden();
        }
        // Una persona che ha ottenuto la cancellazione GDPR non deve tornare dal cestino: si controllano tutte le email
        // dell'istantanea (Contatti e campi dei record, anche i Lead), non solo quelle dei Contatti.
        foreach (var email in CestinoRecordService.EmailDiVoce(voce))
        {
            var chiave = ChiaveBlackList.Normalizza(LivelloBlackList.Contatto, email);
            if (chiave is null) continue;
            var hash = hasher.HashGdpr(LivelloBlackList.Contatto, chiave);
            if (await db.EsclusioniGdpr.AnyAsync(x => x.RimossaIl == null && x.Livello == LivelloBlackList.Contatto
                    && x.ValoreHash == hash && x.Origine == OrigineBlackList.CancellazioneGdpr, ct))
                return Errore.Conflict("Un contatto ha ottenuto la cancellazione GDPR: non si può ripristinare");
        }
        // Record di oggetti custom: chi non è Admin li ripristina solo se li ha eliminati lui o ne è proprietario
        // (stessa regola con cui li vede ed elimina), e mai se l'eliminazione è di un Admin su un record non suo.
        if (!user.IsAdmin() && i.Record.Any(r => r.ProprietarioId != user.Id() && voce.EliminatoDa != user.Id()))
            return Errore.NotFound("Elemento non presente nel cestino");
        if (i.Aziende.Count > 0 && !await db.Qualifiche.AnyAsync(q => i.Aziende.Select(a => a.QualificaId).Contains(q.Id), ct))
            return Errore.Conflict("La qualifica dell'azienda non esiste più: non si può ripristinare");
        var oggettiRichiesti = i.Record.Select(r => r.OggettoCustomId).Distinct().ToList();
        if (oggettiRichiesti.Count > 0 && await db.OggettiCustom.CountAsync(o => oggettiRichiesti.Contains(o.Id), ct) != oggettiRichiesti.Count)
            return Errore.Conflict("L'oggetto del record è nel cestino o non esiste più: ripristinalo prima");

        // L'audit riscrive data e autore di creazione sulle entità stesse: gli originali si leggono prima.
        var originali = Originali(i);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            await RicreaAsync(db, i, voce, ct);
            db.RecordNelCestino.Remove(voce);
            await db.SaveChangesAsync(ct);
            await RimettiDateOriginaliAsync(db, originali, ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException)
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            return Errore.Conflict(MessaggioConflitto);
        }
        return Results.NoContent();
    }

    /// <summary>Reinserisce le righe con gli stessi Id. Il Contatto principale cede se l'Azienda ne ha già un altro.</summary>
    private static async Task RicreaAsync(AppDbContext db, Istantanea i, CestinoRecord voce, CancellationToken ct)
    {
        foreach (var a in i.Aziende) { a.Qualifica = null; a.Contatti = []; a.ChiaviEsterne = []; db.Aziende.Add(a); }
        var tipiChiave = await db.TipiChiaveEsterna.Select(t => t.Id).ToListAsync(ct);
        foreach (var k in i.ChiaviEsterne.Where(k => tipiChiave.Contains(k.TipoId))) { k.Tipo = null; db.ChiaviEsterne.Add(k); }
        foreach (var c in i.Contatti)
        {
            c.Azienda = null; c.Esperienze = [];
            if (voce.Tipo == "contatto" && c.Principale
                && await db.Contatti.IgnoreQueryFilters().AnyAsync(x => x.AziendaId == c.AziendaId && x.Principale, ct))
                c.Principale = false;
            db.Contatti.Add(c);
        }
        foreach (var e in i.Esperienze) db.Esperienze.Add(e);
        foreach (var r in i.Record) db.RecordOggetto.Add(r);
        foreach (var s in i.Condivisioni) db.CondivisioniRecord.Add(s);

        // Collegamenti in uscita: tornano solo se la definizione è ancora attiva e la destinazione esiste.
        var definizioni = await db.DefinizioniRelazione.Select(d => d.Id).ToListAsync(ct);
        foreach (var l in i.Relazioni.Where(l => definizioni.Contains(l.DefinizioneRelazioneId)))
        {
            if (!await DestinazioneEsisteAsync(db, l, i, ct)) continue;
            db.RelazioniOggetto.Add(l);
        }
    }

    private static async Task<bool> DestinazioneEsisteAsync(AppDbContext db, RelazioneOggetto l, Istantanea i, CancellationToken ct)
    {
        if (l.DestinazioneAziendaId is { } a && !i.Aziende.Any(x => x.Id == a) && !await db.Aziende.IgnoreQueryFilters().AnyAsync(x => x.Id == a, ct)) return false;
        if (l.DestinazioneContattoId is { } c && !i.Contatti.Any(x => x.Id == c) && !await db.Contatti.IgnoreQueryFilters().AnyAsync(x => x.Id == c, ct)) return false;
        if (l.DestinazioneRecordId is { } r && !i.Record.Any(x => x.Id == r) && !await db.RecordOggetto.IgnoreQueryFilters().AnyAsync(x => x.Id == r, ct)) return false;
        return true;
    }

    private sealed record Date(DateTime CreatedAt, string? CreatedBy, DateTime UpdatedAt, string? UpdatedBy);

    private sealed record DateOriginali(Dictionary<int, Date> Aziende, Dictionary<int, Date> Contatti, Dictionary<int, Date> Record);

    private static DateOriginali Originali(Istantanea i) => new(
        i.Aziende.ToDictionary(x => x.Id, x => new Date(x.CreatedAt, x.CreatedBy, x.UpdatedAt, x.UpdatedBy)),
        i.Contatti.ToDictionary(x => x.Id, x => new Date(x.CreatedAt, x.CreatedBy, x.UpdatedAt, x.UpdatedBy)),
        i.Record.ToDictionary(x => x.Id, x => new Date(x.CreatedAt, x.CreatedBy, x.UpdatedAt, x.UpdatedBy)));

    /// <summary>L'audit marca le righe come create ora: si rimettono data e autore originali, il ripristino resta nello Storico.</summary>
    private static async Task RimettiDateOriginaliAsync(AppDbContext db, DateOriginali o, CancellationToken ct)
    {
        foreach (var (id, d) in o.Aziende)
            await db.Aziende.IgnoreQueryFilters().Where(x => x.Id == id)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.CreatedAt, d.CreatedAt).SetProperty(x => x.CreatedBy, d.CreatedBy)
                    .SetProperty(x => x.UpdatedAt, d.UpdatedAt).SetProperty(x => x.UpdatedBy, d.UpdatedBy), ct);
        foreach (var (id, d) in o.Contatti)
            await db.Contatti.IgnoreQueryFilters().Where(x => x.Id == id)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.CreatedAt, d.CreatedAt).SetProperty(x => x.CreatedBy, d.CreatedBy)
                    .SetProperty(x => x.UpdatedAt, d.UpdatedAt).SetProperty(x => x.UpdatedBy, d.UpdatedBy), ct);
        foreach (var (id, d) in o.Record)
            await db.RecordOggetto.IgnoreQueryFilters().Where(x => x.Id == id)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.CreatedAt, d.CreatedAt).SetProperty(x => x.CreatedBy, d.CreatedBy)
                    .SetProperty(x => x.UpdatedAt, d.UpdatedAt).SetProperty(x => x.UpdatedBy, d.UpdatedBy), ct);
    }
}
