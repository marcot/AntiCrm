using AntiCrm.Api.Features.Cestino;
using System.Globalization;
using System.Text.RegularExpressions;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Query;
using AntiCrm.Api.Features.Azioni;
using AntiCrm.Api.Features.Arricchimento;
using AntiCrm.Api.Infrastructure;
using AntiCrm.Api.Features.Recenti;
using AntiCrm.Api.Features.Sicurezza;
using Microsoft.EntityFrameworkCore;
using AntiCrm.Api.Features.BlackList;
using AntiCrm.Api.Features.Sicurezza;

namespace AntiCrm.Api.Features.Entita;

public sealed record SelezioneRequest(List<int>? Ids, EntityQuery? Query);

public sealed record BulkQualificaRequest(SelezioneRequest Selezione, string Qualifica);
/// <summary>Selezione dei contatti da cancellare in massa.</summary>
public sealed record BulkContattiDeleteRequest(SelezioneRequest Selezione);
public sealed record BulkAziendeDeleteRequest(SelezioneRequest Selezione);

public sealed record IdentificaPrincipaleRequest(string CrmKey);
public sealed record EscludiEmailRequest(int? Version);

public sealed record StoricoDto(long Id, string Entita, int EntitaId, string Operazione, string Campo, string? ValoreVecchio,
    string? ValoreNuovo, string UtenteId, DateTime Data, string Origine, int? OrigineId, string? Etichetta, string? Livello);

