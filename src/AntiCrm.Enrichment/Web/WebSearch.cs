using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using AngleSharp.Html.Parser;
using AntiCrm.Enrichment.Http;
using AntiCrm.Enrichment.Text;

namespace AntiCrm.Enrichment.Web;

public sealed record RisultatoRicerca(string Title, string Url, string Snippet);

public sealed record EsitoRicerca(string Query, IReadOnlyList<RisultatoRicerca> Results, string? Error, string Motore = "");

/// <summary>
/// enrich.WebTools.web_search: catena di backend con fallback. Prima il backend JSON self-hostato
/// (SearXNG, via <see cref="ISearchBackend"/>), poi lo scraping HTML di DuckDuckGo → Bing come
/// ultima spiaggia.
/// </summary>
public sealed partial class WebSearch
{
    private const string DdgUrl = "https://html.duckduckgo.com/html/";
    private const string BingUrl = "https://www.bing.com/search";
    public const int WebFetchChars = 6000;
    private static readonly HtmlParser Html = new();

    private readonly IWebFetcher http;
    private readonly IReadOnlyList<ISearchBackend> _backend;
    private readonly RicercaCache? _cache;

    /// <param name="searxngUrl">URL statico di SearXNG (valore di partenza dall'ambiente).</param>
    /// <param name="searxngDinamico">Provider che risolve l'URL di SearXNG a ogni ricerca (Impostazioni app);
    /// se ritorna null si ripiega su <paramref name="searxngUrl"/>.</param>
    /// <param name="cache">Cache opzionale dei risultati con TTL; null = nessuna cache.</param>
    public WebSearch(IWebFetcher http, string? searxngUrl = null, Func<CancellationToken, Task<string?>>? searxngDinamico = null,
        RicercaCache? cache = null)
    {
        this.http = http;
        _cache = cache;
        // L'URL risolto viaggia nel delegato del backend: il valore statico è solo il punto di partenza e resta
        // vuoto quando l'indirizzo arriva dalle Impostazioni (il provider dinamico). Il backend JSON è
        // avvolto in un decoratore di resilienza (timeout, ritentativi, circuit-breaker).
        _backend =
        [
            new ResilientSearchBackend(new SearxngBackend(http, Risolutore(searxngUrl, searxngDinamico))),
            // Fallback HTML (ultima spiaggia): DuckDuckGo → Bing, con lo stesso circuit-breaker così un motore
            // che blocca (202/403/429) viene saltato per un po' invece di essere interrogato a ogni query.
            new ResilientSearchBackend(new HtmlSearchBackend("duckduckgo", DdgAsync), ResilienzaHtml),
            // Bing prima in RSS e solo dopo in HTML: il feed è la stessa SERP senza JavaScript e senza i moduli
            // di ripiego che lo scraping HTML legge come risultati organici.
            new ResilientSearchBackend(new HtmlSearchBackend("bing-rss", BingRssAsync), ResilienzaHtml),
            new ResilientSearchBackend(new HtmlSearchBackend("bing", BingAsync), ResilienzaHtml),
        ];
    }

    // Scraper HTML: nessun ritentativo (un blocco non passa riprovando), stesso circuito degli altri backend.
    private static readonly ResilienzaOpzioni ResilienzaHtml = ResilienzaOpzioni.Predefinite with { TentativiExtra = 0 };

    // «dinamico ?? statico»: se il provider dinamico è assente usa il valore statico; se c'è ma ritorna null,
    // ripiega sul valore statico. Replica la risoluzione d'indirizzo storica.
    private static Func<CancellationToken, Task<string?>> Risolutore(string? statico, Func<CancellationToken, Task<string?>>? dinamico)
        => dinamico is null ? _ => Task.FromResult(statico) : async ct => await dinamico(ct) ?? statico;

