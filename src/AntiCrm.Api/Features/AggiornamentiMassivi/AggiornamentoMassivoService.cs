using System.Diagnostics;
using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using System.Globalization;
using AntiCrm.Api.Features.Entita;
using AntiCrm.Api.Features.Lead;
using AntiCrm.Api.Features.Query;
using AntiCrm.Api.Features.Recenti;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.AggiornamentiMassivi;

public sealed class AggiornamentoException(string messaggio) : Exception(messaggio);

/// <summary>Un campo da assegnare. Modo: "costante" (Valore è il testo), "copiaCampo" (Valore è la chiave sorgente), "formula".</summary>
public sealed record AssegnazioneRequest(string Campo, string Modo, string? Valore);

public sealed record AnteprimaRequest(string Entita, SelezioneRequest Selezione, List<AssegnazioneRequest> Assegnazioni,
    int? OggettoCustomId = null);

public sealed record DifferenzaDto(string Campo, string? Vecchio, string? Nuovo);

public sealed record RigaDto(long Id, int EntitaId, string Esito, string? Messaggio, List<DifferenzaDto> Differenze);

public sealed record AggiornamentoDto(int Id, string Entita, int? OggettoCustomId, string Stato, int Trovate, int Modificate,
    int Invariate, int Saltate, int Conflitti, int Errori, string UtenteId, DateTime CreatoIl, DateTime? ApplicatoIl,
    DateTime? RipristinatoIl, List<AssegnazioneRequest> Assegnazioni);

public sealed record RigheDto(int Totale, List<RigaDto> Righe);

/// <summary>Cosa si aggiorna: un'entità core (azienda, contatto) oppure i record di un oggetto custom.</summary>
public sealed record Bersaglio(EntitaTipo? Tipo, int? OggettoId)
{
    /// <summary>Come <see cref="Da"/>, ma risolve gli oggetti di sistema «opportunita» e «lead» (i loro record sono record custom).</summary>
    public static async Task<Bersaglio> DaAsync(AppDbContext db, string entita, int? oggettoId, CancellationToken ct)
    {
        var (codice, etichetta) = entita switch
        {
            "opportunita" => ("opportunita", "Opportunità"),
            "lead" => ("lead", "Lead"),
            _ => (null, null),
        };
        if (codice is null) return Da(entita, oggettoId);
        var id = await db.OggettiCustom.Where(x => x.Codice == codice).Select(x => (int?)x.Id).FirstOrDefaultAsync(ct)
            ?? throw new AggiornamentoException($"Oggetto {etichetta} non configurato");
        return new Bersaglio(null, id);
    }

    public static Bersaglio Da(string entita, int? oggettoId) => entita switch
    {
        "azienda" => new Bersaglio(EntitaTipo.Azienda, null),
        "contatto" => new Bersaglio(EntitaTipo.Contatto, null),
        "oggetto" when oggettoId is not null => new Bersaglio(null, oggettoId),
        "oggetto" => throw new AggiornamentoException("Manca l'oggetto custom da aggiornare"),
        _ => throw new AggiornamentoException($"Entità non supportata: {entita}"),
    };

    public string Nome => OggettoId is not null ? "oggetto" : Tipo == EntitaTipo.Azienda ? "azienda" : "contatto";
}