public static class EntitaEndpoints
{
    public static void MapEntita(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();

        // L'Admin vede di default tutte le colonne: «Visibile in lista» vale per gli altri utenti.
        api.MapGet("/catalogo/{entita}", async (EntitaTipo entita, QueryService qs, HttpContext ctx, CancellationToken ct) =>
        {
            var cat = await qs.CatalogoAsync(entita, ct);
            var tutte = ctx.User.IsAdmin();
            return Results.Ok(cat.Colonne.Select(c => new
            {
                c.Key, c.Label, Tipo = c.Tipo.ToString(), c.Gruppo, DefaultVisibile = tutte || c.DefaultVisibile, c.Opzioni, Calcolata = c.Calcolata, c.Evidenza, c.EvidenzaSeValore,
                Operatori = Operatori.Per(c.Tipo),
            }));
        });

        api.MapPost("/aziende/query", (EntityQuery q, QueryService qs, VisualizzazioniRecentiService recenti, HttpContext ctx, CancellationToken ct) =>
            Esegui(EntitaTipo.Azienda, q, qs, recenti, ctx.User.Id(), ct));
        api.MapPost("/contatti/query", (EntityQuery q, QueryService qs, VisualizzazioniRecentiService recenti, HttpContext ctx, CancellationToken ct) =>
            Esegui(EntitaTipo.Contatto, q, qs, recenti, ctx.User.Id(), ct));

        // ---- Aziende
        api.MapGet("/aziende/{id:int}", async (int id, EntitaService s, VisualizzazioniRecentiService recenti, HttpContext ctx, CancellationToken ct) =>
        {
            var dettaglio = await s.DettaglioAziendaAsync(id, ct);
            if (dettaglio is null) return Errore.NotFound();
            await recenti.RegistraAsync(ctx.User.Id(), VisualizzazioniRecentiService.TipoAzienda, null, id, ct);
            return Results.Ok(dettaglio);
        });

        api.MapPost("/aziende", async (ModificaRequest req, AppDbContext db, EntitaService s, AzioneService azioni, CancellationToken ct) =>
        {
            if (!TipoAziendaValida(req.Campi)) return Errore.Bad("Tipo Azienda non valido");
            var rif = await Riferimenti.LoadAsync(db, ct);
            var a = new Azienda();
            await s.ApplicaAziendaAsync(a, req.Campi, rif, ct);
            await azioni.ApplicaOrigineAsync(req.AzioneContesto, "azienda", null, ct);
            db.Aziende.Add(a);
            await db.SaveChangesAsync(ct);
            return Results.Ok(await s.DettaglioAziendaAsync(a.Id, ct));
        });

        api.MapPut("/aziende/{id:int}", async (int id, ModificaRequest req, AppDbContext db, EntitaService s, IVisibilitaContext vis, CancellationToken ct) =>
        {
            if (!TipoAziendaValida(req.Campi)) return Errore.Bad("Tipo Azienda non valido");
            var a = await s.CaricaAziendaAsync(id, ct);
            if (a is null) return Errore.NotFound();
            if (!await PermessiModifica.PuoModificareAsync(db, vis, EntitaCondivisibili.Azienda, id, ct)) return Errore.Forbidden();
            if (req.Version is not { } v) return Errore.Bad("Versione mancante");
            db.Entry(a).Property(x => x.Version).OriginalValue = v;
            var rif = await Riferimenti.LoadAsync(db, ct);
            await s.ApplicaAziendaAsync(a, req.Campi, rif, ct);
            await db.SaveChangesAsync(ct);
            return Results.Ok(await s.DettaglioAziendaAsync(a.Id, ct));
        });

        api.MapDelete("/aziende/{id:int}", async (int id, AppDbContext db, VisualizzazioniRecentiService recenti, CancellationToken ct) =>
        {
            var a = await db.Aziende.Include(x => x.Contatti).Include(x => x.ChiaviEsterne).FirstOrDefaultAsync(x => x.Id == id, ct);
            if (a is null) return Errore.NotFound();
            // I Contatti spariscono a cascata: anche i loro collegamenti contano per il blocco.
            var insieme = RelazioniEndpoints.Insieme.Azienda(a.Id, a.Contatti.Select(x => x.Id));
            if (await RelazioniEndpoints.CollegamentiInEntrataAsync(db, insieme, ct) is { } blocco) return Errore.Conflict(blocco);
            // Istantanea per il cestino: si legge prima di scollegare le relazioni, si salva con la cancellazione.
            var cestino = await CestinoRecordService.PreparaAziendeAsync(db, [a.Id], ct);
            await RelazioniEndpoints.ScollegaAsync(db, insieme, ancheInEntrata: false, ct);
            await recenti.RimuoviAsync(VisualizzazioniRecentiService.TipoAzienda, null, a.Id, ct);
            foreach (var contatto in a.Contatti)
                await recenti.RimuoviAsync(VisualizzazioniRecentiService.TipoContatto, null, contatto.Id, ct);
            await using var transazione = await db.Database.BeginTransactionAsync(ct);
            await CascataCancellazione.PulisciAsync(db, a.Id, a.Contatti.Select(x => x.Id).ToList(), ct);
            db.RecordNelCestino.AddRange(cestino);
            db.Aziende.Remove(a);
            await db.SaveChangesAsync(ct);
            await transazione.CommitAsync(ct);
            return Results.NoContent();
        }).RequireAuthorization(p => p.RequireRole(Ruoli.Admin));

        // Stesse regole della cancellazione singola (solo Admin, blocco sui collegamenti in entrata), su tutta la selezione.
        api.MapPost("/aziende/cancella-massa", async (BulkAziendeDeleteRequest req, AppDbContext db, QueryService qs,
            VisualizzazioniRecentiService recenti, HttpContext ctx, CancellationToken ct) =>
        {
            var ids = (await IdsAsync(EntitaTipo.Azienda, req.Selezione, qs, recenti, ctx.User.Id(), ct)).Distinct().ToList();
            if (ids.Count == 0) return Errore.Bad("Nessuna azienda selezionata");
            if (ids.Count > MassimoCancellazioneMassiva)
                return Errore.Bad($"Si possono eliminare al massimo {MassimoCancellazioneMassiva:N0} aziende per volta");

            var aziende = await db.Aziende.Include(x => x.Contatti).Include(x => x.ChiaviEsterne)
                .Where(x => ids.Contains(x.Id)).AsSplitQuery().ToListAsync(ct);
            if (aziende.Count != ids.Count) return Errore.NotFound("Una o più aziende non sono più disponibili");

            var contattiIds = aziende.SelectMany(a => a.Contatti).Select(c => c.Id).ToList();
            var insieme = new RelazioniEndpoints.Insieme(ids, contattiIds, []);
            if (await RelazioniEndpoints.CollegamentiInEntrataAsync(db, insieme, ct) is { } blocco) return Errore.Conflict(blocco);
            var cestino = await CestinoRecordService.PreparaAziendeAsync(db, ids, ct);
            await RelazioniEndpoints.ScollegaAsync(db, insieme, ancheInEntrata: false, ct);
            foreach (var a in aziende)
            {
                await recenti.RimuoviAsync(VisualizzazioniRecentiService.TipoAzienda, null, a.Id, ct);
                foreach (var contatto in a.Contatti)
                    await recenti.RimuoviAsync(VisualizzazioniRecentiService.TipoContatto, null, contatto.Id, ct);
            }
            await using var transazione = await db.Database.BeginTransactionAsync(ct);
            foreach (var a in aziende)
                await CascataCancellazione.PulisciAsync(db, a.Id, a.Contatti.Select(x => x.Id).ToList(), ct);
            db.RecordNelCestino.AddRange(cestino);
            db.Aziende.RemoveRange(aziende);
            await db.SaveChangesAsync(ct);
            await transazione.CommitAsync(ct);
            return Results.Ok(new { eliminati = aziende.Count, contattiEliminati = contattiIds.Count });
        }).RequireAuthorization(p => p.RequireRole(Ruoli.Admin));

        api.MapPost("/aziende/bulk-qualifica", async (BulkQualificaRequest req, AppDbContext db, QueryService qs,
            VisualizzazioniRecentiService recenti, RegoleValidazioneService regole, HttpContext ctx, IVisibilitaContext vis, CancellationToken ct) =>
        {
            var rif = await Riferimenti.LoadAsync(db, ct);
            var q = rif.Qualifica(req.Qualifica);
            if (q is null) return Errore.Bad($"Qualifica sconosciuta: {req.Qualifica}");
            // Fase 7: la qualifica si cambia in massa solo se il ruolo la può modificare.
            if (!(await LivelliCampi.PerUtenteAsync(db, vis, ct)).Modificabile(LivelliCampi.Azienda, "qualifica"))
                return Errore.Forbidden("Il campo Qualifica non è modificabile per il tuo ruolo");
            var ids = await IdsAsync(EntitaTipo.Azienda, req.Selezione, qs, recenti, ctx.User.Id(), ct);
            var modificate = 0;
            var modificabili = 0;
            foreach (var chunk in ids.Chunk(500))
            {
                // Solo le aziende che l'utente può modificare: le altre restano invariate e vengono contate come saltate.
                var permesse = PermessiModifica.Aziende(db, vis).Where(a => chunk.Contains(a.Id));
                modificabili += await permesse.CountAsync(ct);
                var aziende = await permesse.Where(a => a.QualificaId != q.Id).ToListAsync(ct);
                foreach (var a in aziende)
                {
                    a.QualificaId = q.Id;
                    var errori = new ErroriValidazione();
                    await regole.VerificaAziendaAsync(a, rif, errori, ct);
                    if (errori.Count > 0) throw new ValidazioneException(errori);
                }
                modificate += aziende.Count;
                await db.SaveChangesAsync(ct);
                db.ChangeTracker.Clear();
            }
            return Results.Ok(new { modificate, selezionate = ids.Count, saltate = ids.Count - modificabili });
        });

        // ---- Contatti
        api.MapGet("/contatti/{id:int}", async (int id, EntitaService s, VisualizzazioniRecentiService recenti, HttpContext ctx, CancellationToken ct) =>
        {
            var dettaglio = await s.DettaglioContattoAsync(id, ct);
            if (dettaglio is null) return Errore.NotFound();
            await recenti.RegistraAsync(ctx.User.Id(), VisualizzazioniRecentiService.TipoContatto, null, id, ct);
            return Results.Ok(dettaglio);
        });

        api.MapPost("/contatti", async (NuovoContattoRequest req, AppDbContext db, EntitaService s, AzioneService azioni, IVisibilitaContext vis, CancellationToken ct) =>
        {
            if (!await db.Aziende.AnyAsync(a => a.Id == req.AziendaId, ct)) return Errore.Bad("Azienda inesistente");
            if (!await PermessiModifica.PuoModificareAsync(db, vis, EntitaCondivisibili.Azienda, req.AziendaId, ct)) return Errore.Forbidden();
            var rif = await Riferimenti.LoadAsync(db, ct);
            var c = new Contatto { AziendaId = req.AziendaId };
            await s.ApplicaContattoAsync(c, req.Campi, rif, ct);
            var primo = !await db.Contatti.AnyAsync(x => x.AziendaId == req.AziendaId, ct);
            c.Principale = primo;
            await azioni.ApplicaOrigineAsync(req.AzioneContesto, "contatto", null, ct);
            db.Contatti.Add(c);
            await db.SaveChangesAsync(ct);
            if (!primo && req.Campi.TryGetValue("principale", out var p) && p is "true") await s.ImpostaPrincipaleAsync(c, ct);
            return Results.Ok(await s.DettaglioContattoAsync(c.Id, ct));
        });

        api.MapPut("/contatti/{id:int}", async (int id, ModificaRequest req, AppDbContext db, EntitaService s, IVisibilitaContext vis, CancellationToken ct) =>
        {
            var c = await db.Contatti.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (c is null) return Errore.NotFound();
            // Il Contatto eredita i permessi dalla sua Azienda.
            if (!await PermessiModifica.PuoModificareAsync(db, vis, EntitaCondivisibili.Azienda, c.AziendaId, ct)) return Errore.Forbidden();
            if (req.Version is not { } v) return Errore.Bad("Versione mancante");
            db.Entry(c).Property(x => x.Version).OriginalValue = v;
            var rif = await Riferimenti.LoadAsync(db, ct);
            await s.ApplicaContattoAsync(c, req.Campi, rif, ct);
            await db.SaveChangesAsync(ct);
            if (req.Campi.TryGetValue("principale", out var p) && p is "true" && !c.Principale) await s.ImpostaPrincipaleAsync(c, ct);
            return Results.Ok(await s.DettaglioContattoAsync(c.Id, ct));
        });

        api.MapPost("/contatti/{id:int}/email-escludi", async (int id, EscludiEmailRequest req, AppDbContext db,
            EntitaService s, IVisibilitaContext vis, RegistroArricchimenti registro, JobWorker worker, HttpContext ctx, CancellationToken ct) =>
        {
            var c = await db.Contatti.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (c is null) return Errore.NotFound();
            if (!await PermessiModifica.PuoModificareAsync(db, vis, EntitaCondivisibili.Azienda, c.AziendaId, ct)) return Errore.Forbidden();
            if (!(await LivelliCampi.PerUtenteAsync(db, vis, ct)).Modificabile(LivelliCampi.Contatto, "email"))
                return Errore.Forbidden("Il campo Email non è modificabile per il tuo ruolo");
            if (req.Version is not { } v) return Errore.Bad("Versione mancante");
            if (string.IsNullOrWhiteSpace(c.Email)) return Errore.Bad("Il contatto non ha un'email da escludere");

            db.Entry(c).Property(x => x.Version).OriginalValue = v;
            await s.EscludiEmailAsync(c, ctx.User.Id(), ct);
            await db.SaveChangesAsync(ct);
            if (registro.Trova(OrigineJob.TipoIndovinaEmail) is { } arr)
            {
                await ArricchimentoEndpoints.CreaJobAsync(db, arr, [c.Id], ctx.User.Id(),
                    "Indovina email dopo esclusione manuale", null, OrigineJob.EmailEsclusaAutomatico, ct);
                worker.Sveglia();
            }
            return Results.Ok(await s.DettaglioContattoAsync(c.Id, ct));
        });

        api.MapPost("/aziende/contatti/identifica-principale", async (IdentificaPrincipaleRequest req, AppDbContext db, EntitaService s, IVisibilitaContext vis, CancellationToken ct) =>
        {
            var a = await db.Aziende.AsNoTracking().FirstOrDefaultAsync(x => x.CrmKey == req.CrmKey, ct);
            if (a is null) return Errore.NotFound("Azienda non trovata");
            if (!await PermessiModifica.PuoModificareAsync(db, vis, EntitaCondivisibili.Azienda, a.Id, ct)) return Errore.Forbidden();
            if (!(await LivelliCampi.PerUtenteAsync(db, vis, ct)).Modificabile(LivelliCampi.Contatto, "principale"))
                return Errore.Forbidden("Il campo Principale non è modificabile per il tuo ruolo");
            var candidato = await s.IdentificaPrincipaleAsync(a.Id, ct);
            if (candidato is null) return Results.Ok(new { principale = (int?)null, messaggio = "Nessun contatto per questa azienda." });
            // Controlla se il candidato è già principale (caso in cui era già stato identificato).
            var c = await db.Contatti.FirstOrDefaultAsync(x => x.Id == candidato.Value, ct);
            if (c is not null && c.Principale)
                return Results.Ok(new { principale = candidato.Value, messaggio = "Il principale era già identificato." });
            await s.ImpostaPrincipaleAsync(c!, ct);
            return Results.Ok(new { principale = candidato.Value, messaggio = $"Contatto principale identificato: {c!.NomeCompleto}" });
        });

        api.MapPost("/contatti/{id:int}/principale", async (int id, AppDbContext db, EntitaService s, IVisibilitaContext vis, CancellationToken ct) =>
        {
            var c = await db.Contatti.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (c is null) return Errore.NotFound();
            if (!await PermessiModifica.PuoModificareAsync(db, vis, EntitaCondivisibili.Azienda, c.AziendaId, ct)) return Errore.Forbidden();
            if (!(await LivelliCampi.PerUtenteAsync(db, vis, ct)).Modificabile(LivelliCampi.Contatto, "principale"))
                return Errore.Forbidden("Il campo Principale non è modificabile per il tuo ruolo");
            if (!c.Principale) await s.ImpostaPrincipaleAsync(c, ct);
            return Results.Ok(await s.DettaglioContattoAsync(c.Id, ct));
        });

        api.MapPost("/contatti/cancella-massa", async (BulkContattiDeleteRequest req, AppDbContext db, QueryService qs,
            VisualizzazioniRecentiService recenti, IVisibilitaContext vis, HttpContext ctx, CancellationToken ct) =>
        {
            var ids = (await IdsAsync(EntitaTipo.Contatto, req.Selezione, qs, recenti, ctx.User.Id(), ct)).Distinct().ToList();
            if (ids.Count == 0) return Errore.Bad("Nessun contatto selezionato");

            var contatti = await db.Contatti.Where(x => ids.Contains(x.Id)).ToListAsync(ct);
            if (contatti.Count != ids.Count) return Errore.NotFound("Uno o più contatti non sono più disponibili");

            var aziende = contatti.Select(x => x.AziendaId).Distinct().ToList();
            var aziendeModificabili = await PermessiModifica.Aziende(db, vis)
                .Where(x => aziende.Contains(x.Id))
                .Select(x => x.Id)
                .ToListAsync(ct);
            if (aziendeModificabili.Count != aziende.Count) return Errore.Forbidden();

            var (correlati, errore) = await RecordCorrelatiAsync(db, vis, ids, ct);
            if (errore is not null) return errore;
            await RimuoviContattiAsync(db, recenti, contatti, correlati, ct);
            return Results.Ok(new { eliminati = contatti.Count, recordCorrelatiEliminati = correlati.Count });
        });

        api.MapDelete("/contatti/{id:int}", (int id, AppDbContext db, VisualizzazioniRecentiService recenti, IVisibilitaContext vis, CancellationToken ct) =>
            CancellaContattoAsync(id, db, recenti, vis, ct));

        api.MapPost("/contatti/{id:int}/cancella-gdpr", async (int id, AppDbContext db, EntitaService s, VisualizzazioniRecentiService recenti, BlackListService bl, IVisibilitaContext vis, CancellationToken ct) =>
        {
            var c = await db.Contatti.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (c is null) return Errore.NotFound();
            // Fase 7: la cancellazione toglie email e telefono: serve poterli modificare.
            var livelli = await LivelliCampi.PerUtenteAsync(db, vis, ct);
            if (!livelli.Modificabile(LivelliCampi.Contatto, "email") || !livelli.Modificabile(LivelliCampi.Contatto, "telefono"))
                return Errore.Forbidden("Email e telefono non sono modificabili per il tuo ruolo: la cancellazione GDPR non è consentita");
            await recenti.RimuoviAsync(VisualizzazioniRecentiService.TipoContatto, null, c.Id, ct);
            // La proiezione HMAC si registra con la chiave che sta per sparire e resta
            // invalicabile per un nuovo consenso.
            await using var transazione = await db.Database.BeginTransactionAsync(ct);
            await bl.AggiungiOptOutAsync(c.Email, OrigineBlackList.CancellazioneGdpr, ct: ct);
            await s.CancellaGdprAsync(c, ct);
            // Se il contatto (o la sua azienda) è nel cestino, anche quell'istantanea contiene i suoi dati.
            await CestinoRecordService.DimenticaContattoAsync(db, c.Id, ct);
            await transazione.CommitAsync(ct);
            return Results.NoContent();
        }).RequireAuthorization(p => p.RequireRole(Ruoli.Admin));

        // ---- Storico
        // Lo storico di un record non visibile non deve rivelarne nemmeno l'esistenza: 404 come per il dettaglio.
        api.MapGet("/aziende/{id:int}/storico", async (int id, string? campo, string? utente, DateTime? da, DateTime? a, int? page,
            AppDbContext db, IVisibilitaContext vis, CancellationToken ct) =>
            await db.Aziende.AnyAsync(x => x.Id == id, ct)
                ? await Storico(db, vis, db.Storico.Where(s => s.AziendaId == id || (s.Entita == nameof(Azienda) && s.EntitaId == id)),
                    campo, utente, da, a, page ?? 1, ct)
                : Errore.NotFound());

        api.MapGet("/contatti/{id:int}/storico", async (int id, string? campo, string? utente, DateTime? da, DateTime? a, int? page,
            AppDbContext db, IVisibilitaContext vis, CancellationToken ct) =>
            await db.Contatti.AnyAsync(x => x.Id == id, ct)
                ? await Storico(db, vis, db.Storico.Where(s => s.Entita == nameof(Contatto) && s.EntitaId == id), campo, utente, da, a, page ?? 1, ct)
                : Errore.NotFound());
    }

