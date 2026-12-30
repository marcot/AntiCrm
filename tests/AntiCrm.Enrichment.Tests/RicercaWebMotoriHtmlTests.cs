using AntiCrm.Enrichment.Http;
using AntiCrm.Enrichment.Web;

namespace AntiCrm.Enrichment.Tests;

/// <summary>DuckDuckGo/Bing sono dietro il circuit-breaker: un blocco anti-bot (202/429) non va ritentato e,
/// ripetuto, esclude il motore per un po' invece di interrogarlo a ogni query.</summary>
public class RicercaWebMotoriHtmlTests
{
    private sealed class FetcherMotori : IWebFetcher
    {
        public int ChiamateDdg;
        public Task<HttpRisposta> GetAsync(string url, IReadOnlyDictionary<string, string>? headers = null, TimeSpan? timeout = null,
            bool insecure = false, CancellationToken ct = default)
            => Task.FromResult(new HttpRisposta(200, url,
                "<li class=\"b_algo\"><h2><a href=\"https://example.com/\">Esempio</a></h2></li>"));

        public Task<HttpRisposta> PostFormAsync(string url, IReadOnlyDictionary<string, string> form, TimeSpan? timeout = null, CancellationToken ct = default)
        {
            Interlocked.Increment(ref ChiamateDdg);
            return Task.FromResult(new HttpRisposta(202, url, ""));
        }
    }

    [Fact]
    public async Task DuckDuckGoBloccato_ApreIlCircuito_EBingRispondeAncora()
    {
        var fetcher = new FetcherMotori();
        var ricerca = new WebSearch(fetcher);

        for (var i = 0; i < 8; i++)
        {
            var esito = await ricerca.SearchAsync($"azienda {i}", 5);
            Assert.Equal("bing", esito.Motore);
            Assert.Single(esito.Results);
        }

        // Nessun ritentativo sul blocco, e dopo il campione minimo il motore non viene più interrogato.
        Assert.Equal(ResilienzaOpzioni.Predefinite.MinimoCampione, fetcher.ChiamateDdg);
    }
}
