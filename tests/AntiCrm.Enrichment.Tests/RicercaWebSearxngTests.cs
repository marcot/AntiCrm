using AntiCrm.Enrichment.Web;

namespace AntiCrm.Enrichment.Tests;

/// <summary>
/// L'indirizzo di SearXNG può arrivare dalle Impostazioni applicative (provider dinamico) invece che dalla
/// variabile d'ambiente: la ricerca deve usare l'indirizzo risolto per la singola ricerca. Quello del
/// costruttore in quel caso è nullo, e leggerlo dentro SearxngAsync era un NullReferenceException che faceva
/// fallire con 500 la Diagnostica di Impostazioni invece di rispondere con l'esito dei motori.
/// </summary>
public class RicercaWebSearxngTests
{
    private const string RispostaSearxng = """
        {"query": "x", "results": [
          {"template": "default.html", "title": "Paprika Software - LinkedIn", "url": "https://www.linkedin.com/company/paprikasoftware", "content": "Business Management Software."}
        ]}
        """;

    private const string RisultatiDdg = """
        <a rel="nofollow" class="result__a" href="https://paprika-software.it/">Paprika - Il gestionale per agenzie di comunicazione</a>
        """;

    [Fact]
    public async Task IndirizzoDalleImpostazioni_VieneUsatoPerLaRicerca()
    {
        var chiamate = new List<string>();
        var fetcher = new FakeFetcher((url, _) => { chiamate.Add(url); return RispostaSearxng; });
        var ricerca = new WebSearch(fetcher, searxngUrl: null, _ => Task.FromResult<string?>("http://searxng.test:8088/"));

        var esito = await ricerca.SearchAsync("site:linkedin.com/company paprika-software", 5);

        Assert.Equal("searxng", esito.Motore);
        Assert.Null(esito.Error);
        var r = Assert.Single(esito.Results);
        Assert.Equal("Paprika Software - LinkedIn", r.Title);
        Assert.Equal("https://www.linkedin.com/company/paprikasoftware", r.Url);
        Assert.Equal("http://searxng.test:8088/search?q=site%3Alinkedin.com%2Fcompany%20paprika-software&format=json&language=it-IT&categories=general", Assert.Single(chiamate));
    }

    [Fact]
    public async Task BingUsaIlMercatoItaliano_EDecodificaLUrlCompleto()
    {
        const string bing = """
            <li class="b_algo"><h2><a href="https://www.bing.com/ck/a?!&amp;u=a1aHR0cHM6Ly9pdC5saW5rZWRpbi5jb20vY29tcGFueS90eWtlbGFiLXNybA&amp;ntb=1">Tykelab srl | LinkedIn</a></h2>
            <cite>https://it.linkedin.com › company › tykelab-srl</cite></li>
            """;
        var chiamate = new List<string>();
        var fetcher = new FakeFetcher((url, _) =>
        {
            chiamate.Add(url);
            return url.Contains("bing.com") ? bing : "<html>nessun risultato</html>";
        });

        var esito = await new WebSearch(fetcher).SearchAsync("TYKELAB S.R.L. Roma", 5);

        Assert.Equal("bing", esito.Motore);
        Assert.Equal("https://it.linkedin.com/company/tykelab-srl", Assert.Single(esito.Results).Url);
        Assert.Contains(chiamate, u => u.Contains("mkt=it-IT") && u.Contains("setlang=it") && u.Contains("cc=it"));
    }

    [Fact]
    public async Task SearxngCheNonRispondeJson_NonInterrompeLaCatena()
    {
        // SearXNG risponde 200 con una pagina non JSON: l'errore si annota e la ricerca prosegue su DuckDuckGo.
        var fetcher = new FakeFetcher((url, _) => url.Contains("searxng.test") ? "<html>403</html>" : RisultatiDdg);
        var ricerca = new WebSearch(fetcher, searxngUrl: null, _ => Task.FromResult<string?>("http://searxng.test:8088"));

        var esito = await ricerca.SearchAsync("paprika", 5);

        Assert.Equal("duckduckgo", esito.Motore);
        Assert.NotEmpty(esito.Results);
    }

