using AntiCrm.Enrichment.Company;
using AntiCrm.Enrichment.Web;

namespace AntiCrm.Enrichment.Tests;

/// <summary>
/// Refuso della partita IVA sul sito: la pagina pubblica un numero a una cifra di distanza da quello atteso
/// (caso reale: paprika-software.it scrive «C.F. P.IVA 0887310967» invece di 08874310967). Deve restare una
/// proposta da rivedere, mai un'applicazione automatica.
/// </summary>
public class SitoQuasiMatchTests
{
    private const string PaginaRefuso = """
        <html><head><title>Paprika - Il gestionale per agenzie di comunicazione</title></head>
        <body><footer>Paprika Software S.r.l. Unipersonale Via Stradivari 6 – 20131 Milano | C.F. P.IVA 0887310967</footer></body></html>
        """;

    private const string PaginaSenzaPiva = """
        <html><head><title>Paprika | Your agency, all joined up</title></head>
        <body><footer>Paprika Software</footer></body></html>
        """;

    private const string RisultatiRicerca = """
        <a rel="nofollow" class="result__a" href="https://paprika-software.it/">Paprika - Il gestionale per agenzie di comunicazione</a>
        """;

    private const string RisultatoLinkedIn = """
        <a rel="nofollow" class="result__a" href="https://www.linkedin.com/company/paprika-software/">Paprika Software | LinkedIn</a>
        """;

    private const string LinkedInAbout = """
        <html><body><section data-test-id="about-us__website"><dl><dd><a href="https://www.paprikasuite.it/" target="_blank">paprikasuite.it</a></dd></dl></section></body></html>
        """;

    private static SiteChecker ConRicerca()
    {
        var f = new FakeFetcher(url =>
            url.Contains("duckduckgo") ? RisultatiRicerca
            : url.Contains("paprika-software.it") ? PaginaRefuso
            : PaginaMuta);
        return new SiteChecker(f, new WebSearch(f));
    }

    /// <summary>Pagina senza nome né partita IVA: isola il percorso in prova dal resto del mondo simulato.</summary>
    private const string PaginaMuta = "<html><body>nessun risultato</body></html>";

    [Fact]
    public void NumeriSimiliAllaPiva()
    {
        Assert.Equal(["0887310967"], SiteChecker.VatLikeNumbersIn(PaginaRefuso));
        // Una cifra in meno (il caso reale), una in più, una diversa
        Assert.True(SiteChecker.NearVatMatch("08874310967", "0887310967"));
        Assert.True(SiteChecker.NearVatMatch("08874310967", "088743109671"));
        Assert.True(SiteChecker.NearVatMatch("08874310967", "08874310667"));
        // Non basta un numero qualsiasi, e un numero corretto non è un "quasi"
        Assert.False(SiteChecker.NearVatMatch("08874310967", "08874310967"));
        Assert.False(SiteChecker.NearVatMatch("08874310967", "12345678901"));
        Assert.False(SiteChecker.NearVatMatch("08874310967", "0887431"));
        Assert.Equal("", SiteChecker.NormalizeVat("0887310967"));
    }

    [Fact]
    public async Task SenzaSito_CercaUsandoLaRagioneSociale_EVerificaIlDominioTrovato()
    {
        // Il dominio trovato non è derivabile dalla ragione sociale (altrimenti lo troverebbero prima gli indovini
        // di dominio): così il test verifica il percorso della ricerca, con nome e città nelle query e senza P.IVA.
        const string risultati = """
            <a rel="nofollow" class="result__a" href="https://www.agenziecom.it/">Paprika Software — il gestionale per agenzie di comunicazione</a>
            """;
        var queries = new List<string>();
        var fetcher = new FakeFetcher((url, q) =>
        {
            if (url.Contains("duckduckgo"))
            {
                queries.Add(q);
                return risultati;
            }

            return url.Contains("agenziecom.it") ? "<html><body>Paprika Software S.r.l. P.IVA 08874310967</body></html>" : PaginaMuta;
        });
        var v = await new SiteChecker(fetcher, new WebSearch(fetcher))
            .VerifyOrFindSiteAsync("08874310967", null, "PAPRIKA SOFTWARE S.R.L.", "Milano", null, default);

        Assert.Contains(queries, q => q.Contains("PAPRIKA SOFTWARE S.R.L.", StringComparison.Ordinal));
        Assert.Contains(queries, q => q.Contains("Milano", StringComparison.Ordinal));
        Assert.Equal("corrected", v.Status);
        Assert.Equal("https://agenziecom.it/", v.CorrectedSite);
        Assert.Equal("web_search", v.Source);
    }

