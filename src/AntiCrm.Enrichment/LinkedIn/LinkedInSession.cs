using System.Net;
using System.Text.Json;
using AntiCrm.Enrichment.Http;

namespace AntiCrm.Enrichment.LinkedIn;

public class LinkedInException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Credenziali mancanti o rifiutate (cookie li_at scaduto).</summary>
public sealed class LinkedInAuthException(string message) : LinkedInException(message);

/// <summary>LinkedIn limita o sfida la sessione (403/429/999): fermarsi.</summary>
public sealed class LinkedInBlockedException(string message) : LinkedInException(message);

public sealed class LinkedInNotFoundException(string message) : LinkedInException(message);

/// <summary>Trasporto HTTP verso LinkedIn (cookie di sessione + impronta Chrome). Astrazione per i test.</summary>
public interface ILinkedInHttp
{
    Task<HttpRisposta> GetAsync(string url, string accept, CancellationToken ct);

    /// <summary>
    /// Vero se LinkedIn ha cancellato il cookie li_at della sessione (Set-Cookie «li_at=delete me», scaduto): da lì in poi le
    /// richieste partirebbero senza cookie e finirebbero in un ciclo di redirect.
    /// </summary>
    bool CookieRevocato => false;

    /// <summary>
    /// Il li_at che la sessione userebbe ora (senza virgolette), anche se LinkedIn l'ha ruotato con un Set-Cookie; null se
    /// non c'è o è stato revocato («delete me»). Serve a salvare il cookie rinnovato.
    /// </summary>
    string? LiAtCorrente => null;

    /// <summary>Scadenza (UTC) del li_at corrente se LinkedIn l'ha indicata nel Set-Cookie; null se ignota.</summary>
    DateTime? LiAtScadeIl => null;
}

/// <summary>
/// Trasporto verso LinkedIn con un'impronta coerente con un browser vero. L'impronta TLS/HTTP2 e gli header di
/// base (User-Agent, sec-ch-ua, Accept-Language) sono quelli di Chrome di <see cref="CurlWebFetcher"/>; sopra questi:
/// <list type="bullet">
/// <item>Le pagine HTML sono navigazioni interne al sito: <c>Sec-Fetch-Site: same-origin</c> con il Referer del feed, senza
/// token CSRF (un browser non lo manda navigando).</item>
/// <item>Le chiamate Voyager (JSON) hanno la forma di una XHR della web app: <c>Sec-Fetch-Mode: cors</c>,
/// <c>Sec-Fetch-Dest: empty</c>, niente header di navigazione, <c>csrf-token</c>, <c>x-restli-protocol-version</c> e
/// <c>x-li-lang</c>. In passato partivano come navigazioni con l'Accept HTML: l'Accept JSON passato andava perso.</item>
/// <item>Il JSESSIONID non si inventa: è quello che LinkedIn assegna con la prima risposta (Set-Cookie). Se manca ancora
/// alla prima chiamata Voyager, una navigazione al feed lo fa assegnare; solo se LinkedIn non lo manda si genera.</item>
/// </list>
/// Le risposte aggiornano i cookie della sessione (anche un li_at ruotato da LinkedIn), che restano in memoria.
/// </summary>
public sealed class CurlLinkedInHttp : ILinkedInHttp, IDisposable
{
    public const string JsessionCookie = "JSESSIONID";
    private static readonly Uri BaseUri = new(LinkedInSession.Base);
    private readonly IWebFetcher _fetcher;
    private readonly CookieContainer _cookies;
    private readonly SemaphoreSlim _avvio = new(1, 1);

    /// <param name="fetcher">Trasporto HTTP; null = Chrome con gli header passati che vincono su quelli del browser. Deve
    /// usare <paramref name="cookies"/> come contenitore dei cookie.</param>
    public CurlLinkedInHttp(string liAt, IWebFetcher? fetcher = null, CookieContainer? cookies = null)
    {
        _cookies = cookies ?? new CookieContainer();
        _cookies.Add(new Cookie("li_at", liAt, "/", ".linkedin.com"));
        _fetcher = fetcher ?? new CurlWebFetcher(_cookies, headerPolicy: CurlImpersonate.Http.BrowserHeaderPolicy.AllowUserOverride,
            maxRedirects: RedirectMassimi);
    }

