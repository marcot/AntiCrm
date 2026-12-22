using AntiCrm.Enrichment.Company;
using AntiCrm.Enrichment.Web;

namespace AntiCrm.Enrichment.Tests;

/// <summary>
/// Diagnostica dell'esito di azienda.verifica-sito: quando la ricerca web non trova il sito, l'esito grezzo deve
/// dire PERCHÉ — quali domini sono stati provati (CheckedAlternatives) e quali errori hanno dato i motori
/// (SearchErrors) — così «non trovato» non è più una scatola nera (caso reale: SearXNG con Google CSE sospeso e
/// DuckDuckGo in timeout restituiva zero risultati e l'app ripiegava su Bing senza trovare il sito giusto).
/// </summary>
public class SitoDiagnosticaTests
{
    [Fact]
    public async Task RicercaSenzaRisultati_RegistraGliErroriDeiMotori()
    {
        // Ogni pagina è priva di risultati: DuckDuckGo non trova result__a e Bing non trova b_algo, quindi
        // SearchAsync torna con un errore per motore. Nessun candidato: CheckedAlternatives resta vuoto.
        var fetcher = new FakeFetcher("<html><body>nessun risultato</body></html>");
        var r = await new SiteChecker(fetcher, new WebSearch(fetcher))
            .VerifyOrFindSiteAsync("01700490020", null, "ROBINSON - S.R.L.", null, null, default);

        Assert.Equal("not_found", r.Status);
        // Gli indovini di dominio vengono comunque provati (e annotati), ma nessuno ha un segno d'identità oltre
        // al dominio derivato dal nome: nessuna conferma, e gli errori dei motori restano la spiegazione.
        Assert.DoesNotContain(r.CheckedAlternatives, a => a.Status == "match");
        Assert.NotEmpty(r.SearchErrors);
        Assert.Contains(r.SearchErrors, e => e.Contains("duckduckgo") && e.Contains("bing"));
    }

    [Fact]
    public async Task DominiProvati_FinisconoInCheckedAlternatives()
    {
        // La ricerca restituisce un dominio candidato che però non pubblica la partita IVA attesa: deve comparire
        // tra i domini controllati, con il suo esito.
        const string ricerca = """<a rel="nofollow" class="result__a" href="https://example.com/">Example</a>""";
        var fetcher = new FakeFetcher(url =>
            url.Contains("duckduckgo") ? ricerca
            : url.Contains("example.com") ? "<html><body>P.IVA 99999999999</body></html>"
            : "<html><body>nessun risultato</body></html>");
        var r = await new SiteChecker(fetcher, new WebSearch(fetcher))
            .VerifyOrFindSiteAsync("01700490020", null, "ROBINSON - S.R.L.", null, null, default);

        Assert.Equal("not_found", r.Status);
        Assert.Contains(r.CheckedAlternatives, a => a.Site.Contains("example.com"));
    }
}
