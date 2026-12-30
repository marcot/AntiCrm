using System.Text.RegularExpressions;
using AntiCrm.Enrichment.Http;
using AntiCrm.Enrichment.LinkedIn;
using AntiCrm.Enrichment.Text;
using AntiCrm.Enrichment.Web;

namespace AntiCrm.Enrichment.Company;

/// <summary>Esito di compare_partita_iva / verify_or_find_site (enrich.py, SECTION: company website).</summary>
public sealed class EsitoSito
{
    /// <summary>match, corrected, unverified, near_match, mismatch, not_found, wrong_company, site_unreachable, site_blocked, no_site, no_input</summary>
    public string Status { get; set; } = "not_found";
    public string Expected { get; set; } = "";
    public List<string> Found { get; set; } = [];
    public string FoundOn { get; set; } = "";
    /// <summary>Numero simile alla P.IVA attesa ma non identico (possibile refuso sul sito: una cifra in meno, in più o diversa).</summary>
    public string? NearVat { get; set; }
    public List<string> Checked { get; set; } = [];
    public List<string> Errors { get; set; } = [];
    /// <summary>present, absent, unknown</summary>
    public string NameStatus { get; set; } = "unknown";
    public string NameFoundOn { get; set; } = "";
    /// <summary>Città dell'azienda trovata sulle pagine: present, absent, unknown (§ verifica a due livelli).</summary>
    public string LocalitaStatus { get; set; } = "unknown";
    public string LocalitaFoundOn { get; set; } = "";
    /// <summary>Il telefono dell'anagrafica sulle pagine del sito: «present», «absent» o «unknown» (nessun telefono o nessuna pagina letta).</summary>
    public string TelefonoStatus { get; set; } = "unknown";
    public string TelefonoFoundOn { get; set; } = "";
    /// <summary>Il nome dell'azienda compare nel titolo di una pagina (prova più forte del nome nel testo).</summary>
    public bool NameInTitle { get; set; }
    /// <summary>Il nome è stato riconosciuto solo dal marchio (prime parole non generiche), non dalla ragione sociale intera.</summary>
    public bool NomeDaMarchio { get; set; }
    /// <summary>La pagina aziendale LinkedIn dell'anagrafica è linkata dal sito: riferimento indipendente.</summary>
    public bool LinkedInSulSito { get; set; }
    /// <summary>Il sito ha un segnale geografico italiano: dominio .it o prefisso +39 (non si guarda la lingua).</summary>
    public bool SegnaleGeografico { get; set; }
    /// <summary>La homepage è in italiano (attributo lang o parole comuni): falso = lingua diversa, null = non determinabile.</summary>
    public bool? LinguaItaliana { get; set; }
    /// <summary>Confidenza calcolata dal motore; se assente la decide il chiamante dallo stato.</summary>
    public int? Confidenza { get; set; }
    public string Site { get; set; } = "";
    public string? CorrectedSite { get; set; }
    public string? GivenSite { get; set; }
    public string? GivenSiteStatus { get; set; }
    public string? Source { get; set; }
    public string Note { get; set; } = "";
    public List<(string Site, string Status, string NameStatus)> CheckedAlternatives { get; set; } = [];
    /// <summary>Errori dei motori durante la ricerca del sito, per query (es. «[robinson] searxng: no results; duckduckgo: HTTP 202»): diagnostica quando la ricerca web non ha prodotto candidati.</summary>
    public List<string> SearchErrors { get; set; } = [];
    /// <summary>
    /// Una riga per ogni candidato provato o scartato, con la sorgente (storico, domain_guess, web_search,
    /// linkedin_about…) e gli indizi trovati: serve a capire quale segnale rende e perché un dominio non è stato scelto.
    /// </summary>
    public List<string> Diagnostica { get; set; } = [];
}

/// <summary>
/// Porting della SECTION "company website" di enrich.py: lettura della homepage (con cache per istanza),
/// link LinkedIn pubblicati dal sito, controllo della P.IVA e correzione del sito via ricerca web.
/// Un'istanza per Azienda/job: la cache serve solo a non rileggere la stessa homepage due volte.
/// </summary>
public sealed record CandidatoSito(string Url, string Source);