    [Fact]
    public async Task SenzaSito_NonUsaLaPartitaIvaNelleQuery()
    {
        const string risultati = """
            <a rel="nofollow" class="result__a" href="https://www.horizonsgroup.it/">Future Horizons S.r.l. — software su misura</a>
            """;
        var queries = new List<string>();
        var fetcher = new FakeFetcher((url, q) =>
        {
            if (url.Contains("duckduckgo"))
            {
                queries.Add(q);
                return q.Contains("future horizons", StringComparison.OrdinalIgnoreCase) ? risultati : "<html><body>nessun risultato</body></html>";
            }
            return url.Contains("horizonsgroup.it")
                ? "<html><head><title>Future Horizons</title></head><body>Future Horizons SRL Partita IVA: 13259690967</body></html>"
                : PaginaMuta;
        });
        var v = await new SiteChecker(fetcher, new WebSearch(fetcher))
            .VerifyOrFindSiteAsync("13259690967", null, "FUTURE HORIZONS SRL", "Milano", null, default);

        Assert.NotEmpty(queries);
        Assert.DoesNotContain(queries, q => q.Contains("13259690967", StringComparison.Ordinal));
        // Match alla prima query: le successive non partono (ricerca a stadi).
        Assert.Single(queries);
        Assert.Equal("corrected", v.Status);
        Assert.Equal("https://horizonsgroup.it/", v.CorrectedSite);
    }

    [Fact]
    public async Task Candidati_ScartanoIPortaliDiVisure_EPremianoIlNomeInTitolo()
    {
        const string risultati = """
            <a rel="nofollow" class="result__a" href="https://www.visureinrete.it/azienda/future-horizons">Visura Future Horizons SRL</a>
            <a rel="nofollow" class="result__a" href="https://www.futurehorizons.it/">Future Horizons</a>
            """;
        var fetcher = new FakeFetcher((url, _) => url.Contains("duckduckgo") ? risultati : PaginaSenzaPiva);
        var candidati = await new SiteChecker(fetcher, new WebSearch(fetcher))
            .SearchCompanyDomainsAsync("FUTURE HORIZONS SRL", "Milano", [], default);

        var c = Assert.Single(candidati);
        Assert.Equal("https://futurehorizons.it/", c.Url);
    }

    [Fact]
    public async Task SenzaSito_UsaIlSitoNelTabAboutDiLinkedIn_EVerificaLaHome()
    {
        var aboutLetto = false;
        var homeLetta = false;
        var fetcher = new FakeFetcher((url, _) =>
        {
            if (url.Contains("duckduckgo")) return RisultatoLinkedIn;
            if (url.Contains("linkedin.com/company/paprika-software/about"))
            {
                aboutLetto = true;
                return LinkedInAbout;
            }
            if (url == "https://paprikasuite.it/")
            {
                homeLetta = true;
                return "<html><body>Paprika Software S.r.l. P.IVA 08874310967</body></html>";
            }
            return PaginaMuta;
        });

        var v = await new SiteChecker(fetcher, new WebSearch(fetcher))
            .VerifyOrFindSiteAsync("08874310967", null, "PAPRIKA SOFTWARE S.R.L.", "Milano", null, default);

        Assert.True(aboutLetto);
        Assert.True(homeLetta);
        Assert.Equal("corrected", v.Status);
        Assert.Equal("https://paprikasuite.it/", v.CorrectedSite);
        Assert.Equal("linkedin_about", v.Source);
    }

    [Fact]
    public async Task Tykelab_SitoDaLinkedInAbout_SenzaPivaInHome_RestaDaConfermare()
    {
        const string risultati = """
            <a rel="nofollow" class="result__a" href="https://www.tykelab.it/">Tykelab</a>
            <a rel="nofollow" class="result__a" href="https://it.linkedin.com/company/tykelab-srl">Tykelab srl | LinkedIn</a>
            """;
        var slugLetto = "";
        var fetcher = new FakeFetcher((url, _) =>
            url.Contains("duckduckgo") ? risultati
            : url.Contains("tykelab.it") ? "<html><head><title>Tykelab</title></head><body>Simple solutions for complex problems.</body></html>"
            : "<html>nessun risultato</html>");
        var checker = new SiteChecker(fetcher, new WebSearch(fetcher), (slug, _) =>
        {
            slugLetto = slug;
            return Task.FromResult("http://www.tykelab.it");
        });

        var v = await checker.VerifyOrFindSiteAsync("11090591006", null, "TYKELAB S.R.L.", "Roma", null, default);

        Assert.Equal("tykelab-srl", slugLetto);
        Assert.Equal("unverified", v.Status);
        Assert.Equal("https://tykelab.it/", v.CorrectedSite);
        Assert.Equal("linkedin_about", v.Source);
        Assert.Contains("11090591006", v.Note);
    }

    [Fact]
    public async Task Tykelab_UsaIlLinkedInGiaNotoQuandoNonEUnRisultatoWeb()
    {
        var aboutLetto = false;
        var fetcher = new FakeFetcher((url, _) =>
        {
            if (url.Contains("duckduckgo"))
                return "<a rel=\"nofollow\" class=\"result__a\" href=\"https://www.tykelab.it/\">Tykelab</a>";
            if (url.Contains("tykelab.it"))
                return "<html><head><title>Tykelab</title></head><body>Simple solutions for complex problems.</body></html>";
            return "<html>nessun risultato</html>";
        });
        var checker = new SiteChecker(fetcher, new WebSearch(fetcher), (slug, _) =>
        {
            aboutLetto = slug == "tykelab-srl";
            return Task.FromResult("http://www.tykelab.it");
        });

        var v = await checker.VerifyOrFindSiteAsync(
            "11090591006", null, "TYKELAB S.R.L.", "Roma", null, default,
            "https://it.linkedin.com/company/tykelab-srl");

        Assert.True(aboutLetto);
        Assert.Equal("unverified", v.Status);
        Assert.Equal("https://tykelab.it/", v.CorrectedSite);
        Assert.Equal("linkedin_about", v.Source);
    }

