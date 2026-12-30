using AntiCrm.Enrichment.Company;
using AntiCrm.Enrichment.Http;
using AntiCrm.Enrichment.Web;

namespace AntiCrm.Enrichment.Tests;

/// <summary>
/// Ricerca del sito con un tetto di tempo e candidati da sorgenti esterne.
/// Il budget serve perché un dominio che accetta la connessione e non risponde costa 15 s per pagina: in
/// produzione un'Azienda è rimasta «in corso» più di 8 minuti. I candidati storici sono i domini annotati
/// nelle ricerche precedenti (campo «Siti candidati»): si verificano senza consumare query ai motori.
/// </summary>
public class SitoBudgetECandidatiTests
{
    private const string Rifiuto = "<html><body>sito generico senza segnali</body></html>";

    /// <summary>Pagina con link «contatti»: senza un tetto duro un candidato costa fino a 4 letture.</summary>
    private const string PaginaConContatti = """
        <html><body>sito generico senza segnali <a href="/contatti">Contatti</a> <a href="/chi-siamo">Chi siamo</a></body></html>
        """;

    [Fact]
    public async Task BudgetEsaurito_ChiudeConQuelloCheHa_ELoDice()
    {
        // Ogni lettura costa 40 ms: con un budget di 60 ms si esaurisce dopo la prima pagina. La pagina ha link
        // «contatti», quindi senza la scadenza controllata a ogni lettura un candidato costerebbe 4 letture.
        var letture = 0;
        var fetcher = new FetcherLento(() => Interlocked.Increment(ref letture), PaginaConContatti, TimeSpan.FromMilliseconds(40));
        var checker = new SiteChecker(fetcher, new WebSearch(fetcher), null, TimeSpan.FromMilliseconds(60));

        var r = await checker.VerifyOrFindSiteAsync("01700490020", null, "ROBINSON - S.R.L.", "Milano",
            ["https://candidato-a.it/", "https://candidato-b.it/", "https://candidato-c.it/"], default, null, "storico");

        Assert.Equal("not_found", r.Status);
        Assert.Contains("Tempo di ricerca esaurito", r.Note);
        // Letto al più l'inizio di un secondo candidato: la scadenza taglia le letture successive.
        Assert.True(letture <= 3, $"letture effettuate: {letture}");
    }

    [Fact]
    public async Task CandidatoStorico_ConLaPiva_ConfermaIlSitoConLaSuaSorgente()
    {
        var fetcher = new FakeFetcher(url => url.Contains("sito-storico.it")
            ? "<html><head><title>Azienda Storica</title></head><body>P.IVA 01700490020</body></html>"
            : Rifiuto);
        var r = await new SiteChecker(fetcher, new WebSearch(fetcher))
            .VerifyOrFindSiteAsync("01700490020", null, "ROBINSON - S.R.L.", "Milano",
                ["https://sito-storico.it/"], default, null, "storico");

        Assert.Equal("corrected", r.Status);
        Assert.Equal("https://sito-storico.it/", r.CorrectedSite);
        Assert.Equal("storico", r.Source);
    }

    /// <summary>Fetcher che ritarda ogni lettura: serve a far scadere il budget in modo deterministico.</summary>
    private sealed class FetcherLento(Action onLettura, string corpo, TimeSpan ritardo) : IWebFetcher
    {
        public async Task<HttpRisposta> GetAsync(string url, IReadOnlyDictionary<string, string>? headers = null, TimeSpan? timeout = null,
            bool insecure = false, CancellationToken ct = default)
        {
            onLettura();
            await Task.Delay(ritardo, ct);
            return new HttpRisposta(200, url, corpo);
        }

        public Task<HttpRisposta> PostFormAsync(string url, IReadOnlyDictionary<string, string> form, TimeSpan? timeout = null, CancellationToken ct = default)
            => Task.FromResult(new HttpRisposta(200, url, Rifiuto));
    }
}
