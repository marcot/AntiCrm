using AntiCrm.Enrichment.Company;
using AntiCrm.Enrichment.Http;
using AntiCrm.Enrichment.Web;

namespace AntiCrm.Enrichment.Tests;

/// <summary>
/// Homepage che è solo uno stub &lt;meta http-equiv="refresh"&gt; verso un'altra pagina dello stesso sito
/// (caso reale: www.robinson.it rimanda a /wp, dove compare «P. IVA 01700490020»). Il controllo deve seguire
/// il refresh e leggere la partita IVA, non fermarsi alla pagina vuota. I refresh verso un altro dominio, invece,
/// non si seguono: il sito «vero» resta quello indicato.
/// </summary>
public class SitoMetaRefreshTests
{
    private const string StubRefresh = """
        <html><head><title></title><meta http-equiv="Refresh" content="0; url=https://www.robinson.it/wp"></head><body></body></html>
        """;

    private const string PaginaWp = """
        <html><head><title>Robinson S.r.l.</title></head>
        <body><footer>© Robinson S.r.l. | P. IVA 01700490020 | REA BI 157992</footer></body></html>
        """;

    [Theory]
    [InlineData("""<meta http-equiv="Refresh" content="0; url=https://www.robinson.it/wp">""", "https://www.robinson.it/wp")]
    [InlineData("""<meta http-equiv='refresh' content='3;URL=/wp/'>""", "https://www.robinson.it/wp/")]
    [InlineData("""<meta http-equiv="refresh" content="0; url='https://www.robinson.it/home'">""", "https://www.robinson.it/home")]
    [InlineData("""<meta http-equiv="content-type" content="text/html">""", null)]
    [InlineData("""<meta http-equiv="refresh" content="5">""", null)]
    public void MetaRefreshTarget_EstraeLUrlDiDestinazione(string tag, string? atteso)
    {
        Assert.Equal(atteso, SiteChecker.MetaRefreshTarget($"<html><head>{tag}</head></html>", "https://www.robinson.it/"));
    }

    [Fact]
    public async Task HomepageConMetaRefresh_SegueIlRedirect_ETrovaLaPiva()
    {
        var fetcher = new FakeFetcher(url => url.Contains("/wp") ? PaginaWp : StubRefresh);
        var r = await new SiteChecker(fetcher, new WebSearch(fetcher))
            .ComparePartitaIvaAsync("01700490020", "https://www.robinson.it/", "ROBINSON - S.R.L.", default);

        Assert.Equal("match", r.Status);
        Assert.Equal(["01700490020"], r.Found);
    }

    [Fact]
    public async Task MetaRefreshVersoUnAltroDominio_NonVieneSeguito()
    {
        // La homepage rimanda a un dominio diverso: non è un redirect interno, quindi non lo si segue e la P.IVA
        // pubblicata altrove non vale come conferma di questo sito.
        const string stubAltrove = """<html><head><meta http-equiv="refresh" content="0; url=https://altro-sito.example/wp"></head><body></body></html>""";
        var fetcher = new FakeFetcher(url => url.Contains("altro-sito.example") ? PaginaWp : stubAltrove);
        var r = await new SiteChecker(fetcher, new WebSearch(fetcher))
            .ComparePartitaIvaAsync("01700490020", "https://www.robinson.it/", "ROBINSON - S.R.L.", default);

        Assert.NotEqual("match", r.Status);
        Assert.DoesNotContain("01700490020", r.Found);
    }

    [Fact]
    public async Task CatenaDiMetaRefresh_SiFermaAlLimiteDiHop()
    {
        // Un sito che rimanda sempre a una pagina nuova non deve mandare in loop il fetcher.
        var richieste = 0;
        var fetcher = new FakeFetcher(url =>
        {
            // Mappa del sito e percorsi comuni (ricerca di pagine informative): non sono la catena sotto esame.
            if (url.Contains("sitemap") || url.Contains("/contatti") || url.Contains("/privacy-policy") || url.Contains("/chi-siamo")) return "";
            richieste++;
            var n = richieste + 1;
            return $"""<html><head><meta http-equiv="refresh" content="0; url=https://www.robinson.it/p{n}"></head><body></body></html>""";
        });
        await new SiteChecker(fetcher, new WebSearch(fetcher))
            .ComparePartitaIvaAsync("01700490020", "https://www.robinson.it/", "ROBINSON - S.R.L.", default);

        // Prima lettura della homepage + al massimo MaxMetaRefreshHops salti seguiti.
        Assert.True(richieste <= 1 + SiteChecker.MaxMetaRefreshHops, $"richieste={richieste}");
    }
}