    private static bool TipoAziendaValida(Dictionary<string, string?> campi) =>
        !campi.TryGetValue("tipoAzienda", out var valore) || string.IsNullOrWhiteSpace(valore) || TipoAziendaParser.TryParse(valore, out _);

    private static async Task<IResult> Esegui(EntitaTipo e, EntityQuery q, QueryService qs,
        VisualizzazioniRecentiService recenti, string utenteId, CancellationToken ct)
    {
        IReadOnlyList<int>? ordineRecenti = null;
        if (q.Recenti)
        {
            ordineRecenti = await recenti.IdsAsync(utenteId, e == EntitaTipo.Azienda
                ? VisualizzazioniRecentiService.TipoAzienda : VisualizzazioniRecentiService.TipoContatto, null, ct);
            q = q with
            {
                Ids = q.Ids is { } selezionati
                    ? selezionati.Intersect(ordineRecenti).ToList()
                    : ordineRecenti.ToList(),
            };
        }
        return Results.Ok(await qs.EseguiAsync(e, q, ordineRecenti, ct));
    }

    public static Task<List<int>> IdsAsync(EntitaTipo e, SelezioneRequest sel, QueryService qs, CancellationToken ct) =>
        IdsAsync(e, sel, qs, null, null, ct);

    /// <summary>
    /// Cancella un contatto con le stesse regole dell'interfaccia: permesso di modifica sull'azienda, cancellazione dei
    /// record che puntano al contatto (<see cref="RecordCorrelatiAsync"/>), pulizia a cascata nella transazione.
    /// Usato dalla rotta interna e da /api/v1.
    /// </summary>
    public static async Task<IResult> CancellaContattoAsync(int id, AppDbContext db, VisualizzazioniRecentiService recenti, IVisibilitaContext vis, CancellationToken ct)
    {
        var c = await db.Contatti.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return Errore.NotFound();
        if (!await PermessiModifica.PuoModificareAsync(db, vis, EntitaCondivisibili.Azienda, c.AziendaId, ct)) return Errore.Forbidden();
        var (correlati, errore) = await RecordCorrelatiAsync(db, vis, [c.Id], ct);
        if (errore is not null) return errore;
        await RimuoviContattiAsync(db, recenti, [c], correlati, ct);
        return Results.NoContent();
    }

