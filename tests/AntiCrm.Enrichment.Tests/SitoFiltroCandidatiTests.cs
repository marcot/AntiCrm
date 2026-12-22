using AntiCrm.Enrichment.Company;
using AntiCrm.Enrichment.Http;
using AntiCrm.Enrichment.Web;

namespace AntiCrm.Enrichment.Tests;

/// <summary>
/// Filtro dei candidati: per le ragioni sociali poco note i motori gratuiti restituiscono contenuti di ripiego
/// (una banca, YouTube, una guida turistica) o portali di visure. Nel caso reale «TELEMACO S.R.L.» due dei tre
/// candidati verificati erano camcom.it e infocamere.it, e un terzo era il sito di un fondo pensione omonimo:
/// tre crawl completi per non arrivare da nessuna parte.
/// </summary>
public class SitoFiltroCandidatiTests
{
    private const string Risultati = """
        <a rel="nofollow" class="result__a" href="https://www.intesasanpaolo.com/it/persone-e-famiglie.html">Login - Intesa Sanpaolo</a>
        <a rel="nofollow" class="result__a" href="https://www.youtube.com/music">Music - YouTube</a>
        <a rel="nofollow" class="result__a" href="https://telemaco.infocamere.it/dama/login">Benvenuti in Telemaco</a>
        <a rel="nofollow" class="result__a" href="https://www.camcom.it/">Camera di commercio</a>
        """;

    private sealed class FetcherConRegistro : IWebFetcher
    {
        public readonly List<string> Richieste = [];

        public Task<HttpRisposta> GetAsync(string url, IReadOnlyDictionary<string, string>? headers = null, TimeSpan? timeout = null,
            bool insecure = false, CancellationToken ct = default)
        {
            lock (Richieste) Richieste.Add(url);
            return Task.FromResult(new HttpRisposta(200, url, "<html><body>nessun risultato</body></html>"));
        }

        public Task<HttpRisposta> PostFormAsync(string url, IReadOnlyDictionary<string, string> form, TimeSpan? timeout = null, CancellationToken ct = default)
            => Task.FromResult(new HttpRisposta(200, url, Risultati));
    }

    [Fact]
    public async Task ContenutiDiRipiego_NonVengonoScaricati_EMaRestanoNelDettaglio()
    {
        var fetcher = new FetcherConRegistro();
        var r = await new SiteChecker(fetcher, new WebSearch(fetcher))
            .VerifyOrFindSiteAsync("05043151215", null, "TELEMACO S.R.L.", "Napoli", null, default);

        Assert.Equal("not_found", r.Status);
        // Nessuna pagina scaricata per banca, YouTube o portali camerali.
        Assert.DoesNotContain(fetcher.Richieste, u => u.Contains("intesasanpaolo") || u.Contains("youtube"));
        Assert.DoesNotContain(fetcher.Richieste, u => u.Contains("camcom.it") || u.Contains("infocamere.it"));
        // Un dominio fuori tema è annotato come «scartato»: il «non trovato» resta spiegabile nel dettaglio.
        Assert.Contains(r.CheckedAlternatives, a => a.Site.Contains("intesasanpaolo.com") && a.Status == "scartato");
        // I portali di visure sono esclusi a monte: non entrano nemmeno tra i provati.
        Assert.DoesNotContain(r.CheckedAlternatives, a => a.Site.Contains("infocamere.it") || a.Site.Contains("camcom.it") || a.Site.Contains("youtube.com"));
    }

    [Fact]
    public void DominioPertinente_ConfrontaIlNomeConLEtichettaEConIlTestoDelRisultato()
    {
        // Il nome sta dentro l'etichetta (anche scritta con i trattini) o l'etichetta dentro il nome.
        Assert.True(SiteChecker.DominioPertinente("telemaco.it", "telemaco"));
        Assert.True(SiteChecker.DominioPertinente("next-stel.com", "next stel solutions"));
        Assert.True(SiteChecker.DominioPertinente("fondotelemaco.it", "telemaco"));
        // Oppure è il motore stesso a dichiarare il nome nel titolo/snippet.
        Assert.True(SiteChecker.DominioPertinente("sito-verdi.it", "verdi costruzioni", "Verdi Costruzioni S.r.l. — sito ufficiale"));
        // Contenuti di ripiego e domini non correlati: no.
        Assert.False(SiteChecker.DominioPertinente("intesasanpaolo.com", "telemaco"));
        Assert.False(SiteChecker.DominioPertinente("visitbritain.com", "kebula"));
        Assert.False(SiteChecker.DominioPertinente("ai.com", "a i"));
    }

    [Fact]
    public async Task CandidatoPertinente_VieneAncoraVerificatoEConfermato()
    {
        const string risultati = """
            <a rel="nofollow" class="result__a" href="https://www.intesasanpaolo.com/it/persone-e-famiglie.html">Login - Intesa Sanpaolo</a>
            <a rel="nofollow" class="result__a" href="https://www.sito-verdi.it/">Verdi Costruzioni S.r.l. — sito ufficiale</a>
            """;
        var lette = new List<string>();
        var fetcher = new FakeFetcher((url, _) =>
        {
            if (url.Contains("duckduckgo"))
                return risultati;
            lock (lette) lette.Add(url);
            return url.Contains("sito-verdi.it")
                ? "<html><head><title>Verdi Costruzioni</title></head><body>P.IVA 01700490020</body></html>"
                : "<html><body>nessun risultato</body></html>";
        });
        var r = await new SiteChecker(fetcher, new WebSearch(fetcher))
            .VerifyOrFindSiteAsync("01700490020", null, "VERDI COSTRUZIONI S.R.L.", "Bologna", null, default);

        Assert.Equal("corrected", r.Status);
        Assert.Equal("https://sito-verdi.it/", r.CorrectedSite);
        Assert.Contains(lette, u => u.Contains("sito-verdi.it"));
    }
}
