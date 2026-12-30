using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Entita;
using AntiCrm.Api.Features.Sicurezza;
using AntiCrm.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Odoo;

public sealed record ConfigOdooRequest(string? Url, string? Database, List<CampoOdoo>? Campi, bool? MostraNellaScheda,
    bool? ScritturaAbilitata, List<MappaCampoOdoo>? Mappature);
public sealed record CredenzialiOdooRequest(string? Login, string? Chiave);
/// <summary>Scrittura verso Odoo: partner da aggiornare (nullo = creare), write_date letto nel confronto, campi scelti.
/// Per l'azienda: creazione del Contatto principale, note in coda al partner, campi del Contatto principale già in Odoo.</summary>
public sealed record AggiornaOdooRequest(int? PartnerId, string? WriteDate, List<string>? Campi, bool CreaContattoPrincipale = false,
    bool ScriviNote = false, List<string>? CampiContatto = null, string? ContattoWriteDate = null);

public static class OdooEndpoints
{
    public static void MapOdoo(this IEndpointRouteBuilder app)
    {
        // Scheda azienda: la lettura dell'azienda passa dai filtri di visibilità di AppDbContext, come il dettaglio.
        app.MapGet("/api/aziende/{id:int}/odoo", async (int id, AppDbContext db, OdooClient client, OdooStore store, IVisibilitaContext vis, HttpContext ctx, CancellationToken ct) =>
        {
            var azienda = await db.Aziende.AsNoTracking().Where(a => a.Id == id).Select(a => new { a.PartitaIva }).FirstOrDefaultAsync(ct);
            if (azienda is null) return Errore.NotFound();
            if (KeyNormalizer.PartitaIva(azienda.PartitaIva) is not { } piva) return Results.Ok(new RisultatoOdoo(StatoOdoo.SenzaPiva));
            var esito = await client.CercaAziendaAsync(ctx.User.Id(), piva, ct);
            return Results.Ok(esito with { Scrivibile = await ScrivibileAsync(store, db, vis, SorgentiOdoo.Azienda, id, ct) });
        }).RequireAuthorization();

        // Scheda contatto: la persona si cerca per email, come l'azienda per P.IVA. Stessi filtri di visibilità del contatto.
        app.MapGet("/api/contatti/{id:int}/odoo", async (int id, AppDbContext db, OdooClient client, OdooStore store, IVisibilitaContext vis, HttpContext ctx, CancellationToken ct) =>
        {
            var contatto = await db.Contatti.AsNoTracking().Where(c => c.Id == id).Select(c => new { c.Email, c.AziendaId }).FirstOrDefaultAsync(ct);
            if (contatto is null) return Errore.NotFound();
            if (string.IsNullOrWhiteSpace(contatto.Email)) return Results.Ok(new RisultatoOdoo(StatoOdoo.SenzaEmail));
            var esito = await client.CercaPersonaAsync(ctx.User.Id(), contatto.Email.Trim(), ct);
            return Results.Ok(esito with { Scrivibile = await ScrivibileAsync(store, db, vis, SorgentiOdoo.Contatto, contatto.AziendaId, ct) });
        }).RequireAuthorization();

        // Confronto e scrittura. Il confronto è in sola lettura; la scrittura richiede di poter modificare il record.
        app.MapGet("/api/aziende/{id:int}/odoo/confronto", async (int id, int? partnerId, AppDbContext db, OdooStore store, OdooClient client, IVisibilitaContext vis, HttpContext ctx, CancellationToken ct) =>
        {
            var contesto = await ContestoAziendaAsync(id, db, store, await LivelliCampi.PerUtenteAsync(db, vis, ct), ct);
            if (contesto is null) return Errore.NotFound();
            if (contesto.Chiave.Length == 0) return Errore.Bad("L'azienda non ha la Partita IVA: senza non si può cercare il partner in Odoo");
            return await Protetto(ct, async () => Results.Ok(await client.ConfrontaAsync(ctx.User.Id(), contesto, partnerId, ct)));
        }).RequireAuthorization();

        app.MapPost("/api/aziende/{id:int}/odoo/aggiorna", async (int id, AggiornaOdooRequest r, AppDbContext db, OdooStore store, OdooClient client, IVisibilitaContext vis, HttpContext ctx, CancellationToken ct) =>
        {
            var contesto = await ContestoAziendaAsync(id, db, store, await LivelliCampi.PerUtenteAsync(db, vis, ct), ct);
            if (contesto is null) return Errore.NotFound();
            if (!await PermessiModifica.PuoModificareAsync(db, vis, EntitaCondivisibili.Azienda, id, ct)) return Errore.Forbidden();
            return await ScriviAsync(db, client, ctx.User.Id(), SorgentiOdoo.Azienda, id, id, contesto, r, ct);
        }).RequireAuthorization();

        app.MapGet("/api/contatti/{id:int}/odoo/confronto", async (int id, int? partnerId, AppDbContext db, OdooStore store, OdooClient client, IVisibilitaContext vis, HttpContext ctx, CancellationToken ct) =>
        {
            var contesto = await ContestoContattoAsync(id, db, store, await LivelliCampi.PerUtenteAsync(db, vis, ct), ct);
            if (contesto is null) return Errore.NotFound();
            if (contesto.Chiave.Length == 0) return Errore.Bad("Il contatto non ha email: senza non si può cercare la persona in Odoo");
            return await Protetto(ct, async () => Results.Ok(await client.ConfrontaAsync(ctx.User.Id(), contesto, partnerId, ct)));
        }).RequireAuthorization();

        app.MapPost("/api/contatti/{id:int}/odoo/aggiorna", async (int id, AggiornaOdooRequest r, AppDbContext db, OdooStore store, OdooClient client, IVisibilitaContext vis, HttpContext ctx, CancellationToken ct) =>
        {
            var contesto = await ContestoContattoAsync(id, db, store, await LivelliCampi.PerUtenteAsync(db, vis, ct), ct);
            if (contesto is null) return Errore.NotFound();
            var aziendaId = await db.Contatti.AsNoTracking().Where(c => c.Id == id).Select(c => c.AziendaId).FirstAsync(ct);
            if (!await PermessiModifica.PuoModificareAsync(db, vis, EntitaCondivisibili.Azienda, aziendaId, ct)) return Errore.Forbidden();
            return await ScriviAsync(db, client, ctx.User.Id(), SorgentiOdoo.Contatto, id, aziendaId, contesto, r, ct);
        }).RequireAuthorization();

        // Configurazione di istanza (Setup › Odoo): nessun segreto, la chiave è personale.
        var admin = app.MapGroup("/api/admin/odoo").RequireAuthorization(p => p.RequireRole(Ruoli.Admin));

        admin.MapGet("", async (OdooStore store, CancellationToken ct) => Results.Ok(await store.ConfigAsync(ct)));

        admin.MapPut("", async (ConfigOdooRequest r, OdooStore store, CancellationToken ct) =>
        {
            var attuale = await store.ConfigAsync(ct);
            var nuova = new ConfigOdoo(
                r.Url?.Trim() is { Length: > 0 } url ? url : null,
                r.Database?.Trim() is { Length: > 0 } db ? db : null,
                r.Campi ?? attuale.Campi,
                r.MostraNellaScheda ?? attuale.MostraNellaScheda,
                r.ScritturaAbilitata ?? attuale.ScritturaAbilitata,
                r.Mappature ?? attuale.Mappature);
            // Indirizzo e database vanno entrambi impostati, oppure entrambi vuoti per disattivare l'integrazione.
            if ((nuova.Url is null) != (nuova.Database is null))
                return Errore.Bad("Indirizzo e database di Odoo vanno impostati insieme");
            if (OdooStore.ValidaConfig(nuova) is { } errore) return Errore.Bad(errore);
            await store.SalvaConfigAsync(nuova, ct);
            return Results.Ok(nuova);
        });

        admin.MapPost("/prova", async (OdooClient client, HttpContext ctx, CancellationToken ct) =>
            Results.Ok(await client.ProvaAsync(ctx.User.Id(), ct)));

        // Controlla su Odoo che i campi mappati esistano, siano scrivibili e testuali.
        admin.MapPost("/mappature/verifica", async (OdooClient client, HttpContext ctx, CancellationToken ct) =>
            await Protetto(ct, async () => Results.Ok(new { problemi = await client.VerificaMappatureAsync(ctx.User.Id(), ct) })));

        // Credenziali personali (Impostazioni › Odoo): login e chiave API dell'utente corrente.
        var personale = app.MapGroup("/api/auth/odoo").RequireAuthorization();

        personale.MapGet("", async (HttpContext ctx, OdooStore store, CancellationToken ct) =>
        {
            var stato = await store.StatoUtenteAsync(ctx.User.Id(), ct);
            var configurata = (await store.ConfigAsync(ct)).Configurata;
            return Results.Ok(new { stato.Login, stato.ChiaveMascherata, configurata });
        });

        personale.MapPut("", async (CredenzialiOdooRequest r, HttpContext ctx, OdooStore store, OdooClient client, CancellationToken ct) =>
        {
            var cfg = await store.ConfigAsync(ct);
            if (!cfg.Configurata) return Errore.Bad("L'amministratore deve prima configurare Odoo");
            if (string.IsNullOrWhiteSpace(r.Login)) return Errore.Bad("Inserisci il login Odoo");
            if (string.IsNullOrWhiteSpace(r.Chiave)) return Errore.Bad("Inserisci la chiave API generata in Odoo");

            // Le credenziali si accettano solo se Odoo le riconosce: niente chiavi salvate che poi falliscono in silenzio.
            var prova = await client.VerificaAsync(cfg, r.Login.Trim(), r.Chiave.Trim(), ct);
            if (!prova.Ok) return Errore.Bad(prova.Messaggio);

            await store.SalvaCredenzialiAsync(ctx.User.Id(), r.Login.Trim(), r.Chiave.Trim(), ct);
            return Results.NoContent();
        });

        personale.MapDelete("", async (HttpContext ctx, OdooStore store, CancellationToken ct) =>
        {
            await store.CancellaCredenzialiAsync(ctx.User.Id(), ct);
            return Results.NoContent();
        });
    }

