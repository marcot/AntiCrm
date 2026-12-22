using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Arricchimento;

/// <summary>Battito e ultimo errore del worker dei job: è ciò che la sorveglianza e la Diagnostica leggono.</summary>
public sealed class StatoEngine
{
    private readonly object _blocco = new();
    public DateTime AvviatoIl { get; } = DateTime.UtcNow;
    public DateTime? UltimoBattito { get; private set; }
    public long Giri { get; private set; }
    public int ErroriConsecutivi { get; private set; }
    public string? UltimoErrore { get; private set; }
    public DateTime? UltimoErroreIl { get; private set; }

    /// <summary>Un giro del worker è terminato bene. Torna quanti errori consecutivi aveva alle spalle.</summary>
    public int GiroRiuscito(DateTime ora)
    {
        lock (_blocco)
        {
            var prima = ErroriConsecutivi;
            UltimoBattito = ora;
            Giri++;
            ErroriConsecutivi = 0;
            return prima;
        }
    }

    /// <summary>Un giro è andato in errore (il ciclo però gira ancora). Torna gli errori consecutivi, questo compreso.</summary>
    public int GiroFallito(DateTime ora, Exception ex)
    {
        lock (_blocco)
        {
            UltimoBattito = ora;
            Giri++;
            UltimoErrore = ex.Message.Length > 500 ? ex.Message[..500] : ex.Message;
            UltimoErroreIl = ora;
            return ++ErroriConsecutivi;
        }
    }
}

public sealed record AnomaliaEngine(string Codice, string Livello, string Messaggio);

public sealed record RiepilogoEngine(bool Attivo, string Stato, DateTime AvviatoIl, DateTime? UltimoBattito, long Giri, int ErroriConsecutivi,
    string? UltimoErrore, DateTime? UltimoErroreIl, int ItemInEsecuzione, int ItemInCoda, int ItemInCodaPronti, DateTime? UltimoCompletamento,
    IReadOnlyList<AnomaliaEngine> Anomalie);