    /// <summary>
    /// Redirect seguiti al massimo: le catene legittime di LinkedIn sono di uno o due passi, e in un ciclo ogni passo è una
    /// richiesta in più contata dall'account.
    /// </summary>
    public const int RedirectMassimi = 5;

    private Cookie? LiAtValido => _cookies.GetCookies(BaseUri).Cast<Cookie>().FirstOrDefault(c => c.Name == "li_at" && c.Value.Trim('"') is { Length: > 0 } v
        && !v.Equals("delete me", StringComparison.OrdinalIgnoreCase));

    public string? LiAtCorrente => LiAtValido?.Value.Trim('"');

    public DateTime? LiAtScadeIl => LiAtValido is { } c && c.Expires != DateTime.MinValue ? c.Expires.ToUniversalTime() : null;

    /// <summary>Nessun li_at valido fra i cookie che partirebbero verso LinkedIn (quelli scaduti il contenitore li toglie da sé).</summary>
    public bool CookieRevocato => !_cookies.GetCookies(BaseUri).Any(c => c.Name == "li_at" && c.Value.Trim('"') is { Length: > 0 } v
        && !v.Equals("delete me", StringComparison.OrdinalIgnoreCase));

    /// <summary>Il JSESSIONID della sessione senza virgolette, o null se LinkedIn non l'ha ancora assegnato.</summary>
    public string? Jsession => _cookies.GetCookies(BaseUri)[JsessionCookie]?.Value.Trim('"') is { Length: > 0 } v ? v : null;

    /// <summary>Quante volte il JSESSIONID è stato generato perché LinkedIn non l'ha assegnato.</summary>
    public int JsessionGenerati { get; private set; }

    public async Task<HttpRisposta> GetAsync(string url, string accept, CancellationToken ct)
    {
        if (accept == LinkedInSession.HtmlAccept) return await _fetcher.GetAsync(url, HeaderNavigazione(), TimeSpan.FromSeconds(30), ct: ct);
        var csrf = await JsessionAsync(ct);
        return await _fetcher.GetAsync(url, HeaderVoyager(accept, csrf), TimeSpan.FromSeconds(30), ct: ct);
    }

    /// <summary>Navigazione da un'altra pagina del sito (il feed): il caso tipico di chi apre un profilo o un'azienda.</summary>
    public static Dictionary<string, string> HeaderNavigazione() => new()
    {
        ["Sec-Fetch-Site"] = "same-origin",
        ["Referer"] = $"{LinkedInSession.Base}/feed/",
    };

    /// <summary>XHR della web app verso Voyager. I valori vuoti tolgono gli header di navigazione del browser imitato.</summary>
    public static Dictionary<string, string> HeaderVoyager(string accept, string csrf) => new()
    {
        ["Accept"] = accept,
        ["Upgrade-Insecure-Requests"] = "",
        ["Sec-Fetch-User"] = "",
        ["Sec-Fetch-Site"] = "same-origin",
        ["Sec-Fetch-Mode"] = "cors",
        ["Sec-Fetch-Dest"] = "empty",
        ["Priority"] = "u=1, i",
        ["Referer"] = $"{LinkedInSession.Base}/feed/",
        ["csrf-token"] = csrf,
        ["x-restli-protocol-version"] = "2.0.0",
        ["x-li-lang"] = "en_US",
    };