    /// <summary>
    /// Il pulsante «Aggiorna in Odoo» compare solo se la scrittura è attiva, la mappatura ha campi per l'entità e
    /// l'utente può modificare il record in AntiCRM.
    /// </summary>
    private static async Task<bool> ScrivibileAsync(OdooStore store, AppDbContext db, IVisibilitaContext vis, string entita, int aziendaId, CancellationToken ct)
    {
        var cfg = await store.ConfigAsync(ct);
        if (!cfg.ScritturaAbilitata || cfg.Mappature.All(m => m.Entita != entita)) return false;
        return await PermessiModifica.PuoModificareAsync(db, vis, EntitaCondivisibili.Azienda, aziendaId, ct);
    }

    /// <summary>Il record azienda come lo legge la scrittura. La chiave è vuota se l'azienda non ha la P.IVA.</summary>
    private static async Task<ContestoScrittura?> ContestoAziendaAsync(int id, AppDbContext db, OdooStore store, LivelliCampi livelli, CancellationToken ct)
    {
        var a = await db.Aziende.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (a is null) return null;
        var cfg = await store.ConfigAsync(ct);
        var piva = KeyNormalizer.PartitaIva(a.PartitaIva) ?? "";
        // Fase 7: i campi nascosti per il ruolo non escono verso Odoo né nel confronto.
        var valori = SorgentiOdoo.Per(SorgentiOdoo.Azienda).Where(s => livelli.Leggibile(LivelliCampi.Azienda, s.Chiave))
            .ToDictionary(s => s.Chiave, s => SorgentiOdoo.Valore(a, s.Chiave));
        var principale = await db.Contatti.AsNoTracking()
            .Where(c => c.AziendaId == id && c.Principale)
            .Select(c => new ContattoPrincipaleOdoo(c.Id, c.NomeCompleto, c.Email, c.Telefono, c.Ruolo))
            .FirstOrDefaultAsync(ct);
        // Fase 7: email, telefono e ruolo nascosti per il ruolo non escono nel confronto né verso Odoo alla creazione.
        // Senza email la persona si cerca in Odoo per nome sotto il partner azienda. Il nome è sempre visibile.
        if (principale is not null)
            principale = principale with
            {
                Email = livelli.Leggibile(LivelliCampi.Contatto, "email") ? principale.Email : null,
                Telefono = livelli.Leggibile(LivelliCampi.Contatto, "telefono") ? principale.Telefono : null,
                Ruolo = livelli.Leggibile(LivelliCampi.Contatto, "ruolo") ? principale.Ruolo : null,
            };
        return new ContestoScrittura(SorgentiOdoo.Azienda, piva, MappatureDi(cfg, SorgentiOdoo.Azienda, livelli), valori,
            piva.Length > 0 ? piva : null, principale, NoteAzienda(a, livelli), CampiContattoLeggibili(livelli));
    }

