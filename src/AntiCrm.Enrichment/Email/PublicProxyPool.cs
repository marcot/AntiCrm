using System.Collections.Concurrent;

namespace AntiCrm.Enrichment.Email;

/// <summary>Pool opzionale di proxy pubblici SOCKS5 usati per cambiare IP nelle verifiche SMTP.</summary>
public interface IEmailProxyPool
{
    Task<IReadOnlyList<string>> PrepareAsync(CancellationToken ct);
    string? Acquire(IReadOnlySet<string>? exclude = null);
    void Report(string proxy, bool ok);
    /// <summary>Esclude definitivamente un proxy che il server remoto ha riconosciuto come bloccato.</summary>
    void Quarantine(string proxy, string reason);
}

/// <param name="FilePath">Lista dei proxy validati, riusata al riavvio.</param>
/// <param name="MaxAgeHours">Dopo quante ore la lista va riverificata.</param>
/// <param name="ValidationSample">Massimo di candidati verificati per refresh (0 = nessun limite oltre al tempo).</param>
/// <param name="ValidationWorkers">Verifiche in parallelo: quasi tutti i candidati sono morti e costano solo un timeout.</param>
/// <param name="MaxSpamhausDiscards">Massimo di proxy listati da Spamhaus per refresh (solo i listati, non gli irraggiungibili).</param>
/// <param name="MaxPortsPerHost">Porte dello stesso IP prese in considerazione: alcuni gateway ne espongono centinaia.</param>
/// <param name="ValidationBudgetSeconds">Durata massima della ricerca; poi si tiene quanto trovato.</param>
/// <param name="LowWaterPercent">Sotto questa quota del target (proxy ancora utilizzabili) il pool si rifornisce.</param>
/// <param name="MinRefreshIntervalMinutes">Intervallo minimo fra due refresh dovuti a pool scarso o refresh fallito.</param>
public sealed record PublicProxyPoolOptions(
    string FilePath,
    int MaxAgeHours = 6,
    int ValidationSample = 6000,
    int ValidationWorkers = 96,
    int WorkingLimit = 20,
    int MaxFailures = 3,
    int CooldownSeconds = 300,
    string? QuarantineFilePath = null,
    int MaxSpamhausDiscards = 400,
    int MaxPortsPerHost = 2,
    int ValidationBudgetSeconds = 180,
    int LowWaterPercent = 25,
    int MinRefreshIntervalMinutes = 10);

/// <summary>
/// Imbuto dell'ultimo refresh: dove si sono persi i candidati. Serve a capire un pool vuoto senza riprodurlo
/// (fonti giù, proxy morti, porta 25 chiusa, IP di uscita listati...).
/// </summary>
public sealed record ProxyFunnel(
    int SourcesOk,
    int SourcesTotal,
    int Unique,
    int Tested,
    int TunnelFailed,
    int SmtpFailed,
    int ExitFailed,
    int DuplicateExit,
    int SpamhausBlocked,
    string? StopReason = null)
{
    public override string ToString() =>
        $"fonti {SourcesOk}/{SourcesTotal} · {Unique} candidati · {Tested} provati: {TunnelFailed} senza tunnel verso la porta 25, " +
        $"{SmtpFailed} senza banner SMTP, {ExitFailed} senza IP di uscita, {DuplicateExit} con IP di uscita duplicato, " +
        $"{SpamhausBlocked} listati da Spamhaus" + (StopReason is null ? "" : $" · {StopReason}");
}

/// <summary>Statistiche aggregate dell'ultimo refresh del pool.</summary>
public sealed record ProxyRefreshStats(
    int Ready,
    int Candidates,
    int Discarded,
    int SpamhausChecked,
    int SpamhausBlocked,
    bool SpamhausEnabled,
    TimeSpan Duration,
    string? Error = null,
    ProxyFunnel? Funnel = null);