    /// <summary>
    /// Il token CSRF di Voyager è il JSESSIONID. Se LinkedIn non l'ha ancora assegnato (nessuna pagina letta finora), una
    /// navigazione al feed lo fa assegnare, come succede in un browser che apre il sito. Se nemmeno così arriva (risposta
    /// anomala, rete) se ne genera uno nel formato di LinkedIn: è quello che si faceva sempre prima.
    /// </summary>
    private async Task<string> JsessionAsync(CancellationToken ct)
    {
        if (Jsession is { } noto) return noto;
        await _avvio.WaitAsync(ct);
        try
        {
            if (Jsession is { } appenaNoto) return appenaNoto;
            try
            {
                // Apertura diretta del sito (barra degli indirizzi): niente Referer, Sec-Fetch-Site resta «none».
                await _fetcher.GetAsync($"{LinkedInSession.Base}/feed/", new Dictionary<string, string>(), TimeSpan.FromSeconds(30), ct: ct);
            }
            catch (Exception ex) when (ex is HttpRequestException or TimeoutException or IOException) { }
            if (Jsession is { } assegnato) return assegnato;
            var generato = $"ajax:{Random.Shared.NextInt64(1_000_000_000_000_000, 9_999_999_999_999_999)}";
            _cookies.Add(new Cookie(JsessionCookie, $"\"{generato}\"", "/", ".www.linkedin.com"));
            JsessionGenerati++;
            return generato;
        }
        finally { _avvio.Release(); }
    }

    public void Dispose()
    {
        (_fetcher as IDisposable)?.Dispose();
        _avvio.Dispose();
    }
}