    /// <summary>
    /// Fase 7: i campi del Contatto principale che l'aggiornamento confronta e scrive, solo se leggibili per il ruolo.
    /// Un campo nascosto risulterebbe vuoto e la scrittura cancellerebbe il valore in Odoo.
    /// </summary>
    private static List<string> CampiContattoLeggibili(LivelliCampi livelli) =>
        new (string Destinazione, string[] Sorgenti)[]
        {
            ("name", ["nome", "cognome"]), ("email", ["email"]), ("phone", ["telefono"]), ("function", ["ruolo"]),
        }
        .Where(c => c.Sorgenti.All(s => livelli.Leggibile(LivelliCampi.Contatto, s)))
        .Select(c => c.Destinazione)
        .ToList();

    /// <summary>
    /// Campi che la creazione dell'azienda scrive nelle note del partner (comment), nell'ordine, se valorizzati.
    /// Chiave «note» = colonna Note; «custom.X» = campo personalizzato X.
    /// </summary>
    private static readonly (string Chiave, string Etichetta)[] CampiNoteAzienda =
    [
        ("note", "Note"),
        ("custom.descrizione_servizi", "Descrizione servizi"),
        ("custom.competenze_data_database", "Competenze data e database"),
    ];

    /// <summary>Le sezioni delle note: solo i campi valorizzati e leggibili per il ruolo.</summary>
    private static List<SezioneNotaOdoo> NoteAzienda(Azienda a, LivelliCampi livelli)
    {
        var custom = EntityWriter.CustomComeDizionario(a.CustomFields);
        var sezioni = new List<SezioneNotaOdoo>();
        foreach (var (chiave, etichetta) in CampiNoteAzienda)
        {
            if (!livelli.Leggibile(LivelliCampi.Azienda, chiave)) continue;
            var valore = chiave.StartsWith("custom.", StringComparison.Ordinal)
                ? TestoCustom(custom.GetValueOrDefault(chiave["custom.".Length..]))
                : a.Note;
            if (!string.IsNullOrWhiteSpace(valore)) sezioni.Add(new SezioneNotaOdoo(etichetta, valore.Trim()));
        }
        return sezioni;
    }

