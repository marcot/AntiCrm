using AntiCrm.Enrichment.Company;
using AntiCrm.Enrichment.Web;

namespace AntiCrm.Enrichment.Tests;

/// <summary>
/// Anagrafica senza P.IVA e P.IVA di una capogruppo in homepage. La P.IVA è ciò che porta la confidenza a 100
/// quando compare sul sito; senza, il sito si propone su nome e sede e non supera «unverified».
/// </summary>
public class SitoSenzaPivaETestiCapogruppoTests
{
    private const string Piva = "08874310967";

    private const string PaginaNomeESede = """
        <html><head><title>Rossi Impianti S.r.l. - Torino</title></head>
        <body><footer>Rossi Impianti S.r.l. Via Roma 1 - Torino</footer></body></html>
        """;

    private static SiteChecker Checker(Func<string, string> pagine)
    {
        var f = new FakeFetcher(pagine);
        return new SiteChecker(f, new WebSearch(f));
    }

    [Fact]
    public async Task SenzaPiva_NomeESedeSulSito_ProponeUnverified()
    {
        var checker = Checker(url => url.Contains("rossiimpianti.it") ? PaginaNomeESede : "<html><body>nulla</body></html>");

        var r = await checker.VerifyOrFindSiteAsync(null, null, "Rossi Impianti S.r.l.", "Torino", [], CancellationToken.None);

        Assert.Equal("unverified", r.Status);
        Assert.Contains("rossiimpianti.it", r.CorrectedSite);
        Assert.Contains("non ha la partita IVA", r.Note);
    }

    [Fact]
    public async Task SenzaPiva_SitoGiaIndicato_NonLoMetteInDiscussione()
    {
        var checker = Checker(_ => PaginaNomeESede);

        var r = await checker.VerifyOrFindSiteAsync("", "https://altro-sito.it/", "Rossi Impianti S.r.l.", "Torino", [], CancellationToken.None);

        Assert.NotEqual("wrong_company", r.Status);
        Assert.Null(r.CorrectedSite);
    }

    [Fact]
    public async Task PivaDiversaInHomepage_MaEsattaInContatti_E_Match()
    {
        var checker = Checker(url => url.Contains("contatti")
            ? $"<html><body>Rossi Impianti S.r.l. P.IVA {Piva}</body></html>"
            : """<html><body><a href="/contatti">Contatti</a> Gruppo Holding S.p.A. P.IVA 12345678903</body></html>""");

        var r = await checker.ComparePartitaIvaAsync(Piva, "https://rossiimpianti.it/", "Rossi Impianti S.r.l.", CancellationToken.None);

        Assert.Equal("match", r.Status);
        Assert.Contains("contatti", r.FoundOn);
    }
}