    /// <summary>Record eliminabili in una sola cancellazione massiva: oltre si rifiuta, per non svuotare il CRM per errore.</summary>
    public const int MassimoCancellazioneMassiva = 5_000;

    /// <summary>Massimo di record correlati cancellati insieme ai contatti: oltre si rifiuta, per non svuotare il CRM per errore.</summary>
    public const int MassimoRecordCorrelati = 5_000;

    /// <summary>
    /// I record di oggetti (Attività, Opportunità, Lead, oggetti custom) che puntano ai contatti da cancellare, anche
    /// indirettamente (un'Attività collegata a un'Opportunità del contatto): spariscono con i contatti. Errore 403 se
    /// l'utente non può modificarli tutti (anche quelli che non vede), 409 se un'Azienda o un Contatto che resta punta
    /// a uno di loro o ai contatti stessi.
    /// </summary>
    public static async Task<(List<RecordOggetto> Record, IResult? Errore)> RecordCorrelatiAsync(AppDbContext db, IVisibilitaContext vis,
        IReadOnlyCollection<int> contattiIds, CancellationToken ct)
    {
        var contatti = contattiIds.ToArray();
        var ids = new HashSet<int>();
        while (true)
        {
            var noti = ids.ToArray();
            var nuovi = (await db.RelazioniOggetto.AsNoTracking()
                    .Where(x => x.SorgenteRecordId != null
                        && ((x.DestinazioneContattoId != null && contatti.Contains(x.DestinazioneContattoId.Value))
                            || (x.DestinazioneRecordId != null && noti.Contains(x.DestinazioneRecordId.Value))))
                    .Select(x => x.SorgenteRecordId!.Value).Distinct().ToListAsync(ct))
                .Where(ids.Add).ToList();
            if (nuovi.Count == 0) break;
            if (ids.Count > MassimoRecordCorrelati)
                return ([], Errore.Bad($"Troppi record collegati da cancellare insieme ai contatti (oltre {MassimoRecordCorrelati:N0})"));
        }

        var elenco = ids.ToArray();
        var modificabili = new List<RecordOggetto>();
        foreach (var chunk in elenco.Chunk(500))
            modificabili.AddRange(await PermessiModifica.Oggetti(db, vis).Where(r => chunk.Contains(r.Id)).ToListAsync(ct));
        if (modificabili.Count != elenco.Length)
            // Messaggio generico: il numero rivelerebbe record che l'utente non vede.
            return ([], Errore.Forbidden("Il contatto ha record collegati (es. attività o opportunità) che non puoi modificare: chiedi al proprietario o a un Admin"));

        var insieme = new RelazioniEndpoints.Insieme([], contatti, elenco);
        if (await RelazioniEndpoints.CollegamentiInEntrataAsync(db, insieme, ct) is { } blocco) return ([], Errore.Conflict(blocco));
        return (modificabili, null);
    }

