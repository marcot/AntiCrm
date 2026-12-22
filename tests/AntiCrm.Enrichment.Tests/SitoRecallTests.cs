using AntiCrm.Enrichment.Company;
using AntiCrm.Enrichment.Web;

namespace AntiCrm.Enrichment.Tests;

/// <summary>
/// Recupero dei «non trovato» (dal job 4522: 559 su 638 senza sito). Le pagine informative si leggono tutte
/// prima di dichiarare una P.IVA diversa; nome e città con un'altra P.IVA, o il dominio uguale al nome con il nome nel
/// titolo di una pagina italiana, diventano proposte da rivedere; i domini parcheggiati e quelli che non esistono nel DNS
/// non costano letture.
/// </summary>
public class SitoRecallTests
{
    private const string Attesa = "09577271217";
    private const string Muta = "<html><body>nessun risultato</body></html>";

    private static SiteChecker Checker(FakeFetcher f, Func<string, CancellationToken, Task<bool>>? dns = null)
        => new(f, new WebSearch(f), dominioEsiste: dns);

    [Fact]
    public async Task UnaPivaDiversaSullaHomepage_NonImpedisceDiLeggereLeNoteLegali()
    {
        var fetcher = new FakeFetcher(url => url switch
        {
            "https://acme.it/" => """<html><body>Gruppo Holding P.IVA 11111111119 <a href="/note-legali">Note legali</a></body></html>""",
            "https://acme.it/note-legali" => "<html><body>Acme S.r.l. P.IVA 09577271217</body></html>",
            _ => "",
        });
        var r = await Checker(fetcher).ComparePartitaIvaAsync(Attesa, "https://acme.it/", "Acme S.r.l.", default);

        Assert.Equal("match", r.Status);
        Assert.Equal("https://acme.it/note-legali", r.FoundOn);
    }

    [Fact]
    public async Task SeLaHomepageNonLinkaNulla_LaMappaDelSitoPortaAlleNoteLegali()
    {
        var fetcher = new FakeFetcher(url => url switch
        {
            "https://acme.it/" => "<html><body>Acme S.r.l.</body></html>",
            "https://acme.it/sitemap.xml" => "<urlset><url><loc>https://acme.it/prodotti</loc></url><url><loc>https://acme.it/note-legali</loc></url></urlset>",
            "https://acme.it/note-legali" => "<html><body>Acme S.r.l. - Partita IVA 09577271217</body></html>",
            _ => "",
        });
        var r = await Checker(fetcher).ComparePartitaIvaAsync(Attesa, "https://acme.it/", "Acme S.r.l.", default);

        Assert.Equal("match", r.Status);
        Assert.Equal("https://acme.it/note-legali", r.FoundOn);
    }

    [Fact]
    public async Task SeLaHomepageNonLinkaNulla_ISitiSenzaMappaSiProvanoConIPercorsiComuni()
    {
        var fetcher = new FakeFetcher(url => url switch
        {
            "https://acme.it/" => "<html><body>Acme S.r.l.</body></html>",
            "https://acme.it/contatti" => "<html><body>Acme S.r.l. P.IVA 09577271217</body></html>",
            _ => "",
        });
        var r = await Checker(fetcher).ComparePartitaIvaAsync(Attesa, "https://acme.it/", "Acme S.r.l.", default);

        Assert.Equal("match", r.Status);
    }

    [Fact]
    public async Task NomeECittaConUnaPivaDiversa_SonoUnaPropostaDaRivedere()
    {
        // Riorganizzazione societaria: stesso nome e stessa città, ma il sito pubblica un'altra partita IVA.
        var fetcher = new FakeFetcher(url => url.Contains("kebula.it")
            ? "<html><head><title>Kebula</title></head><body>Sede di Pellezzano. P.IVA 01234567897</body></html>"
            : Muta);
        var r = await Checker(fetcher).VerifyOrFindSiteAsync(Attesa, null, "Kebula S.r.l.", "Pellezzano", null, default);

        Assert.Equal("unverified", r.Status);
        Assert.Equal("https://kebula.it/", r.CorrectedSite);
        Assert.Equal("piva_diversa", r.Source);
        Assert.Contains("01234567897", r.Note);
        Assert.Contains("Pellezzano", r.Note);
    }

