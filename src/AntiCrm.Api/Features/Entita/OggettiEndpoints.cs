using System.Globalization;
using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Admin;
using AntiCrm.Api.Features.Cestino;
using AntiCrm.Api.Features.Query;
using AntiCrm.Api.Features.Azioni;
using AntiCrm.Api.Infrastructure;
using AntiCrm.Api.Features.Recenti;
using AntiCrm.Api.Features.Sicurezza;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Entita;

public sealed record OggettoRequest(string Name, string Nome, string Plurale, bool Attivo, string? CampoTitolo = null);
public sealed record CampoOggettoRequest(string Name, string Etichetta, TipoCampo Tipo, string[]? Opzioni,
    bool Obbligatorio, int Ordine, bool Attivo, bool VisibileInLista = true, string? Default = null, bool Unico = false,
    string? CodiceValuta = null, int? Scala = null, string? FormatoAutoNumero = null, string? Colore = null);
public sealed record RecordOggettoRequest(Dictionary<string, JsonElement> Campi, int? Version, Dictionary<int, int?>? Relazioni, string? AzioneContesto = null);

/// <summary>Definizioni dei tipi (Admin) e record (utenti), senza DDL generato dall'Admin.</summary>
public sealed record BulkRecordDeleteRequest(SelezioneRequest Selezione);

