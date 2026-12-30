using AntiCrm.Enrichment.Http;
using AntiCrm.Enrichment.Web;

namespace AntiCrm.Enrichment.Tests;

/// <summary>
/// Bing via feed RSS: la stessa SERP senza markup JavaScript. Nelle query «povere» (azienda poco nota)
/// la pagina HTML serve solo contenuti di ripiego — marchi omonimi, pagine popolari — che il parser
/// legge come risultati organici; il feed invece, quando il motore ha il risultato, lo restituisce
/// (caso reale: «Kebula Pellezzano» in HTML dava il login di una banca, in RSS dà kebula.it).
///
/// </summary>
public class RicercaWebBingRssTests
{
    private const string Feed = """
        <?xml version="1.0" encoding="utf-8" ?>
        <rss version="2.0"><channel>
          <title>Kebula Pellezzano - Cerca</title>
          <item>
            <title>Home | Kebula</title>
            <link>https://www.kebula.it/</link>
            <description>Kebula è una software house di &lt;b&gt;Pellezzano&lt;/b&gt;.</description>
          </item>
          <item>
            <title>KEBULA S.R.L., Partita IVA: 09577271217</title>
            <link>https://www.ufficiocamerale.it/4177/kebula-srl</link>
            <description>Scheda azienda.</description>
          </item>
          <item>
            <title>Senza link</title>
            <link></link>
            <description>Da scartare: non è un URL.</description>
          </item>
        </channel></rss>
        """;

    private sealed class FetcherFeed(string body, int status = 200, string? suBingHtml = null) : IWebFetcher
    {
        /// <summary>Quante volte il feed è stato interrogato: serve a verificare che il circuito lo escluda.</summary>
        public int ChiamateRss;

        public Task<HttpRisposta> GetAsync(string url, IReadOnlyDictionary<string, string>? headers = null, TimeSpan? timeout = null,
            bool insecure = false, CancellationToken ct = default)
        {
            if (url.Contains("format=rss"))
            {
                Interlocked.Increment(ref ChiamateRss);
                return Task.FromResult(new HttpRisposta(status, url, body));
            }
            return Task.FromResult(new HttpRisposta(200, url, suBingHtml ?? "<html><body>nessun risultato</body></html>"));
        }

        public Task<HttpRisposta> PostFormAsync(string url, IReadOnlyDictionary<string, string> form, TimeSpan? timeout = null, CancellationToken ct = default)
            => Task.FromResult(new HttpRisposta(202, url, ""));
    }

    [Fact]
    public async Task FeedRss_RestituisceIRisultatiOrganici_SenzaLeVociNonUrl()
    {
        var ricerca = new WebSearch(new FetcherFeed(Feed));
        var esito = await ricerca.SearchAsync("Kebula Pellezzano", 5);

        Assert.Equal("bing-rss", esito.Motore);
        Assert.Equal(["https://www.kebula.it/", "https://www.ufficiocamerale.it/4177/kebula-srl"], esito.Results.Select(r => r.Url));
        Assert.Equal("Home | Kebula", esito.Results[0].Title);
        Assert.Contains("software house", esito.Results[0].Snippet);
        Assert.Contains("Pellezzano", esito.Results[0].Snippet);
    }

    [Fact]
    public async Task FeedNonXml_NonFaFallireLaCatena_SiPassaAlBingHtml()
    {
        // Il backend RSS riceve HTML (finto fetcher) e non deve lanciare: la catena prosegue sul Bing HTML,
        // che risponde con i suoi risultati.
        const string html = """<li class="b_algo"><h2><a href="https://example.com/">Esempio</a></h2></li>""";
        var ricerca = new WebSearch(new FetcherFeed("<html><body>non xml</body></html>", suBingHtml: html));
        var esito = await ricerca.SearchAsync("azienda di prova", 5);

        Assert.Equal("bing", esito.Motore);
        Assert.Equal("https://example.com/", Assert.Single(esito.Results).Url);
    }

    [Fact]
    public async Task FeedBloccato_NonSiRitenta_EIlCircuitoEscludeIlMotore()
    {
        // 403 sul feed = blocco anti-bot: nessun ritentativo sul singolo tentativo e, ripetuto, il
        // circuit-breaker esclude il motore invece di interrogarlo a ogni query.
        var fetcher = new FetcherFeed("", status: 403, suBingHtml: """<li class="b_algo"><h2><a href="https://example.com/">Esempio</a></h2></li>""");
        var ricerca = new WebSearch(fetcher);

        for (var i = 0; i < 8; i++)
        {
            var esito = await ricerca.SearchAsync($"azienda {i}", 5);
            Assert.Equal("bing", esito.Motore);
        }

        Assert.Equal(ResilienzaOpzioni.Predefinite.MinimoCampione, fetcher.ChiamateRss);
    }
}