    [Fact]
    public async Task UnaPivaDiversaSenzaLaCitta_NonBastaPerProporre()
    {
        // Senza la sede è un omonimo possibile: nessuna proposta.
        var fetcher = new FakeFetcher(url => url.Contains("kebula.it")
            ? "<html><head><title>Kebula</title></head><body>Sede di Torino. P.IVA 01234567897</body></html>"
            : Muta);
        var r = await Checker(fetcher).VerifyOrFindSiteAsync(Attesa, null, "Kebula S.r.l.", "Pellezzano", null, default);

        Assert.NotEqual("unverified", r.Status);
        Assert.Null(r.CorrectedSite);
    }

    [Fact]
    public async Task DominioUgualeAlNomeConNomeNelTitolo_ValeUnaPropostaDebole()
    {
        var fetcher = new FakeFetcher(url => url.Contains("kebula.it")
            ? """<html lang="it"><head><title>Kebula | Supply chain</title></head><body>Soluzioni per la logistica</body></html>"""
            : Muta);
        var r = await Checker(fetcher).VerifyOrFindSiteAsync(Attesa, null, "Kebula S.r.l.", "Pellezzano", null, default);

        Assert.Equal("unverified", r.Status);
        Assert.Equal("https://kebula.it/", r.CorrectedSite);
        Assert.Equal("dominio_nome", r.Source);
    }

    [Theory]
    [InlineData("""<html lang="it"><head><title>Benvenuti</title></head><body>Kebula è qui</body></html>""")]
    public async Task LaFasciaDeboleNonScatta_SenzaNomeNelTitolo(string homepage)
    {
        var fetcher = new FakeFetcher(url => url.Contains("kebula.it") ? homepage : Muta);
        var r = await Checker(fetcher).VerifyOrFindSiteAsync(Attesa, null, "Kebula S.r.l.", "Pellezzano", null, default);

        Assert.Equal("not_found", r.Status);
        Assert.Null(r.CorrectedSite);
    }

    [Fact]
    public async Task UnDominioParcheggiato_NonEUnSito()
    {
        var fetcher = new FakeFetcher(url => url.Contains("kebula.it")
            ? """<html lang="it"><head><title>kebula.it</title></head><body>Questo dominio è in vendita. Kebula</body></html>"""
            : Muta);
        var r = await Checker(fetcher).VerifyOrFindSiteAsync(Attesa, null, "Kebula S.r.l.", "Pellezzano", null, default);

        Assert.Equal("not_found", r.Status);
        Assert.Null(r.CorrectedSite);
    }

    [Fact]
    public async Task IDominiIndovinatiCheNonEsistonoNelDns_NonSiLeggono()
    {
        var lette = new List<string>();
        var fetcher = new FakeFetcher(url =>
        {
            lette.Add(url);
            return Muta;
        });
        await Checker(fetcher, (url, _) => Task.FromResult(false))
            .VerifyOrFindSiteAsync(Attesa, null, "Kebula S.r.l.", "Pellezzano", null, default);

        Assert.DoesNotContain(lette, u => u.Contains("kebula.it") || u.Contains("kebula.com"));
    }

    [Fact]
    public void Segnali_DominioUgualeAlNome()
    {
        Assert.True(SiteChecker.DominioUgualeAlNome("https://next-stel.com/", "NEXT-STEL S.R.L."));
        Assert.True(SiteChecker.DominioUgualeAlNome("https://www.kebula.it/", "KEBULA S.R.L. SEMPLIFICATA"));
        Assert.False(SiteChecker.DominioUgualeAlNome("https://kebulagroup.it/", "KEBULA S.R.L."));
    }
}