    /// <summary>Cancella i contatti e i loro record correlati (da <see cref="RecordCorrelatiAsync"/>) in un'unica transazione.</summary>
    private static async Task RimuoviContattiAsync(AppDbContext db, VisualizzazioniRecentiService recenti, IReadOnlyCollection<Contatto> contatti,
        IReadOnlyCollection<RecordOggetto> correlati, CancellationToken ct)
    {
        var contattiIds = contatti.Select(c => c.Id).ToList();
        var insieme = new RelazioniEndpoints.Insieme([], contattiIds, correlati.Select(r => r.Id).ToList());
        var cestino = await CestinoRecordService.PreparaContattiAsync(db, contattiIds, insieme.Record, ct);
        await RelazioniEndpoints.ScollegaAsync(db, insieme, ancheInEntrata: false, ct);
        foreach (var c in contatti) await recenti.RimuoviAsync(VisualizzazioniRecentiService.TipoContatto, null, c.Id, ct);
        foreach (var r in correlati) await recenti.RimuoviAsync(VisualizzazioniRecentiService.TipoOggetto, r.OggettoCustomId, r.Id, ct);
        await using var transazione = await db.Database.BeginTransactionAsync(ct);
        await CascataCancellazione.PulisciAsync(db, null, contattiIds, ct);
        await CascataCancellazione.PulisciRecordAsync(db, correlati.Select(r => r.Id).ToList(), ct);
        db.RecordNelCestino.AddRange(cestino);
        db.RecordOggetto.RemoveRange(correlati);
        db.Contatti.RemoveRange(contatti);
        await db.SaveChangesAsync(ct);
        await transazione.CommitAsync(ct);
    }