    private static string? TestoCustom(object? valore) => valore switch
    {
        null => null,
        System.Text.Json.JsonElement { ValueKind: System.Text.Json.JsonValueKind.String } e => e.GetString(),
        System.Text.Json.JsonElement { ValueKind: System.Text.Json.JsonValueKind.Null or System.Text.Json.JsonValueKind.Undefined } => null,
        System.Text.Json.JsonElement e => e.GetRawText(),
        _ => valore.ToString(),
    };

    /// <summary>Il record contatto come lo legge la scrittura. La chiave è l'email, vuota se manca.</summary>
    private static async Task<ContestoScrittura?> ContestoContattoAsync(int id, AppDbContext db, OdooStore store, LivelliCampi livelli, CancellationToken ct)
    {
        var c = await db.Contatti.AsNoTracking().Include(x => x.Azienda).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return null;
        var cfg = await store.ConfigAsync(ct);
        var piva = KeyNormalizer.PartitaIva(c.Azienda?.PartitaIva);
        var valori = SorgentiOdoo.Per(SorgentiOdoo.Contatto).Where(s => livelli.Leggibile(LivelliCampi.Contatto, s.Chiave))
            .ToDictionary(s => s.Chiave, s => SorgentiOdoo.Valore(c, s.Chiave));
        return new ContestoScrittura(SorgentiOdoo.Contatto, c.Email?.Trim() ?? "", MappatureDi(cfg, SorgentiOdoo.Contatto, livelli), valori, piva);
    }

    /// <summary>
    /// Fase 7: una mappatura il cui campo sorgente è nascosto per il ruolo non entra nel confronto né nella scrittura.
    /// Se entrasse, la scrittura manderebbe a Odoo un valore vuoto al posto di quello vero.
    /// </summary>
    private static List<MappaCampoOdoo> MappatureDi(ConfigOdoo cfg, string entita, LivelliCampi livelli) =>
        cfg.Mappature.Where(m => m.Entita == entita && (string.IsNullOrEmpty(m.Sorgente) || livelli.Leggibile(entita, m.Sorgente))).ToList();