/// <summary>Stato in memoria del pool, senza esporre l'elenco completo dei proxy.</summary>
public sealed record ProxyPoolDiagnostics(
    bool Loaded,
    int Ready,
    bool SpamhausValidated,
    DateTimeOffset? LastRefreshAttempt,
    DateTimeOffset? LastRefresh,
    ProxyRefreshStats? LastRefreshStats,
    bool Refreshing = false);

/// <summary>Seam di sola lettura usato dalla Diagnostica per mostrare pool e refresh Spamhaus.</summary>
public interface IEmailProxyPoolDiagnostics
{
    ProxyPoolDiagnostics Diagnostics();
}

/// <summary>Comando dell'Admin: scarta il pool corrente perché la prossima preparazione ne individui uno nuovo.</summary>
public interface IEmailProxyPoolReset
{
    /// <summary>
    /// Svuota i proxy in memoria e cancella la lista salvata, mantenendo la quarantena dei proxy bloccati.
    /// Restituisce false, senza toccare nulla, se un refresh è già in corso.
    /// </summary>
    bool Invalidate();
}

/// <summary>Non è stato possibile costruire il numero minimo di proxy richiesto.</summary>
public sealed class ProxyPoolValidationException(ProxyRefreshStats stats, string message, Exception? inner = null)
    : Exception(message, inner)
{
    public ProxyRefreshStats Stats { get; } = stats;
}