    public async Task<EsitoRicerca> SearchAsync(string query, int maxResults = 8, CancellationToken ct = default)
    {
        query = (query ?? "").Trim();
        if (query.Length == 0) return new EsitoRicerca(query, [], "empty query");
        var limit = Math.Max(1, maxResults);

        // Cache: si memorizzano solo gli esiti con risultati (vedi Successo), così un fallimento transitorio
        // non resta congelato per tutto il TTL. Lo \u0000 separa limite e query senza collisioni.
        var chiave = $"{limit}\u0000{query}";
        if (_cache is not null && _cache.TryGet(chiave, out var inCache)) return inCache;

        var errors = new List<string>();
        var siti = FiltriSite(query);

        // Backend JSON self-hostato (SearXNG): se non configurato ritorna errore vuoto e viene saltato in
        // silenzio, senza finire tra gli errori dei motori.
        foreach (var backend in _backend)
        {
            var (results, _) = await EseguiAsync(backend.Nome, backend.CercaAsync, query, limit, errors, ct);
            if (results is null) continue;
            // Con «site:» contano solo i risultati di quel sito. Un motore che ignora l'operatore (Bing, e SearXNG
            // con il solo Bing attivo) restituisce pagine qualunque: non è un successo, e la catena deve proseguire
            // invece di fermarsi su risultati che nessun chiamante può usare.
            if (siti.Count > 0)
            {
                results = [.. results.Where(r => siti.Any(s => NelSito(r.Url, s)))];
                if (results.Count == 0)
                {
                    errors.Add($"{backend.Nome}: no results on {string.Join(" | ", siti.Select(s => s.Host + s.Path))} (site: ignorato)");
                    continue;
                }
            }
            return Successo(chiave, query, backend.Nome, results);
        }

        return new EsitoRicerca(query, [], string.Join("; ", errors));
    }

    /// <summary>Sito richiesto con l'operatore <c>site:</c>: dominio (sottodomini compresi) ed eventuale prefisso del percorso.</summary>
    public sealed record FiltroSite(string Host, string Path);

    /// <summary>Gli operatori <c>site:</c> della query (es. <c>site:linkedin.com/company</c> → linkedin.com + /company).</summary>
    public static IReadOnlyList<FiltroSite> FiltriSite(string? query)
    {
        var filtri = new List<FiltroSite>();
        foreach (Match m in SiteRegex().Matches(query ?? ""))
        {
            var valore = m.Groups[1].Value.Trim('"', '\'').Trim();
            if (valore.Contains("://")) valore = valore[(valore.IndexOf("://", StringComparison.Ordinal) + 3)..];
            var slash = valore.IndexOf('/');
            var host = (slash < 0 ? valore : valore[..slash]).Trim('.').ToLowerInvariant();
            var path = slash < 0 ? "" : valore[slash..].TrimEnd('/').ToLowerInvariant();
            if (host.StartsWith("www.")) host = host[4..];
            if (host.Length > 0) filtri.Add(new FiltroSite(host, path));
        }
        return filtri;
    }

    /// <summary>Vero se l'URL appartiene al sito: stesso dominio o un suo sottodominio, e percorso sotto il prefisso.</summary>
    public static bool NelSito(string? url, FiltroSite sito)
    {
        if (!Uri.TryCreate((url ?? "").Trim(), UriKind.Absolute, out var u)) return false;
        var host = u.Host.ToLowerInvariant();
        if (host != sito.Host && !host.EndsWith("." + sito.Host, StringComparison.Ordinal)) return false;
        if (sito.Path.Length == 0) return true;
        var path = u.AbsolutePath.ToLowerInvariant();
        return path == sito.Path || path.StartsWith(sito.Path + "/", StringComparison.Ordinal);
    }

    [GeneratedRegex(@"(?:^|[\s(])site:(\S+)", RegexOptions.IgnoreCase)]
    private static partial Regex SiteRegex();

    /// <summary>Normalizza l'esito vincente: deduplica per URL, lo mette in cache e lo restituisce.</summary>
    private EsitoRicerca Successo(string chiave, string query, string motore, List<RisultatoRicerca> results)
    {
        var esito = new EsitoRicerca(query, Deduplica(results), null, motore);
        _cache?.Set(chiave, esito);
        return esito;
    }

    /// <summary>Rimuove i risultati con lo stesso URL normalizzato, mantenendo l'ordine e il primo di ogni gruppo.</summary>
    private static List<RisultatoRicerca> Deduplica(List<RisultatoRicerca> results)
    {
        var visti = new HashSet<string>(StringComparer.Ordinal);
        var unici = new List<RisultatoRicerca>(results.Count);
        foreach (var r in results)
            if (visti.Add(ChiaveUrl(r.Url))) unici.Add(r);
        return unici;
    }