    public static async Task<List<int>> IdsAsync(EntitaTipo e, SelezioneRequest sel, QueryService qs,
        VisualizzazioniRecentiService? recenti, string? utenteId, CancellationToken ct)
    {
        if (sel.Ids is { Count: > 0 } ids && sel.Query is null) return await qs.IdsVisibiliAsync(e, ids, ct);
        if (sel.Query is null) throw new QueryException("Selezione vuota");
        var query = sel.Query with { Ids = sel.Ids is { Count: > 0 } ? sel.Ids : null };
        if (query.Recenti)
        {
            if (recenti is null || string.IsNullOrWhiteSpace(utenteId))
                return [];
            var recentiIds = await recenti.IdsAsync(utenteId, e == EntitaTipo.Azienda
                ? VisualizzazioniRecentiService.TipoAzienda : VisualizzazioniRecentiService.TipoContatto, null, ct);
            query = query with
            {
                Ids = query.Ids is { } selezionati
                    ? selezionati.Intersect(recentiIds).ToList()
                    : recentiIds,
            };
        }
        return await qs.IdsAsync(e, query, ct);
    }

    internal static async Task<IResult> Storico(AppDbContext db, IVisibilitaContext vis, IQueryable<StoricoModifica> q, string? campo, string? utente,
        DateTime? da, DateTime? a, int page, CancellationToken ct)
    {
        q = await EscludiCampiNascostiAsync(db, vis, q, ct);
        var campi = await q.Select(s => s.Campo).Distinct().ToListAsync(ct);
        if (!string.IsNullOrWhiteSpace(campo)) q = q.Where(s => s.Campo == campo);
        if (!string.IsNullOrWhiteSpace(utente)) q = q.Where(s => s.UtenteId == utente);
        if (da is { } d) q = q.Where(s => s.Data >= d.Date);
        if (a is { } x) q = q.Where(s => s.Data < x.Date.AddDays(1));
        const int size = 100;
        var total = await q.CountAsync(ct);
        var rows = await q.OrderByDescending(s => s.Data).ThenByDescending(s => s.Id).Skip((Math.Max(page, 1) - 1) * size).Take(size)
            .ToListAsync(ct);
        var contatti = rows.Where(r => r.Entita == nameof(Contatto)).Select(r => r.EntitaId).Distinct().ToList();
        var nomi = await db.Contatti.Where(c => contatti.Contains(c.Id))
            .Select(c => new { c.Id, Nome = c.Nome + (c.Cognome == null ? "" : " " + c.Cognome) }).ToDictionaryAsync(c => c.Id, c => c.Nome, ct);
        // Un valore di relazione nello storico riporta il nome del record collegato: se quel record non è visibile, non si mostra.
        // Chi vede tutto (Admin) non ha nulla da nascondere: la redazione riguarda solo i record non visibili a chi legge.
        var defs = vis.Filtra ? await DefinizioniPerStoricoAsync(db, rows, ct) : [];
        var oggettoDi = vis.Filtra ? await OggettoDiRecordAsync(db, rows, ct) : new Dictionary<int, int>();
        var nascosti = vis.Filtra ? await DestinazioniNonVisibiliAsync(db, rows, defs, oggettoDi, ct) : new HashSet<(string Tipo, int Id)>();
        var customIds = rows.Where(r => r.Entita == nameof(RecordOggetto)).Select(r => r.EntitaId).Distinct().ToList();
        var titoli = await db.RecordOggetto.Where(r => customIds.Contains(r.Id))
            .ToDictionaryAsync(r => r.Id, r => r.Titolo, ct);
        return Results.Ok(new
        {
            total,
            campi = campi.Order().ToList(),
            rows = rows.Select(r => new StoricoDto(r.Id, r.Entita, r.EntitaId, r.Operazione.ToString(), r.Campo,
                Mostra(vis, r, r.ValoreVecchio, defs, oggettoDi, nascosti), Mostra(vis, r, r.ValoreNuovo, defs, oggettoDi, nascosti),
                r.UtenteId, r.Data, r.Origine.ToString(), r.OrigineId,
                r.Entita == nameof(Contatto) ? nomi.GetValueOrDefault(r.EntitaId, $"Contatto #{r.EntitaId.ToString(CultureInfo.InvariantCulture)}")
                    : r.Entita == nameof(RecordOggetto) ? titoli.GetValueOrDefault(r.EntitaId, $"Record #{r.EntitaId.ToString(CultureInfo.InvariantCulture)}") : null,
                r.Livello)),
        });
    }