/// <summary>
/// UPDATE massivo da filtro. Anteprima: calcola ogni record con gli stessi writer dell'applicazione e
/// persiste righe e differenze senza toccare le entità. Applicazione: rilegge i record, scarta i conflitti (Version
/// cambiata dopo l'anteprima) e scrive in una transazione con audit <see cref="Origine.Massivo"/>.
/// Le formule vedono i valori di partenza di ogni record, come un UPDATE SQL.
/// </summary>
public sealed class AggiornamentoMassivoService(AppDbContext db, QueryService qs, EntitaService entita,
    VisualizzazioniRecentiService recenti, RecordOggettoWriter writerOggetti, IVisibilitaContext vis)
{
    public const int MaxRighe = 5000;

    public async Task<AggiornamentoMassivo> AnteprimaAsync(AnteprimaRequest req, string utenteId, CancellationToken ct)
    {
        var b = await Bersaglio.DaAsync(db, req.Entita, req.OggettoCustomId, ct);
        ValidaAssegnazioni(req.Assegnazioni);
        var consentiti = await CampiScrivibiliAsync(b, ct);
        foreach (var a in req.Assegnazioni)
            if (!consentiti.Contains(a.Campo)) throw new AggiornamentoException($"Campo non scrivibile in un aggiornamento massivo: {a.Campo}");

        var ids = await IdsAsync(b, req.Selezione, utenteId, ct);
        if (ids.Count == 0) throw new AggiornamentoException("Nessun record selezionato");
        if (ids.Count > MaxRighe) throw new AggiornamentoException($"Troppi record selezionati: il massimo è {MaxRighe}");

        var rif = await Riferimenti.LoadAsync(db, ct);
        var modificabili = await ModificabiliAsync(b, ids, ct);
        var valori = await ValoriAsync(b, ids.Where(modificabili.Contains).ToList(), req.Assegnazioni, ct);

        var batch = new AggiornamentoMassivo
        {
            Entita = b.Nome,
            OggettoCustomId = b.OggettoId,
            Selezione = JsonSerializer.Serialize(req.Selezione),
            Assegnazioni = JsonSerializer.Serialize(req.Assegnazioni),
            Stato = StatoAggiornamento.Anteprima,
            Trovate = ids.Count,
            UtenteId = utenteId,
            CreatoIl = DateTime.UtcNow,
        };
        foreach (var id in ids)
        {
            batch.Righe.Add(!modificabili.Contains(id)
                ? new RigaAggiornamento { EntitaId = id, Esito = EsitoAggiornamento.Saltato, Messaggio = "Permesso di modifica mancante" }
                : await SimulaAsync(b, id, req.Assegnazioni, valori.GetValueOrDefault(id), rif, ct));
        }
        ContaEsiti(batch);
        // Le entità caricate per l'anteprima non devono essere salvate: il tracker si svuota prima di persistere il lotto.
        db.ChangeTracker.Clear();
        db.AggiornamentiMassivi.Add(batch);
        await db.SaveChangesAsync(ct);
        return batch;
    }

    /// <summary>Testata del lotto. Con <paramref name="conRighe"/> carica anche le righe, necessarie ad applicare e ripristinare.</summary>
    public async Task<AggiornamentoMassivo?> CaricaAsync(int id, CancellationToken ct, bool conRighe = false)
    {
        var q = db.AggiornamentiMassivi.AsQueryable();
        if (conRighe) q = q.Include(b => b.Righe);
        var batch = await q.FirstOrDefaultAsync(b => b.Id == id, ct);
        if (batch is { Stato: StatoAggiornamento.InApplicazione } && await RiconciliaAsync(batch))
        {
            // Le righe appena chiuse come Errore: quelle caricate prima della riconciliazione sono superate.
            db.ChangeTracker.Clear();
            return await q.FirstOrDefaultAsync(b => b.Id == id, ct);
        }
        return batch;
    }

    /// <summary>Ultimi lotti di un bersaglio: quelli dell'utente, oppure tutti per un Admin.</summary>
    public async Task<List<AggiornamentoMassivo>> ListaAsync(Bersaglio b, string utenteId, bool admin, CancellationToken ct)
    {
        var q = db.AggiornamentiMassivi.AsNoTracking().Where(x => x.Entita == b.Nome);
        if (b.OggettoId is { } oid) q = q.Where(x => x.OggettoCustomId == oid);
        if (!admin) q = q.Where(x => x.UtenteId == utenteId);
        return await q.OrderByDescending(x => x.Id).Take(20).ToListAsync(ct);
    }

    public async Task AnnullaAsync(AggiornamentoMassivo batch, CancellationToken ct)
    {
        if (batch.Stato != StatoAggiornamento.Anteprima) throw new AggiornamentoException("Si può annullare solo un'anteprima non ancora applicata");
        batch.Stato = StatoAggiornamento.Annullato;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Record per transazione: un blocco tiene il blocco in scrittura di SQLite per decine di millisecondi, non per l'intero lotto.</summary>
    public const int RecordPerBlocco = 200;

    private static readonly TimeSpan PausaMinima = TimeSpan.FromMilliseconds(30);

    /// <summary>Un'applicazione senza segni di vita da così tanto è considerata morta (riavvio, crash): ogni blocco la aggiorna.</summary>
    private static readonly TimeSpan ApplicazioneAbbandonata = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Applica il lotto a blocchi. Prima di scrivere, e fuori da ogni transazione, calcola permessi e valori di tutti i record
    /// (le formule vedono i valori di partenza, come un UPDATE SQL). Poi scrive <see cref="RecordPerBlocco"/> record per
    /// transazione: gli altri scrittori (worker, utenti) passano tra un blocco e l'altro. Se si interrompe, le righe non
    /// ancora scritte chiudono come Errore e il lotto resta coerente: «Ripristina» annulla esattamente ciò che è stato scritto.
    /// </summary>
    public async Task ApplicaAsync(AggiornamentoMassivo batch, string utenteId, CancellationToken ct)
    {
        if (batch.Stato == StatoAggiornamento.InApplicazione) throw new AggiornamentoException("L'applicazione di questo aggiornamento è già in corso");
        if (batch.Stato != StatoAggiornamento.Anteprima) throw new AggiornamentoException("Questo aggiornamento è già stato applicato o annullato");
        ControllaLottoLegacy(batch);
        var b = await Bersaglio.DaAsync(db, batch.Entita, batch.OggettoCustomId, ct);
        var assegnazioni = Assegnazioni(batch);
        var rif = await Riferimenti.LoadAsync(db, ct);
        var daScrivere = batch.Righe.Where(r => r.Esito == EsitoAggiornamento.Modificato).Select(r => r.EntitaId).ToList();
        var modificabili = await ModificabiliAsync(b, daScrivere, ct);
        // Valori ricalcolati adesso: le formule leggono i record come sono ora, prima di qualunque scrittura del lotto.
        var valori = await ValoriAsync(b, daScrivere.Where(modificabili.Contains).ToList(), assegnazioni, ct);

        // Le righe restano in memoria, non tracciate: ogni blocco ne salva solo quelle cambiate.
        db.ChangeTracker.Clear();
        // Presa atomica: due richieste sullo stesso lotto non possono applicarlo entrambe.
        var adesso = DateTime.UtcNow;
        var preso = await db.AggiornamentiMassivi.Where(x => x.Id == batch.Id && x.Stato == StatoAggiornamento.Anteprima)
            .ExecuteUpdateAsync(u => u.SetProperty(x => x.Stato, StatoAggiornamento.InApplicazione).SetProperty(x => x.ApplicatoIl, adesso), ct);
        if (preso == 0) throw new AggiornamentoException("Questo aggiornamento è già stato applicato o annullato, oppure è in corso");
        batch.Stato = StatoAggiornamento.InApplicazione;

        try
        {
            foreach (var blocco in batch.Righe.Where(r => r.Esito == EsitoAggiornamento.Modificato).ToList().Chunk(RecordPerBlocco))
            {
                var durata = Stopwatch.StartNew();
                await ApplicaBloccoAsync(batch, b, blocco, assegnazioni, modificabili, valori, rif, utenteId, ct);
                // SQLite non ha una coda equa per il blocco in scrittura: chi aspetta riprova a intervalli crescenti e, con blocchi
                // senza pause, non trova mai uno spiraglio (misurato: una scrittura ferma per tutto il lotto). Dopo ogni blocco si
                // lascia libero il database per un tempo pari al blocco stesso, almeno PausaMinima: circa metà del tempo è per gli altri.
                await Task.Delay(durata.Elapsed > PausaMinima ? durata.Elapsed : PausaMinima, CancellationToken.None);
            }
        }
        catch
        {
            // Interruzione (errore del database, annullo): non si lascia un lotto a metà in uno stato che non si può più chiudere.
            await ChiudiInterrottoAsync(batch, "Applicazione interrotta prima di questo record");
            throw;
        }
        await ChiudiAsync(batch);
    }

    private async Task ApplicaBloccoAsync(AggiornamentoMassivo batch, Bersaglio b, RigaAggiornamento[] blocco,
        List<AssegnazioneRequest> assegnazioni, HashSet<int> modificabili, Dictionary<int, Dictionary<string, string?>> valori,
        Riferimenti rif, string utenteId, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.Audit.Imposta(utenteId, Origine.Massivo, batch.Id);
        var cambiate = new List<RigaAggiornamento>();
        foreach (var riga in blocco)
        {
            var esito = riga.Esito;
            var messaggio = riga.Messaggio;
            var differenze = riga.Differenze;
            if (!modificabili.Contains(riga.EntitaId))
            {
                riga.Esito = EsitoAggiornamento.Saltato;
                riga.Messaggio = "Permesso di modifica mancante";
            }
            else
            {
                var record = await CaricaEntitaAsync(b, riga.EntitaId, ct);
                if (record is null)
                {
                    riga.Esito = EsitoAggiornamento.Errore;
                    riga.Messaggio = "Record non trovato";
                }
                else if (Versione(record) != riga.VersionePrecedente)
                {
                    riga.Esito = EsitoAggiornamento.Conflitto;
                    riga.Messaggio = "Il record è cambiato dopo l'anteprima";
                }
                else if (!valori.TryGetValue(riga.EntitaId, out var campi))
                {
                    riga.Esito = EsitoAggiornamento.Errore;
                    riga.Messaggio = "Valore non calcolabile";
                }
                else
                {
                    await ScriviAsync(record, assegnazioni, campi, riga, rif, ct);
                }
            }
            // Il tracker si svuota a ogni record: non accumula entità e non porta lo stato di un record al successivo.
            db.ChangeTracker.Clear();
            if (riga.Esito != esito || riga.Messaggio != messaggio || riga.Differenze != differenze) cambiate.Add(riga);
        }

        // Solo le righe cambiate si riscrivono; per tutte si segna l'elaborazione con un unico UPDATE.
        var adesso = DateTime.UtcNow;
        foreach (var riga in blocco) riga.ApplicataIl = adesso;
        if (cambiate.Count > 0)
        {
            db.RigheAggiornamento.UpdateRange(cambiate);
            await db.SaveChangesAsync(ct);
            db.ChangeTracker.Clear();
        }
        var ids = blocco.Select(r => r.Id).ToList();
        await db.RigheAggiornamento.Where(r => ids.Contains(r.Id)).ExecuteUpdateAsync(u => u.SetProperty(r => r.ApplicataIl, adesso), ct);
        // Segno di vita: un'applicazione ferma da troppo tempo viene riconosciuta come abbandonata.
        await db.AggiornamentiMassivi.Where(x => x.Id == batch.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.ApplicatoIl, adesso), ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>Chiude un lotto interrotto: le righe non elaborate diventano Errore, i conteggi si ricalcolano dalle righe.</summary>
    private async Task ChiudiInterrottoAsync(AggiornamentoMassivo batch, string motivo)
    {
        db.ChangeTracker.Clear();
        await db.RigheAggiornamento.Where(r => r.AggiornamentoMassivoId == batch.Id && r.Esito == EsitoAggiornamento.Modificato && r.ApplicataIl == null)
            .ExecuteUpdateAsync(u => u.SetProperty(r => r.Esito, EsitoAggiornamento.Errore).SetProperty(r => r.Messaggio, motivo), CancellationToken.None);
        await ChiudiDaDbAsync(batch);
    }

    /// <summary>Stato finale e conteggi del lotto, calcolati dalle righe in memoria dopo l'applicazione.</summary>
    private async Task ChiudiAsync(AggiornamentoMassivo batch)
    {
        ContaEsiti(batch);
        batch.Stato = StatoAggiornamento.Applicato;
        batch.ApplicatoIl = DateTime.UtcNow;
        await db.AggiornamentiMassivi.Where(x => x.Id == batch.Id).ExecuteUpdateAsync(u => u
            .SetProperty(x => x.Stato, batch.Stato).SetProperty(x => x.ApplicatoIl, batch.ApplicatoIl)
            .SetProperty(x => x.Modificate, batch.Modificate).SetProperty(x => x.Invariate, batch.Invariate)
            .SetProperty(x => x.Saltate, batch.Saltate).SetProperty(x => x.Conflitti, batch.Conflitti).SetProperty(x => x.Errori, batch.Errori),
            CancellationToken.None);
    }

    /// <summary>Come <see cref="ChiudiAsync"/>, ma i conteggi vengono dal database: dopo un'interruzione le righe in memoria non bastano.</summary>
    private async Task ChiudiDaDbAsync(AggiornamentoMassivo batch)
    {
        var conteggi = await db.RigheAggiornamento.AsNoTracking().Where(r => r.AggiornamentoMassivoId == batch.Id)
            .GroupBy(r => r.Esito).Select(g => new { Esito = g.Key, N = g.Count() }).ToListAsync(CancellationToken.None);
        int N(EsitoAggiornamento e) => conteggi.FirstOrDefault(x => x.Esito == e)?.N ?? 0;
        batch.Modificate = N(EsitoAggiornamento.Modificato);
        batch.Invariate = N(EsitoAggiornamento.Invariato);
        batch.Saltate = N(EsitoAggiornamento.Saltato);
        batch.Conflitti = N(EsitoAggiornamento.Conflitto);
        batch.Errori = N(EsitoAggiornamento.Errore);
        batch.Stato = StatoAggiornamento.Applicato;
        batch.ApplicatoIl = DateTime.UtcNow;
        await db.AggiornamentiMassivi.Where(x => x.Id == batch.Id).ExecuteUpdateAsync(u => u
            .SetProperty(x => x.Stato, batch.Stato).SetProperty(x => x.ApplicatoIl, batch.ApplicatoIl)
            .SetProperty(x => x.Modificate, batch.Modificate).SetProperty(x => x.Invariate, batch.Invariate)
            .SetProperty(x => x.Saltate, batch.Saltate).SetProperty(x => x.Conflitti, batch.Conflitti).SetProperty(x => x.Errori, batch.Errori),
            CancellationToken.None);
    }

    /// <summary>
    /// Un'applicazione che non dà segni di vita (container riavviato a metà, crash) lascia il lotto in «InApplicazione» per sempre:
    /// chi lo consulta lo chiude, con le righe non scritte come Errore.
    /// </summary>
    public async Task<bool> RiconciliaAsync(AggiornamentoMassivo batch)
    {
        if (batch.Stato != StatoAggiornamento.InApplicazione) return false;
        if (batch.ApplicatoIl is { } ultimo && DateTime.UtcNow - ultimo < ApplicazioneAbbandonata) return false;
        await ChiudiInterrottoAsync(batch, "Applicazione interrotta (riavvio o errore del server) prima di questo record");
        return true;
    }

    /// <summary>Riporta ogni campo al valore prima del lotto. Un campo cambiato dopo l'applicazione non viene toccato.</summary>
    public async Task RipristinaAsync(AggiornamentoMassivo batch, string utenteId, CancellationToken ct)
    {
        if (batch.Stato == StatoAggiornamento.InApplicazione) throw new AggiornamentoException("Un'operazione su questo aggiornamento è già in corso");
        if (batch.Stato != StatoAggiornamento.Applicato) throw new AggiornamentoException("Si può ripristinare solo un aggiornamento applicato");
        ControllaLottoLegacy(batch);
        var b = await Bersaglio.DaAsync(db, batch.Entita, batch.OggettoCustomId, ct);
        var rif = await Riferimenti.LoadAsync(db, ct);
        // I permessi cambiano dopo l'applicazione: si ricontrollano adesso, come in ApplicaAsync.
        var daRipristinare = batch.Righe.Where(r => r.Esito == EsitoAggiornamento.Modificato && r.Differenze is not null).ToList();
        var modificabili = await ModificabiliAsync(b, daRipristinare.Select(r => r.EntitaId).ToList(), ct);

        // Presa atomica, come in ApplicaAsync: due ripristini dello stesso lotto non possono procedere insieme.
        db.ChangeTracker.Clear();
        var applicatoIl = batch.ApplicatoIl;
        var preso = await db.AggiornamentiMassivi.Where(x => x.Id == batch.Id && x.Stato == StatoAggiornamento.Applicato)
            .ExecuteUpdateAsync(u => u.SetProperty(x => x.Stato, StatoAggiornamento.InApplicazione).SetProperty(x => x.ApplicatoIl, DateTime.UtcNow), ct);
        if (preso == 0) throw new AggiornamentoException("Questo aggiornamento è già stato ripristinato, oppure è in corso un'altra operazione");
        batch.Stato = StatoAggiornamento.InApplicazione;

        try
        {
            // A blocchi, come l'applicazione. Un'interruzione lascia ripristinate le righe già fatte (Esito Ripristinato) e le altre
            // ancora Modificato: il lotto torna Applicato e «Ripristina» si può rilanciare per completare.
            foreach (var blocco in daRipristinare.Chunk(RecordPerBlocco))
            {
                var durata = Stopwatch.StartNew();
                await RipristinaBloccoAsync(batch, b, blocco, modificabili, rif, utenteId, ct);
                await Task.Delay(durata.Elapsed > PausaMinima ? durata.Elapsed : PausaMinima, CancellationToken.None);
            }
        }
        catch
        {
            db.ChangeTracker.Clear();
            batch.Stato = StatoAggiornamento.Applicato;
            batch.ApplicatoIl = applicatoIl;
            await db.AggiornamentiMassivi.Where(x => x.Id == batch.Id).ExecuteUpdateAsync(u => u
                .SetProperty(x => x.Stato, StatoAggiornamento.Applicato).SetProperty(x => x.ApplicatoIl, applicatoIl), CancellationToken.None);
            throw;
        }
        batch.Stato = StatoAggiornamento.Ripristinato;
        batch.RipristinatoIl = DateTime.UtcNow;
        batch.ApplicatoIl = applicatoIl;
        await db.AggiornamentiMassivi.Where(x => x.Id == batch.Id).ExecuteUpdateAsync(u => u
            .SetProperty(x => x.Stato, StatoAggiornamento.Ripristinato).SetProperty(x => x.RipristinatoIl, batch.RipristinatoIl)
            .SetProperty(x => x.ApplicatoIl, applicatoIl), CancellationToken.None);
    }

    private async Task RipristinaBloccoAsync(AggiornamentoMassivo batch, Bersaglio b, RigaAggiornamento[] blocco,
        HashSet<int> modificabili, Riferimenti rif, string utenteId, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.Audit.Imposta(utenteId, Origine.Massivo, batch.Id);
        foreach (var riga in blocco)
        {
            if (!modificabili.Contains(riga.EntitaId))
            {
                riga.Esito = EsitoAggiornamento.Saltato;
                riga.Messaggio = "Permesso di modifica mancante";
                continue;
            }
            var differenze = JsonSerializer.Deserialize<List<DifferenzaDto>>(riga.Differenze!) ?? [];
            var record = await CaricaEntitaAsync(b, riga.EntitaId, ct);
            if (record is null)
            {
                riga.Esito = EsitoAggiornamento.Errore;
                riga.Messaggio = "Record non trovato";
            }
            else if (differenze.Any(d => Leggi(record, d.Campo, rif) != d.Nuovo))
            {
                riga.Esito = EsitoAggiornamento.Conflitto;
                riga.Messaggio = "Modificato dopo l'applicazione";
            }
            else
            {
                var vecchi = differenze.ToDictionary(d => d.Campo, d => d.Vecchio);
                try
                {
                    await ApplicaCampiAsync(record, vecchi, rif, ct);
                    await db.SaveChangesAsync(ct);
                    riga.Esito = EsitoAggiornamento.Ripristinato;
                    riga.Messaggio = null;
                }
                catch (ValidazioneException ex)
                {
                    riga.Esito = EsitoAggiornamento.Errore;
                    riga.Messaggio = ex.Message;
                }
            }
            db.ChangeTracker.Clear();
        }
        // Le righe del blocco cambiano tutte esito: si riscrivono insieme. Segno di vita per la riconciliazione.
        db.RigheAggiornamento.UpdateRange(blocco);
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
        await db.AggiornamentiMassivi.Where(x => x.Id == batch.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.ApplicatoIl, DateTime.UtcNow), ct);
        await tx.CommitAsync(ct);
    }

    public async Task<RigheDto> RigheAsync(int batchId, EsitoAggiornamento? esito, int pagina, int dimensione, CancellationToken ct)
    {
        var q = db.RigheAggiornamento.AsNoTracking().Where(r => r.AggiornamentoMassivoId == batchId);
        if (esito is { } e) q = q.Where(r => r.Esito == e);
        var totale = await q.CountAsync(ct);
        var righe = await q.OrderBy(r => r.Id).Skip((Math.Max(1, pagina) - 1) * dimensione).Take(dimensione).ToListAsync(ct);
        return new RigheDto(totale, righe.Select(Riga).ToList());
    }

    /// <summary>Campi che il bersaglio può assegnare, con i nomi del catalogo: <c>name</c>, <c>custom.x</c>, <c>ragioneSociale</c>…</summary>
    public async Task<HashSet<string>> CampiScrivibiliAsync(Bersaglio b, CancellationToken ct)
    {
        if (b.OggettoId is { } oid)
        {
            var campi = await db.CampiOggetto.Where(x => x.OggettoCustomId == oid && x.Attivo).ToListAsync(ct);
            // I campi di sistema hanno struttura bloccata, ma il contenuto si aggiorna in massa come gli altri.
            return campi.Where(f => f.Tipo != TipoCampo.AutoNumero)
                .Select(f => f.Chiave == "name" ? "name"
                    : CatalogoBuilder.ChiaveSicura().IsMatch(f.Chiave) ? $"custom.{f.Chiave}" : null)
                .OfType<string>().ToHashSet();
        }
        var rif = await Riferimenti.LoadAsync(db, ct);
        return CampiScrivibili(b.Tipo!.Value, rif);
    }

    /// <summary>Colonne filtrabili del bersaglio con le condizioni ammesse per tipo: serve al costruttore di filtri.</summary>
    public async Task<List<object>> FiltriAsync(Bersaglio b, CancellationToken ct)
    {
        var catalogo = b.OggettoId is { } oid ? await qs.CatalogoOggettoAsync(oid, ct) : await qs.CatalogoAsync(b.Tipo!.Value, ct);
        return catalogo.Colonne.Select(c => (object)new { c.Key, c.Label, Tipo = c.Tipo.ToString(), c.Opzioni, Operatori = Operatori.Per(c.Tipo) }).ToList();
    }

    /// <summary>Quanti record seleziona un filtro, con la stessa visibilità e lo stesso percorso dell'anteprima.</summary>
    public async Task<int> ContaAsync(Bersaglio b, EntityQuery query, string utenteId, CancellationToken ct) =>
        (await IdsAsync(b, new SelezioneRequest(null, query), utenteId, ct)).Count;

    /// <summary>Campi scrivibili con etichetta, tipo e opzioni del catalogo, per l'interfaccia.</summary>
    public async Task<List<object>> EtichetteAsync(Bersaglio b, HashSet<string> scrivibili, CancellationToken ct)
    {
        var catalogo = b.OggettoId is { } oid ? await qs.CatalogoOggettoAsync(oid, ct) : await qs.CatalogoAsync(b.Tipo!.Value, ct);
        return catalogo.Colonne.Where(c => scrivibili.Contains(c.Key))
            .Select(c => (object)new { c.Key, c.Label, Tipo = c.Tipo.ToString(), c.Opzioni }).ToList();
    }

    public static AggiornamentoDto Dto(AggiornamentoMassivo b) => new(b.Id, b.Entita, b.OggettoCustomId, b.Stato.ToString(),
        b.Trovate, b.Modificate, b.Invariate, b.Saltate, b.Conflitti, b.Errori, b.UtenteId, b.CreatoIl, b.ApplicatoIl,
        b.RipristinatoIl, Assegnazioni(b));

    public static RigaDto Riga(RigaAggiornamento r) => new(r.Id, r.EntitaId, r.Esito.ToString(), r.Messaggio,
        string.IsNullOrEmpty(r.Differenze) ? [] : JsonSerializer.Deserialize<List<DifferenzaDto>>(r.Differenze) ?? []);

    /// <summary>
    /// Campi scrivibili delle entità core. "principale" dei Contatti ha un suo percorso e resta fuori. Sui Contatti si
    /// assegna anche la Qualifica dell'Azienda collegata: si scrive sull'Azienda, con i suoi permessi e le sue regole.
    /// </summary>
    public static HashSet<string> CampiScrivibili(EntitaTipo tipo, Riferimenti rif)
    {
        var campi = new HashSet<string>(tipo == EntitaTipo.Azienda
            ? [.. EntityWriter.CampiAzienda, "paese", "settore"]
            : [.. EntityWriter.CampiContatto.Where(c => c != "principale"), CatalogoBuilder.ChiaveQualificaAzienda]);
        foreach (var (chiave, campo) in rif.Campi)
            if (chiave.Item1 == tipo && campo.Tipo != TipoCampo.AutoNumero) campi.Add($"custom.{chiave.Item2}");
        if (tipo == EntitaTipo.Azienda)
            foreach (var codice in rif.Tipi.Keys) campi.Add($"chiave.{codice}");
        return campi;
    }

    private static void ValidaAssegnazioni(List<AssegnazioneRequest> assegnazioni)
    {
        if (assegnazioni.Count == 0) throw new AggiornamentoException("Nessuna assegnazione");
        if (assegnazioni.Select(a => a.Campo).Distinct().Count() != assegnazioni.Count)
            throw new AggiornamentoException("Un campo compare più di una volta");
        foreach (var a in assegnazioni)
            if (a.Modo is not ("costante" or "copiaCampo" or "formula")) throw new AggiornamentoException($"Modo sconosciuto: {a.Modo}");
    }

    private static List<AssegnazioneRequest> Assegnazioni(AggiornamentoMassivo b) =>
        JsonSerializer.Deserialize<List<AssegnazioneRequest>>(b.Assegnazioni) ?? [];

    /// <summary>Id scelti: esplicitamente, oppure risolti dal filtro con la stessa visibilità delle liste.</summary>
    private async Task<List<int>> IdsAsync(Bersaglio b, SelezioneRequest sel, string utenteId, CancellationToken ct)
    {
        if (b.Tipo is { } tipo) return await EntitaEndpoints.IdsAsync(tipo, sel, qs, recenti, utenteId, ct);
        if (sel.Ids is { Count: > 0 } ids && sel.Query is null) return await qs.IdsOggettoVisibiliAsync(b.OggettoId!.Value, ids, ct);
        if (sel.Query is null) throw new QueryException("Selezione vuota");
        if (sel.Query.Recenti) throw new AggiornamentoException("La vista Recenti non è disponibile per questo elenco");
        var query = sel.Query with { Ids = sel.Ids is { Count: > 0 } ? sel.Ids : null };
        return await qs.IdsOggettoAsync(b.OggettoId!.Value, query, ct);
    }

    private async Task<HashSet<int>> ModificabiliAsync(Bersaglio b, List<int> ids, CancellationToken ct)
    {
        if (ids.Count == 0) return [];
        IQueryable<int> query;
        if (b.OggettoId is { } oid)
            query = PermessiModifica.Oggetti(db, vis).Where(r => r.OggettoCustomId == oid && ids.Contains(r.Id)).Select(r => r.Id);
        else if (b.Tipo == EntitaTipo.Azienda)
            query = PermessiModifica.Aziende(db, vis).Where(a => ids.Contains(a.Id)).Select(a => a.Id);
        else
            query = db.Contatti.Where(c => ids.Contains(c.Id) && PermessiModifica.Aziende(db, vis).Any(a => a.Id == c.AziendaId)).Select(c => c.Id);
        return (await query.ToListAsync(ct)).ToHashSet();
    }

    /// <summary>Valore testuale di ogni assegnazione per ogni record. Le costanti non passano da SQL.</summary>
    private async Task<Dictionary<int, Dictionary<string, string?>>> ValoriAsync(Bersaglio b, List<int> ids,
        List<AssegnazioneRequest> assegnazioni, CancellationToken ct)
    {
        var risultati = new Dictionary<int, Dictionary<string, string?>>();
        if (ids.Count == 0) return risultati;

        var catalogo = b.OggettoId is { } oid ? await qs.CatalogoOggettoAsync(oid, ct) : await qs.CatalogoAsync(b.Tipo!.Value, ct);
        var espressioni = new List<string>();
        var indici = new List<int?>();
        foreach (var a in assegnazioni)
        {
            if (a.Modo == "costante")
            {
                indici.Add(null);
                continue;
            }
            if (string.IsNullOrWhiteSpace(a.Valore)) throw new AggiornamentoException($"Valore mancante per {a.Campo}");
            var formula = a.Modo == "copiaCampo" ? $"[{a.Valore.Trim()}]" : a.Valore;
            try
            {
                espressioni.Add(Espressione.Compila(formula, catalogo, TipoCampoCalcolato.Testo));
            }
            catch (EspressioneException ex)
            {
                throw new AggiornamentoException($"{a.Campo}: {ex.Message}");
            }
            indici.Add(espressioni.Count - 1);
        }

        var calcolati = espressioni.Count == 0 ? []
            : await qs.ValoriAsync(SqlPer(b, catalogo, ids), espressioni, ct);
        foreach (var id in ids)
        {
            // Un record che la query non restituisce non ha valori: finisce come errore per riga.
            if (espressioni.Count > 0 && !calcolati.ContainsKey(id)) continue;
            var campi = new Dictionary<string, string?>();
            for (var i = 0; i < assegnazioni.Count; i++)
                campi[assegnazioni[i].Campo] = indici[i] is { } k ? calcolati[id][k] : assegnazioni[i].Valore?.Trim();
            risultati[id] = campi;
        }
        return risultati;
    }

    private SqlQuery SqlPer(Bersaglio b, Catalogo catalogo, List<int> ids) => b.OggettoId is { } oid
        ? new SqlQuery(catalogo, oid, new EntityQuery { Ids = ids }, vis)
        : new SqlQuery(catalogo, b.Tipo!.Value, new EntityQuery { Ids = ids }, vis);

    /// <summary>Anteprima di un record: applica i valori in memoria, misura il diff e non salva nulla.</summary>
    private async Task<RigaAggiornamento> SimulaAsync(Bersaglio b, int id, List<AssegnazioneRequest> assegnazioni,
        Dictionary<string, string?>? campi, Riferimenti rif, CancellationToken ct)
    {
        var riga = new RigaAggiornamento { EntitaId = id };
        var record = campi is null ? null : await CaricaEntitaAsync(b, id, ct);
        if (campi is null || record is null)
        {
            riga.Esito = EsitoAggiornamento.Errore;
            riga.Messaggio = "Record non trovato o valore non calcolabile";
            return riga;
        }
        riga.VersionePrecedente = Versione(record);
        var prima = assegnazioni.ToDictionary(a => a.Campo, a => Leggi(record, a.Campo, rif));
        try
        {
            await ApplicaCampiAsync(record, campi, rif, ct);
            var differenze = Differenze(record, assegnazioni, prima, rif);
            riga.Esito = differenze.Count > 0 ? EsitoAggiornamento.Modificato : EsitoAggiornamento.Invariato;
            riga.Differenze = JsonSerializer.Serialize(differenze);
        }
        catch (ValidazioneException ex)
        {
            riga.Esito = EsitoAggiornamento.Errore;
            riga.Messaggio = ex.Message;
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
        return riga;
    }

    /// <summary>Scrive i valori su un record e salva. Un errore di validazione annulla solo questo record.</summary>
    private async Task ScriviAsync(object record, List<AssegnazioneRequest> assegnazioni, Dictionary<string, string?> campi,
        RigaAggiornamento riga, Riferimenti rif, CancellationToken ct)
    {
        var prima = assegnazioni.ToDictionary(a => a.Campo, a => Leggi(record, a.Campo, rif));
        try
        {
            await ApplicaCampiAsync(record, campi, rif, ct);
            var differenze = Differenze(record, assegnazioni, prima, rif);
            riga.Esito = differenze.Count > 0 ? EsitoAggiornamento.Modificato : EsitoAggiornamento.Invariato;
            riga.Differenze = JsonSerializer.Serialize(differenze);
            await db.SaveChangesAsync(ct);
        }
        catch (ValidazioneException ex)
        {
            riga.Esito = EsitoAggiornamento.Errore;
            riga.Messaggio = ex.Message;
        }
    }

    private static List<DifferenzaDto> Differenze(object record, List<AssegnazioneRequest> assegnazioni,
        Dictionary<string, string?> prima, Riferimenti rif) =>
        assegnazioni.Select(a => new DifferenzaDto(a.Campo, prima[a.Campo], Leggi(record, a.Campo, rif)))
            .Where(d => d.Vecchio != d.Nuovo).ToList();

    private async Task<object?> CaricaEntitaAsync(Bersaglio b, int id, CancellationToken ct)
    {
        if (b.OggettoId is { } oid) return await db.RecordOggetto.FirstOrDefaultAsync(r => r.OggettoCustomId == oid && r.Id == id, ct);
        if (b.Tipo == EntitaTipo.Azienda) return await entita.CaricaAziendaAsync(id, ct);
        // L'Azienda serve a leggere e scrivere «Qualifica azienda»; si carica come la carica l'aggiornamento delle Aziende.
        return await db.Contatti.Include(c => c.Azienda).ThenInclude(a => a!.Qualifica)
            .Include(c => c.Azienda).ThenInclude(a => a!.ChiaviEsterne).ThenInclude(k => k.Tipo)
            .FirstOrDefaultAsync(c => c.Id == id, ct);
    }

    private Task ApplicaCampiAsync(object record, Dictionary<string, string?> campi, Riferimenti rif, CancellationToken ct) => record switch
    {
        Azienda a => entita.ApplicaAziendaAsync(a, campi, rif, ct),
        Contatto c => ApplicaContattoAsync(c, campi, rif, ct),
        RecordOggetto r => ApplicaOggettoAsync(r, campi, ct),
        _ => throw new InvalidOperationException("Tipo non supportato"),
    };

    /// <summary>
    /// I campi del Contatto passano dal writer del Contatto; «Qualifica azienda» dal writer dell'Azienda, che controlla il
    /// permesso sul campo Qualifica e le regole dell'Azienda. Più Contatti della stessa Azienda la cambiano una volta sola:
    /// dal secondo in poi il valore è già quello nuovo e la riga risulta invariata.
    /// </summary>
    private async Task ApplicaContattoAsync(Contatto c, Dictionary<string, string?> campi, Riferimenti rif, CancellationToken ct)
    {
        var propri = campi.Where(x => x.Key != CatalogoBuilder.ChiaveQualificaAzienda).ToDictionary(x => x.Key, x => x.Value);
        if (propri.Count > 0) await entita.ApplicaContattoAsync(c, propri, rif, ct);
        if (!campi.TryGetValue(CatalogoBuilder.ChiaveQualificaAzienda, out var qualifica)) return;
        if (c.Azienda is null) throw Validazione(CatalogoBuilder.ChiaveQualificaAzienda, "Azienda del contatto non trovata");
        await entita.ApplicaAziendaAsync(c.Azienda, new Dictionary<string, string?> { ["qualifica"] = qualifica }, rif, ct);
    }

    /// <summary>
    /// Il writer dei record custom unisce i campi omessi e valida; gli errori diventano errori di riga.
    /// Per i lead aggiunge le regole che il writer generico non conosce: lead anonimizzati esclusi, nome o email obbligatori.
    /// </summary>
    private async Task ApplicaOggettoAsync(RecordOggetto record, Dictionary<string, string?> campi, CancellationToken ct)
    {
        var fields = await db.CampiOggetto.Where(x => x.OggettoCustomId == record.OggettoCustomId && x.Attivo).ToListAsync(ct);
        var input = campi.ToDictionary(k => ChiaveOggetto(k.Key), k => JsonSerializer.SerializeToElement<string?>(k.Value));
        var lead = await OggettoLeadAsync(record.OggettoCustomId, ct);
        if (lead && LeadAnonimizzato(record))
            throw Validazione("lead", "Lead anonimizzato: i dati personali sono stati rimossi");
        try
        {
            await writerOggetti.ApplicaAsync(record.OggettoCustomId, record, input, fields, ct);
        }
        catch (OggettoException ex)
        {
            throw Validazione("oggetto", ex.Message);
        }
        if (lead && LeadSenzaIdentita(record))
            throw Validazione("nome", "Indica almeno nome o email");
    }

    private async Task<bool> OggettoLeadAsync(int oggettoId, CancellationToken ct) =>
        await db.OggettiCustom.AnyAsync(x => x.Id == oggettoId && x.Codice == LeadRecordService.Oggetto, ct);

    private static bool LeadAnonimizzato(RecordOggetto record) =>
        LeadRecordService.CampiDi(record).TryGetValue("anonimizzatoIl", out var v) && v.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined);

    private static bool LeadSenzaIdentita(RecordOggetto record)
    {
        var campi = LeadRecordService.CampiDi(record);
        return string.IsNullOrWhiteSpace(LeadRecordService.Testo(campi, "nome")) && string.IsNullOrWhiteSpace(LeadRecordService.Testo(campi, "email"));
    }

    private static ValidazioneException Validazione(string campo, string messaggio)
    {
        var errori = new ErroriValidazione();
        errori.Add(campo, messaggio);
        return new ValidazioneException(errori);
    }

    /// <summary>Un lotto dei lead creato prima della migrazione punta alle righe della vecchia tabella: non si riapplica.</summary>
    private static void ControllaLottoLegacy(AggiornamentoMassivo batch)
    {
        if (batch.Entita == "lead" && batch.OggettoCustomId is null)
            throw new AggiornamentoException("Lotto dei lead creato prima della migrazione: non si può applicare né ripristinare");
    }

    /// <summary>Nel catalogo il campo custom è "custom.x", nel record è "x"; "name" resta com'è.</summary>
    private static string ChiaveOggetto(string campo) => campo.StartsWith("custom.") ? campo[7..] : campo;

    private static string? Leggi(object record, string campo, Riferimenti rif) => record switch
    {
        Azienda a when campo.StartsWith("chiave.") => a.ChiaviEsterne.FirstOrDefault(k => k.Tipo?.Codice == campo[7..])?.Valore,
        Azienda a => EntityWriter.LeggiAzienda(a, campo, rif),
        Contatto c when campo == CatalogoBuilder.ChiaveQualificaAzienda => c.Azienda is { } a ? EntityWriter.LeggiAzienda(a, "qualifica", rif) : null,
        Contatto c => EntityWriter.LeggiContatto(c, campo),
        RecordOggetto r => EntityWriter.LeggiCustom(r.CustomFields, ChiaveOggetto(campo)),
        _ => null,
    };

    private static int Versione(object record) => ((IVersioned)record).Version;

    private static void ContaEsiti(AggiornamentoMassivo b)
    {
        b.Modificate = b.Righe.Count(r => r.Esito == EsitoAggiornamento.Modificato);
        b.Invariate = b.Righe.Count(r => r.Esito == EsitoAggiornamento.Invariato);
        b.Saltate = b.Righe.Count(r => r.Esito == EsitoAggiornamento.Saltato);
        b.Conflitti = b.Righe.Count(r => r.Esito == EsitoAggiornamento.Conflitto);
        b.Errori = b.Righe.Count(r => r.Esito == EsitoAggiornamento.Errore);
    }
}