    private static async Task<IResult> ScriviAsync(AppDbContext db, OdooClient client, string utenteId, string entita, int entitaId, int aziendaId,
        ContestoScrittura contesto, AggiornaOdooRequest r, CancellationToken ct)
    {
        if (contesto.Chiave.Length == 0)
            return Errore.Bad(entita == SorgentiOdoo.Azienda
                ? "L'azienda non ha la Partita IVA: senza non si può scrivere su Odoo"
                : "Il contatto non ha email: senza non si può scrivere su Odoo");
        return await Protetto(ct, async () =>
        {
            var richiesta = new RichiestaScrittura(r.PartnerId, r.WriteDate, r.Campi ?? [], r.CreaContattoPrincipale, r.ScriviNote,
                r.CampiContatto, r.ContattoWriteDate);
            var esito = await client.ScriviAsync(utenteId, contesto, richiesta, ct);
            RegistraStorico(db, entita, entitaId, aziendaId, utenteId, esito, contesto.ContattoPrincipale);
            await db.SaveChangesAsync(ct);
            client.InvalidaCache(utenteId, contesto);
            // «scritti» conta i campi del partner: le note e il contatto hanno i loro indicatori.
            return Results.Ok(new
            {
                esito.PartnerId, esito.Creato, contattoCreato = esito.ContattoPartnerId,
                scritti = esito.Modifiche.Count(m => !(esito.NoteScritte && m.Campo == "comment")),
                modifiche = esito.Modifiche, noteScritte = esito.NoteScritte,
                contattoAggiornato = esito.ModificheContatto?.Count ?? 0,
            });
        });
    }

    /// <summary>Ogni campo scritto (o il partner creato) entra nello storico della scheda, con l'origine Odoo.</summary>
    private static void RegistraStorico(AppDbContext db, string entita, int entitaId, int aziendaId, string utenteId,
        EsitoScrittura esito, ContattoPrincipaleOdoo? principale)
    {
        var data = DateTime.UtcNow;
        var modifiche = esito.Creato
            ? new List<ModificaOdoo> { new("partner", null, esito.PartnerId.ToString()) }
            : esito.Modifiche;
        var nomeEntita = entita == SorgentiOdoo.Azienda ? nameof(Azienda) : nameof(Contatto);
        foreach (var m in modifiche)
        {
            db.Storico.Add(new StoricoModifica
            {
                Entita = nomeEntita, EntitaId = entitaId, AziendaId = aziendaId, Operazione = Operazione.Evento,
                Campo = $"odoo.{m.Campo}", ValoreVecchio = m.ValoreVecchio, ValoreNuovo = m.ValoreNuovo,
                UtenteId = utenteId, Data = data, Origine = Origine.Odoo, Livello = "info",
            });
        }
        if (esito.ModificheContatto is { Count: > 0 } modificheContatto && principale is not null)
            foreach (var m in modificheContatto)
                db.Storico.Add(new StoricoModifica
                {
                    Entita = nameof(Contatto), EntitaId = principale.Id, AziendaId = aziendaId, Operazione = Operazione.Evento,
                    Campo = $"odoo.{m.Campo}", ValoreVecchio = m.ValoreVecchio, ValoreNuovo = m.ValoreNuovo,
                    UtenteId = utenteId, Data = data, Origine = Origine.Odoo, Livello = "info",
                });
        if (esito.ContattoPartnerId is { } partnerId && principale is not null)
        {
            db.Storico.Add(new StoricoModifica
            {
                Entita = nameof(Contatto), EntitaId = principale.Id, AziendaId = aziendaId, Operazione = Operazione.Evento,
                Campo = "odoo.partner", ValoreNuovo = partnerId.ToString(), UtenteId = utenteId, Data = data,
                Origine = Origine.Odoo, Livello = "info",
            });
        }
    }

    /// <summary>Traduce gli errori della scrittura in risposte: stato HTTP di chi chiama, messaggio leggibile.</summary>
    private static async Task<IResult> Protetto(CancellationToken ct, Func<Task<IResult>> operazione)
    {
        try
        {
            return await operazione();
        }
        catch (OdooScritturaException ex)
        {
            return ex.Stato switch
            {
                403 => Errore.Forbidden(ex.Message),
                404 => Errore.NotFound(ex.Message),
                409 => Errore.Conflict(ex.Message),
                _ => Errore.Bad(ex.Message),
            };
        }
        catch (OdooFaultException ex)
        {
            return Errore.Bad(ex.Message);
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            return Errore.Bad("Odoo non risponde in questo momento");
        }
    }
}