public static class OggettiEndpoints
{
    public static void MapOggetti(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/oggetti").RequireAuthorization();
        api.MapVisteOggetto();
        var admin = app.MapGroup("/api/admin/oggetti").RequireAuthorization(p => p.RequireRole(Ruoli.Admin));

        api.MapGet("", async (AppDbContext db, CancellationToken ct) =>
            Results.Ok(await db.OggettiCustom.Where(x => x.Attivo).OrderBy(x => x.Plurale).ToListAsync(ct)));
        admin.MapGet("", async (AppDbContext db, CancellationToken ct) =>
            Results.Ok(await db.OggettiCustom.OrderBy(x => x.Plurale).ToListAsync(ct)));
        // Ricerca globale (⌘K): record dei tipi attivi per titolo, al massimo 5 per tipo.
        api.MapGet("/ricerca", async (string? q, AppDbContext db, CancellationToken ct) =>
        {
            q = (q ?? "").Trim();
            if (q.Length < 2) return Results.Ok(Array.Empty<object>());
            var righe = await db.RecordOggetto
                .Join(db.OggettiCustom.Where(o => o.Attivo), r => r.OggettoCustomId, o => o.Id, (r, o) => new { r.Id, r.Titolo, Tipo = o.Id, Name = o.Codice, o.Plurale })
                .Where(x => EF.Functions.Like(x.Titolo, "%" + q.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%", "\\"))
                .OrderBy(x => x.Plurale).ThenBy(x => x.Titolo).Take(200).ToListAsync(ct);
            return Results.Ok(righe.GroupBy(x => x.Tipo).SelectMany(g => g.Take(5)).Select(x => new { x.Id, x.Titolo, x.Tipo, x.Name, x.Plurale }));
        });
        api.MapGet("/{tipo:int}", async (int tipo, AppDbContext db, CancellationToken ct) =>
        {
            var oggetto = await db.OggettiCustom.FirstOrDefaultAsync(x => x.Id == tipo && x.Attivo, ct);
            if (oggetto is null) return Errore.NotFound();
            var campi = await db.CampiOggetto.Where(x => x.OggettoCustomId == tipo && x.Attivo).OrderBy(x => x.Ordine).ToListAsync(ct);
            return Results.Ok(new { oggetto, campi = campi.Select(CampoDto) });
        });
        api.MapGet("/by-name/{name}", async (string name, AppDbContext db, CancellationToken ct) =>
        {
            var codice = name.Trim().ToLowerInvariant();
            var oggetto = await db.OggettiCustom.FirstOrDefaultAsync(x => x.Codice == codice && x.Attivo, ct);
            if (oggetto is null) return Errore.NotFound();
            var campi = await db.CampiOggetto.Where(x => x.OggettoCustomId == oggetto.Id && x.Attivo).OrderBy(x => x.Ordine).ToListAsync(ct);
            return Results.Ok(new { oggetto, campi = campi.Select(CampoDto) });
        });
        admin.MapGet("/{tipo:int}/campi", async (int tipo, AppDbContext db, CancellationToken ct) =>
        {
            var fields = await db.CampiOggetto.Where(x => x.OggettoCustomId == tipo).OrderBy(x => x.Ordine).ToListAsync(ct);
            // La riga legacy «nome» vale solo per il campo Name: gli altri campi di sistema (flussi) non la hanno.
            return Results.Ok(fields.SelectMany<CampoOggetto, object>(x => x.Sistema && x.Chiave == "name" ? new object[] { CampoDto(x), CampoDtoLegacy(x) } : new object[] { CampoDto(x) }));
        });

        admin.MapPost("", async (OggettoRequest r, AppDbContext db, CancellationToken ct) =>
        {
            var codice = Norm(r.Name);
            if (!CatalogoBuilder.ChiaveSicura().IsMatch(codice) || string.IsNullOrWhiteSpace(r.Nome) || string.IsNullOrWhiteSpace(r.Plurale))
                return Errore.Bad("Developer Name, nome singolare e plurale sono obbligatori; il Developer Name ammette solo a-z, 0-9 e _");
            // «azienda» e «contatto» sono gli oggetti standard: il Developer Name è riservato (Object Manager).
            if (codice is "azienda" or "contatto" || Seeder.NomiSistema.Contains(codice))
                return Errore.Bad("Il Developer Name «" + codice + "» è riservato all'oggetto standard");
            if (await db.OggettiCustom.AnyAsync(x => x.Codice == codice, ct)) return Errore.Conflict("Developer Name già in uso da un altro oggetto");
            if (r.CampoTitolo is not null && Norm(r.CampoTitolo) is not ("name" or "nome")) return Errore.Bad("Il campo Name è fisso per ogni oggetto custom");
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var o = new OggettoCustom { Codice = codice, Nome = r.Nome.Trim(), Plurale = r.Plurale.Trim(), CampoTitolo = "name", Attivo = r.Attivo };
            db.OggettiCustom.Add(o);
            await db.SaveChangesAsync(ct);
            db.CampiOggetto.Add(new CampoOggetto
            {
                OggettoCustomId = o.Id, Chiave = "name", Etichetta = "Name", Tipo = TipoCampo.Testo,
                Sistema = true, Obbligatorio = true, Attivo = true, Ordine = -100,
            });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Results.Ok(o);
        });
        admin.MapPut("/{tipo:int}", async (int tipo, OggettoRequest r, AppDbContext db, CancellationToken ct) =>
        {
            var o = await db.OggettiCustom.FindAsync([tipo], ct);
            if (o is null) return Errore.NotFound();
            if (string.IsNullOrWhiteSpace(r.Nome) || string.IsNullOrWhiteSpace(r.Plurale)) return Errore.Bad("Nome singolare e plurale sono obbligatori");
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            if (r.CampoTitolo is { } t && Norm(t) is not ("name" or "nome"))
            {
                // Compatibilità con i client precedenti a Name: il nuovo frontend non invia più questo campo,
                // ma le integrazioni legacy possono ancora chiedere il ricalcolo del titolo da un campo Testo.
                var legacy = Norm(t);
                var definizione = await db.CampiOggetto.FirstOrDefaultAsync(x => x.OggettoCustomId == tipo && x.Chiave == legacy && x.Attivo && x.Tipo == TipoCampo.Testo, ct);
                if (definizione is null) return Errore.Bad("Il campo Name è fisso; il campo titolo legacy non esiste o non è un Testo attivo");
                var records = await db.RecordOggetto.Where(x => x.OggettoCustomId == tipo).ToListAsync(ct);
                var mancanti = records.Count(record => ValoreTesto(record.CustomFields, legacy) is null);
                if (mancanti > 0) return Errore.Conflict($"{mancanti} record non hanno un valore nel campo titolo legacy");
                foreach (var record in records) record.Titolo = ValoreTesto(record.CustomFields, legacy)!;
                o.CampoTitolo = legacy;
            }
            else o.CampoTitolo = "name";
            o.Nome = r.Nome.Trim(); o.Plurale = r.Plurale.Trim(); o.Attivo = r.Attivo;
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Results.Ok(o);
        });
        admin.MapPost("/{tipo:int}/campi", async (int tipo, CampoOggettoRequest r, AppDbContext db, CancellationToken ct) =>
        {
            if (!await db.OggettiCustom.AnyAsync(x => x.Id == tipo, ct)) return Errore.NotFound();
            var key = Norm(r.Name);
            if (!CatalogoBuilder.ChiaveSicura().IsMatch(key) || string.IsNullOrWhiteSpace(r.Etichetta)) return Errore.Bad("Developer Name o etichetta non valida");
            if (key is "name" or "nome") return Errore.Bad("Name è un campo di sistema: è creato automaticamente e non si può duplicare");
            if (r.Tipo is TipoCampo.Lista or TipoCampo.ListaMultipla && r.Opzioni is not { Length: > 0 }) return Errore.Bad("Definisci le opzioni della lista");
            if (AttributiNonValidi(r) is { } attributi) return Errore.Bad(attributi);
            if (await db.CampiOggetto.AnyAsync(x => x.OggettoCustomId == tipo && x.Chiave == key, ct)) return Errore.Conflict("Chiave già definita");
            if (r.Obbligatorio && await db.RecordOggetto.AnyAsync(x => x.OggettoCustomId == tipo, ct))
                return Errore.Conflict("Non puoi introdurre un campo obbligatorio su record già presenti");
            var c = new CampoOggetto { OggettoCustomId = tipo, Chiave = key };
            Imposta(c, r);
            db.CampiOggetto.Add(c);
            await db.SaveChangesAsync(ct);
            return Results.Ok(CampoDto(c));
        });
        admin.MapPut("/{tipo:int}/campi/{id:int}", async (int tipo, int id, CampoOggettoRequest r, bool? conferma, AppDbContext db, CancellationToken ct) =>
        {
            var c = await db.CampiOggetto.FirstOrDefaultAsync(x => x.Id == id && x.OggettoCustomId == tipo, ct);
            if (c is null) return Errore.NotFound();
            if (c.Sistema) return Errore.Conflict("Un campo di sistema non si modifica: il suo contenuto sì");
            if (string.IsNullOrWhiteSpace(r.Etichetta)) return Errore.Bad("L'etichetta è obbligatoria");
            if (r.Tipo is TipoCampo.Lista or TipoCampo.ListaMultipla && r.Opzioni is not { Length: > 0 }) return Errore.Bad("Definisci le opzioni della lista");
            if (AttributiNonValidi(r) is { } attributi) return Errore.Bad(attributi);
            if (c.Chiave != Norm(r.Name)) return Errore.Bad("Il Developer Name di un campo non si può cambiare");
            if (r.Unico && !c.Unico && await DuplicatiAsync(db, tipo, c.Chiave, ct) is { Count: > 0 } doppi)
                return Errore.Conflict($"Ci sono valori ripetuti: {string.Join(", ", doppi.Take(10).Select(x => $"«{x}»"))}. Correggili prima di rendere il campo unico");
            var titolo = "name";
            if (c.Chiave == titolo && !r.Attivo) return Errore.Conflict("Il campo Name non si può disattivare");
            if (c.Attivo && !r.Attivo && Dipendenze.Blocco(
                    await Dipendenze.DiCampoAsync(db, new("oggetto", tipo), c.Chiave, null, ct), conferma == true) is { } usato)
                return usato;
            var path = $"$.\"{c.Chiave}\"";
            var inUso = await db.Database.SqlQuery<int>($"SELECT count(*) AS Value FROM RecordOggetto WHERE OggettoCustomId = {tipo} AND json_extract(CustomFields, {path}) IS NOT NULL")
                .SingleAsync(ct) > 0;
            if (inUso && c.Tipo != r.Tipo)
                return Errore.Conflict("Non si può cambiare il tipo di un campo valorizzato");
            if (c.Tipo == TipoCampo.Lista && await AntiCrm.Api.Features.Admin.OpzioniInUso.MessaggioAsync(c.Opzioni, r.Opzioni, async opzione =>
                    await db.Database.SqlQuery<int>($"SELECT count(*) AS Value FROM RecordOggetto WHERE OggettoCustomId = {tipo} AND json_extract(CustomFields, {path}) = {opzione}")
                        .SingleAsync(ct)) is { } bloccate)
                return Errore.Conflict(bloccate);
            if (r.Obbligatorio && !c.Obbligatorio && await db.RecordOggetto.AnyAsync(x => x.OggettoCustomId == tipo, ct))
                return Errore.Conflict("Compila prima i record esistenti");
            Imposta(c, r);
            await db.SaveChangesAsync(ct);
            return Results.Ok(CampoDto(c));
        });

        // Come /api/catalogo/{entita}: l'Admin vede di default tutte le colonne.
        api.MapGet("/{tipo:int}/catalogo", async (int tipo, AppDbContext db, IVisibilitaContext vis, HttpContext ctx, CancellationToken ct) =>
        {
            if (!await db.OggettiCustom.AnyAsync(x => x.Id == tipo && x.Attivo, ct)) return Errore.NotFound();
            var cat = await CatalogoBuilder.BuildCustomAsync(db, tipo, vis, ct: ct);
            var tutte = ctx.User.IsAdmin();
            return Results.Ok(cat.Colonne.Select(c => new { c.Key, c.Label, tipo = c.Tipo.ToString(), c.Gruppo, DefaultVisibile = tutte || c.DefaultVisibile, c.Opzioni, c.Evidenza, c.EvidenzaSeValore, operatori = Operatori.Per(c.Tipo) }));
        });
        api.MapPost("/{tipo:int}/query", async (int tipo, EntityQuery q, AppDbContext db, QueryService qs,
            VisualizzazioniRecentiService recenti, HttpContext ctx, CancellationToken ct) =>
        {
            if (!await db.OggettiCustom.AnyAsync(x => x.Id == tipo && x.Attivo, ct)) return Errore.NotFound();
            IReadOnlyList<int>? ordineRecenti = null;
            if (q.Recenti)
            {
                ordineRecenti = await recenti.IdsAsync(ctx.User.Id(), VisualizzazioniRecentiService.TipoOggetto, tipo, ct);
                q = q with
                {
                    Ids = q.Ids is { } selezionati
                        ? selezionati.Intersect(ordineRecenti).ToList()
                        : ordineRecenti.ToList(),
                };
            }
            return Results.Ok(await qs.EseguiCustomAsync(tipo, q, ordineRecenti, ct));
        });
        api.MapGet("/{tipo:int}/records", async (int tipo, int? page, string? q, AppDbContext db, IVisibilitaContext vis, CancellationToken ct) =>
        {
            if (!await db.OggettiCustom.AnyAsync(x => x.Id == tipo && x.Attivo, ct)) return Errore.NotFound();
            var records = db.RecordOggetto.Where(x => x.OggettoCustomId == tipo);
            if (!string.IsNullOrWhiteSpace(q)) records = records.Where(x => x.Titolo.Contains(q));
            var total = await records.CountAsync(ct);
            var rows = await records.OrderBy(x => x.Titolo).ThenBy(x => x.Id).Skip((Math.Clamp(page ?? 1, 1, 100_000) - 1) * 50).Take(50).ToListAsync(ct);
            var livelli = await LivelliCampi.PerUtenteAsync(db, vis, ct);
            return Results.Ok(new { total, rows = rows.Select(r => Dto(r, livelli)) });
        });
        api.MapGet("/{tipo:int}/records/{id:int}", async (int tipo, int id, AppDbContext db,
            VisualizzazioniRecentiService recenti, IVisibilitaContext vis, HttpContext ctx, CancellationToken ct) =>
        {
            var record = await db.RecordOggetto.FirstOrDefaultAsync(x => x.OggettoCustomId == tipo && x.Id == id, ct);
            if (record is null) return Errore.NotFound();
            await recenti.RegistraAsync(ctx.User.Id(), VisualizzazioniRecentiService.TipoOggetto, tipo, id, ct);
            return Results.Ok(Dto(record, await LivelliCampi.PerUtenteAsync(db, vis, ct)));
        });
        api.MapGet("/{tipo:int}/records/{id:int}/storico", async (int tipo, int id, string? campo, string? utente,
            DateTime? da, DateTime? a, int? page, AppDbContext db, IVisibilitaContext vis, CancellationToken ct) =>
        {
            if (!await db.RecordOggetto.AnyAsync(x => x.OggettoCustomId == tipo && x.Id == id, ct)) return Errore.NotFound();
            return await EntitaEndpoints.Storico(db, vis,
                db.Storico.Where(x => x.Entita == nameof(RecordOggetto) && x.EntitaId == id),
                campo, utente, da, a, page ?? 1, ct);
        });
        api.MapPost("/{tipo:int}/records", async (int tipo, RecordOggettoRequest r, AppDbContext db,
            RecordOggettoWriter writer, AzioneService azioni, IVisibilitaContext vis, CancellationToken ct) =>
        {
            var oggetto = await db.OggettiCustom.FirstOrDefaultAsync(x => x.Id == tipo && x.Attivo, ct);
            if (oggetto is null) return Errore.NotFound();
            var fields = await db.CampiOggetto.Where(x => x.OggettoCustomId == tipo && x.Attivo).ToListAsync(ct);
            var input = RecordOggettoWriter.Normalizza(r.Campi);
            DefaultCampiService.ApplicaOggetto(input, fields);
            var record = new RecordOggetto { OggettoCustomId = tipo };
            try
            {
                await writer.ApplicaAsync(tipo, record, input, fields, ct);
            }
            catch (OggettoException ex)
            {
                return ErroreOggetto(ex, oggetto);
            }
            var defs = await db.DefinizioniRelazione.Where(x => x.SorgenteTipo == "oggetto" && x.SorgenteOggettoId == tipo && x.Attiva).ToListAsync(ct);
            if (!await ValidaRelazioniAsync(db, defs, r.Relazioni, true, ct)) return Errore.Bad("Relazione obbligatoria mancante, sconosciuta o destinazione inesistente");
            await azioni.ApplicaOrigineAsync(r.AzioneContesto, "oggetto", tipo, ct);
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            db.RecordOggetto.Add(record);
            await db.SaveChangesAsync(ct);
            foreach (var def in defs.Where(d => r.Relazioni?.GetValueOrDefault(d.Id) is not null))
                await RelazioniEndpoints.ImpostaAsync(db, def, record.Id, r.Relazioni![def.Id], ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Results.Ok(Dto(record, await LivelliCampi.PerUtenteAsync(db, vis, ct)));
        });
        api.MapPut("/{tipo:int}/records/{id:int}", async (int tipo, int id, RecordOggettoRequest r, AppDbContext db,
            RecordOggettoWriter writer, IVisibilitaContext vis, CancellationToken ct) =>
        {
            var record = await db.RecordOggetto.FirstOrDefaultAsync(x => x.OggettoCustomId == tipo && x.Id == id, ct);
            if (record is null) return Errore.NotFound();
            if (!await PermessiModifica.PuoModificareAsync(db, vis, EntitaCondivisibili.Oggetto, id, ct)) return Errore.Forbidden();
            if (r.Version is not { } version) return Errore.Bad("Versione mancante");
            db.Entry(record).Property(x => x.Version).OriginalValue = version;
            var oggetto = await db.OggettiCustom.FindAsync([tipo], ct);
            if (oggetto is null) return Errore.NotFound();
            var fields = await db.CampiOggetto.Where(x => x.OggettoCustomId == tipo && x.Attivo).ToListAsync(ct);
            try
            {
                // Un PUT può essere parziale: il writer unisce i campi omessi, così le regole vedono lo stato finale.
                await writer.ApplicaAsync(tipo, record, RecordOggettoWriter.Normalizza(r.Campi), fields, ct);
            }
            catch (OggettoException ex)
            {
                return ErroreOggetto(ex, oggetto);
            }
            var defs = await db.DefinizioniRelazione.Where(x => x.SorgenteTipo == "oggetto" && x.SorgenteOggettoId == tipo && x.Attiva).ToListAsync(ct);
            if (!await ValidaRelazioniAsync(db, defs, r.Relazioni, false, ct)) return Errore.Bad("Relazione sconosciuta o destinazione inesistente");
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            if (r.Relazioni is not null)
                foreach (var def in defs.Where(d => r.Relazioni.ContainsKey(d.Id)))
                    await RelazioniEndpoints.ImpostaAsync(db, def, record.Id, r.Relazioni[def.Id], ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Results.Ok(Dto(record, await LivelliCampi.PerUtenteAsync(db, vis, ct)));
        });
        api.MapPost("/{tipo:int}/records/cancella-massa", (int tipo, BulkRecordDeleteRequest req, AppDbContext db, QueryService qs,
            VisualizzazioniRecentiService recenti, IVisibilitaContext vis, CancellationToken ct) =>
            CancellaRecordMassaAsync(tipo, req.Selezione, db, qs, recenti, vis, ct));
        api.MapDelete("/{tipo:int}/records/{id:int}", async (int tipo, int id, AppDbContext db,
            VisualizzazioniRecentiService recenti, IVisibilitaContext vis, CancellationToken ct) =>
        {
            var record = await db.RecordOggetto.FirstOrDefaultAsync(x => x.OggettoCustomId == tipo && x.Id == id, ct);
            if (record is null) return Errore.NotFound();
            if (!await PermessiModifica.PuoModificareAsync(db, vis, EntitaCondivisibili.Oggetto, id, ct)) return Errore.Forbidden();
            // Blocca solo chi punta a questo record; i suoi link in uscita spariscono con lui.
            var insieme = RelazioniEndpoints.Insieme.RecordCustom(id);
            if (await RelazioniEndpoints.CollegamentiInEntrataAsync(db, insieme, ct) is { } blocco) return Errore.Conflict(blocco);
            var cestino = await CestinoRecordService.PreparaRecordAsync(db, [id], ct);
            await RelazioniEndpoints.ScollegaAsync(db, insieme, ancheInEntrata: false, ct);
            await recenti.RimuoviAsync(VisualizzazioniRecentiService.TipoOggetto, tipo, id, ct);
            await using var transazione = await db.Database.BeginTransactionAsync(ct);
            await CascataCancellazione.PulisciRecordAsync(db, [id], ct);
            db.RecordNelCestino.AddRange(cestino);
            db.RecordOggetto.Remove(record);
            await db.SaveChangesAsync(ct);
            await transazione.CommitAsync(ct);
            return Results.NoContent();
        });
    }

    /// <summary>
    /// Cancellazione massiva dei record di un oggetto: stesse regole della singola. Si rifiuta tutto se anche un solo
    /// record non è modificabile dall'utente o ha collegamenti in entrata da record che restano.
    /// </summary>
    private static async Task<IResult> CancellaRecordMassaAsync(int tipo, SelezioneRequest selezione, AppDbContext db,
        QueryService qs, VisualizzazioniRecentiService recenti, IVisibilitaContext vis, CancellationToken ct)
    {
        List<int> ids;
        try
        {
            if (selezione.Ids is { Count: > 0 } scelti && selezione.Query is null)
                ids = await qs.IdsOggettoVisibiliAsync(tipo, scelti, ct);
            else if (selezione.Query is null || selezione.Query.Recenti)
                return Errore.Bad("Selezione non valida");
            else
                ids = await qs.IdsOggettoAsync(tipo, selezione.Query with { Ids = selezione.Ids is { Count: > 0 } ? selezione.Ids : null }, ct);
        }
        catch (QueryException ex) { return Errore.Bad(ex.Message); }
        ids = ids.Distinct().ToList();
        if (ids.Count == 0) return Errore.Bad("Nessun record selezionato");
        if (ids.Count > EntitaEndpoints.MassimoCancellazioneMassiva)
            return Errore.Bad($"Si possono eliminare al massimo {EntitaEndpoints.MassimoCancellazioneMassiva:N0} record per volta");

        var record = new List<RecordOggetto>();
        foreach (var chunk in ids.Chunk(500))
            record.AddRange(await PermessiModifica.Oggetti(db, vis).Where(r => r.OggettoCustomId == tipo && chunk.Contains(r.Id)).ToListAsync(ct));
        if (record.Count != ids.Count) return Errore.Forbidden("Alcuni record selezionati non sono modificabili per te");

        var insieme = new RelazioniEndpoints.Insieme([], [], ids);
        if (await RelazioniEndpoints.CollegamentiInEntrataAsync(db, insieme, ct) is { } blocco) return Errore.Conflict(blocco);
        var cestino = await CestinoRecordService.PreparaRecordAsync(db, ids, ct);
        await RelazioniEndpoints.ScollegaAsync(db, insieme, ancheInEntrata: false, ct);
        foreach (var id in ids) await recenti.RimuoviAsync(VisualizzazioniRecentiService.TipoOggetto, tipo, id, ct);
        await using var transazione = await db.Database.BeginTransactionAsync(ct);
        await CascataCancellazione.PulisciRecordAsync(db, ids, ct);
        db.RecordNelCestino.AddRange(cestino);
        db.RecordOggetto.RemoveRange(record);
        await db.SaveChangesAsync(ct);
        await transazione.CommitAsync(ct);
        return Results.Ok(new { eliminati = record.Count });
    }

    private static async Task<bool> ValidaRelazioniAsync(AppDbContext db, List<DefinizioneRelazione> defs,
        Dictionary<int, int?>? values, bool nuovo, CancellationToken ct)
    {
        if (values?.Keys.Any(id => defs.All(d => d.Id != id)) == true) return false;
        foreach (var def in defs)
        {
            if (nuovo && def.Obbligatoria && (values is null || !values.TryGetValue(def.Id, out var required) || required is null)) return false;
            if (values is not null && values.TryGetValue(def.Id, out var dest))
            {
                if (dest is null && def.Obbligatoria) return false;
                if (dest is { } id && !await RelazioniEndpoints.EsisteAsync(db, def.DestinazioneTipo, id, def.DestinazioneOggettoId, ct)) return false;
            }
        }
        return true;
    }
    private static string Norm(string? s) => (s ?? "").Trim().ToLowerInvariant();
    private static string? ValoreTesto(string json, string key)
    {
        try
        {
            var values = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json) ?? [];
            return values.TryGetValue(key, out var value) && value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())
                ? value.GetString()!.Trim() : null;
        }
        catch (JsonException) { return null; }
    }
    private static object CampoDto(CampoOggetto c) => new { c.Id, c.OggettoCustomId, Name = c.Chiave, c.Etichetta, tipo = c.Tipo.ToString(), opzioni = c.Opzioni is null ? null : JsonSerializer.Deserialize<string[]>(c.Opzioni), c.Sistema, legacy = false, c.Obbligatorio, c.Ordine, c.Attivo, c.VisibileInLista, c.Default, c.Unico, c.CodiceValuta, c.Scala, c.FormatoAutoNumero, c.Colore };
    private static object CampoDtoLegacy(CampoOggetto c) => new { c.Id, c.OggettoCustomId, Name = "nome", Etichetta = "Nome", tipo = c.Tipo.ToString(), opzioni = (string[]?)null, c.Sistema, legacy = true, c.Obbligatorio, c.Ordine, c.Attivo, c.VisibileInLista, c.Default, c.Unico };
    /// <summary>Il record per il client: i campi che il ruolo non può leggere non ci sono.</summary>
    private static object Dto(RecordOggetto r, LivelliCampi livelli)
    {
        var campi = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(r.CustomFields) ?? [];
        var scope = LivelliCampi.ScopeOggetto(r.OggettoCustomId);
        foreach (var chiave in campi.Keys.Where(k => !livelli.Leggibile(scope, LivelliCampi.ChiaveCampoOggetto(k))).ToList())
            campi.Remove(chiave);
        campi.TryAdd("name", JsonSerializer.SerializeToElement(r.Titolo));
        // Alias di lettura per i client precedenti alla introduzione del campo Name.
        campi.TryAdd("nome", JsonSerializer.SerializeToElement(r.Titolo));
        return new { r.Id, r.OggettoCustomId, name = r.Titolo, r.Titolo, campi, r.Version, r.CreatedAt, r.CreatedBy, r.UpdatedAt, r.UpdatedBy };
    }
    private static void Imposta(CampoOggetto c, CampoOggettoRequest r)
    {
        c.Etichetta = r.Etichetta.Trim(); c.Tipo = r.Tipo; c.Obbligatorio = r.Obbligatorio;
        c.Opzioni = r.Opzioni is null ? null : JsonSerializer.Serialize(r.Opzioni);
        c.Ordine = r.Ordine; c.Attivo = r.Attivo;
        c.VisibileInLista = r.VisibileInLista; c.Unico = r.Unico; c.Colore = ColoriEvidenza.Normalizza(r.Colore);
        c.CodiceValuta = r.CodiceValuta?.Trim().ToUpperInvariant(); c.Scala = r.Scala; c.FormatoAutoNumero = r.FormatoAutoNumero?.Trim();
        if (c.Tipo == TipoCampo.AutoNumero) c.ProssimoAutoNumero ??= 1;
        // Il default si salva nel formato canonico (data ISO, true/false) che il form legge senza conversioni.
        // Un campo Data può avere invece una funzione (TODAY, TOMORROW, TODAY+30…): si salva il nome canonico e il
        // form dei nuovi record la valuta quando si apre.
        c.Default = c.Tipo == TipoCampo.Data && ValoriCampo.FunzioneData(r.Default) is { } funzione ? funzione
            : string.IsNullOrWhiteSpace(r.Default) || !RecordOggettoWriter.Converti(c, JsonSerializer.SerializeToElement(r.Default.Trim()), out var v) ? null
            : v is bool b ? (b ? "true" : "false") : Convert.ToString(v, CultureInfo.InvariantCulture);
    }

    /// <summary>Default valido per il tipo e unicità ammessa solo dove ha senso.</summary>
    private static string? AttributiNonValidi(CampoOggettoRequest r)
    {
        if (!ColoriEvidenza.Valido(r.Colore)) return "Colore di evidenza non valido";
        if (r.Unico && r.Tipo is TipoCampo.Booleano or TipoCampo.TestoLungo) return "Un campo Sì/No o Testo lungo non può essere unico";
        if (r.Unico && !string.IsNullOrWhiteSpace(r.Default)) return "Un campo unico non può avere un valore di default";
        if (string.IsNullOrWhiteSpace(r.Default)) return null;
        if (r.Tipo == TipoCampo.Data && ValoriCampo.FunzioneData(r.Default) is not null) return null;
        var prova = new CampoOggetto { Tipo = r.Tipo, Opzioni = r.Opzioni is null ? null : JsonSerializer.Serialize(r.Opzioni) };
        return RecordOggettoWriter.Converti(prova, JsonSerializer.SerializeToElement(r.Default.Trim()), out _) ? null
            : r.Tipo == TipoCampo.Data ? $"Valore di default non valido per il tipo Data: usa una data o una funzione ({string.Join(", ", ValoriCampo.FunzioniData.Take(4))}…, TODAY+30)"
            : $"Valore di default non valido per il tipo {r.Tipo}";
    }
    /// <summary>Errore di scrittura di un record custom: con un conflitto di unicità porta anche il record
    /// esistente, così l'interfaccia può linkarne la scheda (<c>/objects/{name}/{id}</c>).</summary>
    private static IResult ErroreOggetto(OggettoException ex, OggettoCustom oggetto)
    {
        if (!ex.Conflitto) return Errore.Bad(ex.Message);
        var err = new ErroriValidazione();
        var campo = ex.Campo ?? "__record";
        if (ex.ConflittoId > 0 && !string.IsNullOrEmpty(ex.ConflittoEtichetta))
            err.Conflitto(campo, ex.Message, oggetto.Codice, ex.ConflittoId, ex.ConflittoEtichetta);
        else
            // Il record esiste ma non è visibile: blocca il duplicato senza rivelarne identità o collegamento.
            err.Add(campo, ex.Message);
        return Errore.Conflict(ex.Message, err, err.Conflitti);
    }

    /// <summary>Valori ripetuti di un campo: impediscono di renderlo Unico.</summary>
    private static Task<List<string>> DuplicatiAsync(AppDbContext db, int tipo, string chiave, CancellationToken ct)
    {
        var path = $"$.\"{chiave}\"";
        return db.Database.SqlQuery<string>($"""
            SELECT min(CAST(json_extract(CustomFields, {path}) AS TEXT)) AS Value FROM RecordOggetto
            WHERE OggettoCustomId = {tipo} AND json_extract(CustomFields, {path}) IS NOT NULL
            GROUP BY lower(CAST(json_extract(CustomFields, {path}) AS TEXT)) HAVING count(*) > 1
            """).ToListAsync(ct);
    }
}