    /// <summary>Chiave di deduplica: schema+host in minuscolo, path senza lo slash finale, query conservata.</summary>
    private static string ChiaveUrl(string? url)
    {
        if (!Uri.TryCreate((url ?? "").Trim(), UriKind.Absolute, out var u)) return (url ?? "").Trim().ToLowerInvariant();
        var path = u.AbsolutePath.Length > 1 ? u.AbsolutePath.TrimEnd('/') : u.AbsolutePath;
        return $"{u.Scheme}://{u.Host}{path}{u.Query}".ToLowerInvariant();
    }

    // Collassa gli spazi (anche interni) a uno solo e taglia i bordi, come faceva HtmlToText sui titoli inline.
    private static string Pulisci(string? s) => string.Join(' ', (s ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>
    /// Esegue un motore e applica la politica di catena: un motore non deve far fallire la catena (l'errore si
    /// annota e si prosegue), la cancellazione invece si propaga. Ritorna i risultati se non vuoti, altrimenti null.
    /// </summary>
    private static async Task<(List<RisultatoRicerca>? Results, string Error)> EseguiAsync(
        string nome, Func<string, int, CancellationToken, Task<(List<RisultatoRicerca>, string)>> cerca,
        string query, int limit, List<string> errors, CancellationToken ct)
    {
        List<RisultatoRicerca> results;
        string error;
        try { (results, error) = await cerca(query, limit, ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { (results, error) = ([], $"{ex.GetType().Name}: {ex.Message}"); }
        if (results.Count > 0) return (results, "");
        if (error.Length > 0) errors.Add($"{nome}: {error}");
        return (null, error);
    }

    private async Task<(List<RisultatoRicerca>, string)> DdgAsync(string query, int limit, CancellationToken ct)
    {
        var r = await http.PostFormAsync(DdgUrl, new Dictionary<string, string> { ["q"] = query, ["kl"] = "it-it" }, ct: ct);
        if (r.Status is 202 or 403 or 429) throw new MotoreBloccatoException($"HTTP {r.Status}");
        if (r.Status != 200) return ([], $"duckduckgo: HTTP {r.Status}");
        // Scraping HTML con AngleSharp (DOM + selettori CSS) al posto delle regex: più robusto al variare del
        // markup. I risultati sono `a.result__a` (titolo + href), gli snippet `a.result__snippet`, appaiati per
        // posizione come prima.
        var doc = Html.ParseDocument(r.Body);
        var ancore = doc.QuerySelectorAll("a.result__a");
        var snippets = doc.QuerySelectorAll("a.result__snippet");
        var results = new List<RisultatoRicerca>();
        for (var i = 0; i < ancore.Length && results.Count < limit; i++)
        {
            var url = (ancore[i].GetAttribute("href") ?? "").Trim();
            if (url.Length == 0) continue;
            results.Add(new RisultatoRicerca(
                Pulisci(ancore[i].TextContent), url, i < snippets.Length ? Pulisci(snippets[i].TextContent) : ""));
        }
        return (results, results.Count > 0 ? "" : "duckduckgo: no results");
    }

    /// <summary>
    /// Bing via feed RSS (<c>&amp;format=rss</c>): stessa SERP, niente markup JavaScript. Quando il motore ha il
    /// risultato lo mette qui; la pagina HTML, per le query «povere» (azienda poco nota), serve invece solo
    /// contenuti di ripiego — marchi omonimi, pagine popolari — che il parser HTML legge come risultati veri.
    /// </summary>
    private async Task<(List<RisultatoRicerca>, string)> BingRssAsync(string query, int limit, CancellationToken ct)
    {
        var r = await http.GetAsync($"{BingUrl}?q={Uri.EscapeDataString(query)}&format=rss&mkt=it-IT&setlang=it&cc=it", ct: ct);
        if (r.Status is 202 or 403 or 429) throw new MotoreBloccatoException($"HTTP {r.Status}");
        if (r.Status != 200) return ([], $"bing-rss: HTTP {r.Status}");
        var results = new List<RisultatoRicerca>();
        try
        {
            foreach (var item in XDocument.Parse(r.Body).Descendants("item"))
            {
                var url = (item.Element("link")?.Value ?? "").Trim();
                if (!url.StartsWith("http://") && !url.StartsWith("https://")) continue;
                results.Add(new RisultatoRicerca(Pulisci(item.Element("title")?.Value), url,
                    Pulisci(TextUtil.HtmlToText(item.Element("description")?.Value ?? ""))));
                if (results.Count >= limit) break;
            }
        }
        catch (XmlException) { return ([], "bing-rss: risposta non XML"); }
        return (results, results.Count > 0 ? "" : "bing-rss: no results");
    }

    private async Task<(List<RisultatoRicerca>, string)> BingAsync(string query, int limit, CancellationToken ct)
    {
        // Senza mercato/lingua Bing può ignorare di fatto una ragione sociale italiana e restituire
        // risultati globali non correlati. I parametri rendono stabile la ricerca per le aziende del CRM.
        var r = await http.GetAsync($"{BingUrl}?q={Uri.EscapeDataString(query)}&mkt=it-IT&setlang=it&cc=it", ct: ct);
        if (r.Status is 202 or 403 or 429) throw new MotoreBloccatoException($"HTTP {r.Status}");
        if (r.Status != 200) return ([], $"bing: HTTP {r.Status}");
        // Ogni risultato organico è un `li.b_algo`: il link sta in `h2 a` (destinazione avvolta in /ck/a, decodificata
        // da BingDestination), con ripiego sul testo di `cite` quando il link manca. AngleSharp al posto delle regex.
        var results = new List<RisultatoRicerca>();
        foreach (var block in Html.ParseDocument(r.Body).QuerySelectorAll("li.b_algo"))
        {
            var ancora = block.QuerySelector("h2 a");
            var url = ancora is not null ? BingDestination(ancora.GetAttribute("href")) : "";
            if (url.Length == 0 && block.QuerySelector("cite")?.TextContent is { } cite)
                url = cite.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
            if (!url.StartsWith("http")) continue;
            results.Add(new RisultatoRicerca(Pulisci(block.QuerySelector("h2")?.TextContent), url, ""));
            if (results.Count >= limit) break;
        }
        return (results, results.Count > 0 ? "" : "bing: no results");
    }

    /// <summary>Bing avvolge gli URL in /ck/a e mette la destinazione Base64 nel parametro u=a1….</summary>
    public static string BingDestination(string? href)
    {
        href = WebUtility.HtmlDecode(href ?? "").Trim();
        if (!Uri.TryCreate(href, UriKind.Absolute, out var uri)) return "";
        if (!uri.Host.EndsWith("bing.com", StringComparison.OrdinalIgnoreCase)) return href;
        var m = Regex.Match(uri.Query, @"(?:^|[?&])u=([^&]+)", RegexOptions.IgnoreCase);
        if (!m.Success) return "";
        var encoded = Uri.UnescapeDataString(m.Groups[1].Value);
        if (encoded.StartsWith("a1", StringComparison.Ordinal)) encoded = encoded[2..];
        encoded = encoded.Replace('-', '+').Replace('_', '/');
        encoded = encoded.PadRight(encoded.Length + (4 - encoded.Length % 4) % 4, '=');
        try
        {
            var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(encoded));
            return Uri.TryCreate(decoded, UriKind.Absolute, out var destination) && destination.Scheme is "http" or "https" ? decoded : "";
        }
        catch (FormatException) { return ""; }
    }

    /// <summary>enrich.WebTools.web_fetch: testo leggibile di una pagina, troncato a 6000 caratteri.</summary>
    public async Task<(string Url, string Text, string? Error)> FetchAsync(string url, CancellationToken ct = default)
    {
        url = (url ?? "").Trim();
        if (!url.StartsWith("http://") && !url.StartsWith("https://")) return (url, "", $"not an http(s) url: {url}");
        try
        {
            var r = await http.GetAsync(url, ct: ct);
            if (r.Status != 200) return (url, "", $"HTTP {r.Status}");
            var text = TextUtil.HtmlToText(r.Body);
            return (r.Url, text.Length > WebFetchChars ? text[..WebFetchChars] : text, null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TimeoutException or IOException)
        {
            return (url, "", $"fetch failed: {ex.Message}");
        }
    }
}
