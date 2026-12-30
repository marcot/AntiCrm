using AntiCrm.Enrichment.Company;
using AntiCrm.Enrichment.Web;

namespace AntiCrm.Enrichment.Tests;

/// <summary>
/// Marchio, riferimenti indipendenti, sottodomini di servizio, siti istituzionali o condivisi, segnale
/// geografico (senza controllo della lingua) e fasce di confidenza ridotte invece di esclusioni.
/// </summary>
public class SitoMarchioRiferimentiTests
{
    [Theory]
    [InlineData("Zyxel Communications Italy S.r.l.", "zyxel")]
    [InlineData("Cyberoo Global S.p.A.", "cyberoo")]
    [InlineData("Group Italia S.r.l.", "")]
    public void Marchio_ePrimaParolaNonGenerica(string nome, string atteso) =>
        Assert.Equal(atteso, SiteChecker.Marchio(nome));

    [Fact]
    public void MarchioOnPage_TrovaIlMarchioComeParolaIntera()
    {
        const string html = "<html><head><title>Zyxel | reti</title></head><body>Zyxel Networks</body></html>";
        Assert.Equal("title", SiteChecker.MarchioOnPage("Zyxel Communications Italy S.r.l.", html));
        Assert.Equal("", SiteChecker.MarchioOnPage("Zyxel Communications Italy S.r.l.", "<html><body>zyxelxyz</body></html>"));
        // Il marchio che coincide con tutto il nome è già coperto da NameOnPage.
        Assert.Equal("", SiteChecker.MarchioOnPage("Zyxel S.r.l.", html));
    }

    [Theory]
    [InlineData("https://spid.unigestweb.it/", true)]
    [InlineData("https://webmail.azienda.it/", true)]
    [InlineData("https://www.azienda.it/", false)]
    [InlineData("https://azienda.it/", false)]
    public void SottodominioDiServizio(string url, bool atteso) =>
        Assert.Equal(atteso, SiteChecker.SottodominioDiServizio(url));

    [Theory]
    [InlineData("https://www.comune.sassofeltrio.rn.it/", true)]
    [InlineData("https://dima.uniroma1.it/", true)]
    [InlineData("https://azienda.altervista.org/", true)]
    [InlineData("https://www.azienda.it/", false)]
    public void SitoIstituzionaleOCondiviso(string url, bool atteso) =>
        Assert.Equal(atteso, SiteChecker.SitoIstituzionaleOCondiviso(url));

    [Fact]
    public void ConfidenzaConferma_ridottaPerServizioEIstituzionale()
    {
        Assert.Equal(100, SiteChecker.ConfidenzaConferma("https://www.azienda.it/"));
        Assert.Equal(70, SiteChecker.ConfidenzaConferma("https://spid.unigestweb.it/"));
        Assert.Equal(60, SiteChecker.ConfidenzaConferma("https://www.comune.sassofeltrio.rn.it/"));
    }

    [Fact]
    public void SegnaleGeografico_dominioItOPrefisso39_nonLaLingua()
    {
        Assert.True(SiteChecker.SegnaleGeograficoIt("https://azienda.it/", "<html>hello</html>"));
        Assert.True(SiteChecker.SegnaleGeograficoIt("https://azienda.com/", "<html>Tel. +39 049 123456</html>"));
        Assert.False(SiteChecker.SegnaleGeograficoIt("https://azienda.com/", "<html>Contattaci in italiano, siamo a Padova</html>"));
    }

    [Fact]
    public void Confidenza_riferimentiAlzanoMaNonA100_eSenzaGeoAbbassa()
    {
        EsitoSito Base(bool geo) => new()
        {
            NameStatus = "present", NameFoundOn = "https://a.it/ (text)",
            LocalitaStatus = "present", SegnaleGeografico = geo,
        };
        Assert.Equal(75, SiteChecker.ConfidenzaIndizi(Base(true), 75));
        Assert.Equal(40, SiteChecker.ConfidenzaIndizi(Base(false), 75));

        var tre = Base(true); tre.TelefonoStatus = "present";
        Assert.Equal(78, SiteChecker.ConfidenzaIndizi(tre, 75));
        var quattro = Base(true); quattro.TelefonoStatus = "present"; quattro.LinkedInSulSito = true;
        Assert.Equal(85, SiteChecker.ConfidenzaIndizi(quattro, 75));

        var marchio = Base(true); marchio.NomeDaMarchio = true;
        Assert.Equal(70, SiteChecker.ConfidenzaIndizi(marchio, 75));
    }

    [Fact]
    public void Confidenza_altraPivaESoloNome()
    {
        Assert.Equal(60, SiteChecker.ConfidenzaPivaDiversa(new EsitoSito { SegnaleGeografico = true }));
        Assert.Equal(35, SiteChecker.ConfidenzaPivaDiversa(new EsitoSito { SegnaleGeografico = false }));
        Assert.Equal(50, SiteChecker.ConfidenzaSoloNome(new EsitoSito { SegnaleGeografico = true }, "https://a.it/"));
        Assert.Equal(25, SiteChecker.ConfidenzaSoloNome(new EsitoSito(), "https://a.com/"));
    }

    [Fact]
    public async Task SitoSenzaPiva_conMarchioNomeCittaEGeo_ePropostaConConfidenzaRidotta()
    {
        const string home = "<html><head><title>Zyxel</title></head><body>Zyxel — sede a Padova. Tel +39 049 1234567</body></html>";
        var f = new FakeFetcher(_ => home);
        var r = await new SiteChecker(f, new WebSearch(f))
            .VerifyOrFindSiteAsync("02167300280", null, "Zyxel Communications Italy S.r.l.", "Padova", ["https://www.zyxel.it/"],
                CancellationToken.None);
        Assert.Equal("unverified", r.Status);
        Assert.True(r.NomeDaMarchio);
        Assert.True(r.SegnaleGeografico);
        Assert.Equal(70, r.Confidenza);
    }
}