/// <summary>
/// Sorveglia il worker dei job: quando non si vedono esecuzioni dice perché. Ogni minuto verifica che il ciclo
/// giri ancora, che il worker non sia spento con lavoro in coda, che nessun item sia rimasto «in corso» per sempre e che
/// la coda non resti ferma senza ragione. Le anomalie vanno nel Log di sistema (una volta ogni mezz'ora per tipo),
/// con una riga informativa quando rientrano.
/// </summary>
public sealed class SorveglianzaEngine(IServiceScopeFactory scopes, JobWorker worker, StatoEngine stato,
    RegistroLogSistema registroLog, ILogger<SorveglianzaEngine> logger) : BackgroundService
{
    public static readonly TimeSpan Intervallo = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan BattitoMassimo = TimeSpan.FromSeconds(90);
    public static readonly TimeSpan CodaFermaDopo = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan RipetizioneAvviso = TimeSpan.FromMinutes(30);

    private readonly Dictionary<string, DateTime> _segnalate = [];
    private DateTime? _codaFermaDal;

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        // Lascia al worker il tempo di fare il primo giro prima di giudicarlo.
        await Task.Delay(BattitoMassimo, stop).ContinueWith(_ => { }, TaskScheduler.Default);
        while (!stop.IsCancellationRequested)
        {
            try { await GiroAsync(DateTime.UtcNow, stop); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Un guasto alla sorveglianza non deve fermarla; il livello Warning non rientra nel log di sistema.
                logger.LogWarning(ex, "Controllo dell'engine dei job non riuscito");
            }
            await Task.Delay(Intervallo, stop).ContinueWith(_ => { }, TaskScheduler.Default);
        }
    }

    /// <summary>Un controllo: scrive nel Log di sistema le anomalie nuove (o da ripetere) e le riprese.</summary>
    public async Task<IReadOnlyList<AnomaliaEngine>> GiroAsync(DateTime ora, CancellationToken ct)
    {
        var riepilogo = await RiepilogoAsync(ora, ct);
        var codici = riepilogo.Anomalie.Select(a => a.Codice).ToHashSet();
        foreach (var a in riepilogo.Anomalie)
        {
            if (_segnalate.TryGetValue(a.Codice, out var ultima) && ora - ultima < RipetizioneAvviso) continue;
            _segnalate[a.Codice] = ora;
            await ScriviAsync(a.Livello, $"arricchimento.{a.Codice}", a.Messaggio, ct);
        }
        foreach (var risolta in _segnalate.Keys.Where(k => !codici.Contains(k)).ToList())
        {
            _segnalate.Remove(risolta);
            await ScriviAsync("Informazione", $"arricchimento.{risolta}-risolto", $"Rientrata l'anomalia dell'engine dei job: {risolta}", ct);
        }
        return riepilogo.Anomalie;
    }

    public async Task<RiepilogoEngine> RiepilogoAsync(DateTime ora, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var incorso = await db.JobItems.AsNoTracking().CountAsync(i => i.Stato == StatoItem.InCorso, ct);
        var inCoda = await db.JobItems.AsNoTracking().CountAsync(i => i.Stato == StatoItem.InCoda
            && (i.Job!.Stato == StatoJob.InCoda || i.Job.Stato == StatoJob.InCorso), ct);
        var inAttesaDi = db.Jobs.Where(p => p.Stato == StatoJob.InCoda || p.Stato == StatoJob.InCorso || p.Stato == StatoJob.InPausa).Select(p => p.Id);
        var pronti = await db.JobItems.AsNoTracking().CountAsync(i => i.Stato == StatoItem.InCoda
            && (i.ProssimoTentativo == null || i.ProssimoTentativo <= ora)
            && (i.Job!.Stato == StatoJob.InCoda || i.Job.Stato == StatoJob.InCorso)
            && (i.Job.DopoJobId == null || !inAttesaDi.Contains(i.Job.DopoJobId.Value)), ct);
        var impostazioni = scope.ServiceProvider.GetRequiredService<ImpostazioniArricchimento>();
        var itemInCorsoMassimo = TimeSpan.FromMinutes((await impostazioni.LimitiAsync(ct)).ItemBloccatoMinuti);
        var bloccati = await db.JobItems.AsNoTracking().CountAsync(i => i.Stato == StatoItem.InCorso && i.AvviatoIl < ora - itemInCorsoMassimo, ct);
        var ultimo = await db.JobItems.AsNoTracking().MaxAsync(i => i.FinitoIl, ct);

        var anomalie = new List<AnomaliaEngine>();
        var attivo = await impostazioni.EngineAttivoAsync(ct);
        var battito = stato.UltimoBattito ?? stato.AvviatoIl;
        if (!attivo && pronti > 0)
            anomalie.Add(new("engine-disattivato", "Avviso",
                $"Il worker dei job è disattivato (ANTICRM_WORKER_ENABLED=false o fermato da un amministratore) ma ci sono {pronti} item in coda: non partiranno finché non viene riattivato da Impostazioni › Diagnostica."));
        if (attivo && ora - battito > BattitoMassimo)
            anomalie.Add(new("engine-fermo", "Errore",
                $"Il worker dei job non completa un giro da {(int)(ora - battito).TotalSeconds} secondi (ultimo battito {battito:HH:mm:ss} UTC). {Math.Max(pronti, 0)} item pronti in coda."
                + (stato.UltimoErrore is null ? "" : $" Ultimo errore: {stato.UltimoErrore}")));
        if (bloccati > 0)
            anomalie.Add(new("item-bloccati", "Avviso",
                $"{bloccati} item risultano «in corso» da oltre {(int)itemInCorsoMassimo.TotalMinutes} minuti: probabilmente un'esecuzione si è interrotta. Si rimettono in coda al riavvio dell'applicazione."));

        // La coda è «ferma» se ha item pronti, il worker è sano ma nulla gira né si conclude da un po'.
        var inEsecuzione = worker.InCorso;
        var senzaProgressi = ultimo is null || ultimo < ora - CodaFermaDopo;
        if (attivo && pronti > 0 && inEsecuzione == 0 && senzaProgressi) _codaFermaDal ??= ora;
        else _codaFermaDal = null;
        if (_codaFermaDal is { } dal && ora - dal >= CodaFermaDopo)
            anomalie.Add(new("coda-ferma", "Avviso",
                $"{pronti} item sono pronti da {(int)(ora - dal).TotalMinutes} minuti ma il worker non ne avvia nessuno. Controlla il limite di worker paralleli e i limiti per risorsa in Setup › Arricchimenti."));

        var statoTesto = !attivo ? "Disattivato" : anomalie.Any(a => a.Codice == "engine-fermo") ? "Fermo"
            : stato.ErroriConsecutivi > 0 ? "In errore" : anomalie.Count > 0 ? "Da controllare" : "Ok";
        return new RiepilogoEngine(attivo, statoTesto, stato.AvviatoIl, stato.UltimoBattito, stato.Giri, stato.ErroriConsecutivi,
            stato.UltimoErrore, stato.UltimoErroreIl, incorso, inCoda, pronti, ultimo, anomalie);
    }

    private async Task ScriviAsync(string livello, string evento, string messaggio, CancellationToken ct)
    {
        try
        {
            await registroLog.ScriviAsync(new NuovoLogSistema(DateTime.UtcNow, livello, evento, "Arricchimento", messaggio, TraceId: "engine"), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Impossibile registrare nel log di sistema l'evento {Evento}", evento);
        }
    }
}