    /// <summary>
    /// Fase 7: lo storico non riporta le modifiche ai campi nascosti per il ruolo di chi legge, né il loro nome nel filtro «campo».
    /// Per gli oggetti custom la regola è per nome di campo, senza distinguere l'oggetto: più restrittiva, mai meno.
    /// </summary>
    private static async Task<IQueryable<StoricoModifica>> EscludiCampiNascostiAsync(AppDbContext db, IVisibilitaContext vis,
        IQueryable<StoricoModifica> q, CancellationToken ct)
    {
        var livelli = await LivelliCampi.PerUtenteAsync(db, vis, ct);
        if (!livelli.Restretti) return q;
        var azienda = livelli.ChiaviNascoste(LivelliCampi.Azienda).Select(LivelliCampi.CampoStorico).ToArray();
        var contatto = livelli.ChiaviNascoste(LivelliCampi.Contatto).Select(LivelliCampi.CampoStorico).ToArray();
        var custom = livelli.ChiaviNascosteOggetti().SelectMany(c => new[] { c, $"custom.{c}" }).ToArray();
        return q.Where(s => !(s.Entita == nameof(Azienda) && azienda.Contains(s.Campo))
            && !(s.Entita == nameof(Contatto) && contatto.Contains(s.Campo))
            && !(s.Entita == nameof(RecordOggetto) && custom.Contains(s.Campo)));
    }

    private static readonly Regex IdNelValore = new(@"\(#(\d+)\)\s*$");