    private const string SearxngFuoriSito = """
        {"query": "x", "results": [
          {"title": "Telemaco - Registro Imprese", "url": "https://www.registroimprese.it/telemaco", "content": ""},
          {"title": "Wikipedia", "url": "https://www.wikipedia.org/", "content": ""}
        ]}
        """;

    /// <summary>
    /// Caso reale (job #4241, 2026-11-25): SearXNG con il solo Bing attivo ignora «site:» e restituisce pagine di altri
    /// siti. La catena si fermava lì (risultati non vuoti) e «Trova pagina LinkedIn» non trovava mai nulla, mentre il
    /// test del Setup diceva «5 risultati da searxng». I risultati fuori sito non contano: si passa al motore successivo.
    /// </summary>
    [Fact]
    public async Task SiteIgnoratoDaSearxng_SiPassaAlMotoreSuccessivo()
    {
        const string ddg = """
            <a rel="nofollow" class="result__a" href="https://www.registroimprese.it/">Registro</a>
            <a rel="nofollow" class="result__a" href="https://it.linkedin.com/company/telemaco-srl">Telemaco srl | LinkedIn</a>
            """;
        var fetcher = new FakeFetcher((url, _) => url.Contains("searxng.test") ? SearxngFuoriSito : ddg);
        var ricerca = new WebSearch(fetcher, searxngUrl: null, _ => Task.FromResult<string?>("http://searxng.test:8088"));

        var esito = await ricerca.SearchAsync("site:linkedin.com/company \"TELEMACO S.R.L.\"", 8);

        Assert.Equal("duckduckgo", esito.Motore);
        Assert.Equal("https://it.linkedin.com/company/telemaco-srl", Assert.Single(esito.Results).Url);
    }

    [Fact]
    public async Task SiteIgnoratoDaTuttiIMotori_NessunRisultatoEMotivoNellErrore()
    {
        var fetcher = new FakeFetcher((url, _) => url.Contains("searxng.test") ? SearxngFuoriSito : "<html>nessun risultato</html>");
        var ricerca = new WebSearch(fetcher, searxngUrl: null, _ => Task.FromResult<string?>("http://searxng.test:8088"));

        var esito = await ricerca.SearchAsync("site:linkedin.com/company \"TELEMACO S.R.L.\"", 8);

        Assert.Empty(esito.Results);
        Assert.Contains("searxng: no results on linkedin.com/company (site: ignorato)", esito.Error);
    }

    [Fact]
    public async Task SenzaSite_INonFiltraIRisultati()
    {
        var fetcher = new FakeFetcher((url, _) => SearxngFuoriSito);
        var ricerca = new WebSearch(fetcher, searxngUrl: null, _ => Task.FromResult<string?>("http://searxng.test:8088"));

        var esito = await ricerca.SearchAsync("TELEMACO S.R.L. Napoli", 8);

        Assert.Equal("searxng", esito.Motore);
        Assert.Equal(2, esito.Results.Count);
    }

    [Theory]
    [InlineData("site:linkedin.com/company \"x\"", "https://it.linkedin.com/company/telemaco-srl", true)]
    [InlineData("site:linkedin.com/company \"x\"", "https://www.linkedin.com/company/telemaco-srl/", true)]
    [InlineData("site:linkedin.com/company \"x\"", "https://www.linkedin.com/in/mario-rossi", false)]
    [InlineData("site:linkedin.com/company \"x\"", "https://www.linkedin.com/companyfoo/x", false)]
    [InlineData("site:linkedin.com/company \"x\"", "https://notlinkedin.com/company/x", false)]
    [InlineData("\"x\" site:linkedin.com", "https://it.linkedin.com/in/mario-rossi", true)]
    [InlineData("\"x\" site:linkedin.com", "https://www.registroimprese.it/telemaco", false)]
    [InlineData("site:LinkedIn.com/in \"x\" (CEO OR Founder)", "https://it.linkedin.com/in/mario-rossi", true)]
    public void FiltroSite_RiconosceDominioEPercorso(string query, string url, bool atteso)
    {
        var filtri = WebSearch.FiltriSite(query);
        Assert.Equal(atteso, filtri.Any(f => WebSearch.NelSito(url, f)));
    }
}