/// <summary>
/// Porting di enrich.LinkedInSession: richieste HTML/JSON con ritmo 5–10 s, cache limitata, tolleranza ai login wall
/// (3 di fila → verifica del cookie su una pagina pubblica), nessun retry sugli status (un retry trasforma un blocco
/// morbido in uno duro). Un'unica istanza per processo: il lock serializza le richieste (risorsa "linkedin").
/// </summary>
/// <param name="gate">Semaforo di accesso a LinkedIn. Condiviso fra tutte le sessioni del processo, così una sola
/// richiesta alla volta parte verso LinkedIn; se assente la sessione usa un semaforo proprio.</param>
/// <param name="cacheStore">Cache persistente: letta prima della rete, fuori dal semaforo, e scritta dopo
/// una risposta valida. Null = solo la cache in memoria.</param>
public sealed class LinkedInSession(ILinkedInHttp http, TimeSpan? delayMin = null, TimeSpan? delayMax = null,
    TimeSpan? cooldownMin = null, TimeSpan? cooldownMax = null, SemaphoreSlim? gate = null, TimeSpan? richiestaDeadline = null,
    ILinkedInCacheStore? cacheStore = null)
{
    public const string Base = "https://www.linkedin.com";
    public const string HtmlAccept = "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8";
    public const string JsonAccept = "application/vnd.linkedin.normalized+json+2.1";
    private const string CookieProbeUrl = "https://www.linkedin.com/company/microsoft/";
    private const int LoginWallTolerance = 3;
    /// <summary>
    /// Redirect non risolti consecutivi oltre i quali la sessione è considerata morta: con un li_at scaduto o a metà LinkedIn
    /// rimanda in ciclo ogni richiesta Voyager (302), senza mai passare da una pagina di login riconoscibile.
    /// </summary>
    public const int RedirectNonRisoltiTolleranza = 3;
    private const int CacheMax = 64;
    /// <summary>
    /// Durata di una voce della cache in memoria: serve a riusare le risposte dentro un job; più a lungo c'è la cache
    /// persistente. Il limite fa sì che i dati di un Contatto cancellato non restino in memoria per giorni.
    /// </summary>
    public static readonly TimeSpan ValiditaMemoria = TimeSpan.FromMinutes(15);
    private static readonly string[] BlockMarkers = ["/checkpoint", "/authwall", "/uas/login", "/login"];

    private readonly TimeSpan _min = delayMin ?? TimeSpan.FromSeconds(5);
    private readonly TimeSpan _max = delayMax ?? TimeSpan.FromSeconds(10);
    // Cooldown dopo il rilascio del lock (enrich.py: _LINKEDIN_COOLDOWN). Sta fuori dal lock: il worker
    // successivo parte subito, e la sua prima richiesta di rete applica comunque il proprio pacing.
    private readonly TimeSpan _cooldownMin = cooldownMin ?? TimeSpan.FromSeconds(3);
    private readonly TimeSpan _cooldownMax = cooldownMax ?? TimeSpan.FromSeconds(6);
    // Limite wall-clock di una richiesta (LINKEDIN_REQUEST_DEADLINE).
    private readonly TimeSpan _deadline = richiestaDeadline ?? TimeSpan.FromSeconds(45);
    private readonly SemaphoreSlim _lock = gate ?? new SemaphoreSlim(1, 1);
    private readonly Dictionary<string, (string Corpo, DateTime Scade)> _cache = [];
    private readonly LinkedList<string> _ordine = new();
    private int _loginWalls;
    private int _redirectNonRisolti;

    private int _requestsMade;
    private int _cacheHits;
    private int _cacheHitsPersistenti;

    public int RequestsMade => _requestsMade;
    /// <summary>Letture servite da una cache (in memoria o persistente) senza richiesta di rete.</summary>
    public int CacheHits => _cacheHits;
    /// <summary>Di <see cref="CacheHits"/>, quelle servite dalla cache persistente.</summary>
    public int CacheHitsPersistenti => _cacheHitsPersistenti;
    /// <summary>Errori consecutivi della ricerca interna dopo i quali la si salta per il resto della sessione.</summary>
    public const int MaxErroriRicerca = 3;
    private int _erroriRicerca;
    /// <summary>
    /// Vero dopo <see cref="MaxErroriRicerca"/> errori consecutivi: un singolo errore transitorio (redirect, 5xx)
    /// non deve spegnere la ricerca per tutte le aziende del job. Un successo azzera il conteggio.
    /// </summary>
    public bool SearchDisabled => Volatile.Read(ref _erroriRicerca) >= MaxErroriRicerca;
    public void RegistraErroreRicerca() => Interlocked.Increment(ref _erroriRicerca);
    public void RegistraRicercaRiuscita() => Volatile.Write(ref _erroriRicerca, 0);

    /// <summary>
    /// Notifica ogni richiesta non riuscita (HTTP ≥ 400 esclusi i 404, login wall, errori di rete): (URL, stato HTTP o 0, messaggio).
    /// Molti chiamanti tollerano l'errore e passano a un'alternativa; questo aggancio permette comunque di registrarlo
    /// nel log di sistema. Un'eccezione dell'aggancio non deve mai interrompere la richiesta.
    /// </summary>
    public Action<string, int, string>? ErroreRichiesta { get; set; }

    /// <summary>
    /// Notifica ogni richiesta arrivata a LinkedIn (qualunque stato HTTP), con il suo tipo (<see cref="TipiRichiestaLinkedIn"/>):
    /// serve a contare i consumi dell'account per il budget giornaliero. Le letture dalle cache non contano.
    /// Un'eccezione dell'aggancio non deve mai interrompere la richiesta.
    /// </summary>
    public Func<string, CancellationToken, Task>? RichiestaFatta { get; set; }

    private T Segnala<T>(T ex, string url, int status) where T : Exception
    {
        try { ErroreRichiesta?.Invoke(url, status, ex.Message); }
        catch { /* il log non deve rompere la lettura */ }
        return ex;
    }

    private async Task PaceAsync(CancellationToken ct)
    {
        if (_max <= TimeSpan.Zero) return;
        var ms = _min.TotalMilliseconds + Random.Shared.NextDouble() * (_max - _min).TotalMilliseconds;
        await Task.Delay(TimeSpan.FromMilliseconds(ms), ct);
    }

    /// <summary>
    /// Pausa dopo una richiesta di rete, eseguita dopo il rilascio del lock. Disattiva insieme al pacing nei test.
    /// Una cancellazione durante la pausa non deve sostituire il risultato già ottenuto (o un errore di blocco): la
    /// cache è già aggiornata e il chiamante vedrà la cancellazione alla prossima operazione.
    /// </summary>
    private async Task CooldownAsync(CancellationToken ct)
    {
        if (_max <= TimeSpan.Zero || _cooldownMax <= TimeSpan.Zero) return;
        var ms = _cooldownMin.TotalMilliseconds + Random.Shared.NextDouble() * (_cooldownMax - _cooldownMin).TotalMilliseconds;
        try { await Task.Delay(TimeSpan.FromMilliseconds(ms), ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }

    private void Memorizza(string key, string value)
    {
        if (_cache.TryAdd(key, (value, DateTime.UtcNow + ValiditaMemoria))) _ordine.AddLast(key);
        while (_cache.Count > CacheMax)
        {
            _cache.Remove(_ordine.First!.Value);
            _ordine.RemoveFirst();
        }
    }

    private async Task<bool> CookieIsAliveAsync(CancellationToken ct)
    {
        try
        {
            var r = await http.GetAsync(CookieProbeUrl, HtmlAccept, ct);
            await ContaAsync(CookieProbeUrl, ct);
            return !http.CookieRevocato && !BlockMarkers.Any(r.Url.Contains);
        }
        catch (Exception ex) when (ex is HttpRequestException or TimeoutException or IOException) { return true; }
    }

    private async Task<Exception> LoginWallErrorAsync(string finalUrl, string requested, CancellationToken ct)
    {
        _loginWalls++;
        if (_loginWalls >= LoginWallTolerance)
        {
            if (await CookieIsAliveAsync(ct)) _loginWalls = 0;
            else
                return new LinkedInAuthException(
                    $"redirected to a login wall ({finalUrl}), and {CookieProbeUrl} is walled too -- the li_at cookie is expired or invalid.");
        }
        return new LinkedInException($"{requested} redirected to a login wall ({finalUrl}) -- that page is gated; the session is still valid");
    }

    private LinkedInAuthException CookieRevocatoErrore() => new(
        "LinkedIn ha revocato il cookie li_at di questa sessione (lo ha cancellato in una risposta): rinnovalo in Setup › LinkedIn.");

    private async Task<HttpRisposta> RichiestaAsync(string url, string accept, CancellationToken ct)
    {
        // Senza li_at ogni richiesta finirebbe in un ciclo di redirect e consumerebbe richieste dell'account: non parte.
        if (http.CookieRevocato) throw Segnala(CookieRevocatoErrore(), url, 0);
        Interlocked.Increment(ref _requestsMade);
        await PaceAsync(ct);
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(_deadline);
            var r = await http.GetAsync(url, accept, cts.Token);
            await ContaAsync(url, ct);
            return r;
        }
        catch (Exception ex) when (ex is HttpRequestException or TimeoutException or IOException ||
                                   ex is OperationCanceledException && !ct.IsCancellationRequested)
        {
            // Una richiesta andata in timeout o interrotta può essere arrivata a LinkedIn: si conta comunque, altrimenti il
            // consumo mostrato resta sotto quello reale proprio quando la rete va male e si ritenta.
            await ContaAsync(url, ct);
            throw Segnala(new LinkedInException($"request failed for {url}: {ex.Message}", ex), url, 0);
        }
    }

    private async Task Classifica(HttpRisposta r, string url, bool allow404, CancellationToken ct)
    {
        if (r.Status == 401) throw Segnala(new LinkedInAuthException("LinkedIn rejected the cookie (401). Refresh li_at."), url, 401);
        if (r.Status is 403 or 429 or 999)
            throw Segnala(new LinkedInBlockedException($"LinkedIn returned HTTP {r.Status} for {url} -- rate-limited or blocked. Stop and retry much later."), url, r.Status);
        if (r.Status == 404)
        {
            if (allow404) return;
            throw new LinkedInNotFoundException($"404 for {url}");
        }
        // LinkedIn che cancella li_at (di solito con un redirect) ha revocato la sessione: rinnovare il cookie è l'unico rimedio.
        if (http.CookieRevocato) throw Segnala(CookieRevocatoErrore(), url, r.Status);
        if (BlockMarkers.Any(r.Url.Contains)) throw Segnala(await LoginWallErrorAsync(r.Url, url, ct), url, r.Status);
        _loginWalls = 0;
        if (r.Status >= 400) throw Segnala(new LinkedInException($"HTTP {r.Status} for {url}"), url, r.Status);
        // I redirect si seguono: uno stato 3xx finale è un redirect non risolto (ciclo o cookie non più valido) e il corpo è
        // vuoto. Trattarlo come risposta valida darebbe pagine e profili vuoti senza alcun errore.
        if (r.Status is >= 300 and < 400)
        {
            var dettaglio = $"HTTP {r.Status} (redirect non risolto{(r.Url == url ? "" : $", ultimo passo {r.Url}")}) for {url}";
            // Un redirect isolato può dipendere dalla singola risorsa; una serie senza nessuna risposta valida in mezzo è il
            // cookie li_at non più accettato: l'elemento si ferma (il job con lui) invece di proseguire solo sul web e
            // escludere le persone con «profilo non leggibile».
            if (++_redirectNonRisolti >= RedirectNonRisoltiTolleranza)
                throw Segnala(new LinkedInAuthException(
                    $"LinkedIn rimanda in ciclo le richieste ({_redirectNonRisolti} redirect non risolti di fila): il cookie li_at non funziona più, rinnovalo in Setup › LinkedIn. Ultimo errore: {dettaglio}"), url, r.Status);
            throw Segnala(new LinkedInException(dettaglio), url, r.Status);
        }
        _redirectNonRisolti = 0;
    }

    /// <summary>enrich.LinkedInSession.get_html</summary>
    /// <param name="usaCache">False per leggere sempre dalla rete (la prova della Diagnostica deve provare il cookie).</param>
    public Task<string> GetHtmlAsync(string path, bool allow404 = false, CancellationToken ct = default, bool usaCache = true) =>
        LeggiAsync(path.StartsWith("http") ? path : Base + path, json: false, allow404, usaCache, ct);

    /// <summary>
    /// Prova la sessione leggendo la pagina di controllo (una pagina aziendale molto nota): serve al test di
    /// connessione in Impostazioni › Diagnostica. Solleva le stesse eccezioni classificate delle altre letture
    /// (cookie scaduto, blocco, rete), così il messaggio è quello vero di LinkedIn. Non passa dalle cache.
    /// </summary>
    public async Task<string> ProvaAsync(CancellationToken ct = default)
    {
        var html = await GetHtmlAsync(CookieProbeUrl, allow404: true, ct, usaCache: false);
        if (html.Length == 0) throw new LinkedInException("LinkedIn non ha restituito la pagina di prova (404)");
        // La pagina aziendale si legge anche con una sessione mezza scaduta: la ricerca interna (e la scheda Persone)
        // invece rimbalza in un ciclo di redirect, e «Trova pagina LinkedIn» finisce in «Ricerca LinkedIn non disponibile».
        // Si prova anche lei, così la Diagnostica lo dice prima di lanciare un job.
        try { await GetHtmlAsync(SearchProbePath, ct: ct, usaCache: false); }
        catch (LinkedInException ex) when (ex is not (LinkedInAuthException or LinkedInBlockedException))
        {
            throw new LinkedInException(
                "La pagina aziendale di prova si legge, ma la ricerca interna di LinkedIn non risponde " +
                $"({ex.Message}). Di solito il cookie li_at va rinnovato in Setup › LinkedIn: senza ricerca " +
                "«Trova pagina LinkedIn» si ferma su «Ricerca LinkedIn non disponibile».", ex);
        }
        return $"pagina di prova letta ({html.Length.ToString("N0")} caratteri), ricerca interna raggiungibile";
    }

    /// <summary>Ricerca aziende usata come seconda prova della Diagnostica: richiede una sessione davvero attiva.</summary>
    private const string SearchProbePath = "/search/results/companies/?keywords=microsoft";

    /// <summary>enrich.LinkedInSession.get_json (endpoint Voyager con lo stesso cookie).</summary>
    public async Task<JsonDocument> GetJsonAsync(string path, CancellationToken ct = default) =>
        JsonDocument.Parse(await LeggiAsync(path.StartsWith("http") ? path : Base + path, json: true, allow404: false, usaCache: true, ct));

    /// <summary>
    /// Lettura comune di HTML e JSON: cache in memoria, poi cache persistente (entrambe fuori dal semaforo: una risposta
    /// già nota non aspetta la richiesta in volo di un altro), poi la rete sotto il semaforo con pacing e cooldown.
    /// Solo le risposte valide e non vuote finiscono in cache; un 404 tollerato restituisce "" e non si salva.
    /// </summary>
    private async Task<string> LeggiAsync(string url, bool json, bool allow404, bool usaCache, CancellationToken ct)
    {
        var key = json ? "json " + url : url;
        var validita = usaCache && cacheStore is not null ? ValiditaCacheLinkedIn.Per(url) : null;
        if (usaCache)
        {
            if (InMemoria(key) is { } inMemoria) return inMemoria;
            if (validita is not null && await LeggiCachePersistenteAsync(key, ct) is { } salvato)
            {
                Interlocked.Increment(ref _cacheHits);
                Interlocked.Increment(ref _cacheHitsPersistenti);
                lock (_cache) Memorizza(key, salvato);
                return salvato;
            }
        }

        var inRete = false;
        string body;
        await _lock.WaitAsync(ct);
        try
        {
            // Un'altra lettura dello stesso URL può averlo appena scaricato mentre questa aspettava il semaforo.
            if (usaCache && InMemoria(key) is { } appenaLetto) return appenaLetto;
            inRete = true;
            var r = await RichiestaAsync(url, json ? JsonAccept : HtmlAccept, ct);
            await Classifica(r, url, allow404, ct);
            if (r.Status == 404) return "";
            if (json)
            {
                if (r.Body.Length == 0) throw Segnala(new LinkedInException($"empty response from {url}"), url, r.Status);
                try { JsonDocument.Parse(r.Body).Dispose(); }
                catch (JsonException ex) { throw Segnala(new LinkedInException($"non-JSON response from {url}", ex), url, r.Status); }
            }
            body = r.Body;
            if (body.Length > 0) lock (_cache) Memorizza(key, body);
        }
        finally
        {
            _lock.Release();
            if (inRete) await CooldownAsync(ct);
        }
        if (validita is { } v && body.Length > 0) await ScriviCachePersistenteAsync(key, url, body, v, ct);
        return body;
    }

    private string? InMemoria(string key)
    {
        lock (_cache)
        {
            if (!_cache.TryGetValue(key, out var cached)) return null;
            if (cached.Scade <= DateTime.UtcNow)
            {
                _cache.Remove(key);
                _ordine.Remove(key);
                return null;
            }
            Interlocked.Increment(ref _cacheHits);
            return cached.Corpo;
        }
    }

    private async Task ContaAsync(string url, CancellationToken ct)
    {
        if (RichiestaFatta is null) return;
        try { await RichiestaFatta(TipiRichiestaLinkedIn.Di(url), ct); }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested) { /* il conteggio non deve rompere la lettura */ }
    }

    // Un guasto della cache persistente non deve mai far fallire la lettura: si va in rete (o si rinuncia a salvare).
    private async Task<string?> LeggiCachePersistenteAsync(string key, CancellationToken ct)
    {
        try { return await cacheStore!.LeggiAsync(key, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested) { return null; }
    }

    private async Task ScriviCachePersistenteAsync(string key, string url, string body, TimeSpan validita, CancellationToken ct)
    {
        try { await cacheStore!.ScriviAsync(key, url, body, validita, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested) { }
    }
}

/// <summary>Tipi di richiesta LinkedIn per il budget giornaliero: le ricerche e i profili sono quelli che LinkedIn sorveglia.</summary>
public static class TipiRichiestaLinkedIn
{
    public const string Ricerca = "ricerca";
    public const string Profilo = "profilo";
    public const string Altra = "altra";

    public static string Di(string url)
    {
        var u = url ?? "";
        if (u.Contains("/voyager/api/search/", StringComparison.OrdinalIgnoreCase) || u.Contains("/search/results/", StringComparison.OrdinalIgnoreCase))
            return Ricerca;
        if (u.Contains("/voyager/api/identity/", StringComparison.OrdinalIgnoreCase) || u.Contains("linkedin.com/in/", StringComparison.OrdinalIgnoreCase))
            return Profilo;
        return Altra;
    }
}
