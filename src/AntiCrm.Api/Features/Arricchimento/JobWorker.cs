using System.Collections.Concurrent;
using System.Text.Json;
using System.Threading.Channels;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.BlackList;
using AntiCrm.Api.Features.Entita;
using AntiCrm.Api.Infrastructure;
using AntiCrm.Enrichment.LinkedIn;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Arricchimento;

/// <summary>
/// Evento di avanzamento. Per l'esito di un singolo record porta anche entità, id e livello (info/avviso/errore),
/// così la scheda del record può mostrare un avviso.
/// </summary>
public sealed record EventoJob(int JobId, string Stato, int Totale, int Completati, int Falliti, int Saltati, string? Messaggio, long? ItemId,
    string? Tipo = null, string? Entita = null, int? EntitaId = null, string? Livello = null);

/// <summary>Distribuisce gli eventi di avanzamento ai client SSE collegati.</summary>
public sealed class JobEventi
{
    private readonly ConcurrentDictionary<Guid, (int JobId, Channel<EventoJob> Ch)> _iscritti = new();

    public (Guid Id, ChannelReader<EventoJob> Reader) Iscrivi(int jobId)
    {
        var ch = Channel.CreateBounded<EventoJob>(new BoundedChannelOptions(200) { FullMode = BoundedChannelFullMode.DropOldest });
        var id = Guid.NewGuid();
        _iscritti[id] = (jobId, ch);
        return (id, ch.Reader);
    }

    public void Annulla(Guid id)
    {
        if (_iscritti.TryRemove(id, out var x)) x.Ch.Writer.TryComplete();
    }

    public void Pubblica(EventoJob e)
    {
        foreach (var (_, (jobId, ch)) in _iscritti)
            if (jobId == e.JobId || jobId == 0) ch.Writer.TryWrite(e);
    }
}

public sealed class RegistroArricchimenti(IEnumerable<IArricchimento> tutti)
{
    private readonly Dictionary<string, IArricchimento> _perTipo = tutti.ToDictionary(a => a.Tipo);
    public IReadOnlyCollection<IArricchimento> Tutti => _perTipo.Values;
    public IArricchimento? Trova(string tipo) => _perTipo.GetValueOrDefault(tipo);
}