/// <summary>
/// Individua, verifica e ruota proxy SOCKS5 pubblici per la verifica SMTP (e per reportaziende.it). I proxy HTTP
/// vengono ignorati perché non possono trasportare SMTP.
///
/// <para><b>Fonti.</b> Più aggregatori scaricati in parallelo, ordinati per resa misurata. Un candidato presente in più
/// fonti viene provato prima; quelli già validati al refresh precedente prima ancora. Dello stesso IP si provano al
/// massimo <see cref="PublicProxyPoolOptions.MaxPortsPerHost"/> porte: alcuni gateway ne pubblicano centinaia, che
/// riempirebbero il campione di un solo IP.</para>
///
/// <para><b>Verifica.</b> Non basta che il proxy risponda al CONNECT: deve portare dati fino alla porta 25 di un MX
/// (banner 220) e rivelare l'IP di uscita tramite un servizio di eco (vedi <see cref="SocksProxyProbe"/>). La ricerca
/// procede in streaming con molti worker e si ferma al target, al tempo massimo o a candidati esauriti.</para>
///
/// <para><b>Spamhaus.</b> Quando il filtro è attivo si controlla l'IP di <i>uscita</i>, l'unico che vedono i server SMTP.
/// Il limite <see cref="PublicProxyPoolOptions.MaxSpamhausDiscards"/> conta solo i proxy listati: gli irraggiungibili
/// non consumano più il budget degli scarti (prima lo esaurivano subito e il pool restava vuoto). Sotto il minimo
/// configurato il refresh fallisce invece di usare proxy non verificati; per qualche minuto il fallimento viene
/// restituito subito, senza ripetere una ricerca di minuti a ogni verifica.</para>
///
/// <para><b>Rifornimento.</b> Proxy che falliscono o finiscono in quarantena escono dal giro; quando quelli utilizzabili
/// scendono sotto <see cref="PublicProxyPoolOptions.LowWaterPercent"/> del target il pool si rifornisce, invece di
/// attendere la scadenza della lista.</para>
/// </summary>
public sealed class PublicProxyPool(
    HttpClient http,
    PublicProxyPoolOptions options,
    Func<CancellationToken, Task<int>>? target = null,
    Func<int, int, TimeSpan, Task>? onRefresh = null,
    ISpamhausProxyChecker? spamhaus = null,
    Func<string, CancellationToken, Task<bool>>? validateProxy = null,
    Func<ProxyRefreshStats, Task>? onRefreshStats = null,
    Func<CancellationToken, Task<int>>? minimumReadyAfterSpamhaus = null,
    Func<string, CancellationToken, Task<ProxyProbeResult>>? probeProxy = null)
    : IEmailProxyPool, IEmailProxyPoolDiagnostics, IEmailProxyPoolReset
{
    /// <summary>
    /// Aggregatori SOCKS5, in ordine di resa (quota di candidati che apre davvero un tunnel) misurata l'11/11/2026.
    /// Il formato non conta: da ogni risposta si estraggono le coppie IP:porta, scartando quelle con schema diverso
    /// da socks5.
    /// </summary>
    internal static readonly (string Name, string Url)[] Sources =
    [
        ("hideip.me", "https://raw.githubusercontent.com/zloi-user/hideip.me/main/socks5.txt"),
        ("proxyscrape", "https://api.proxyscrape.com/v4/free-proxy-list/get?request=display_proxies&protocol=socks5&proxy_format=ipport&format=text"),
        ("iplocate", "https://raw.githubusercontent.com/iplocate/free-proxy-list/main/protocols/socks5.txt"),
        ("monosans", "https://raw.githubusercontent.com/monosans/proxy-list/main/proxies/socks5.txt"),
        ("TheSpeedX", "https://raw.githubusercontent.com/TheSpeedX/PROXY-List/master/socks5.txt"),
        ("databay", "https://cdn.jsdelivr.net/gh/databay-labs/free-proxy-list/socks5.txt"),
        ("openproxylist", "https://api.openproxylist.xyz/socks5.txt"),
        ("r00tee", "https://raw.githubusercontent.com/r00tee/Proxy-List/main/Socks5.txt"),
        ("proxifly", "https://raw.githubusercontent.com/proxifly/free-proxy-list/main/proxies/protocols/socks5/data.txt"),
    ];

    private static readonly TimeSpan SourceTimeout = TimeSpan.FromSeconds(20);
    private static readonly System.Text.RegularExpressions.Regex ProxyPattern = new(
        @"(?:(?<scheme>[A-Za-z0-9]+)://)?(?<host>\d{1,3}(?:\.\d{1,3}){3}):(?<port>\d{1,5})(?!\d)",
        System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    private const int MinimumReadyAfterSpamhausLimit = 10;
    private const int SpamhausConcurrency = 4;

    private readonly SemaphoreSlim _refresh = new(1, 1);
    private readonly object _gate = new();
    private List<string> _proxies = [];
    private readonly Dictionary<string, int> _failures = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTimeOffset> _downUntil = new(StringComparer.Ordinal);
    private bool _loaded;
    private DateTimeOffset? _lastRefreshAttempt;
    private int _index;
    private int _target = Math.Max(1, options.WorkingLimit);
    private bool _quarantineLoaded;
    private bool _spamhausValidated;
    private DateTimeOffset? _lastRefresh;
    private ProxyRefreshStats? _lastRefreshStats;
    private readonly HashSet<string> _quarantined = new(StringComparer.Ordinal);
    private string QuarantineFilePath => options.QuarantineFilePath ?? options.FilePath + ".quarantined";

    public async Task<IReadOnlyList<string>> PrepareAsync(CancellationToken ct)
    {
        LoadQuarantine();
        var spamhausEnabled = await SpamhausEnabledAsync(ct);
        if (Ready(spamhausEnabled)) return Live();

        await _refresh.WaitAsync(ct);
        try
        {
            spamhausEnabled = await SpamhausEnabledAsync(ct);
            if (Ready(spamhausEnabled)) return Live();

            var requested = target is not null ? Math.Max(1, await target(ct)) : Math.Max(1, options.WorkingLimit);
            lock (_gate) _target = requested;
            var previous = ReadFile();

            // All'avvio una lista salvata da poco si riusa senza riverificarla (solo senza Spamhaus: con il filtro
            // attivo serve la conferma del refresh in corso).
            if (!_loaded && !spamhausEnabled && previous.Count > 0 &&
                File.GetLastWriteTimeUtc(options.FilePath) > DateTime.UtcNow.AddHours(-options.MaxAgeHours))
            {
                SetProxies(previous, requested, spamhausValidated: false);
                if (Ready(spamhausEnabled: false)) return Live();
            }

            // Un refresh Spamhaus fallito non può lasciare valida la lista precedente.
            if (spamhausEnabled) lock (_gate) _spamhausValidated = false;
            lock (_gate) _lastRefreshAttempt = DateTimeOffset.UtcNow;
            var started = DateTimeOffset.UtcNow;
            try
            {
                var outcome = await RefreshAsync(requested, spamhausEnabled, previous, ct);
                var stats = outcome.Stats with { Duration = DateTimeOffset.UtcNow - started };
                RicordaRefresh(stats);
                if (outcome.Live.Count > 0)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(options.FilePath) ?? ".");
                    var temp = options.FilePath + ".tmp";
                    await File.WriteAllLinesAsync(temp, ["# proxy SOCKS5 verificati per AntiCRM", .. outcome.Live], ct);
                    File.Move(temp, options.FilePath, true);
                    SetProxies(outcome.Live, requested, spamhausEnabled);
                }
                else
                {
                    // Senza nessun proxy nuovo si tiene quanto c'era: un problema di rete momentaneo non svuota il pool.
                    SetProxies(previous, requested, spamhausValidated: false);
                }

                await NotifyRefreshAsync(stats);
                return Live();
            }
            catch (ProxyPoolValidationException ex)
            {
                var stats = ex.Stats with { Duration = DateTimeOffset.UtcNow - started, Error = ex.Message };
                RicordaRefresh(stats);
                await NotifyRefreshAsync(stats);
                throw;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                var stats = new ProxyRefreshStats(0, 0, 0, 0, 0, spamhausEnabled,
                    DateTimeOffset.UtcNow - started, ex.Message);
                RicordaRefresh(stats);
                await NotifyRefreshAsync(stats);
                throw;
            }
        }
        finally { _refresh.Release(); }
    }

    public ProxyPoolDiagnostics Diagnostics()
    {
        lock (_gate)
        {
            return new ProxyPoolDiagnostics(_loaded, LiveCountLocked(), _spamhausValidated, _lastRefreshAttempt, _lastRefresh,
                _lastRefreshStats, Refreshing: _refresh.CurrentCount == 0);
        }
    }

    public bool Invalidate()
    {
        // Il semaforo del refresh garantisce che un refresh in volo non riscriva subito la lista appena scartata.
        if (!_refresh.Wait(0)) return false;
        try
        {
            lock (_gate)
            {
                _proxies = [];
                _failures.Clear();
                _downUntil.Clear();
                _loaded = false;
                _spamhausValidated = false;
                _lastRefreshAttempt = null;
                _index = 0;
            }
            try { File.Delete(options.FilePath); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* la lista in memoria resta vuota */ }
            return true;
        }
        finally { _refresh.Release(); }
    }

    public string? Acquire(IReadOnlySet<string>? exclude = null)
    {
        lock (_gate)
        {
            var now = DateTimeOffset.UtcNow;
            var live = _proxies.Where(p => IsUsableLocked(p, now) && (exclude is null || !exclude.Contains(p))).ToList();
            if (live.Count == 0) return null;
            return live[_index++ % live.Count];
        }
    }

    public void Report(string proxy, bool ok)
    {
        lock (_gate)
        {
            if (ok)
            {
                _failures.Remove(proxy);
                _downUntil.Remove(proxy);
                return;
            }
            var failures = _failures.GetValueOrDefault(proxy) + 1;
            _failures[proxy] = failures;
            if (failures >= options.MaxFailures)
                _downUntil[proxy] = DateTimeOffset.UtcNow.AddSeconds(options.CooldownSeconds);
        }
    }

    public void Quarantine(string proxy, string reason)
    {
        var normalized = Normalize(proxy);
        if (normalized is null) return;
        LoadQuarantine();
        lock (_gate)
        {
            if (!_quarantined.Add(normalized)) return;
            // Il resto della lista resta valido: sarà la soglia minima a far partire il rifornimento.
            _proxies.Remove(normalized);
            _failures.Remove(normalized);
            _downUntil.Remove(normalized);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(QuarantineFilePath) ?? ".");
                File.AppendAllText(QuarantineFilePath,
                    $"# {DateTime.UtcNow:O} {reason}{Environment.NewLine}{normalized}{Environment.NewLine}");
            }
            catch (IOException) { /* il blocco in memoria resta valido fino al riavvio */ }
        }
    }

    private async Task<bool> SpamhausEnabledAsync(CancellationToken ct)
    {
        var enabled = spamhaus is not null && await spamhaus.IsEnabledAsync(ct);
        if (!enabled) lock (_gate) _spamhausValidated = false;
        return enabled;
    }

    /// <summary>
    /// True se il pool attuale va bene così. Lancia l'errore dell'ultimo refresh Spamhaus se è fallito da poco:
    /// ripetere subito una ricerca di minuti per ogni verifica non cambierebbe l'esito.
    /// </summary>
    private bool Ready(bool spamhausEnabled)
    {
        lock (_gate)
        {
            var recent = _lastRefreshAttempt is { } attempt &&
                attempt > DateTimeOffset.UtcNow.AddMinutes(-Math.Max(0, options.MinRefreshIntervalMinutes));
            if (spamhausEnabled && !_spamhausValidated)
            {
                if (recent && _lastRefreshStats is { Error: { } error } stats)
                    throw new ProxyPoolValidationException(stats, error);
                return false;
            }
            if (!_loaded || !FreshLocked()) return false;
            return LiveCountLocked() >= LowWaterLocked() || recent;
        }
    }

    private bool FreshLocked() =>
        (_lastRefreshAttempt is { } attempt && attempt > DateTimeOffset.UtcNow.AddHours(-options.MaxAgeHours)) ||
        (File.Exists(options.FilePath) && File.GetLastWriteTimeUtc(options.FilePath) > DateTime.UtcNow.AddHours(-options.MaxAgeHours));

    private int LowWaterLocked() => Math.Max(1, (int)Math.Ceiling(_target * Math.Clamp(options.LowWaterPercent, 0, 100) / 100.0));

    private bool IsUsableLocked(string proxy, DateTimeOffset now) =>
        !_quarantined.Contains(proxy) && (!_downUntil.TryGetValue(proxy, out var until) || until <= now);

    private int LiveCountLocked()
    {
        var now = DateTimeOffset.UtcNow;
        return _proxies.Count(p => IsUsableLocked(p, now));
    }

    private IReadOnlyList<string> Live()
    {
        lock (_gate)
        {
            var now = DateTimeOffset.UtcNow;
            return _proxies.Where(p => IsUsableLocked(p, now)).ToArray();
        }
    }

    private void SetProxies(IEnumerable<string> proxies, int limit, bool spamhausValidated)
    {
        LoadQuarantine();
        lock (_gate)
        {
            var distinti = proxies.Distinct(StringComparer.Ordinal).Where(p => !_quarantined.Contains(p));
            _proxies = (limit > 0 ? distinti.Take(limit) : distinti).ToList();
            _loaded = true;
            _spamhausValidated = spamhausValidated;
        }
    }

    private List<string> ReadFile()
    {
        LoadQuarantine();
        try
        {
            if (!File.Exists(options.FilePath)) return [];
            return File.ReadLines(options.FilePath)
                .Select(line => Normalize(line))
                .OfType<string>()
                .Where(p => !IsQuarantined(p))
                .Distinct(StringComparer.Ordinal)
                .ToList();
        }
        catch (IOException) { return []; }
    }

    private void LoadQuarantine()
    {
        lock (_gate)
        {
            if (_quarantineLoaded) return;
            try
            {
                if (File.Exists(QuarantineFilePath))
                    foreach (var proxy in File.ReadLines(QuarantineFilePath).Select(line => Normalize(line)).OfType<string>())
                        _quarantined.Add(proxy);
            }
            catch (IOException) { }
            _quarantineLoaded = true;
        }
    }

    private bool IsQuarantined(string proxy)
    {
        lock (_gate) return _quarantined.Contains(proxy);
    }

    private sealed record RefreshOutcome(List<string> Live, ProxyRefreshStats Stats);

    private async Task<RefreshOutcome> RefreshAsync(int target, bool spamhausEnabled, IReadOnlyList<string> previous,
        CancellationToken ct)
    {
        LoadQuarantine();
        var (fetched, sourcesOk) = await FetchSourcesAsync(ct);
        var candidates = OrderCandidates(previous, fetched);
        var funnel = new ProxyFunnel(sourcesOk, Sources.Length, candidates.Count, 0, 0, 0, 0, 0, 0);

        if (candidates.Count == 0)
        {
            var empty = new ProxyRefreshStats(0, 0, 0, 0, 0, spamhausEnabled, TimeSpan.Zero, Funnel: funnel);
            if (spamhausEnabled)
                throw new ProxyPoolValidationException(empty, "Spamhaus è attivo ma non ci sono candidati proxy da verificare.");
            return new RefreshOutcome([], empty);
        }

        var probe = await CreateProbeAsync(ct);
        var search = await SearchAsync(candidates, target, spamhausEnabled, probe, ct);
        funnel = search.Funnel with { SourcesOk = sourcesOk, SourcesTotal = Sources.Length, Unique = candidates.Count };
        var stats = new ProxyRefreshStats(search.Live.Count, search.Funnel.Tested, search.Funnel.Tested - search.Live.Count,
            search.SpamhausChecked, search.Funnel.SpamhausBlocked, spamhausEnabled, TimeSpan.Zero, Funnel: funnel);

        if (search.Fatal is { } fatal)
            throw new ProxyPoolValidationException(stats, $"Verifica Spamhaus non riuscita: {fatal.Message}", fatal);
        if (!spamhausEnabled) return new RefreshOutcome(search.Live, stats);

        var minimumReady = minimumReadyAfterSpamhaus is null
            ? MinimumReadyAfterSpamhausLimit
            : Math.Max(1, await minimumReadyAfterSpamhaus(ct));
        if (search.Live.Count < target && search.Live.Count < minimumReady)
            throw new ProxyPoolValidationException(stats,
                $"Spamhaus ha scartato i proxy disponibili: {search.Live.Count}/{target} validi; ne servono almeno {minimumReady} " +
                $"dopo {search.Funnel.SpamhausBlocked} listati ({funnel}).");

        return new RefreshOutcome(search.Live, stats);
    }

    /// <summary>Scarica le fonti in parallelo; per ogni candidato conta in quante compare e qual è la migliore.</summary>
    private async Task<(Dictionary<string, (int Count, int Best)> Candidates, int SourcesOk)> FetchSourcesAsync(
        CancellationToken ct)
    {
        var texts = await Task.WhenAll(Sources.Select(async source =>
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(SourceTimeout);
                return await http.GetStringAsync(source.Url, timeout.Token);
            }
            catch (Exception) when (!ct.IsCancellationRequested) { return null; /* una fonte pubblica può essere down */ }
        }));

        var candidates = new Dictionary<string, (int Count, int Best)>(StringComparer.Ordinal);
        var sourcesOk = 0;
        for (var i = 0; i < texts.Length; i++)
        {
            if (texts[i] is not { } text) continue;
            var found = ParseSource(text);
            if (found.Count > 0) sourcesOk++;
            foreach (var proxy in found)
                candidates[proxy] = candidates.TryGetValue(proxy, out var seen)
                    ? (seen.Count + 1, Math.Min(seen.Best, i))
                    : (1, i);
        }
        return (candidates, sourcesOk);
    }

    /// <summary>Estrae i proxy SOCKS5 da una lista in qualsiasi formato testuale (righe, CSV, JSON, prefissi di schema).</summary>
    internal static HashSet<string> ParseSource(string text)
    {
        var found = new HashSet<string>(StringComparer.Ordinal);
        foreach (System.Text.RegularExpressions.Match m in ProxyPattern.Matches(text))
        {
            var scheme = m.Groups["scheme"].Success ? m.Groups["scheme"].Value.ToLowerInvariant() : "socks5";
            if (scheme is not ("socks5" or "socks5h")) continue;
            if (Normalize($"{m.Groups["host"].Value}:{m.Groups["port"].Value}") is { } proxy) found.Add(proxy);
        }
        return found;
    }

    /// <summary>
    /// Ordine di prova: prima i proxy già validati, poi quelli citati da più fonti e dalle fonti migliori, a parità
    /// in ordine casuale (le liste sono spesso ordinate per IP). Al massimo N porte per IP.
    /// </summary>
    private List<string> OrderCandidates(IReadOnlyList<string> previous, Dictionary<string, (int Count, int Best)> fetched)
    {
        var ordered = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var perHost = new Dictionary<string, int>(StringComparer.Ordinal);
        var maxPorts = Math.Max(1, options.MaxPortsPerHost);

        void Add(string proxy)
        {
            if (IsQuarantined(proxy) || !seen.Add(proxy)) return;
            var host = HostOf(proxy);
            var count = perHost.GetValueOrDefault(host);
            if (count >= maxPorts) return;
            perHost[host] = count + 1;
            ordered.Add(proxy);
        }

        foreach (var proxy in previous) Add(proxy);
        foreach (var proxy in fetched
                     .Select(kv => (Proxy: kv.Key, kv.Value.Count, kv.Value.Best, Order: Random.Shared.Next()))
                     .OrderByDescending(x => x.Count).ThenBy(x => x.Best).ThenBy(x => x.Order)
                     .Select(x => x.Proxy))
            Add(proxy);

        return options.ValidationSample > 0 && ordered.Count > options.ValidationSample
            ? ordered.Take(options.ValidationSample).ToList()
            : ordered;
    }

    private async Task<Func<string, CancellationToken, Task<ProxyProbeResult>>> CreateProbeAsync(CancellationToken ct)
    {
        if (probeProxy is not null) return probeProxy;
        if (validateProxy is not null)
            return async (proxy, token) => await validateProxy(proxy, token) ? ProxyProbeResult.Accettato : ProxyProbeResult.SenzaTunnel;
        var probe = await SocksProxyProbe.CreateAsync(SocksProxyProbe.DefaultSmtpHosts, SocksProxyProbe.DefaultEchoHosts, ct);
        return probe.ProbeAsync;
    }

    private sealed record SearchOutcome(List<string> Live, ProxyFunnel Funnel, int SpamhausChecked, Exception? Fatal);

    private async Task<SearchOutcome> SearchAsync(IReadOnlyList<string> candidates, int target, bool spamhausEnabled,
        Func<string, CancellationToken, Task<ProxyProbeResult>> probe, CancellationToken ct)
    {
        var live = new List<string>();
        var exits = new HashSet<string>(StringComparer.Ordinal);
        int started = 0, tested = 0, tunnel = 0, smtp = 0, exit = 0, duplicate = 0, spamhausChecked = 0, blocked = 0;
        Exception? fatal = null;
        string? stopReason = null;
        using var spamhausGate = new SemaphoreSlim(SpamhausConcurrency);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (options.ValidationBudgetSeconds > 0) stop.CancelAfter(TimeSpan.FromSeconds(options.ValidationBudgetSeconds));

        void Stop(string reason)
        {
            Interlocked.CompareExchange(ref stopReason, reason, null);
            try { stop.Cancel(); } catch (ObjectDisposedException) { }
        }

        try
        {
            await Parallel.ForEachAsync(candidates, new ParallelOptions
            {
                MaxDegreeOfParallelism = Math.Max(1, options.ValidationWorkers), CancellationToken = stop.Token,
            }, async (proxy, token) =>
            {
                Interlocked.Increment(ref started);
                ProxyProbeResult result;
                try { result = await probe(proxy, token); }
                catch (Exception) when (!token.IsCancellationRequested) { result = ProxyProbeResult.SenzaTunnel; }
                // Le verifiche interrotte dallo stop non contano come provate.
                if (token.IsCancellationRequested) return;
                Interlocked.Increment(ref tested);

                switch (result.Stage)
                {
                    case ProxyProbeStage.Tunnel: Interlocked.Increment(ref tunnel); return;
                    case ProxyProbeStage.Smtp: Interlocked.Increment(ref smtp); return;
                    case ProxyProbeStage.Exit: Interlocked.Increment(ref exit); return;
                }

                // Un IP di uscita vale un proxy: due ingressi verso la stessa uscita non cambiano IP agli occhi del server.
                var key = result.ExitAddress?.ToString() ?? HostOf(proxy);
                lock (live)
                {
                    if (live.Count >= target) return;
                    if (!exits.Add(key)) { duplicate++; return; }
                }

                if (spamhausEnabled)
                {
                    SpamhausProxyCheckResult check;
                    await spamhausGate.WaitAsync(token);
                    try
                    {
                        check = result.ExitAddress is { } address
                            ? await spamhaus!.CheckAddressAsync(address, token)
                            : await spamhaus!.CheckAsync(proxy, token);
                    }
                    catch (Exception ex) when (!token.IsCancellationRequested)
                    {
                        Interlocked.CompareExchange(ref fatal, ex, null);
                        Stop("errore Spamhaus");
                        return;
                    }
                    finally { spamhausGate.Release(); }

                    Interlocked.Increment(ref spamhausChecked);
                    if (check.Verdict == SpamhausProxyVerdict.Listed)
                    {
                        Quarantine(proxy, "spamhaus-api");
                        if (Interlocked.Increment(ref blocked) >= MaxSpamhausDiscards())
                            Stop($"raggiunto il limite di {MaxSpamhausDiscards()} proxy listati");
                        return;
                    }
                }

                lock (live)
                {
                    if (live.Count < target) live.Add(proxy);
                    if (live.Count >= target) Stop("target raggiunto");
                }
            });
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { /* target, limite o tempo massimo */ }

        if (stopReason is null)
            stopReason = started >= candidates.Count
                ? "candidati esauriti"
                : $"tempo massimo di {options.ValidationBudgetSeconds}s raggiunto";
        var funnel = new ProxyFunnel(0, 0, candidates.Count, tested, tunnel, smtp, exit, duplicate, blocked, stopReason);
        return new SearchOutcome(live, funnel, spamhausChecked, fatal);
    }

    private int MaxSpamhausDiscards() => Math.Max(1, options.MaxSpamhausDiscards);

    private static string HostOf(string proxy)
    {
        var start = proxy.IndexOf("://", StringComparison.Ordinal);
        var host = start < 0 ? proxy : proxy[(start + 3)..];
        var colon = host.LastIndexOf(':');
        return colon < 0 ? host : host[..colon];
    }

    private void RicordaRefresh(ProxyRefreshStats stats)
    {
        lock (_gate)
        {
            _lastRefresh = DateTimeOffset.UtcNow;
            _lastRefreshStats = stats;
        }
    }

    private async Task NotifyRefreshAsync(ProxyRefreshStats stats)
    {
        if (onRefresh is not null)
        {
            try { await onRefresh(stats.Ready, stats.Candidates, stats.Duration); }
            catch (Exception) { /* il logging non deve fermare la verifica */ }
        }
        if (onRefreshStats is not null)
        {
            try { await onRefreshStats(stats); }
            catch (Exception) { /* il logging non deve fermare la verifica */ }
        }
    }

    /// <summary>Forma canonica <c>socks5://host:porta</c>: socks5h è equivalente, perché al proxy si invia sempre un IP.</summary>
    private static string? Normalize(string line, string defaultScheme = "socks5")
    {
        var text = line.Trim();
        if (text.Length == 0 || text.StartsWith('#')) return null;
        if (!text.Contains("://", StringComparison.Ordinal)) text = $"{defaultScheme}://{text}";
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme is not ("socks5" or "socks5h") ||
            uri.Host.Length == 0 || uri.Port is <= 0 or > 65535 || uri.UserInfo.Length > 0) return null;
        var host = uri.DnsSafeHost.Contains(':') ? $"[{uri.DnsSafeHost}]" : uri.DnsSafeHost;
        return $"socks5://{host}:{uri.Port}";
    }
}
