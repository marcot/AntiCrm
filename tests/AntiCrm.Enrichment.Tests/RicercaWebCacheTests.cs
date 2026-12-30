using AntiCrm.Enrichment.Web;

namespace AntiCrm.Enrichment.Tests;

/// <summary>
/// Cache con TTL e deduplica dei risultati: query ripetute non ribattono sui motori, solo gli esiti
/// con risultati vengono memorizzati, e i risultati con lo stesso URL (a meno dello slash finale) si fondono.
/// </summary>
public class RicercaWebCacheTests
{
    private const string RisultatiDdg =
        """<a rel="nofollow" class="result__a" href="https://paprika-software.it/">Paprika</a>""";

    [Fact]
    public async Task QueryRipetuta_VieneServitaDallaCache_SenzaRiInterrogareIMotori()
    {
        var chiamate = 0;
        var fetcher = new FakeFetcher((url, _) => { chiamate++; return RisultatiDdg; });
        var ricerca = new WebSearch(fetcher, cache: new RicercaCache(TimeSpan.FromMinutes(10)));

        var primo = await ricerca.SearchAsync("paprika", 5);
        var secondo = await ricerca.SearchAsync("paprika", 5);

        Assert.Equal("duckduckgo", primo.Motore);
        Assert.Single(primo.Results);
        Assert.Equal(primo.Results[0].Url, secondo.Results[0].Url);
        Assert.Equal(1, chiamate); // la seconda ricerca non tocca la rete
    }

    [Fact]
    public async Task VoceScaduta_FaRiInterrogareIMotori()
    {
        var adesso = DateTimeOffset.UtcNow;
        var chiamate = 0;
        var fetcher = new FakeFetcher((url, _) => { chiamate++; return RisultatiDdg; });
        var ricerca = new WebSearch(fetcher, cache: new RicercaCache(TimeSpan.FromMinutes(10), adesso: () => adesso));

        await ricerca.SearchAsync("paprika", 5);
        await ricerca.SearchAsync("paprika", 5); // ancora in cache
        Assert.Equal(1, chiamate);

        adesso = adesso.AddMinutes(11); // oltre il TTL
        await ricerca.SearchAsync("paprika", 5);
        Assert.Equal(2, chiamate); // la cache è scaduta: nuova interrogazione
    }

    [Fact]
    public async Task EsitoSenzaRisultati_NonVieneMessoInCache()
    {
        // Primo giro: nessun risultato (non deve essere memorizzato). Secondo giro: risultati. Se l'esito vuoto
        // fosse in cache, la seconda ricerca lo restituirebbe invece di ritrovare i risultati.
        var tentativi = 0;
        var fetcher = new FakeFetcher((url, _) => ++tentativi <= 2 ? "<html>nessun risultato</html>" : RisultatiDdg);
        var ricerca = new WebSearch(fetcher, cache: new RicercaCache(TimeSpan.FromMinutes(10)));

        var primo = await ricerca.SearchAsync("paprika", 5); // DuckDuckGo + Bing: entrambi vuoti
        var secondo = await ricerca.SearchAsync("paprika", 5);

        Assert.Empty(primo.Results);
        Assert.NotNull(primo.Error);
        Assert.NotEmpty(secondo.Results); // ha ri-interrogato e trovato
    }

    [Fact]
    public async Task RisultatiConStessoUrl_VengonoDeduplicati()
    {
        // Tre risultati: i primi due puntano allo stesso URL (uno con slash finale, uno senza) e vanno fusi.
        const string ddg = """
            <a class="result__a" href="https://example.com/">Uno</a>
            <a class="result__a" href="https://example.com">Due</a>
            <a class="result__a" href="https://altro.it/">Tre</a>
            """;
        var ricerca = new WebSearch(new FakeFetcher(ddg));

        var esito = await ricerca.SearchAsync("x", 5);

        Assert.Equal("duckduckgo", esito.Motore);
        Assert.Equal(2, esito.Results.Count);
        Assert.Equal("https://example.com/", esito.Results[0].Url); // si conserva il primo
        Assert.Equal("https://altro.it/", esito.Results[1].Url);
    }
}