/// <summary>
/// Worker dei job: preleva gli item in coda, rispetta i limiti di concorrenza per risorsa,
/// ritenta gli errori transitori con backoff e mette in pausa i job di una risorsa bloccata.
/// </summary>
public sealed class JobWorker(IServiceScopeFactory scopes, RegistroArricchimenti registro, JobEventi eventi,
    RegistroLogSistema registroLog, StatoEngine stato, ILogger<JobWorker> logger) : BackgroundService
{

    /// <summary>
    /// Motivo di pausa del limite giornaliero LinkedIn. È anche la chiave con cui la ripresa automatica riconosce
    /// quali job rimettere in coda quando il contatore rientra: deve restare identico tra pausa e ripresa, e
    /// distinto dai motivi di blocco (cookie scaduto) o di pausa manuale, che NON vanno ripresi da soli.
    /// </summary>
    public const string MotivoLimiteGiornalieroLinkedIn =
        "Limite giornaliero di richieste LinkedIn raggiunto: riprende da solo dopo la mezzanotte (UTC), oppure alza il limite in Setup › Arricchimenti.";

    /// <summary>
    /// Un solo item LinkedIn alla volta per account: anche se ci sono più workers, si riduce la pressione sul
    /// singolo cookie. Account diversi lavorano in parallelo.
    /// </summary>
    public const int LinkedInItemPerAccount = 1;

    /// <summary>
    /// Item LinkedIn ammessi insieme in tutto, dato il numero di workers: uno per account, ma con almeno due workers ne resta
    /// sempre uno libero per web e LLM. Il limite per account si applica a parte (<see cref="ItemAvviabiliAccount"/>).
    /// </summary>
    public static int LimiteItemLinkedIn(int workers) => Math.Max(1, workers - 1);

    /// <summary>Item LinkedIn che un account può ancora avviare, dato quanti ne ha in corso.</summary>
    public static int ItemAvviabiliAccount(int liberi, int inCorsoAccount) => Math.Max(0, Math.Min(liberi, LinkedInItemPerAccount - inCorsoAccount));

    /// <summary>Limite di item in parallelo per risorsa. LinkedIn non serializza le richieste: lo fa il gate di LinkedInSession.</summary>
    public static int LimiteRisorsa(string risorsa, LimitiRisorse limiti) => risorsa switch
    {
        Risorse.LinkedIn => LimiteItemLinkedIn(limiti.Workers),
        Risorse.Smtp => limiti.Smtp,
        Risorse.Llm => limiti.Llm,
        // Un item alla volta: l'abbonamento reportaziende.it si blocca con troppe schede in parallelo.
        Risorse.Reportaziende => 1,
        // Un item alla volta: ogni bozza ruota il refresh token dell'utente, in parallelo i rinnovi si invaliderebbero a vicenda.
        Risorse.Graph => 1,
        // Solo calcolo locale: limitato dai workers, non da una risorsa esterna.
        Risorse.Locale => limiti.Workers,
        _ => limiti.Web,
    };

    /// <summary>Item che un giro può avviare per una risorsa: il limite globale dei workers e quello della risorsa, al netto di ciò che è già in corso.</summary>
    public static int CapacitaRisorsa(int workers, int inCorsoTotali, int limiteRisorsa, int inCorsoRisorsa) =>
        Math.Max(0, Math.Min(workers - inCorsoTotali, limiteRisorsa - inCorsoRisorsa));

    /// <summary>Item LinkedIn avviabili senza superare il limite giornaliero, dato il conteggio di oggi.</summary>
    public static int ItemAvviabiliLinkedIn(int liberi, int limiteGiornaliero, int oggi) => Math.Max(0, Math.Min(liberi, limiteGiornaliero - oggi));

    private readonly ConcurrentDictionary<string, int> _inCorso = new();
    // Item LinkedIn in corso per utente (cioè per cookie).
    private readonly ConcurrentDictionary<string, int> _inCorsoLinkedIn = new();
    private readonly ConcurrentDictionary<long, Task> _task = new();
    private readonly SemaphoreSlim _sveglia = new(0);

    /// <summary>Quanti item sta eseguendo adesso (tutte le risorse).</summary>
    public int InCorso => _inCorso.Values.Sum();

    /// <summary>Sveglia il worker subito (nuovo job, ripresa).</summary>
    public void Sveglia()
    {
        if (_sveglia.CurrentCount == 0) _sveglia.Release();
    }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        bool? attivoPrima = null;
        var errori = 0;
        while (!stop.IsCancellationRequested)
        {
            try
            {
                var attivo = await EngineAttivoAsync(stop);
                if (!attivo)
                {
                    if (attivoPrima != false)
                        logger.LogWarning("Worker dei job disattivato (ANTICRM_WORKER_ENABLED=false o fermato da un amministratore): nessun job verrà eseguito da questa istanza");
                    attivoPrima = false;
                    errori = 0;
                }
                else
                {
                    // Se il worker è stato riavviato dalla UI, recupera gli item eventualmente interrotti mentre era spento.
                    if (attivoPrima != true) await RipristinaAsync(stop);
                    attivoPrima = true;
                    await GiroAsync(stop);
                    var prima = stato.GiroRiuscito(DateTime.UtcNow);
                    if (prima >= 3) await RegistraRipresaAsync(prima, stop);
                    errori = 0;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                errori = stato.GiroFallito(DateTime.UtcNow, ex);
                // Il ciclo gira ogni 2 secondi: si registra il primo errore e poi uno ogni 30, non uno a giro.
                if (errori == 1 || errori % 30 == 0)
                    logger.LogError(ex, "Errore nel worker dei job ({Errori} giri consecutivi in errore)", errori);
            }
            // Con errori ripetuti si rallenta (fino a 30 secondi) per non martellare un database o un servizio guasto.
            var attesa = attivoPrima == false ? TimeSpan.FromSeconds(2) : TimeSpan.FromSeconds(Math.Min(30, 2 * (1 + errori)));
            await _sveglia.WaitAsync(attesa, stop).ContinueWith(_ => { }, TaskScheduler.Default);
        }
        await Task.WhenAll(_task.Values);
    }

    private async Task<bool> EngineAttivoAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ImpostazioniArricchimento>().EngineAttivoAsync(ct);
    }

    private async Task RegistraRipresaAsync(int errori, CancellationToken ct)
    {
        try
        {
            await registroLog.ScriviAsync(new NuovoLogSistema(DateTime.UtcNow, "Informazione", "arricchimento.engine-ripreso", "Arricchimento",
                $"Il worker dei job è ripartito dopo {errori} giri in errore.", TraceId: "engine"), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Impossibile registrare nel log di sistema la ripresa del worker");
        }
    }

    /// <summary>Dopo un riavvio gli item rimasti "in corso" tornano in coda.</summary>
    private async Task RipristinaAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var n = await db.JobItems.Where(i => i.Stato == StatoItem.InCorso)
            .ExecuteUpdateAsync(u => u.SetProperty(i => i.Stato, StatoItem.InCoda).SetProperty(i => i.Lock, (Guid?)null), ct);
        if (n > 0) logger.LogInformation("Rimessi in coda {N} item interrotti", n);
    }

    private async Task GiroAsync(CancellationToken stop)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var limiti = await scope.ServiceProvider.GetRequiredService<ImpostazioniArricchimento>().LimitiAsync(stop);
        var ora = DateTime.UtcNow;

        // Ripresa automatica dei job fermati da un tetto del budget LinkedIn, non appena il budget del loro utente rientra:
        // dopo la mezzanotte UTC per il giornaliero, all'ora successiva per l'orario, oppure perché l'Admin ha
        // alzato i limiti. Riguarda solo i job con quei motivi, così blocchi del cookie e pause manuali restano fermi. Il
        // controllo usa il costo massimo del tipo, lo stesso dell'avvio: un job ripreso qui non torna subito in pausa.
        var inPausaLimite = new List<Job>();
        var pausaOrario = BudgetLinkedIn.PrefissoMotivoOrario;
        foreach (var gruppo in (await db.Jobs
                     .Where(j => j.Stato == StatoJob.InPausa && j.MotivoPausa != null
                         && (j.MotivoPausa.StartsWith(MotivoLimiteGiornalieroLinkedIn) || j.MotivoPausa.StartsWith(pausaOrario)))
                     .ToListAsync(stop)).GroupBy(j => j.UtenteId))
        {
            var uso = await BudgetLinkedIn.OggiAsync(db, gruppo.Key, stop);
            inPausaLimite.AddRange(gruppo.Where(j => BudgetLinkedIn.Motivo(uso, limiti, registro.Trova(j.Tipo) as ICostoLinkedIn, ora) is null));
        }
        if (inPausaLimite.Count > 0)
        {
            foreach (var j in inPausaLimite) { j.Stato = StatoJob.InCoda; j.MotivoPausa = null; }
            await db.SaveChangesAsync(stop);
            foreach (var j in inPausaLimite)
                eventi.Pubblica(new EventoJob(j.Id, j.Stato.ToString(), j.Totale, j.Completati, j.Falliti, j.Saltati,
                    "Ripreso: budget LinkedIn rientrato", null));
            logger.LogInformation("Ripresi {N} job LinkedIn dopo il rientro del budget", inPausaLimite.Count);
        }

        // Ripresa automatica dopo la pausa graduata di un blocco LinkedIn: quando la pausa dell'utente è finita.
        var imp = scope.ServiceProvider.GetRequiredService<ImpostazioniArricchimento>();
        var inPausaBlocco = new List<Job>();
        foreach (var gruppo in (await db.Jobs
                     .Where(j => j.Stato == StatoJob.InPausa && j.MotivoPausa != null && j.MotivoPausa.StartsWith(FermoLinkedIn.PrefissoMotivo))
                     .ToListAsync(stop)).GroupBy(j => j.UtenteId))
            if (await imp.MotivoFermoLinkedInAsync(gruppo.Key, stop) is null) inPausaBlocco.AddRange(gruppo);
        if (inPausaBlocco.Count > 0)
        {
            foreach (var j in inPausaBlocco) { j.Stato = StatoJob.InCoda; j.MotivoPausa = null; }
            await db.SaveChangesAsync(stop);
            foreach (var j in inPausaBlocco)
                eventi.Pubblica(new EventoJob(j.Id, j.Stato.ToString(), j.Totale, j.Completati, j.Falliti, j.Saltati,
                    "Ripreso: pausa dopo il blocco LinkedIn finita", null));
            logger.LogInformation("Ripresi {N} job LinkedIn dopo la pausa per un blocco", inPausaBlocco.Count);
        }

        var jobs = await db.Jobs.Where(j => j.Stato == StatoJob.InCoda || j.Stato == StatoJob.InCorso).OrderBy(j => j.Id).ToListAsync(stop);
        var predecessori = jobs.Where(j => j.DopoJobId is not null).Select(j => j.DopoJobId!.Value).Distinct().ToList();
        var inAttesa = await db.Jobs.Where(j => predecessori.Contains(j.Id)
                && (j.Stato == StatoJob.InCoda || j.Stato == StatoJob.InCorso || j.Stato == StatoJob.InPausa))
            .Select(j => j.Id).ToListAsync(stop);
        foreach (var job in jobs)
        {
            // Catena di "Tutti gli arricchimenti": aspetta che il passo precedente sia concluso.
            if (job.DopoJobId is { } prima && inAttesa.Contains(prima)) continue;
            var arr = registro.Trova(job.Tipo);
            if (arr is null)
            {
                job.Stato = StatoJob.Fallito;
                job.MotivoPausa = $"Tipo di arricchimento sconosciuto: {job.Tipo}";
                await db.SaveChangesAsync(stop);
                continue;
            }
            // Il cooldown Outlook è persistente e condiviso tra istanze: dopo un 429 nessun job interroga
            // la stessa casella fino alla scadenza indicata da Graph.
            if (arr.Risorsa == Risorse.Graph && job.UtenteId != AuditContext.Sistema
                && await PausaCasellaOutlook.AttivaAsync(db, job.UtenteId, ora, stop)) continue;
            // Il limite globale protegge il server oltre ai limiti specifici della risorsa:
            // ogni item ammesso qui occupa uno worker fino alla scrittura dell'esito.
            var liberi = CapacitaRisorsa(limiti.Workers, _inCorso.Values.Sum(), LimiteRisorsa(arr.Risorsa, limiti),
                _inCorso.GetValueOrDefault(arr.Risorsa));
            if (liberi <= 0) continue;
            if (arr.Risorsa == Risorse.LinkedIn)
            {
                // Pausa graduata dopo un blocco: vale anche per un job ripreso a mano o avviato durante la pausa.
                if (await imp.MotivoFermoLinkedInAsync(job.UtenteId, stop) is { } fermo)
                {
                    await PausaRisorsaAsync(db, Risorse.LinkedIn, fermo, stop, job.UtenteId);
                    continue;
                }
                // Budget dell'account di chi ha avviato il job, letto una volta per job: si avviano al massimo
                // gli item che restano nel limite, e uno solo per account alla volta.
                // Il tetto orario tiene conto del costo massimo dichiarato dal tipo.
                var uso = await BudgetLinkedIn.OggiAsync(db, job.UtenteId, stop);
                var costo = arr as ICostoLinkedIn;
                if (BudgetLinkedIn.Motivo(uso, limiti, costo, ora) is { } budget)
                {
                    var messaggio = BudgetLinkedIn.Messaggio(uso, limiti, costo, ora) ?? budget;
                    // Il giornaliero ferma tutti i job LinkedIn dell'utente; l'orario solo questo job, perché dipende dal costo
                    // del tipo: un job che costa meno può ancora partire nella stessa ora.
                    if (budget == MotivoLimiteGiornalieroLinkedIn) await PausaRisorsaAsync(db, Risorse.LinkedIn, messaggio, stop, job.UtenteId);
                    else await PausaJobAsync(db, job, messaggio, stop);
                    continue;
                }
                liberi = ItemAvviabiliLinkedIn(liberi, limiti.LinkedInGiornaliero, uso.Item);
                liberi = ItemAvviabiliAccount(liberi, _inCorsoLinkedIn.GetValueOrDefault(job.UtenteId));
                if (liberi <= 0) continue;
            }

            var candidati = await db.JobItems
                .Where(i => i.JobId == job.Id && i.Stato == StatoItem.InCoda && (i.ProssimoTentativo == null || i.ProssimoTentativo <= ora))
                .OrderBy(i => i.Id).Select(i => i.Id).Take(liberi).ToListAsync(stop);
            if (candidati.Count == 0)
            {
                await ChiudiSeFinitoAsync(db, job.Id, stop);
                continue;
            }
            if (job.Stato == StatoJob.InCoda)
            {
                // Il comando Ferma potrebbe aver annullato il job dopo la lettura: non rimetterlo InCorso.
                var avviato = await db.Jobs.Where(j => j.Id == job.Id && j.Stato == StatoJob.InCoda)
                    .ExecuteUpdateAsync(u => u.SetProperty(j => j.Stato, StatoJob.InCorso)
                        .SetProperty(j => j.AvviatoIl, j => j.AvviatoIl ?? ora), stop);
                if (avviato == 0) continue;
            }
            foreach (var itemId in candidati)
            {
                var lockId = Guid.NewGuid();
                var preso = await db.JobItems.Where(i => i.Id == itemId && i.Stato == StatoItem.InCoda)
                    .ExecuteUpdateAsync(u => u.SetProperty(i => i.Stato, StatoItem.InCorso).SetProperty(i => i.Lock, lockId)
                        .SetProperty(i => i.Esito, (string?)null)
                        .SetProperty(i => i.AvviatoIl, DateTime.UtcNow), stop);
                if (preso == 0) continue;
                _inCorso.AddOrUpdate(arr.Risorsa, 1, (_, v) => v + 1);
                var linkedIn = arr.Risorsa == Risorse.LinkedIn;
                var utente = job.UtenteId;
                if (linkedIn) _inCorsoLinkedIn.AddOrUpdate(utente, 1, (_, v) => v + 1);
                var t = Task.Run(() => ElaboraAsync(job.Id, itemId, arr, stop), stop);
                _task[itemId] = t;
                _ = t.ContinueWith(_ =>
                {
                    _inCorso.AddOrUpdate(arr.Risorsa, 0, (_, v) => Math.Max(0, v - 1));
                    if (linkedIn) _inCorsoLinkedIn.AddOrUpdate(utente, 0, (_, v) => Math.Max(0, v - 1));
                    _task.TryRemove(itemId, out Task? _);
                    Sveglia();
                }, TaskScheduler.Default);
            }
        }
    }

    public sealed record LinkedInUsoDto(string UtenteId, int Totale, int Job, int Singolo, Dictionary<string, int> PerTipo,
        int Ricerche = 0, int Profili = 0, int Altre = 0, int RicercheOra = 0, int ProfiliOra = 0);

    /// <summary>
    /// Consumi LinkedIn di oggi per utente: elementi avviati (per tipo, job o singoli), richieste di rete per tipo e, per il
    /// tetto orario, ricerche e profili dell'ora UTC corrente.
    /// </summary>
    public static async Task<List<LinkedInUsoDto>> LinkedInUsoOggiAsync(AppDbContext db, CancellationToken ct)
    {
        var adesso = DateTime.UtcNow;
        var oggi = adesso.Date;
        var tipi = BudgetLinkedIn.TipiLinkedIn;
        var items = await db.JobItems
            .Where(i => i.AvviatoIl >= oggi && i.Job != null && tipi.Contains(i.Job.Tipo))
            .Select(i => new { i.Job!.UtenteId, i.Job.Tipo, i.Job.Totale })
            .ToListAsync(ct);
        // Una riga per utente e ora: il giorno è la somma delle ore.
        var consumi = (await db.ConsumiLinkedIn.AsNoTracking().Where(x => x.Giorno == oggi).ToListAsync(ct))
            .GroupBy(x => x.UtenteId).ToDictionary(g => g.Key, g => g.ToList());

        return items.Select(x => x.UtenteId).Concat(consumi.Keys).Distinct()
            .Select(utente =>
            {
                var g = items.Where(x => x.UtenteId == utente).ToList();
                var totale = g.Count;
                var job = g.Count(x => x.Totale > 1);
                var perTipo = g.GroupBy(x => x.Tipo).ToDictionary(k => k.Key, v => v.Count());
                var c = consumi.GetValueOrDefault(utente) ?? [];
                var ora = c.FirstOrDefault(x => x.Ora == adesso.Hour);
                return new LinkedInUsoDto(utente, totale, job, totale - job, perTipo, c.Sum(x => x.Ricerche), c.Sum(x => x.Profili), c.Sum(x => x.Altre),
                    ora?.Ricerche ?? 0, ora?.Profili ?? 0);
            })
            .OrderByDescending(x => x.Totale).ThenByDescending(x => x.Ricerche + x.Profili + x.Altre)
            .ToList();
    }

    private static Task SalvaCookieRuotatoAsync(IServiceProvider sp, IArricchimento arr, string? utenteId) =>
        arr.Risorsa == Risorse.LinkedIn
            ? sp.GetRequiredService<LinkedInServizio>().SalvaCookieRuotatoAsync(utenteId, sp.GetRequiredService<ImpostazioniArricchimento>(), CancellationToken.None)
            : Task.CompletedTask;

    private async Task ElaboraAsync(int jobId, long itemId, IArricchimento arr, CancellationToken stop)
    {
        await using var scope = scopes.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<AppDbContext>();
        var item = await db.JobItems.Include(i => i.Job).FirstAsync(i => i.Id == itemId, stop);
        var job = item.Job!;
        var entitaId = item.EntitaId;
        // Il job agisce con la visibilità di chi lo ha avviato; i job di sistema restano senza filtri.
        if (job.UtenteId != AuditContext.Sistema)
            sp.GetRequiredService<IVisibilitaContext>().ImpostaUtente(job.UtenteId, await VisibilitaContext.EAdminAsync(db, job.UtenteId, stop));
        db.Audit.Imposta(job.UtenteId, Origine.Arricchimento, job.Id);
        string? messaggio = null;
        // Esito da scrivere nello storico del record e da mostrare come avviso: null finché non c'è un esito.
        (string Livello, string Testo)? evento = null;
        try
        {
            if (await db.Jobs.Where(j => j.Id == jobId).Select(j => j.Stato).FirstAsync(stop) is { } stato &&
                stato is StatoJob.Annullato or StatoJob.InPausa)
            {
                if (stato == StatoJob.Annullato)
                {
                    item.Stato = StatoItem.Annullato;
                    item.Esito = EsitiItem.Annullato;
                    item.FinitoIl = DateTime.UtcNow;
                    item.Lock = null;
                    await db.SaveChangesAsync(stop);
                    await AggiornaContatoriAsync(db, jobId, itemId, "Fermato", stop);
                }
                else await RilasciaAsync(db, item, StatoItem.InCoda, null, stop);
                return;
            }
            var rif = await Riferimenti.LoadAsync(db, stop);
            // Un Contatto nella lista di esclusione o con consenso revocato non si cerca né si arricchisce: l'elemento esce come saltato.
            // Stessa logica per Contatti e Aziende: un'Azienda nella lista di esclusione non si cerca né si arricchisce
            // (un Contatto, lo stesso, anche per l'esclusione della sua Azienda: ValutaContattoAsync la include).
            var contattabilita = sp.GetRequiredService<ContattabilitaService>();
            var bloccato = job.Tipo == OrigineJob.TipoMonitorConsegnaOutlook ? null : job.Entita switch
            {
                EntitaTipo.Contatto => await contattabilita.ValutaContattoAsync(item.EntitaId, stop),
                EntitaTipo.Azienda => await contattabilita.ValutaAziendaAsync(item.EntitaId, stop),
                _ => null,
            };
            var qualificaAzienda = job.Entita == EntitaTipo.Azienda && PoliticaQualificaArricchimenti.RicercaInizialeAzienda.Contains(job.Tipo)
                ? await db.Aziende.AsNoTracking().Where(a => a.Id == item.EntitaId)
                    .Select(a => a.Qualifica!.Nome).FirstOrDefaultAsync(stop)
                : null;
            var esito = bloccato is { Contattabile: false }
                ? EsitoArricchimento.Saltato($"{(job.Entita == EntitaTipo.Azienda ? "Azienda bloccata" : "Contatto bloccato")}: {bloccato.Blocchi[0].Descrizione}", EsitiItem.PrerequisitoMancante)
                : qualificaAzienda is not null && qualificaAzienda != Qualifica.DaValutare
                    ? EsitoArricchimento.Saltato($"Qualifica azienda «{qualificaAzienda}»: per la ricerca iniziale serve «{Qualifica.DaValutare}»", EsitiItem.PrerequisitoMancante)
                : await arr.EseguiAsync(new ContestoItem(db, rif, item.EntitaId, job, sp, item.Parametri), stop);
            db.ChangeTracker.Clear();
            item = await db.JobItems.Include(i => i.Job).FirstAsync(i => i.Id == itemId, stop);
            job = item.Job!;
            if (job.Stato == StatoJob.Annullato)
            {
                item.Stato = StatoItem.Annullato;
                item.Esito = EsitiItem.Annullato;
                item.FinitoIl = DateTime.UtcNow;
                item.Lock = null;
                await db.SaveChangesAsync(stop);
                // Il job è stato annullato durante l'elemento, ma LinkedIn può aver già ruotato il cookie.
                await SalvaCookieRuotatoAsync(sp, arr, job.UtenteId);
                await AggiornaContatoriAsync(db, jobId, itemId, "Fermato", stop);
                return;
            }
            string livello;
            if (esito.RiprovaIl is { } riprovaIl)
            {
                item.Stato = StatoItem.InCoda;
                item.Esito = null;
                item.ProssimoTentativo = riprovaIl;
                item.FinitoIl = null;
                item.Errore = null;
                messaggio = esito.Riepilogo ?? "Controllo programmato di nuovo";
                livello = Livelli.Info;
                evento = (livello, messaggio);
                item.Risultato = JsonSerializer.Serialize(new { riepilogo = messaggio, livello, prossimoControllo = riprovaIl }, ProposteService.Json);
            }
            else if (esito.MotivoSalto is not null)
            {
                item.Stato = StatoItem.Saltato;
                item.Esito = esito.Codice ?? EsitiItem.PrerequisitoMancante;
                item.Errore = esito.MotivoSalto;
                messaggio = esito.MotivoSalto;
                livello = Livelli.Info;
                evento = (livello, $"Saltato: {esito.MotivoSalto}");
            }
            else
            {
                if (esito.AggiornamentiDiretti is { } agg)
                {
                    agg(db, rif);
                    await db.SaveChangesAsync(stop);
                }
                var (create, applicate) = await sp.GetRequiredService<ProposteService>().RegistraAsync(job, item, esito.Proposte, rif, stop);
                item.Stato = StatoItem.Completato;
                item.Esito = esito.Codice ?? (esito.Anomalia is not null ? EsitiItem.DatoIncerto : create == 0 ? EsitiItem.NessunaModifica : EsitiItem.Elaborato);
                messaggio = esito.Riepilogo ?? (create == 0 ? "Nessuna modifica proposta" : $"{create} proposte, {applicate} applicate");
                if (create > 0 && esito.Riepilogo is not null)
                    messaggio += create == applicate ? $" · {applicate} modifiche applicate" : $" · {create} proposte ({applicate} applicate)";
                item.Errore = null;
                item.ProssimoTentativo = null;
                livello = esito.Anomalia is null ? Livelli.Info : Livelli.Avviso;
                evento = (livello, esito.Anomalia is null ? messaggio : $"{esito.Anomalia} ({messaggio})");
            }
            if (esito.RiprovaIl is null)
            {
                item.Risultato = JsonSerializer.Serialize(new { riepilogo = messaggio, anomalia = esito.Anomalia, livello, esito = item.Esito, dati = esito.Grezzo,
                    erroriInterni = esito.ErroriInterni.Count > 0 ? esito.ErroriInterni : null }, ProposteService.Json);
                item.FinitoIl = DateTime.UtcNow;
            }
            item.Lock = null;
            if (esito.RiprovaIl is null)
                await RegistraEventoAsync(db, job, arr, entitaId, evento.Value.Livello, evento.Value.Testo, item.Esito, stop);
            foreach (var errore in esito.ErroriInterni.Distinct())
                await RegistraLogArricchimentoAsync(job, arr, entitaId, Livelli.Avviso, errore, "errore-interno", stop);
            await db.SaveChangesAsync(stop);
        }
        catch (ArricchimentoException ex) when (ex.Tipo == TipoErrore.BloccoRisorsa)
        {
            db.ChangeTracker.Clear();
            item = await db.JobItems.FirstAsync(i => i.Id == itemId, stop);
            var imp = sp.GetRequiredService<ImpostazioniArricchimento>();
            // Un blocco LinkedIn (429, 999, 403) dà una pausa graduata con ripresa automatica; un cookie scaduto o
            // mancante resta in pausa finché l'utente non lo aggiorna.
            var motivo = arr.Risorsa == Risorse.LinkedIn && ex.InnerException is LinkedInBlockedException
                && await imp.RegistraBloccoLinkedInAsync(job.UtenteId, ex.Message, stop) is { } fermo
                ? FermoLinkedIn.Motivo(fermo)
                : ex.Message;
            await RilasciaAsync(db, item, StatoItem.InCoda, motivo, stop, EsitiItem.RisorsaBloccata);
            evento = (Livelli.Avviso, $"In pausa: {motivo}");
            await RegistraEventoAsync(db, job, arr, entitaId, evento.Value.Livello, evento.Value.Testo, EsitiItem.RisorsaBloccata, stop);
            await db.SaveChangesAsync(stop);
            // LinkedIn: il cookie è personale, quindi un blocco (o un cookie scaduto) ferma solo i job di quell'utente.
            await PausaRisorsaAsync(db, arr.Risorsa, motivo, stop, arr.Risorsa == Risorse.LinkedIn ? job.UtenteId : null);
            if (arr.Risorsa == Risorse.LinkedIn)
                await imp.SegnalaLinkedInAsync(job.UtenteId, motivo, stop);
            messaggio = motivo;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stop.IsCancellationRequested)
        {
            db.ChangeTracker.Clear();
            item = await db.JobItems.FirstAsync(i => i.Id == itemId, stop);
            item.Tentativi++;
            var tipo = ex is ArricchimentoException ae ? ae.Tipo : TipoErrore.Transitorio;
            var limiti = await sp.GetRequiredService<ImpostazioniArricchimento>().LimitiAsync(stop);
            if (tipo == TipoErrore.Transitorio && item.Tentativi < limiti.Tentativi)
            {
                item.Stato = StatoItem.InCoda;
                item.Esito = null;
                item.ProssimoTentativo = DateTime.UtcNow.AddSeconds(limiti.AttesaRitentativoSecondi * Math.Pow(2, item.Tentativi - 1));
                messaggio = $"Errore temporaneo, nuovo tentativo {item.Tentativi + 1} di {limiti.Tentativi}: {ex.Message}";
            }
            else
            {
                item.Stato = tipo is TipoErrore.NonTrovato ? StatoItem.Saltato : StatoItem.Fallito;
                item.Esito = tipo switch
                {
                    TipoErrore.NonTrovato => EsitiItem.NonTrovato,
                    TipoErrore.NonValido => EsitiItem.NonValido,
                    TipoErrore.Transitorio => ex is ArricchimentoException ? EsitiItem.ErroreTemporaneo : EsitiItem.Errore,
                    _ => EsitiItem.Errore,
                };
                item.FinitoIl = DateTime.UtcNow;
                messaggio = ex.Message;
                evento = tipo is TipoErrore.NonTrovato
                    ? (Livelli.Avviso, $"Non trovato: {ex.Message}")
                    : (Livelli.Errore, item.Tentativi > 1 ? $"Non riuscito dopo {item.Tentativi} tentativi: {ex.Message}" : $"Non riuscito: {ex.Message}");
                item.Risultato = JsonSerializer.Serialize(new { riepilogo = messaggio, livello = evento.Value.Livello, esito = item.Esito }, ProposteService.Json);
                // Solo un'eccezione vera (imprevista o transitoria rimasta tale dopo i tentativi) va nel log di sistema.
                await RegistraEventoAsync(db, job, arr, entitaId, evento.Value.Livello, evento.Value.Testo, item.Esito, stop,
                    eccezione: tipo == TipoErrore.Transitorio);
            }
            item.Errore = ex.Message;
            item.Lock = null;
            await db.SaveChangesAsync(stop);
            if (ex is not ArricchimentoException) logger.LogWarning(ex, "Item {Item} del job {Job} non riuscito", itemId, jobId);
        }
        // Il li_at rinnovato da LinkedIn durante l'elemento si salva anche se è andato male.
        await SalvaCookieRuotatoAsync(sp, arr, job.UtenteId);
        await AggiornaContatoriAsync(db, jobId, itemId, messaggio, stop,
            new EventoJob(jobId, "", 0, 0, 0, 0, evento?.Testo ?? messaggio, itemId, arr.Tipo, arr.Entita.ToString(), entitaId,
                evento?.Livello ?? Livelli.Avviso));
    }

    /// <summary>Scrive l'esito dell'arricchimento nello storico del record (Operazione.Evento), anche quando non cambia nulla.</summary>
    private async Task RegistraEventoAsync(AppDbContext db, Job job, IArricchimento arr, int entitaId, string livello, string testo,
        string? esito, CancellationToken ct, bool eccezione = false)
    {
        var aziendaId = arr.Entita == EntitaTipo.Azienda
            ? entitaId
            : await db.Contatti.Where(c => c.Id == entitaId).Select(c => (int?)c.AziendaId).FirstOrDefaultAsync(ct);
        db.Storico.Add(new StoricoModifica
        {
            Entita = arr.Entita.ToString(),
            EntitaId = entitaId,
            AziendaId = aziendaId,
            Operazione = Operazione.Evento,
            Campo = $"Arricchimento: {arr.Nome}",
            ValoreNuovo = testo.Length > 2000 ? testo[..2000] : testo,
            UtenteId = job.UtenteId,
            Data = DateTime.UtcNow,
            Origine = Origine.Arricchimento,
            OrigineId = job.Id,
            Livello = livello,
        });
        // Nel log di sistema vanno solo le eccezioni: un errore imprevisto o del servizio che l'arricchimento
        // usa. Gli esiti negativi (non trovato, dati non validi, anomalia, saltato) sono risultati, non guasti: restano
        // nello storico del record e nella pagina Attività.
        if (eccezione) await RegistraLogArricchimentoAsync(job, arr, entitaId, livello, testo, esito, ct);
    }

    /// <summary>
    /// Porta nel registro di sistema l'eccezione che ha fatto fallire un elemento. Usa uno scope proprio
    /// (via <see cref="RegistroLogSistema"/>) ed è tollerante ai guasti: un errore del registro non deve fermare il job.
    /// </summary>
    private async Task RegistraLogArricchimentoAsync(Job job, IArricchimento arr, int entitaId, string livello, string testo,
        string? esito, CancellationToken ct)
    {
        if (livello != Livelli.Avviso && livello != Livelli.Errore) return;
        var messaggio = $"{arr.Nome} · {arr.Entita} #{entitaId}: {testo}";
        try
        {
            await registroLog.ScriviAsync(new NuovoLogSistema(
                DateTime.UtcNow,
                livello == Livelli.Errore ? "Errore" : "Avviso",
                $"arricchimento.{esito ?? livello}",
                "Arricchimento",
                messaggio.Length > 4000 ? messaggio[..4000] : messaggio,
                UtenteId: string.IsNullOrEmpty(job.UtenteId) ? null : job.UtenteId,
                TraceId: $"job:{job.Id}"), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Impossibile registrare nel log di sistema l'esito {Esito} dell'arricchimento {Tipo}", esito, arr.Tipo);
        }
    }

    private static async Task RilasciaAsync(AppDbContext db, JobItem item, StatoItem stato, string? errore, CancellationToken ct, string? esito = null)
    {
        item.Stato = stato;
        item.Lock = null;
        item.Errore = errore;
        item.Esito = esito;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Mette in pausa un solo job (tetto orario LinkedIn). Non va nel log di sistema: è il ritmo normale di un job
    /// lungo, non un'anomalia, e il worker lo riprende da solo.
    /// </summary>
    private async Task PausaJobAsync(AppDbContext db, Job job, string motivo, CancellationToken ct)
    {
        var aggiornati = await db.Jobs.Where(j => j.Id == job.Id && (j.Stato == StatoJob.InCoda || j.Stato == StatoJob.InCorso))
            .ExecuteUpdateAsync(u => u.SetProperty(j => j.Stato, StatoJob.InPausa).SetProperty(j => j.MotivoPausa, motivo), ct);
        if (aggiornati == 0) return;
        eventi.Pubblica(new EventoJob(job.Id, nameof(StatoJob.InPausa), job.Totale, job.Completati, job.Falliti, job.Saltati, motivo, null));
        logger.LogInformation("Job {Job} in pausa: {Motivo}", job.Id, motivo);
    }

    /// <param name="utenteId">Se indicato, solo i job di questo utente (risorse personali come il cookie LinkedIn).</param>
    private async Task PausaRisorsaAsync(AppDbContext db, string risorsa, string motivo, CancellationToken ct, string? utenteId = null)
    {
        var tipi = registro.Tutti.Where(a => a.Risorsa == risorsa).Select(a => a.Tipo).ToList();
        var jobs = await db.Jobs.Where(j => tipi.Contains(j.Tipo) && (j.Stato == StatoJob.InCoda || j.Stato == StatoJob.InCorso)
            && (utenteId == null || j.UtenteId == utenteId)).ToListAsync(ct);
        foreach (var j in jobs)
        {
            j.Stato = StatoJob.InPausa;
            j.MotivoPausa = motivo;
        }
        await db.SaveChangesAsync(ct);
        foreach (var j in jobs) eventi.Pubblica(new EventoJob(j.Id, j.Stato.ToString(), j.Totale, j.Completati, j.Falliti, j.Saltati, motivo, null));
        if (jobs.Count > 0)
        {
            logger.LogWarning("Risorsa {Risorsa} in pausa ({N} job): {Motivo}", risorsa, jobs.Count, motivo);
            // Issue 33: la pausa di una risorsa (cookie scaduto, limite raggiunto) è un'anomalia da registrare.
            try
            {
                await registroLog.ScriviAsync(new NuovoLogSistema(
                    DateTime.UtcNow, "Avviso", "arricchimento.risorsa-in-pausa", "Arricchimento",
                    $"Risorsa {risorsa} in pausa ({jobs.Count} job{(utenteId is null ? "" : $" dell'utente {utenteId}")}): {motivo}", TraceId: $"risorsa:{risorsa}"), ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Impossibile registrare nel log di sistema la pausa della risorsa {Risorsa}", risorsa);
            }
        }
    }

    private async Task AggiornaContatoriAsync(AppDbContext db, int jobId, long itemId, string? messaggio, CancellationToken ct,
        EventoJob? esitoRecord = null)
    {
        // I contatori si contano e si scrivono in un solo comando, sul database. Gli item dello stesso job
        // finiscono in parallelo, ognuno nel proprio DbContext: contarli in memoria e poi salvare l'istanza
        // tracciata fa vincere l'ultimo che scrive, che può aver letto prima degli altri, e il job resta
        // «Completato» con i contatori indietro (visto in CI il 2026-10-12: completati a 1 su 6 item tutti
        // finiti). Contando qui, l'ultimo comando eseguito legge lo stato più recente e il valore converge.
        // I chiamanti hanno già salvato l'item, quindi non resta niente in sospeso da scrivere.
        var items = db.JobItems.Where(i => i.JobId == jobId);
        await db.Jobs.Where(j => j.Id == jobId).ExecuteUpdateAsync(u => u
            .SetProperty(j => j.Completati, j => items.Count(i => i.Stato == StatoItem.Completato))
            .SetProperty(j => j.Falliti, j => items.Count(i => i.Stato == StatoItem.Fallito))
            .SetProperty(j => j.Saltati, j => items.Count(i => i.Stato == StatoItem.Saltato || i.Stato == StatoItem.Annullato)), ct);
        await ChiudiSeFinitoAsync(db, jobId, ct);
        // ExecuteUpdate e il comando Ferma cambiano lo stato senza aggiornare le istanze tracciate: stato e
        // contatori si rileggono dal database, che è l'unica fonte aggiornata.
        var dopo = await db.Jobs.AsNoTracking().Where(j => j.Id == jobId)
            .Select(j => new { j.Stato, j.Totale, j.Completati, j.Falliti, j.Saltati }).FirstAsync(ct);
        var e = new EventoJob(jobId, dopo.Stato.ToString(), dopo.Totale, dopo.Completati, dopo.Falliti, dopo.Saltati, messaggio, itemId);
        eventi.Pubblica(esitoRecord is null ? e : esitoRecord with { Stato = e.Stato, Totale = e.Totale, Completati = e.Completati, Falliti = e.Falliti, Saltati = e.Saltati });
    }

    private async Task ChiudiSeFinitoAsync(AppDbContext db, int jobId, CancellationToken ct)
    {
        // La condizione sullo stato sta nell'UPDATE: se due item finiscono insieme chiude solo il primo,
        // che è anche l'unico a pubblicare l'evento.
        var aperti = await db.JobItems.AnyAsync(i => i.JobId == jobId && (i.Stato == StatoItem.InCoda || i.Stato == StatoItem.InCorso), ct);
        if (aperti) return;
        // I contatori si scrivono qui, insieme allo stato: chi chiude il job — anche il giro del worker, che non
        // passa da AggiornaContatoriAsync — lascia comunque i numeri allineati agli item. Senza, il job poteva
        // chiudersi «Completato» con un item contato in meno, se a chiudere era il giro e non l'item finito per
        // ultimo (visto in CI il 2026-10-12: 12 item completati, contatore a 11).
        var items = db.JobItems.Where(i => i.JobId == jobId);
        var chiuso = await db.Jobs.Where(j => j.Id == jobId && (j.Stato == StatoJob.InCoda || j.Stato == StatoJob.InCorso))
            .ExecuteUpdateAsync(u => u
                .SetProperty(j => j.Stato, StatoJob.Completato)
                .SetProperty(j => j.FinitoIl, DateTime.UtcNow)
                .SetProperty(j => j.Completati, j => items.Count(i => i.Stato == StatoItem.Completato))
                .SetProperty(j => j.Falliti, j => items.Count(i => i.Stato == StatoItem.Fallito))
                .SetProperty(j => j.Saltati, j => items.Count(i => i.Stato == StatoItem.Saltato || i.Stato == StatoItem.Annullato)), ct);
        if (chiuso == 0) return;
        var dopo = await db.Jobs.AsNoTracking().Where(j => j.Id == jobId)
            .Select(j => new { j.Totale, j.Completati, j.Falliti, j.Saltati }).FirstAsync(ct);
        eventi.Pubblica(new EventoJob(jobId, StatoJob.Completato.ToString(), dopo.Totale, dopo.Completati, dopo.Falliti, dopo.Saltati, "Completato", null));
        await db.SaveChangesAsync(ct);
    }
}