    /// <summary>Chiave della relazione e direzione di un campo di storico («relazione.x» o «relazione-inversa.x»).</summary>
    private static (string Chiave, bool Inversa)? RelazioneDi(string campo) =>
        campo.StartsWith("relazione-inversa.", StringComparison.Ordinal) ? (campo["relazione-inversa.".Length..], true)
        : campo.StartsWith("relazione.", StringComparison.Ordinal) ? (campo["relazione.".Length..], false)
        : null;

    private static async Task<List<DefinizioneRelazione>> DefinizioniPerStoricoAsync(AppDbContext db, List<StoricoModifica> rows, CancellationToken ct)
    {
        var chiavi = rows.Select(r => RelazioneDi(r.Campo)?.Chiave).OfType<string>().Distinct().ToList();
        return chiavi.Count == 0 ? [] : await db.DefinizioniRelazione.AsNoTracking().Where(d => chiavi.Contains(d.Chiave)).ToListAsync(ct);
    }

    /// <summary>Oggetto custom dei record citati dallo storico: serve a identificare la relazione giusta (la chiave non è unica).</summary>
    private static async Task<Dictionary<int, int>> OggettoDiRecordAsync(AppDbContext db, List<StoricoModifica> rows, CancellationToken ct)
    {
        var ids = rows.Where(r => r.Entita == nameof(RecordOggetto)).Select(r => r.EntitaId).Distinct().ToList();
        return ids.Count == 0 ? [] : await db.RecordOggetto.AsNoTracking().Where(x => ids.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.OggettoCustomId, ct);
    }

    /// <summary>
    /// Tipo e Id del record collegato indicato da un valore di storico. La relazione si riconosce da chiave, tipo e
    /// oggetto del record che ha generato la riga; se non si riconosce in modo univoco il valore viene nascosto.
    /// </summary>
    private static (string Tipo, int Id)? DestinazioneDi(StoricoModifica r, string? valore, List<DefinizioneRelazione> defs, Dictionary<int, int> oggettoDi)
    {
        if (RelazioneDi(r.Campo) is not { } rel || valore is null) return null;
        var m = IdNelValore.Match(valore);
        if (!m.Success || !int.TryParse(m.Groups[1].ValueSpan, CultureInfo.InvariantCulture, out var id)) return ("?", 0);
        var tipoRiga = r.Entita == nameof(RecordOggetto) ? EntitaCondivisibili.Oggetto
            : r.Entita == nameof(Azienda) ? EntitaCondivisibili.Azienda : "contatto";
        var oggettoRiga = r.Entita == nameof(RecordOggetto) && oggettoDi.TryGetValue(r.EntitaId, out var o) ? o : -1;
        var candidati = defs.Where(d => d.Chiave == rel.Chiave && (rel.Inversa
            ? d.DestinazioneTipo == tipoRiga && (tipoRiga != EntitaCondivisibili.Oggetto || d.DestinazioneOggettoId == oggettoRiga)
            : d.SorgenteTipo == tipoRiga && (tipoRiga != EntitaCondivisibili.Oggetto || d.SorgenteOggettoId == oggettoRiga))).ToList();
        if (candidati.Count != 1) return ("?", 0);
        var def = candidati[0];
        return (rel.Inversa ? def.SorgenteTipo : def.DestinazioneTipo, id);
    }

    private static async Task<HashSet<(string Tipo, int Id)>> DestinazioniNonVisibiliAsync(AppDbContext db, List<StoricoModifica> rows,
        List<DefinizioneRelazione> defs, Dictionary<int, int> oggettoDi, CancellationToken ct)
    {
        var richieste = rows.SelectMany(r => new[] { DestinazioneDi(r, r.ValoreVecchio, defs, oggettoDi), DestinazioneDi(r, r.ValoreNuovo, defs, oggettoDi) })
            .OfType<(string Tipo, int Id)>().Where(x => x.Tipo != "?").Distinct().ToList();
        var nascosti = new HashSet<(string, int)>();
        foreach (var gruppo in richieste.GroupBy(x => x.Tipo))
        {
            var ids = gruppo.Select(x => x.Id).ToList();
            var visibili = gruppo.Key switch
            {
                EntitaCondivisibili.Azienda => await db.Aziende.AsNoTracking().Where(a => ids.Contains(a.Id)).Select(a => a.Id).ToListAsync(ct),
                "contatto" => await db.Contatti.AsNoTracking().Where(c => ids.Contains(c.Id)).Select(c => c.Id).ToListAsync(ct),
                _ => await db.RecordOggetto.AsNoTracking().Where(x => ids.Contains(x.Id)).Select(x => x.Id).ToListAsync(ct),
            };
            foreach (var id in ids.Except(visibili)) nascosti.Add((gruppo.Key, id));
        }
        return nascosti;
    }

    private static string? Mostra(IVisibilitaContext vis, StoricoModifica r, string? valore, List<DefinizioneRelazione> defs,
        Dictionary<int, int> oggettoDi, HashSet<(string Tipo, int Id)> nascosti)
    {
        if (!vis.Filtra || DestinazioneDi(r, valore, defs, oggettoDi) is not { } d) return valore;
        return d.Tipo == "?" || nascosti.Contains(d) ? "Record non visibile" : valore;
    }
}