public sealed partial class SiteChecker(IWebFetcher http, WebSearch search,
    Func<string, CancellationToken, Task<string>>? websiteDaLinkedInAbout = null,
    TimeSpan? searchBudget = null,
    Func<string, CancellationToken, Task<bool>>? dominioEsiste = null)
{
    public static readonly TimeSpan SiteFetchTimeout = TimeSpan.FromSeconds(15);

    /// <summary>Budget complessivo della ricerca del sito (indovini compresi): oltre, si chiude con quello che si è
    /// trovato. Senza, un candidato che accetta la connessione e non risponde costa 15 s per pagina (fino a 4 pagine)
    /// e con più candidati l'elemento può restare occupato per minuti: in produzione un'Azienda è rimasta in corso
    /// più di 8 minuti. Il budget si può accorciare nei test tramite il costruttore.</summary>
    public static readonly TimeSpan SearchBudget = TimeSpan.FromSeconds(90);

    private readonly TimeSpan _budget = searchBudget ?? SearchBudget;

    /// <summary>Timeout per singola lettura durante gli indovini di dominio: sono tentativi a basso costo, non
    /// devono pagare il timeout pieno di un sito indicato dall'utente.</summary>
    public static readonly TimeSpan GuessFetchTimeout = TimeSpan.FromSeconds(6);

    /// <summary>Budget complessivo dello stadio «indovini di dominio»: oltre, si passa alla ricerca web.</summary>
    public static readonly TimeSpan GuessTotalBudget = TimeSpan.FromSeconds(20);

    /// <summary>Quanti indovini generare al massimo: le tre etichette più probabili su <c>.it</c> e <c>.com</c>.</summary>
    public const int MaxGuesses = 6;

    /// <summary>Lunghezza minima dell'etichetta di un indovino: tre lettere bastano per una sigla (A.T.R. → atr).</summary>
    public const int MinGuessLabelChars = 3;
    public const int MaxContactPages = 3;
    /// <summary>Pagine informative lette per confrontare P.IVA, nome e città (ContactPages + le voci aggiuntive).</summary>
    public const int MaxInformativePages = 4;
    public const int MaxSiteCandidates = 3;
    public const int MaxLinkedInAboutCandidates = 3;
    public const double NameDomainSimilarity = 0.7;
    public const int MinNameMatchChars = 4;

    private static readonly int[] BlockStatuses = [403, 429, 999];
    private static readonly string[] ChainOnlyMarkers = ["unable to get local issuer certificate", "unable to verify the first certificate"];

    private static readonly string[] ContactHints =
    [
        "contatt", "contact", "kontakt",
        "note-legali", "note_legali", "legal", "impressum", "credits",
        "privacy", "cookie",
        "chi-siamo", "chi_siamo", "about", "azienda", "company",
    ];

    /// <summary>Voci in più rispetto a <see cref="ContactHints"/> (che resta quella del porting): servono a trovare dove il
    /// sito dice la sede e la ragione sociale quando contatti e privacy non bastano.</summary>
    private static readonly string[] ExtraHints = ["dove-siamo", "sede", "societa", "informativa", "termini", "trasparenza"];

    /// <summary>Pagine che quasi ogni sito italiano ha: si provano alla cieca solo se la homepage non ne linka abbastanza
    /// (siti costruiti con JavaScript, menu come immagini).</summary>
    private static readonly string[] PercorsiComuni = ["/contatti", "/contatti/", "/privacy-policy", "/chi-siamo"];

    public static readonly HashSet<string> NotACompanySite =
    [
        "linkedin.com", "facebook.com", "instagram.com", "twitter.com", "x.com",
        "youtube.com", "tiktok.com", "pinterest.com", "wikipedia.org",
        "paginegialle.it", "paginebianche.it", "virgilio.it", "misterimprese.it",
        "ufficiocamerale.it", "registroimprese.it", "infoimprese.it", "guidamonaci.it",
        "reportaziende.it", "aziende.it", "italiaaziende.it", "aziendeitalia.com",
        "companyreports.it", "cerved.com", "atoka.io", "kompass.com", "europages.it",
        "opencorporates.com", "dnb.com", "bloomberg.com", "glassdoor.com",
        "visureinrete.it", "visura.it", "visurecamerali.it", "visure-camerali.it", "informazione-aziendale.it",
        "fatturatoitalia.it", "ilsole24ore.com", "lavoro.corriere.it", "ufficiocamerale.com",
        "indeed.com", "google.com", "bing.com", "duckduckgo.com", "amazon.it",
        // Portali camerali e di visure: pubblicano la P.IVA di tutte le aziende, quindi non sono una prova, e
        // per le ragioni sociali poco note sono i primi risultati dei motori (caso reale: «TELEMACO» restituiva
        // telemaco.infocamere.it e dl.camcom.it, bruciando due dei tre candidati verificabili).
        "infocamere.it", "camcom.it", "camcom.gov.it", "unioncamere.it", "registroaziende.it",
        "visura.pro", "visure.pro", "creditsafe.com", "creditsafe.it", "reteimprese.it",
        "informazione-aziende.it", "globaldatabase.com", "xrayfinance.it", "annodomini.it",
    ];

    /// <summary>Lunghezza minima dell'etichetta di un dominio perché valga la pena confrontarla col nome.</summary>
    public const int MinDomainLabelChars = 4;

    /// <summary>Somiglianza minima fra etichetta del dominio e nome (senza spazi) perché il candidato sia credibile.</summary>
    public const double DomainNameSimilarity = 0.6;

    /// <summary>Somiglianza grezza (caratteri) sufficiente quando il dominio è un accorciamento del nome.</summary>
    public const double DomainNamePrefixSimilarity = 0.75;

    // Nomi commerciali italiani con più parole spesso usano solo il marchio nel dominio
    // (es. «Zyxel Communications Italy» → zyxel.com). I termini descrittivi o geografici
    // non identificano da soli il marchio e non devono allargare il filtro.
    private static readonly HashSet<string> GenericCompanyNameTokens = new(StringComparer.Ordinal)
    {
        "azienda", "aziende", "costruzioni", "consulting", "consulenza", "group", "holding",
        "italia", "italian", "italy", "service", "services", "solution", "solutions",
        "technology", "technologies", "trading",
    };

    public const int MaxMetaRefreshHops = 3;

    private readonly Dictionary<string, (string Html, string Why, bool Blocked)> _cache = [];

    /// <summary>
    /// enrich._site_get: legge una pagina una volta sola (con catena TLS incompleta riprova senza verifica) e
    /// segue i meta-refresh HTML verso lo stesso dominio: molte homepage sono solo uno stub
    /// <c>&lt;meta http-equiv="refresh" url=...&gt;</c> che rimanda alla pagina vera (es. robinson.it → /wp),
    /// dove compaiono partita IVA e contatti. Senza seguirli il controllo leggerebbe una pagina vuota.
    /// </summary>
    public async Task<string> SiteGetAsync(string url, List<string> notes, CancellationToken ct, TimeSpan? timeout = null)
    {
        // Il timeout è un budget per l'*intera* lettura (compresi i salti meta-refresh): senza la scadenza, ogni
        // salto pagherebbe di nuovo il timeout pieno.
        var fine = timeout is { } t ? DateTime.UtcNow + t : (DateTime?)null;
        TimeSpan? Residuo()
        {
            if (fine is not { } f) return null;
            var r = f - DateTime.UtcNow;
            return r <= TimeSpan.Zero ? TimeSpan.Zero : r;
        }
        if (_cache.TryGetValue(url, out var hit))
        {
            if (hit.Why.Length > 0) notes.Add(hit.Why);
            return hit.Html;
        }
        var (html, why, blocked) = await FetchOnceAsync(url, ct, Residuo());
        var current = url;
        for (var hop = 0; html.Length > 0 && hop < MaxMetaRefreshHops; hop++)
        {
            if (MetaRefreshTarget(html, current) is not { } target
                || target == current
                || Domini.Registrabile(target) != Domini.Registrabile(current))
                break;
            if (Residuo() is { Ticks: 0 }) break;
            var (nextHtml, nextWhy, nextBlocked) = await FetchOnceAsync(target, ct, Residuo());
            if (nextHtml.Length == 0)
            {
                if (nextWhy.Length > 0) why = why.Length > 0 ? $"{why}; {nextWhy}" : nextWhy;
                break;
            }
            notes.Add($"{current}: meta refresh → {target}");
            (current, html, why, blocked) = (target, nextHtml, nextWhy, nextBlocked);
        }
        if (why.Length > 0) notes.Add(why);
        _cache[url] = (html, why, blocked);
        return html;
    }

    /// <summary>Una singola lettura HTTP: con catena TLS incompleta riprova senza verifica. Non segue i meta-refresh.</summary>
    private async Task<(string Html, string Why, bool Blocked)> FetchOnceAsync(string url, CancellationToken ct, TimeSpan? timeout = null)
    {
        var attesa = timeout ?? SiteFetchTimeout;
        string html = "", why = "";
        var blocked = false;
        try
        {
            var r = await http.GetAsync(url, HeaderBrowserItaliano, timeout: attesa, ct: ct);
            if (r.Status == 200)
            {
                html = r.Body;
                // Il dominio finale cambia (redirect): un portale, un social o un motore non è il sito dell'azienda,
                // e il suo contenuto non va letto come se lo fosse. Un altro dominio qualsiasi resta leggibile, ma lo si annota.
                var finale = Domini.Registrabile(r.Url);
                if (finale.Length > 0 && finale != Domini.Registrabile(url))
                {
                    if (NotACompanySite.Contains(finale))
                    {
                        html = "";
                        why = $"{url}: reindirizza a {finale}, che non è un sito aziendale";
                    }
                    else why = $"{url}: reindirizza a {finale}";
                }
            }
            else if (BlockStatuses.Contains(r.Status))
            {
                blocked = true;
                why = $"{url}: HTTP {r.Status} (blocked)";
            }
            else why = $"{url}: HTTP {r.Status}";
        }
        catch (Exception ex) when (ex is HttpRequestException or TimeoutException or IOException or InvalidOperationException)
        {
            why = $"{url}: {ex.Message}";
            if (ChainOnlyMarkers.Any(m => ex.ToString().Contains(m)))
            {
                try
                {
                    var r = await http.GetAsync(url, HeaderBrowserItaliano, timeout: attesa, insecure: true, ct: ct);
                    html = r.Status == 200 ? r.Body : "";
                    why = html.Length > 0
                        ? $"{url}: TLS chain incomplete (server omits the intermediate certificate); read without verification. Strict error: {ex.Message}"
                        : $"{url}: {ex.Message} then HTTP {r.Status} without verification";
                }
                catch (Exception ex2) when (ex2 is HttpRequestException or TimeoutException or IOException)
                {
                    why = $"{url}: {ex.Message} (also with verification off: {ex2.Message})";
                }
            }
        }
        return (html, why, blocked);
    }

    /// <summary>URL di destinazione di un &lt;meta http-equiv="refresh" content="N; url=..."&gt;, risolto su baseUrl.</summary>
    public static string? MetaRefreshTarget(string? html, string baseUrl)
    {
        foreach (Match tag in MetaTagRegex().Matches(html ?? ""))
        {
            if (!Regex.IsMatch(tag.Value, @"http-equiv\s*=\s*[""']?\s*refresh", RegexOptions.IgnoreCase)) continue;
            // La virgoletta del content è catturata e richiamata, così le virgolette "interne" (content="0; url='…'")
            // non chiudono il valore in anticipo.
            var content = Regex.Match(tag.Value, @"content\s*=\s*([""'])(.*?)\1", RegexOptions.IgnoreCase | RegexOptions.Singleline);
            if (!content.Success) continue;
            var dest = Regex.Match(content.Groups[2].Value, @"url\s*=\s*['""]?\s*([^'""\s]+)", RegexOptions.IgnoreCase);
            if (!dest.Success) continue;
            var raw = TextUtil.Unescape(dest.Groups[1].Value).Trim();
            if (!Uri.TryCreate(new Uri(baseUrl), raw, out var abs)) continue;
            var url = abs.ToString();
            if (url.StartsWith("http://") || url.StartsWith("https://")) return url;
        }
        return null;
    }

    /// <summary>enrich._site_urls</summary>
    public static List<string> SiteUrls(string? website)
    {
        var value = (website ?? "").Trim();
        if (value.Length == 0 || CompanyResolver.ClassifyInput(value) != "domain") return [];
        if (!value.StartsWith("http://") && !value.StartsWith("https://")) value = "https://" + value.TrimStart('/');
        var urls = new List<string> { value };
        var domain = Domini.Registrabile(value);
        if (domain.Length > 0)
            foreach (var root in new[] { $"https://www.{domain}/", $"https://{domain}/" })
                if (!urls.Contains(root)) urls.Add(root);
        return urls;
    }

    /// <summary>enrich.fetch_homepage: (url, html, status ∈ ok/unreachable/blocked/no_site)</summary>
    public async Task<(string Url, string Html, string Status)> FetchHomepageAsync(string? website, List<string> notes, CancellationToken ct, TimeSpan? timeout = null)
    {
        var urls = SiteUrls(website);
        if (urls.Count == 0) return ("", "", "no_site");
        var fine = timeout is { } t ? DateTime.UtcNow + t : (DateTime?)null;
        var sawBlocked = false;
        foreach (var url in urls)
        {
            var residuo = fine is { } f ? f - DateTime.UtcNow : (TimeSpan?)null;
            if (residuo is { Ticks: <= 0 }) break;
            var html = await SiteGetAsync(url, notes, ct, residuo);
            if (html.Length > 0) return (url, html, "ok");
            if (_cache.TryGetValue(url, out var c) && c.Blocked) sawBlocked = true;
        }
        // Sito rimasto solo su HTTP (o con HTTPS non funzionante): ultimo tentativo in chiaro, solo se nessun
        // errore è un blocco. Un sito che ha risposto 403/429 non va insistito.
        var dominio = Domini.Registrabile(urls[0]);
        if (!sawBlocked && dominio.Length > 0 && !urls.Any(u => u.StartsWith("http://", StringComparison.Ordinal)))
        {
            var residuo = fine is { } f2 ? f2 - DateTime.UtcNow : (TimeSpan?)null;
            if (residuo is not { Ticks: <= 0 })
            {
                var chiaro = $"http://{dominio}/";
                var html = await SiteGetAsync(chiaro, notes, ct, residuo);
                if (html.Length > 0) return (chiaro, html, "ok");
            }
        }
        return ("", "", sawBlocked ? "blocked" : "unreachable");
    }

    /// <summary>enrich.linkedin_slugs_on_site: slug delle pagine aziendali linkate dalla homepage, in ordine.</summary>
    public async Task<(List<string> Slugs, string SiteStatus, List<string> Notes)> LinkedInSlugsOnSiteAsync(string? website, CancellationToken ct)
    {
        var notes = new List<string>();
        var (url, html, status) = await FetchHomepageAsync(website, notes, ct);
        if (html.Length == 0) return ([], status, notes);
        var slugs = SlugsIn(html);
        if (slugs.Count == 0) notes.Add($"{url}: no linkedin.com/company link");
        return (slugs, status, notes);
    }

    public static List<string> SlugsIn(string html)
    {
        var slugs = new List<string>();
        foreach (Match m in SiteCompanyLinkRegex().Matches(html))
        {
            var slug = TextUtil.Unescape(m.Groups[1].Value).Trim().Trim('/').ToLowerInvariant();
            if (slug.Length == 0 || slug is "setup" or "signup" or "admin") continue;
            if (!slugs.Contains(slug)) slugs.Add(slug);
        }
        return slugs;
    }

    /// <summary>
    /// Slug delle pagine aziendali LinkedIn trovate con la ricerca web. Si provano più formulazioni, dalla più
    /// precisa alla più larga, e ci si ferma alla prima che trova qualcosa:
    /// <c>site:linkedin.com/company "ragione sociale"</c> → <c>"ragione sociale" site:linkedin.com</c> →
    /// <c>site:linkedin.com/company "nome senza qualifiche" città</c> → <c>ragione sociale linkedin.com/company</c> →
    /// dominio aziendale registrabile tra virgolette.
    /// </summary>
    public Task<(List<string> Slugs, string Status, List<string> Notes)> LinkedInSlugsOnWebAsync(
        string? name, string? city, CancellationToken ct) => LinkedInSlugsOnWebAsync(name, city, null, ct);

    /// <summary>Trova pagine aziendali LinkedIn con query X-ray per ragione sociale e, se disponibile, dominio.</summary>
    /// <param name="name">Ragione sociale da cercare.</param>
    /// <param name="city">Città facoltativa usata nella query col nome ripulito.</param>
    /// <param name="companyDomain">Sito o dominio aziendale usato nell'ultima query X-ray.</param>
    /// <param name="ct">Token di cancellazione.</param>
    public async Task<(List<string> Slugs, string Status, List<string> Notes)> LinkedInSlugsOnWebAsync(
        string? name, string? city, string? companyDomain, CancellationToken ct)
    {
        var ragione = (name ?? "").Trim();
        if (ragione.Length == 0) return ([], "no_query", []);
        var citta = (city ?? "").Trim();
        var cercabile = CompanyResolver.NomeCercabile(ragione);
        var formulazioni = new List<string>
        {
            $"site:linkedin.com/company \"{ragione}\"",
            $"\"{ragione}\" site:linkedin.com",
        };
        if (!string.Equals(cercabile, ragione, StringComparison.OrdinalIgnoreCase))
            formulazioni.Add($"site:linkedin.com/company \"{cercabile}\"{(citta.Length > 0 ? $" {citta}" : "")}");
        formulazioni.Add($"{ragione} linkedin.com/company");
        var dominio = Domini.Registrabile(companyDomain);
        if (dominio.Length > 0 && !dominio.EndsWith("linkedin.com", StringComparison.OrdinalIgnoreCase))
            formulazioni.Add($"site:linkedin.com/company \"{dominio}\"");

        var notes = new List<string>();
        var errori = new List<string>();
        foreach (var query in formulazioni.Distinct())
        {
            var esito = await search.SearchAsync(query, 8, ct);
            var slugs = LinkedInSlugsInResults(esito.Results.Select(r => r.Url));
            if (slugs.Count > 0)
            {
                if (notes.Count > 0) notes.Add($"trovata con: {query}");
                return (slugs, "ok", notes);
            }
            if (esito.Error is { Length: > 0 } errore)
            {
                // "nessun risultato" non è un guasto del motore di ricerca.
                if (errore.Contains("no results", StringComparison.OrdinalIgnoreCase)) notes.Add($"{query}: nessuna pagina aziendale LinkedIn nei risultati");
                else errori.Add($"{query}: {errore}");
            }
            else notes.Add($"{query}: nessuna pagina aziendale LinkedIn nei risultati");
        }
        return ([], errori.Count > 0 ? "search_unavailable" : "no_results", [.. notes, .. errori]);
    }

    /// <summary>Slug <c>linkedin.com/company/…</c> contenuti negli URL dei risultati di ricerca, in ordine e senza duplicati.</summary>
    public static List<string> LinkedInSlugsInResults(IEnumerable<string> urls)
    {
        var slugs = new List<string>();
        foreach (var url in urls)
        {
            var slug = CompanyResolver.ExtractUniversalName(url).Trim('/').ToLowerInvariant();
            if (slug.Length == 0 || slug is "setup" or "signup" or "admin" || slugs.Contains(slug)) continue;
            slugs.Add(slug);
        }
        return slugs;
    }

    /// <summary>enrich.normalize_vat: 11 cifre o "".</summary>
    public static string NormalizeVat(string? value)
    {
        var digits = new string((value ?? "").Where(char.IsAsciiDigit).ToArray());
        return digits.Length == 11 ? digits : "";
    }

    /// <summary>
    /// Numeri etichettati come partita IVA o codice fiscale che sembrano un numero di 9–12 cifre anche se non
    /// validi: servono a riconoscere i refusi sul sito (es. "C.F. P.IVA 0887310967" invece di 08874310967).
    /// </summary>
    public static List<string> VatLikeNumbersIn(string html)
    {
        var numeri = new List<string>();
        foreach (Match m in VatLabelRegex().Matches(TextUtil.HtmlToText(html)))
        {
            var primo = Regex.Split(m.Groups[1].Value.Trim(), @"\s{1,}")[0];
            var digitato = new string(primo.Where(char.IsAsciiDigit).ToArray());
            if (digitato.Length is >= 9 and <= 12 && !numeri.Contains(digitato)) numeri.Add(digitato);
        }
        return numeri;
    }

    /// <summary>Vero se il numero trovato differisce da quello atteso per una sola cifra (in meno, in più o diversa).</summary>
    public static bool NearVatMatch(string expected, string? found)
    {
        if (string.IsNullOrEmpty(expected) || string.IsNullOrEmpty(found) || found == expected) return false;
        if (found.Length is < 9 or > 12 || Math.Abs(found.Length - expected.Length) > 1) return false;
        if (found.Length == expected.Length) return found.Where((c, i) => c != expected[i]).Count() == 1;
        var lungo = found.Length > expected.Length ? found : expected;
        var corto = found.Length > expected.Length ? expected : found;
        var i = 0;
        while (i < corto.Length && lungo[i] == corto[i]) i++;
        return lungo[(i + 1)..] == corto[i..];
    }

    /// <summary>enrich.vat_numbers_in: P.IVA etichettate sulla pagina, in ordine, senza duplicati.</summary>
    public static List<string> VatNumbersIn(string html)
    {
        var text = TextUtil.HtmlToText(html);
        var found = new List<string>();
        foreach (Match m in VatLabelRegex().Matches(text))
        {
            var vat = NormalizeVat(m.Groups[1].Value);
            if (vat.Length > 0 && !found.Contains(vat)) found.Add(vat);
        }
        return found;
    }

    /// <summary>enrich._contains_vat: la P.IVA compare anche senza etichetta (con separatori tra le cifre).</summary>
    public static bool ContainsVat(string html, string vat)
    {
        if (vat.Length == 0) return false;
        var spaced = string.Join(@"[\s.\-/]{0,2}", vat.Select(c => c.ToString()));
        var cifre = $@"(?<!\d){spaced}(?!\d)";
        if (Regex.IsMatch(TextUtil.HtmlToText(html), cifre)) return true;
        // Dati strutturati (JSON-LD, schema.org): vatID/taxID stanno in uno <script> che il testo della pagina non include.
        foreach (Match m in StructuredVatRegex().Matches(html ?? ""))
            if (Regex.IsMatch(m.Groups[1].Value, cifre)) return true;
        return false;
    }

    /// <summary>
    /// Il telefono dell'anagrafica compare sulla pagina: confronto sulle sole cifre, senza prefisso internazionale.
    /// Servono almeno 7 cifre, per non scambiare un numero corto per un indizio.
    /// </summary>
    public static bool PhoneOnPage(string? phone, string? html)
    {
        var cifre = new string((phone ?? "").Where(char.IsAsciiDigit).ToArray());
        if (cifre.StartsWith("0039")) cifre = cifre[4..];
        else if (cifre.StartsWith("39") && cifre.Length > 10) cifre = cifre[2..];
        if (cifre.Length < 7 || string.IsNullOrEmpty(html)) return false;
        var spaced = string.Join(@"[\s.\-/]{0,2}", cifre.Select(c => c.ToString()));
        return Regex.IsMatch(TextUtil.HtmlToText(html), $@"(?<!\d){spaced}(?!\d)");
    }

    /// <summary>enrich._page_titles: &lt;title&gt; e meta og:site_name / og:title.</summary>
    public static List<string> PageTitles(string? html)
    {
        var outList = TitleRegex().Matches(html ?? "").Select(m => TextUtil.Unescape(m.Groups[1].Value)).ToList();
        foreach (Match tag in MetaTagRegex().Matches(html ?? ""))
        {
            if (!Regex.IsMatch(tag.Value, "og:(?:site_name|title)", RegexOptions.IgnoreCase)) continue;
            var c = Regex.Match(tag.Value, "content\\s*=\\s*[\"']([^\"']*)[\"']", RegexOptions.IgnoreCase);
            if (c.Success) outList.Add(TextUtil.Unescape(c.Groups[1].Value));
        }
        return outList;
    }

    /// <summary>
    /// enrich.name_on_page: "title", "text", "domain" o "". Il testo viene prima del dominio: per un dominio
    /// derivato dal nome (un indovino) la corrispondenza del dominio è vera per costruzione e da sola non
    /// proverebbe nulla, mentre titolo e testo sono una prova dell'identità vera (§ verifica a due livelli,
    ///).
    /// </summary>
    public static string NameOnPage(string? name, string? html, string url = "")
    {
        var core = TextUtil.NormalizeCompanyName(name);
        if (core.Length < MinNameMatchChars) return "";
        if (!string.IsNullOrEmpty(html))
        {
            if (TextUtil.NormalizeCompanyName(string.Join(" ", PageTitles(html))).Contains(core)) return "title";
            if (TextUtil.NormalizeCompanyName(TextUtil.HtmlToText(html)).Contains(core)) return "text";
        }
        if (url.Length > 0 && TextUtil.NameSimilarity(Domini.Label(url), core.Replace(" ", "")) >= NameDomainSimilarity) return "domain";
        return "";
    }

    /// <summary>
    /// Normalizza una località per il confronto: minuscolo, senza accenti, solo lettere e spazi. Un numero civico
    /// o un CAP non servono a riconoscere una sede.
    /// </summary>
    public static string LuogoNormalizzato(string? value)
    {
        var pulito = new string(TextUtil.SenzaCombinanti((value ?? "").ToLowerInvariant())
            .Select(c => char.IsAsciiLetter(c) ? c : ' ').ToArray());
        return string.Join(' ', pulito.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>
    /// La città dell'azienda sulle pagine del candidato: "domain", "title", "text" o "". È la seconda prova
    /// (§ verifica a due livelli): da sola non basta — vale solo insieme al nome — perché una città
    /// compare anche nei riferimenti a clienti e partner di un'altra azienda.
    /// </summary>
    public static string LocalitaOnPage(string? localita, string? html, string url = "")
    {
        var attesa = LuogoNormalizzato(localita);
        if (attesa.Length < MinNameMatchChars) return "";
        // Città lunghe (es. «Sesto San Giovanni») scritte in modo parziale sulla pagina: basta il primo toponimo.
        var primo = attesa.Split(' ')[0];
        bool Presente(string testo) => testo.Contains(attesa, StringComparison.Ordinal)
            || primo.Length >= MinNameMatchChars && testo.Contains(primo, StringComparison.Ordinal);
        if (url.Length > 0 && Presente(LuogoNormalizzato(Domini.Label(url)))) return "domain";
        if (string.IsNullOrEmpty(html)) return "";
        if (Presente(LuogoNormalizzato(string.Join(" ", PageTitles(html))))) return "title";
        return Presente(LuogoNormalizzato(TextUtil.HtmlToText(html))) ? "text" : "";
    }

    /// <summary>enrich._contact_urls: pagine dello stesso sito che probabilmente riportano la P.IVA.</summary>
    public static List<string> ContactUrls(string baseUrl, string? html) => ContactUrls(baseUrl, html, ContactHints, MaxContactPages);

    /// <summary>Pagine informative per la verifica: le voci del porting più quelle aggiuntive, fino a <see cref="MaxInformativePages"/>.</summary>
    public static List<string> InformativeUrls(string baseUrl, string? html) =>
        ContactUrls(baseUrl, html, [.. ContactHints, .. ExtraHints], MaxInformativePages);

    private static List<string> ContactUrls(string baseUrl, string? html, string[] hints, int massimo)
    {
        var domain = Domini.Registrabile(baseUrl);
        var ranked = new List<(int Rank, string Url)>();
        var seen = new HashSet<string>();
        foreach (Match m in HrefRegex().Matches(html ?? ""))
        {
            var href = TextUtil.Unescape(m.Groups[1].Value).Trim();
            if (href.Length == 0 || href.StartsWith('#') || href.StartsWith("mailto:") || href.StartsWith("tel:") || href.StartsWith("javascript:")) continue;
            if (!Uri.TryCreate(new Uri(baseUrl), href, out var abs)) continue;
            var url = abs.ToString();
            if (!url.StartsWith("http://") && !url.StartsWith("https://")) continue;
            if (Domini.Registrabile(url) != domain || seen.Contains(url)) continue;
            var lowered = url.ToLowerInvariant();
            for (var rank = 0; rank < hints.Length; rank++)
                if (lowered.Contains(hints[rank]))
                {
                    seen.Add(url);
                    ranked.Add((rank, url));
                    break;
                }
        }
        return ranked.OrderBy(x => x.Rank).Take(massimo).Select(x => x.Url).ToList();
    }

    /// <summary>enrich.compare_partita_iva</summary>
    public async Task<EsitoSito> ComparePartitaIvaAsync(string? partitaIva, string? website, string? name, CancellationToken ct,
        string? city = null, TimeSpan? timeout = null, string? phone = null, string? linkedInAzienda = null)
    {
        var expected = NormalizeVat(partitaIva);
        var slugLinkedIn = SlugsIn(linkedInAzienda ?? "").FirstOrDefault();
        var result = new EsitoSito { Expected = expected };
        var core = TextUtil.NormalizeCompanyName(name);
        EsitoSito Finish(EsitoSito r)
        {
            if (r.NameStatus == "unknown" && core.Length >= MinNameMatchChars && r.Checked.Count > 0) r.NameStatus = "absent";
            if (r.LocalitaStatus == "unknown" && LuogoNormalizzato(city).Length >= MinNameMatchChars && r.Checked.Count > 0) r.LocalitaStatus = "absent";
            return r;
        }
        // Anagrafica senza P.IVA: non è un errore. Il sito si cerca e si confronta su nome e sede, e la P.IVA
        // (assente) non può confermarlo: l'esito non supera «unverified». Una P.IVA scritta male resta no_input.
        var senzaPiva = string.IsNullOrWhiteSpace(partitaIva);
        if (expected.Length == 0 && !senzaPiva)
        {
            result.Status = "no_input";
            result.Note = $"not a valid Italian VAT number: '{partitaIva}'";
            return result;
        }
        var (homeUrl, html, status) = await FetchHomepageAsync(website, result.Errors, ct, timeout);
        if (html.Length == 0)
        {
            if (status == "blocked")
            {
                result.Status = "site_blocked";
                result.Note = "The website answered but refused an automated request (HTTP 403/429/999), so it can neither confirm nor deny the company.";
            }
            else
            {
                result.Status = status == "unreachable" ? "site_unreachable" : "no_site";
                result.Note = status == "unreachable"
                    ? "The website did not answer, so it can neither confirm nor deny the company."
                    : $"no usable website given: '{website}'";
            }
            return result;
        }
        if (PaginaParcheggiata(html))
        {
            result.Status = "site_unreachable";
            result.Note = $"{homeUrl} è un dominio parcheggiato o in vendita: non è il sito di un'azienda.";
            return result;
        }
        var found = new List<string>();
        string? nearVat = null, nearOn = null;
        // La scadenza vale per l'intero confronto: homepage più pagine informative non possono superarla.
        var fine = timeout is { } t0 ? DateTime.UtcNow + t0 : (DateTime?)null;
        var pagineInformative = InformativeUrls(homeUrl, html);
        if (pagineInformative.Count < 2)
            pagineInformative = await PagineAlternativeAsync(homeUrl, pagineInformative, fine, ct);
        foreach (var url in new[] { homeUrl }.Concat(pagineInformative))
        {
            var residuo = fine is { } f ? f - DateTime.UtcNow : (TimeSpan?)null;
            if (residuo is { Ticks: <= 0 }) break;
            var page = url == homeUrl ? html : await SiteGetAsync(url, result.Errors, ct, residuo);
            if (page.Length == 0) continue;
            result.Checked.Add(url);
            if (NameOnPage(name, page, url) is { Length: > 0 } where)
            {
                if (where == "title") result.NameInTitle = true;
                if (result.NameStatus != "present" || result.NomeDaMarchio)
                {
                    result.NameStatus = "present";
                    result.NomeDaMarchio = false;
                    result.NameFoundOn = $"{url} ({where})";
                }
            }
            else if (result.NameStatus != "present" && MarchioOnPage(name, page) is { Length: > 0 } doveMarchio)
            {
                // Il nome intero non c'è ma il marchio sì (es. «Zyxel Communications Italy» → «Zyxel»): vale come
                // nome, con una confidenza più bassa.
                result.NameStatus = "present";
                result.NomeDaMarchio = true;
                result.NameFoundOn = $"{url} ({doveMarchio}, marchio)";
            }
            result.LinguaItaliana ??= PaginaInItaliano(page);
            if (!result.SegnaleGeografico && SegnaleGeograficoIt(url, page)) result.SegnaleGeografico = true;
            if (!result.LinkedInSulSito && slugLinkedIn is not null
                && SlugsIn(page).Any(x => string.Equals(x, slugLinkedIn, StringComparison.OrdinalIgnoreCase)))
                result.LinkedInSulSito = true;
            if (result.LocalitaStatus != "present" && LocalitaOnPage(city, page, url) is { Length: > 0 } dove)
            {
                result.LocalitaStatus = "present";
                result.LocalitaFoundOn = $"{url} ({dove})";
            }
            if (result.TelefonoStatus != "present" && PhoneOnPage(phone, page))
            {
                result.TelefonoStatus = "present";
                result.TelefonoFoundOn = url;
            }
            if (senzaPiva) continue;
            if (ContainsVat(page, expected))
            {
                result.Status = "match";
                result.Found = [expected];
                result.FoundOn = url;
                return Finish(result);
            }
            foreach (var vat in VatNumbersIn(page))
                if (!found.Contains(vat))
                {
                    found.Add(vat);
                    if (result.FoundOn.Length == 0) result.FoundOn = url;
                }
            if (nearVat is null)
                foreach (var quasi in VatLikeNumbersIn(page))
                    if (NearVatMatch(expected, quasi))
                    {
                        nearVat = quasi;
                        nearOn = url;
                        break;
                    }
            // Una P.IVA diversa sulla homepage non chiude il confronto: può essere quella di una capogruppo o di
            // una società collegata, e quella giusta stare nelle note legali. Si leggono tutte le pagine
            // informative (sono al massimo MaxContactPages) prima di dichiarare la P.IVA diversa.
        }
        result.Found = found;
        // Nessuna corrispondenza esatta, ma il sito pubblica un numero a una cifra di distanza e riporta il nome
        // dell'azienda: è un possibile refuso del sito, quindi resta una proposta da rivedere.
        if (found.Count == 0 && nearVat is not null && result.NameStatus == "present")
        {
            result.Status = "near_match";
            result.Found = [nearVat];
            result.FoundOn = nearOn ?? "";
            result.NearVat = nearVat;
            result.Note = $"Il sito pubblica «{nearVat}» invece della partita IVA attesa {expected} (differenza di una cifra).";
            return Finish(result);
        }
        result.Status = found.Count > 0 ? "mismatch" : "not_found";
        if (senzaPiva) result.Note = "L'anagrafica non ha la partita IVA: il sito non può essere confermato, solo confrontato su nome e sede.";
        return Finish(result);
    }

    /// <summary>
    /// Pagine informative quando la homepage non ne linka abbastanza (siti con menu in JavaScript): prima la mappa del
    /// sito, poi i percorsi che quasi ogni sito italiano ha. Le letture a vuoto (404) non entrano nelle note del
    /// risultato, perché sono tentativi e non errori.
    /// </summary>
    private async Task<List<string>> PagineAlternativeAsync(string homeUrl, List<string> giaTrovate, DateTime? fine, CancellationToken ct)
    {
        var risultato = new List<string>(giaTrovate);
        TimeSpan? Residuo() => fine is { } f ? f - DateTime.UtcNow : null;
        if (Residuo() is { Ticks: <= 0 }) return risultato;
        var origine = new Uri(homeUrl).GetLeftPart(UriPartial.Authority);
        var mappa = await SiteGetAsync(origine + "/sitemap.xml", [], ct, Residuo());
        if (mappa.Length > 0)
            foreach (Match m in SitemapLocRegex().Matches(mappa))
            {
                var loc = TextUtil.Unescape(m.Groups[1].Value).Trim();
                if (risultato.Count >= MaxInformativePages) break;
                if (!loc.StartsWith("http", StringComparison.OrdinalIgnoreCase) || risultato.Contains(loc)) continue;
                if (Domini.Registrabile(loc) != Domini.Registrabile(homeUrl)) continue;
                var minuscolo = loc.ToLowerInvariant();
                if (ContactHints.Concat(ExtraHints).Any(minuscolo.Contains)) risultato.Add(loc);
            }
        foreach (var percorso in PercorsiComuni)
        {
            if (risultato.Count >= 2 || Residuo() is { Ticks: <= 0 }) break;
            var url = origine + percorso;
            if (risultato.Contains(url)) continue;
            if ((await SiteGetAsync(url, [], ct, Residuo())).Length > 0) risultato.Add(url);
        }
        return risultato.Take(MaxInformativePages).ToList();
    }

    /// <summary>
    /// Vero se il dominio trovato può essere quello dell'azienda: l'etichetta (senza trattini) sta dentro il nome
    /// o il nome dentro l'etichetta, oppure il nome compare nel titolo/snippet restituito dal motore. Serve a
    /// scartare i contenuti di ripiego dei motori prima di scaricarne le pagine: sono i crawl più costosi e inutili.
    /// </summary>
    public static bool DominioPertinente(string? dominio, string nomeNormalizzato, string testo = "")
    {
        var label = Domini.Label(dominio).Replace("-", "");
        if (label.Length < MinDomainLabelChars) return false;
        var atteso = nomeNormalizzato.Replace(" ", "");
        if (atteso.Length >= MinNameMatchChars && (atteso.Contains(label) || label.Contains(atteso))) return true;
        if (TextUtil.NameSimilarity(label, atteso) >= DomainNameSimilarity) return true;
        // I nomi lunghi spesso si accorciano nel dominio («thinkacademy-funzioni» per «think academy»):
        // la somiglianza grezza perdona la coda in più, che la sovrapposizione di parole punirebbe.
        if (SequenceMatcher.Ratio(label, atteso) >= DomainNamePrefixSimilarity) return true;
        // I brand abbreviati rispetto alla ragione sociale completa (soprattutto marchi internazionali)
        // non superano la similarità calcolata sull'intera stringa. Accetta un token distintivo del nome;
        // i termini generici/geografici sono esclusi per non riempire la lista di directory non pertinenti.
        if (nomeNormalizzato.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(token => token.Length >= MinDomainLabelChars && !GenericCompanyNameTokens.Contains(token))
            .Any(token => label.Contains(token, StringComparison.Ordinal) || token.Contains(label, StringComparison.Ordinal)))
            return true;
        return testo.Length > 0 && nomeNormalizzato.Length > 0
            && TextUtil.NormalizeCompanyName(testo).Contains(nomeNormalizzato, StringComparison.Ordinal);
    }

    /// <summary>Legge il sito dichiarato nel tab About di una pagina aziendale LinkedIn.</summary>
    private async Task<string> WebsiteFromLinkedInAboutAsync(string resultUrl, CancellationToken ct)
    {
        var slug = CompanyResolver.ExtractUniversalName(resultUrl).Trim('/');
        if (slug.Length == 0) return "";

        var website = websiteDaLinkedInAbout is null ? "" : await websiteDaLinkedInAbout(slug, ct);
        if (website.Length == 0)
        {
            // Ripiego pubblico: LinkedIn spesso non espone il campo senza sessione, ma quando lo fa
            // evitiamo di richiedere un cookie solo per leggere il tab About.
            var aboutUrl = CompanyResolver.CanonicalCompanyUrl(slug).TrimEnd('/') + "/about/";
            var html = await SiteGetAsync(aboutUrl, [], ct);
            if (html.Length == 0) return "";
            website = CompanyResolver.ParseAboutFields(html).GetValueOrDefault("website", "");
        }
        var domain = Domini.Registrabile(website);
        if (domain.Length == 0 || NotACompanySite.Contains(domain)) return "";
        // Il controllo successivo deve partire dalla home del dominio, non da un eventuale
        // percorso di tracking o dalla pagina indicata da LinkedIn.
        return $"https://{domain}/";
    }

    /// <summary>enrich.search_company_domains: tutte le homepage candidate (stadio per stadio), la più simile al nome prima.</summary>
    public async Task<List<CandidatoSito>> SearchCompanyDomainsAsync(string? name, string? city, IEnumerable<string> exclude,
        CancellationToken ct, List<string>? searchErrors = null, Action<string>? scartato = null)
    {
        var all = new List<CandidatoSito>();
        await foreach (var stadio in SearchCompanyDomainStagesAsync(name, city, exclude, searchErrors, ct, scartato))
            all.AddRange(stadio);
        return all.Take(MaxSiteCandidates).ToList();
    }

    /// <summary>
    /// Ricerca a stadi: una query per volta, ciascuno stadio restituisce i soli candidati nuovi (i migliori
    /// <see cref="MaxSiteCandidates"/>). Chi consuma può fermarsi appena un candidato è verificato, così non si
    /// spendono le query successive (quota dei motori). La P.IVA non entra mai nelle query: cercandola i motori
    /// restituiscono portali di visure; resta il criterio di verifica sulla homepage.
    /// </summary>
    public async IAsyncEnumerable<List<CandidatoSito>> SearchCompanyDomainStagesAsync(string? name, string? city,
        IEnumerable<string> exclude, List<string>? searchErrors,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct, Action<string>? scartato = null)
    {
        name = (name ?? "").Trim();
        if (name.Length == 0) yield break;
        // Per query, filtro e ordinamento si usa il nome senza le qualifiche che nessuno scrive in un dominio o in
        // un titolo («SEMPLIFICATA», «UNIPERSONALE»): «THINK ACADEMY S.R.L. SEMPLIFICATA» si cerca come «think academy».
        var core = CompanyResolver.NomeCercabile(name);
        if (core.Length == 0) core = name;
        // Il nome che la gente scrive nel dominio e nel titolo è di norma la prima parola («ROSSI MARIO COSTRUZIONI S.R.L.»
        // → «rossi»): si prova subito dopo la ragione sociale esatta, poi il nome intero come ripiego.
        var primo = CompanyResolver.NomePrimaParola(name);
        if (primo.Length == 0) primo = core;
        var citta = (city ?? "").Trim();
        var queryCitta = citta.Length > 0 ? $" {citta}" : "";
        var queries = new[]
        {
            $"\"{name}\"{queryCitta}",
            $"{primo}{queryCitta}",
            $"{core}{queryCitta}",
            $"{primo} sito ufficiale{queryCitta}",
        }.Distinct(StringComparer.OrdinalIgnoreCase);
        var skip = exclude.Where(x => !string.IsNullOrEmpty(x)).Select(Domini.Registrabile).ToHashSet();
        var expected = core;
        var seen = new HashSet<string>();
        var seenLinkedIn = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var linkedinAboutConsultati = 0;
        foreach (var query in queries)
        {
            var ranked = new List<(double Score, int Ordine, string Url, string Source)>();
            var esito = await search.SearchAsync(query, 10, ct);
            var hits = esito.Results;
            // Annota perché una query non ha prodotto risultati (motori in errore, timeout, bot-block): è la prova
            // che manca quando la ricerca web non trova candidati e l'esito resta «non trovato».
            if (hits.Count == 0 && !string.IsNullOrWhiteSpace(esito.Error))
                searchErrors?.Add($"[{query}] {esito.Error}");
            var posizione = 0;
            foreach (var hit in hits)
            {
                posizione++;
                // LinkedIn è spesso il risultato più visibile per la ragione sociale, ma non è
                // il sito dell'azienda. Apriamo il tab About e trasformiamo il sito dichiarato
                // in una normale candidata: VerifyOrFindSite ne leggerà poi la home e controllerà
                // la partita IVA come per ogni altro dominio trovato dal motore.
                var linkedinSlug = CompanyResolver.ExtractUniversalName(hit.Url);
                if (linkedinSlug.Length > 0)
                {
                    if (!seenLinkedIn.Add(linkedinSlug) || linkedinAboutConsultati >= MaxLinkedInAboutCandidates) continue;
                    linkedinAboutConsultati++;
                    var linkedinWebsite = await WebsiteFromLinkedInAboutAsync(hit.Url, ct);
                    var linkedinDomain = Domini.Registrabile(linkedinWebsite);
                    if (linkedinDomain.Length > 0 && !skip.Contains(linkedinDomain))
                    {
                        var giaPresente = ranked.FindIndex(x => Domini.Registrabile(x.Url) == linkedinDomain);
                        if (giaPresente >= 0)
                        {
                            // Lo stesso dominio può essere comparso prima come risultato diretto: la pagina
                            // LinkedIn aggiunge una prova più forte, quindi ne promuoviamo la sorgente.
                            var candidato = ranked[giaPresente];
                            ranked[giaPresente] = (candidato.Score, candidato.Ordine, candidato.Url, "linkedin_about");
                        }
                        else if (seen.Add(linkedinDomain))
                            ranked.Add((TextUtil.NameSimilarity(Domini.Label(linkedinDomain), expected), ranked.Count, linkedinWebsite, "linkedin_about"));
                    }
                    continue;
                }

                var domain = Domini.Registrabile(hit.Url);
                if (domain.Length == 0 || skip.Contains(domain) || NotACompanySite.Contains(domain)) continue;
                if (!seen.Add(domain)) continue;
                // Per le query poco note i motori gratuiti restituiscono contenuti di ripiego (una banca, YouTube,
                // una guida turistica): un dominio senza alcun rapporto con la ragione sociale non vale un crawl.
                // Si annota comunque, così il «non trovato» resta spiegabile nel dettaglio del job.
                if (!DominioPertinente(domain, expected, $"{hit.Title} {hit.Snippet}"))
                {
                    scartato?.Invoke($"https://{domain}/");
                    continue;
                }
                // Il dominio pesa di più; titolo/snippet che contengono il nome e le prime posizioni sono un
                // segnale secondario (premiano il sito ufficiale rispetto a domini casualmente simili).
                var score = TextUtil.NameSimilarity(Domini.Label(domain), expected);
                if (expected.Length >= MinNameMatchChars
                    && $"{hit.Title} {hit.Snippet}".Contains(expected, StringComparison.OrdinalIgnoreCase)) score += 0.1;
                score += Math.Max(0, 11 - posizione) * 0.005;
                ranked.Add((score, ranked.Count, $"https://{domain}/", "web_search"));
            }
            var stadio = ranked.OrderByDescending(x => x.Score).ThenBy(x => x.Ordine).Take(MaxSiteCandidates)
                .Select(x => new CandidatoSito(x.Url, x.Source)).ToList();
            if (stadio.Count > 0) yield return stadio;
        }
    }

    /// <summary>
    /// Homepage candidate costruite dalla sola ragione sociale (nessuna query al motore): le PMI italiane usano
    /// spesso il proprio nome come dominio («kebula.it», «next-stel.com»). L'ordine segue la probabilità: nome
    /// tutto attaccato, con i trattini, primo token, poi la sigla — ognuno su <c>.it</c> e <c>.com</c>.
    /// </summary>
    public static List<CandidatoSito> IndoviniDiDominio(string? name, int massimo = MaxGuesses)
    {
        var normalizzato = CompanyResolver.NomeCercabile(name);
        if (normalizzato.Length == 0) normalizzato = TextUtil.NormalizeCompanyName(name);
        if (normalizzato.Length == 0) return [];
        var tokens = normalizzato.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var etichette = new List<string> { string.Concat(tokens) };
        if (tokens.Length > 1)
        {
            etichette.Add(string.Join('-', tokens));
            etichette.Add(tokens[0]);
            // Sigla dalle iniziali (A.T.R. → atr): viene per ultima, il dominio è più spesso un accorciamento del nome.
            etichette.Add(string.Concat(tokens.Select(t => t[0])));
        }
        var indovini = new List<CandidatoSito>();
        foreach (var etichetta in etichette.Distinct())
        {
            if (etichetta.Length < MinGuessLabelChars || etichetta.StartsWith('-') || etichetta.EndsWith('-')) continue;
            if (!etichetta.All(a => char.IsAsciiLetterOrDigit(a) || a == '-')) continue;
            foreach (var tld in new[] { ".it", ".com" })
                if (indovini.Count < massimo) indovini.Add(new CandidatoSito($"https://{etichetta}{tld}/", "domain_guess"));
            if (indovini.Count >= massimo) break;
        }
        return indovini;
    }

    /// <summary>enrich.verify_or_find_site: conferma il sito con la P.IVA o trova quello giusto.</summary>
    /// <param name="extraCandidatesSource">Sorgente da attribuire ai candidati in <paramref name="extraCandidates"/>:
    /// sono domini che arrivano da fuori (scheda di un portale, annotazioni storiche) e vanno dichiarati come tali.</param>
    public async Task<EsitoSito> VerifyOrFindSiteAsync(string? partitaIva, string? website, string? name, string? city,
        IReadOnlyList<string>? extraCandidates, CancellationToken ct, string? linkedInAzienda = null,
        string extraCandidatesSource = "reportaziende", string? phone = null)
    {
        var result = await ComparePartitaIvaAsync(partitaIva, website, name, ct, city, phone: phone, linkedInAzienda: linkedInAzienda);
        result.Site = (website ?? "").Trim();
        result.GivenSite = result.Site;
        if (result.Status is "match" or "no_input" || string.IsNullOrWhiteSpace(name)) return result;
        // Senza P.IVA un sito già indicato non si mette in discussione: non c'è nulla che lo smentisca, e cercarne
        // un altro per nome e sede rischierebbe di proporre un omonimo al suo posto.
        var senzaPiva = string.IsNullOrWhiteSpace(partitaIva);
        if (senzaPiva && result.Status != "no_site") return result;

        var contradicted = result.Status == "mismatch";
        var unnamed = result.Status == "not_found" && result.NameStatus == "absent";
        var givenStatus = result.Status;
        var tried = new List<(string, string, string)>();
        var searchErrors = result.SearchErrors;
        var diagnostica = result.Diagnostica;
        EsitoSito? quasi = null, nonVerificato = null, ripiego = null, diversaPiva = null, soloNome = null;
        string? ripiegoSito = null, diversaPivaSito = null, diversaPivaFonte = null, soloNomeSito = null, soloNomeFonte = null;
        var scartatiDallaRicerca = 0;
        var provatiDallaRicerca = 0;
        string? quasiSito = null, quasiFonte = null, nonVerificatoSito = null, nonVerificatoFonte = null;

        // La ricerca ha un budget: si prova finché c'è tempo, poi si chiude con quello che si ha (indovini e candidati
        // condividono lo stesso tempo residuo, e ogni lettura non può superarlo).
        var scadenza = DateTime.UtcNow + _budget;
        var budgetEsaurito = false;

        async Task<EsitoSito?> TryAsync(string candidate, string source, TimeSpan? timeout = null)
        {
            var restante = scadenza - DateTime.UtcNow;
            if (restante <= TimeSpan.Zero)
            {
                budgetEsaurito = true;
                return null;
            }
            if (timeout is null || timeout > restante) timeout = restante;
            var alt = await ComparePartitaIvaAsync(partitaIva, candidate, name, ct, city, timeout, phone, linkedInAzienda);
            tried.Add((candidate, alt.Status, alt.NameStatus));
            diagnostica.Add($"{source}: {candidate} → {alt.Status} (nome {alt.NameStatus}, sede {alt.LocalitaStatus}, telefono {alt.TelefonoStatus})");
            alt.Diagnostica = diagnostica;
            if (source is "web_search" or "linkedin_about") provatiDallaRicerca++;
            if (alt.Status == "match")
            {
                alt.Status = "corrected";
                alt.Site = candidate;
                alt.CorrectedSite = candidate;
                alt.GivenSite = result.Site;
                alt.GivenSiteStatus = givenStatus;
                alt.CheckedAlternatives = tried;
                alt.Source = source;
                alt.Confidenza = ConfidenzaConferma(candidate);
                alt.Note = $"The website in the input row ({(result.Site.Length > 0 ? result.Site : "empty")}) is {givenStatus}; {candidate} publishes the expected VAT number {alt.Expected}, so it is the company's real site{(source == "reportaziende" ? " (from reportaziende.it)" : "")}.";
                return alt;
            }
            // Il sito pubblica una P.IVA a una cifra di distanza e riporta il nome dell'azienda: possibile refuso,
            // si tiene da parte e si usa solo se nessun altro dominio pubblica la P.IVA esatta.
            if (alt.Status == "near_match" && alt.NameStatus == "present" && quasi is null)
            {
                quasi = alt;
                quasiSito = candidate;
                quasiFonte = source;
            }
            // Senza P.IVA il sito non è confermato, ma la città dell'anagrafica trovata sulla homepage o su una
            // pagina contatti, insieme al nome (anche solo nel dominio), vale una proposta da rivedere (75).
            // Al dominio dichiarato dalla pagina aziendale LinkedIn basta il nome, perché la pagina stessa è
            // l'indizio d'identità.
            // Senza P.IVA in anagrafica serve di più: il nome nel testo o nel titolo (non solo nel dominio) e la
            // sede oppure il telefono, anche per il dominio dichiarato da LinkedIn.
            var nomeNelTesto = alt.NameStatus == "present" && !alt.NameFoundOn.EndsWith("(domain)", StringComparison.Ordinal);
            var indizi = alt.Status == "not_found" && alt.NameStatus == "present"
                && (senzaPiva
                    ? nomeNelTesto && (alt.LocalitaStatus == "present" || alt.TelefonoStatus == "present")
                    : source == "linkedin_about" || alt.LocalitaStatus == "present" || alt.TelefonoStatus == "present");
            // Il sito indicato non risponde: un candidato con il nome sul sito, anche senza altre prove, è almeno
            // un'ipotesi da far vedere a una persona (ultima scelta, dopo ogni altra prova).
            if (!indizi && alt.Status == "not_found" && alt.NameStatus == "present" && ripiego is null
                && givenStatus is "site_unreachable" or "site_blocked")
            {
                ripiego = alt;
                ripiegoSito = candidate;
            }
            // Nome e città coincidono ma il sito pubblica un'altra P.IVA (una al massimo due: un elenco di numeri è
            // un portale): tipico di una riorganizzazione societaria o di una capogruppo. Si propone a bassa confidenza
            // con la differenza dichiarata, perché un omonimo nella stessa città è possibile.
            if (alt.Status == "mismatch" && alt.NameStatus == "present" && alt.LocalitaStatus == "present"
                && alt.Found.Count is >= 1 and <= 2 && diversaPiva is null)
            {
                diversaPiva = alt;
                diversaPivaSito = candidate;
                diversaPivaFonte = source;
            }
            // Il dominio è il nome dell'azienda, il nome è nel titolo, ma né la P.IVA né la
            // città sono pubblicate (gruppi internazionali, siti in JavaScript): ultima fascia, sempre da rivedere.
            if (!senzaPiva && !indizi && alt.Status == "not_found" && alt.NameStatus == "present" && alt.NameInTitle
                && source is "domain_guess" or "web_search" or "storico" && DominioUgualeAlNome(candidate, name)
                && (soloNome is null || Domini.Registrabile(candidate).EndsWith(".it") && !Domini.Registrabile(soloNomeSito!).EndsWith(".it")))
            {
                soloNome = alt;
                soloNomeSito = candidate;
                soloNomeFonte = source;
            }
            if (indizi && (nonVerificato is null || source == "linkedin_about" && nonVerificatoFonte != "linkedin_about"))
            {
                nonVerificato = alt;
                nonVerificatoSito = candidate;
                nonVerificatoFonte = source;
            }
            return null;
        }

        var seen = new HashSet<string> { result.Site };
        // Gli indovini non entrano in `seen` (che esclude i candidati della ricerca): un dominio già tentato come
        // indovino può tornare dalla ricerca o dal tab About di LinkedIn con una prova più forte, e in quel caso
        // va riprovato — la pagina è già in cache, quindi non costa una seconda lettura. `giaProvati` evita solo
        // di ripetere lo stesso indovino.
        var giaProvati = new HashSet<string>(seen);
        foreach (var raw in extraCandidates ?? [])
        {
            var c = (raw ?? "").Trim();
            if (c.Length == 0 || !seen.Add(c) || !giaProvati.Add(c)) continue;
            if (await TryAsync(c, extraCandidatesSource) is { } hit) return hit;
        }
        // Indovini di dominio: nessuna query, solo nomi di dominio costruiti dalla ragione sociale. Costano poco
        // e battono la ricerca quando questa non risponde (motori bloccati), ma hanno un budget complessivo per
        // non trattenere il job su domini che accettano la connessione e non rispondono.
        var scadenzaIndovini = DateTime.UtcNow + GuessTotalBudget;
        foreach (var indovino in IndoviniDiDominio(name))
        {
            if (budgetEsaurito || DateTime.UtcNow > scadenzaIndovini) break;
            if (!giaProvati.Add(indovino.Url)) continue;
            // Un dominio indovinato che non esiste nel DNS non costa una lettura (né il suo timeout).
            if (dominioEsiste is not null && !await dominioEsiste(indovino.Url, ct)) continue;
            if (await TryAsync(indovino.Url, indovino.Source, GuessFetchTimeout) is { } hit) return hit;
        }
        if (!budgetEsaurito)
        {
            await foreach (var stadio in SearchCompanyDomainStagesAsync(name, city, seen, searchErrors, ct,
                site =>
                {
                    scartatiDallaRicerca++;
                    tried.Add((site, "scartato", "unknown"));
                    diagnostica.Add($"web_search: {site} → scartato (il dominio non somiglia al nome e il risultato non lo cita)");
                }))
            {
                foreach (var c in stadio)
                {
                    if (budgetEsaurito) break;
                    if (await TryAsync(c.Url, c.Source) is { } hit) return hit;
                }
                // A budget esaurito non si passa allo stadio successivo: ognuno costa nuove query ai motori.
                if (budgetEsaurito) break;
            }
        }

        // Se la pagina aziendale è già nota, usala come fallback esplicito: il motore web può trovare il dominio
        // ma non restituire anche il risultato LinkedIn. In quel caso l'About è la prova che consente di proporre
        // il dominio quando la homepage non pubblica la P.IVA, senza trasformare una semplice ricerca web in una
        // conferma automatica.
        if (nonVerificato is null && !budgetEsaurito && !string.IsNullOrWhiteSpace(linkedInAzienda))
        {
            var linkedinWebsite = await WebsiteFromLinkedInAboutAsync(linkedInAzienda, ct);
            if (linkedinWebsite.Length > 0 && await TryAsync(linkedinWebsite, "linkedin_about") is { } hit)
                return hit;
        }

        var notaBudget = budgetEsaurito ? " Tempo di ricerca esaurito: alcuni candidati non sono stati provati." : "";

        if (quasi is not null)
        {
            quasi.Site = quasiSito!;
            quasi.CorrectedSite = quasiSito;
            quasi.GivenSite = result.Site;
            quasi.GivenSiteStatus = givenStatus;
            quasi.CheckedAlternatives = tried;
            quasi.Source = quasiFonte;
            quasi.Confidenza = Math.Min(80, ConfidenzaIndizi(quasi, 80));
            quasi.Note = $"Il sito {(result.Site.Length > 0 ? result.Site : "indicato")} non pubblica la partita IVA attesa {quasi.Expected}; {quasiSito} la pubblica come {quasi.NearVat}, diversa per una cifra (possibile refuso sul sito). Da confermare." + notaBudget;
            return quasi;
        }

        if (nonVerificato is not null)
        {
            nonVerificato.Status = "unverified";
            nonVerificato.Site = nonVerificatoSito!;
            nonVerificato.CorrectedSite = nonVerificatoSito;
            nonVerificato.GivenSite = result.Site;
            nonVerificato.GivenSiteStatus = givenStatus;
            nonVerificato.CheckedAlternatives = tried;
            nonVerificato.Source = nonVerificatoFonte;
            nonVerificato.Confidenza = ConfidenzaIndizi(nonVerificato, nonVerificatoFonte == "linkedin_about" ? 80 : 75);
            nonVerificato.Note = (senzaPiva
                ? $"L'anagrafica non ha la partita IVA: il sito {nonVerificatoSito} riporta il nome dell'azienda e la sede di {city} ({nonVerificato.LocalitaFoundOn}) o il telefono dell'anagrafica. Da confermare."
                : nonVerificatoFonte == "linkedin_about"
                ? $"La pagina aziendale LinkedIn dichiara {nonVerificatoSito} come sito ufficiale e il dominio è coerente con «{name}», ma la homepage non pubblica la partita IVA attesa {nonVerificato.Expected}. Da confermare."
                : $"Il sito {nonVerificatoSito} non pubblica la partita IVA attesa {nonVerificato.Expected}, ma riporta il nome dell'azienda e la sede di {city} ({nonVerificato.LocalitaFoundOn}). Da confermare.") + notaBudget;
            return nonVerificato;
        }

        if (diversaPiva is not null)
        {
            diversaPiva.Status = "unverified";
            diversaPiva.Site = diversaPivaSito!;
            diversaPiva.CorrectedSite = diversaPivaSito;
            diversaPiva.GivenSite = result.Site;
            diversaPiva.GivenSiteStatus = givenStatus;
            diversaPiva.CheckedAlternatives = tried;
            diversaPiva.Source = "piva_diversa";
            diversaPiva.Confidenza = ConfidenzaPivaDiversa(diversaPiva);
            diversaPiva.Note = $"Il sito {diversaPivaSito} riporta il nome dell'azienda e la sede di {city} ({diversaPiva.LocalitaFoundOn}), ma pubblica la partita IVA {string.Join(", ", diversaPiva.Found)} invece di {diversaPiva.Expected}: possibile riorganizzazione societaria, capogruppo o omonimo. Da confermare." + notaBudget;
            return diversaPiva;
        }

        if (soloNome is not null)
        {
            soloNome.Status = "unverified";
            soloNome.Site = soloNomeSito!;
            soloNome.CorrectedSite = soloNomeSito;
            soloNome.GivenSite = result.Site;
            soloNome.GivenSiteStatus = givenStatus;
            soloNome.CheckedAlternatives = tried;
            soloNome.Source = "dominio_nome";
            soloNome.Confidenza = ConfidenzaSoloNome(soloNome, soloNomeSito!);
            soloNome.Note = $"Il dominio {soloNomeSito} coincide con il nome dell'azienda e il nome è nel titolo del sito, ma non pubblica né la partita IVA {soloNome.Expected} né la sede di {city}. Prova debole: da confermare." + notaBudget;
            return soloNome;
        }

        if (ripiego is not null)
        {
            ripiego.Status = "unverified";
            ripiego.Site = ripiegoSito!;
            ripiego.CorrectedSite = ripiegoSito;
            ripiego.GivenSite = result.Site;
            ripiego.GivenSiteStatus = givenStatus;
            ripiego.CheckedAlternatives = tried;
            ripiego.Source = "sito_non_risponde";
            ripiego.Note = $"Il sito indicato ({result.Site}) non risponde e non si può verificare; {ripiegoSito} riporta il nome dell'azienda ma non pubblica la partita IVA attesa {ripiego.Expected}. Da confermare." + notaBudget;
            return ripiego;
        }

        result.CheckedAlternatives = tried;
        if (scartatiDallaRicerca > 0 && provatiDallaRicerca == 0)
            result.SearchErrors.Add($"Ricerca web poco utile: {scartatiDallaRicerca} risultati scartati perché senza rapporto con la ragione sociale, nessuno da verificare");
        if (contradicted || unnamed)
        {
            var evidence = contradicted
                ? $"il sito {result.Site} pubblica la partita IVA {string.Join(", ", result.Found)}, diversa da quella attesa {result.Expected}"
                : $"il nome «{name}» non compare da nessuna parte su {result.Site} e la partita IVA attesa {result.Expected} non è pubblicata";
            result.Status = "wrong_company";
            result.Note = $"Il sito indicato non è di questa azienda: {evidence}. "
                + (tried.Count > 0
                    ? $"Sono stati cercati e controllati {tried.Count} altri domini e nessuno pubblica {result.Expected}."
                    : "La ricerca sul web non ha trovato nessun altro dominio candidato.") + notaBudget;
            return result;
        }
        if (result.Status == "no_site")
        {
            // La ricerca web è comunque il flusso previsto quando il campo sito è vuoto:
            // non è un prerequisito mancante, ma un sito non ancora trovato/verificato.
            result.Status = "not_found";
            result.Note = "Nessun sito indicato: ricerca web eseguita dalla Ragione sociale, ma nessun dominio verificabile è stato trovato." + notaBudget;
        }
        else
        {
            result.Note = (result.Note.Length > 0 ? result.Note + " " : "")
                + (tried.Count > 0
                    ? $"Searched the web for the real site and checked {tried.Count} other domain(s); none published the expected VAT number."
                    : "Searched the web for the real site but found no other candidate domain.") + notaBudget;
        }
        return result;
    }

    [GeneratedRegex(@"linkedin\.com/(?:[a-z]{2,3}/)?company/([A-Za-z0-9._%+-]+)", RegexOptions.IgnoreCase)] private static partial Regex SiteCompanyLinkRegex();
    [GeneratedRegex(@"(?:p(?:artita)?\s*\.?\s*i(?:va)?\s*\.?\s*v?\s*\.?\s*a?\s*\.?|vat(?:\s*(?:number|no\.?|id|reg\.?))?|cod(?:ice)?\.?\s*fisc(?:ale)?|c\.?\s*f\.?)[^0-9]{0,24}((?:IT)?[\s.\-/]*\d[\d\s.\-/]{9,20})", RegexOptions.IgnoreCase)]
    private static partial Regex VatLabelRegex();
    [GeneratedRegex(@"<title[^>]*>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline)] private static partial Regex TitleRegex();
    [GeneratedRegex(@"<meta\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Singleline)] private static partial Regex MetaTagRegex();
    [GeneratedRegex(@"<loc>\s*([^<\s]+)\s*</loc>", RegexOptions.IgnoreCase)] private static partial Regex SitemapLocRegex();
    [GeneratedRegex("\"(?:vatID|taxID)\"\\s*:\\s*\"([^\"]{6,40})\"", RegexOptions.IgnoreCase)] private static partial Regex StructuredVatRegex();
    [GeneratedRegex("href\\s*=\\s*[\"']([^\"']+)[\"']", RegexOptions.IgnoreCase)] private static partial Regex HrefRegex();
}