    [Fact]
    public async Task SenzaSito_LinkedInGiaNoto_ConPivaEsatta_ConfermaIlSito()
    {
        var slugLetto = "";
        var fetcher = new FakeFetcher((url, _) => url == "https://paprikasuite.it/"
            ? "<html><body>Paprika Software S.r.l. P.IVA 08874310967</body></html>"
            : PaginaMuta);
        var checker = new SiteChecker(fetcher, new WebSearch(fetcher), (slug, _) =>
        {
            slugLetto = slug;
            return Task.FromResult("https://www.paprikasuite.it/");
        });

        var v = await checker.VerifyOrFindSiteAsync(
            "08874310967", null, "PAPRIKA SOFTWARE S.R.L.", "Milano", null, default,
            "https://www.linkedin.com/company/paprika-software/");

        Assert.Equal("paprika-software", slugLetto);
        Assert.Equal("corrected", v.Status);
        Assert.Equal("https://paprikasuite.it/", v.CorrectedSite);
        Assert.Equal("linkedin_about", v.Source);
        Assert.Equal("https://paprikasuite.it/", v.FoundOn);
        Assert.Equal(["08874310967"], v.Found);
    }

    [Fact]
    public async Task SenzaSito_SenzaCandidatoNonÈPrerequisitoMancante()
    {
        var richieste = 0;
        var fetcher = new FakeFetcher((url, _) =>
        {
            if (url.Contains("duckduckgo") || url.Contains("bing.com"))
            {
                richieste++;
                return "<html><body>nessun risultato</body></html>";
            }
            return PaginaSenzaPiva;
        });
        var v = await new SiteChecker(fetcher, new WebSearch(fetcher))
            .VerifyOrFindSiteAsync("08874310967", null, "PAPRIKA SOFTWARE S.R.L.", "Milano", null, default);

        Assert.Equal("not_found", v.Status);
        Assert.True(richieste >= 2);
        Assert.Contains("ricerca web", v.Note, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SitoConRefuso_QuasiCorrispondenza()
    {
        var checker = new SiteChecker(new FakeFetcher(PaginaRefuso), new WebSearch(new FakeFetcher(PaginaRefuso)));
        var r = await checker.ComparePartitaIvaAsync("08874310967", "https://paprika-software.it/", "PAPRIKA SOFTWARE S.R.L.", default);

        Assert.Equal("near_match", r.Status);
        Assert.Equal("0887310967", r.NearVat);
        Assert.Equal(["0887310967"], r.Found);
        Assert.Equal("present", r.NameStatus);
        Assert.Null(r.CorrectedSite);
    }

    [Fact]
    public async Task SitoConRefuso_CorreggeIlSitoIndicato()
    {
        var v = await ConRicerca().VerifyOrFindSiteAsync("08874310967", "https://paprika-software.com", "PAPRIKA SOFTWARE S.R.L.", "Milano", null, default);

        Assert.Equal("near_match", v.Status);
        Assert.Equal("https://paprika-software.it/", v.CorrectedSite);
        Assert.Equal("0887310967", v.NearVat);
        // Il dominio è derivabile dal nome: lo trova prima lo stadio degli indovini, che non consuma query.
        Assert.Equal("domain_guess", v.Source);
        Assert.Equal("https://paprika-software.it/", v.Site);
        Assert.Contains("refuso", v.Note, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SitoConRefuso_IlSitoIndicatoNonVieneSostituito()
    {
        var v = await ConRicerca().VerifyOrFindSiteAsync("08874310967", "https://paprika-software.it/", "PAPRIKA SOFTWARE S.R.L.", "Milano", null, default);

        Assert.Equal("near_match", v.Status);
        Assert.Null(v.CorrectedSite);
        Assert.Equal("0887310967", v.NearVat);
    }

    [Fact]
    public async Task PivaEsattaSuUnAltroDominio_VinceSulRefuso()
    {
        const string paginaCorretta = """
            <html><head><title>Paprika Software</title></head>
            <body><footer>Paprika Software S.r.l. P.IVA 08874310967</footer></body></html>
            """;
        var fetcher = new FakeFetcher(url =>
            url.Contains("duckduckgo") ? RisultatiRicerca
            : url.Contains("paprika-software.it") ? paginaCorretta
            : PaginaSenzaPiva);
        var checker = new SiteChecker(fetcher, new WebSearch(fetcher));

        var v = await checker.VerifyOrFindSiteAsync("08874310967", "https://paprika-software.com", "PAPRIKA SOFTWARE S.R.L.", "Milano", null, default);

        Assert.Equal("corrected", v.Status);
        Assert.Equal("https://paprika-software.it/", v.CorrectedSite);
        Assert.Null(v.NearVat);
    }
}
