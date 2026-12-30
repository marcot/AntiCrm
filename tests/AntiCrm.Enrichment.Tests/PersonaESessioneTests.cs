using AntiCrm.Enrichment.Company;
using AntiCrm.Enrichment.Http;
using AntiCrm.Enrichment.LinkedIn;

namespace AntiCrm.Enrichment.Tests;

public sealed class FakeLinkedIn(Func<string, HttpRisposta> risposta) : ILinkedInHttp
{
    public List<string> Richieste { get; } = [];
    public Task<HttpRisposta> GetAsync(string url, string accept, CancellationToken ct)
    {
        Richieste.Add(url);
        return Task.FromResult(risposta(url));
    }
}

public class PersonaESessioneTests
{
    private static string Fixture(string n) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", n));
    private static LinkedInSession Sessione(FakeLinkedIn f) => new(f, TimeSpan.Zero, TimeSpan.Zero);

    [Fact]
    public void Profilo_DaFixtureReale()
    {
        var p = PersonFinder.ParseProfile(Fixture("profile.html"), "https://it.linkedin.com/in/enriconerini?trk=x");
        Assert.Equal("Enrico Nerini", p.Nome);
        Assert.Equal("Acme Ventures - Company Builder", p.Headline);
        Assert.Equal("Milano, Lombardia, Italia", p.Localita);
        Assert.Equal("enriconerini", p.ProfileId);
        Assert.Equal("https://www.linkedin.com/in/enriconerini/", p.Url);
        var attuale = p.Attuale!;
        Assert.Equal("Acme Ventures - Company Builder", attuale.Azienda);
        Assert.Equal("https://it.linkedin.com/company/acme-ventures-company-builder", attuale.AziendaLinkedInUrl);
        // Le esperienze oscurate (asterischi) della vista pubblica vengono ignorate
        Assert.DoesNotContain(p.Esperienze, e => e.Azienda.Contains('*'));
    }

    [Fact]
    public void VerificaImpiego()
    {
        var p = PersonFinder.ParseProfile(Fixture("profile.html"), "https://www.linkedin.com/in/enriconerini/");
        Assert.Equal("Confermato", PersonFinder.CheckEmployment(p, "Altro nome", "https://www.linkedin.com/company/acme-ventures-company-builder/").Stato);
        Assert.Equal("Cambiato", PersonFinder.CheckEmployment(p, "Acme", "https://www.linkedin.com/company/altra-azienda/").Stato);
        Assert.Equal("Confermato", PersonFinder.CheckEmployment(p with { Esperienze = [p.Esperienze[0] with { AziendaLinkedInUrl = null }] },
            "Acme Ventures Company Builder S.r.l.", null).Stato);
        var cambiato = PersonFinder.CheckEmployment(p with { Esperienze = [p.Esperienze[0] with { AziendaLinkedInUrl = null }] }, "INSOFT OSRA S.R.L.", null);
        Assert.Equal("Cambiato", cambiato.Stato);
        Assert.Equal("Acme Ventures - Company Builder", cambiato.AziendaDichiarata);
        Assert.Equal("Incerto", PersonFinder.CheckEmployment(p with { Esperienze = [] }, "INSOFT", null).Stato);
    }

    [Fact]
    public void ValutazioneCandidati()
    {
        var p = new PersonEntry { Name = "Ugo Gallini", Role = "Responsabile Commerciale presso Insoft Osra", LinkedInUrl = "u" };
        Assert.Equal(100, PersonFinder.Valuta(p, "Ugo Gallini", "INSOFT OSRA S.R.L.", true).Punteggio);
        Assert.Equal(88, PersonFinder.Valuta(p, "Ugo Gallini", "INSOFT OSRA S.R.L.", false).Punteggio);
        Assert.True(PersonFinder.Valuta(p, "Mario Rossi", "Altra Srl", false).Punteggio < 40);
    }

    [Fact]
    public async Task Sessione_999_Bloccata()
    {
        var f = new FakeLinkedIn(u => new HttpRisposta(999, u, ""));
        await Assert.ThrowsAsync<LinkedInBlockedException>(() => Sessione(f).GetHtmlAsync("/company/x/"));
    }

    [Fact]
    public async Task Sessione_401_Auth_E_404()
    {
        await Assert.ThrowsAsync<LinkedInAuthException>(() => Sessione(new FakeLinkedIn(u => new HttpRisposta(401, u, ""))).GetHtmlAsync("/x"));
        var s = Sessione(new FakeLinkedIn(u => new HttpRisposta(404, u, "")));
        Assert.Equal("", await s.GetHtmlAsync("/x", allow404: true));
        await Assert.ThrowsAsync<LinkedInNotFoundException>(() => s.GetHtmlAsync("/y"));
    }

    [Fact]
    public async Task Sessione_LoginWall_TolleratoPoiCookieScaduto()
    {
        // Ogni pagina rimanda al login, compresa la pagina di prova: al terzo muro di fila il cookie è considerato scaduto.
        var f = new FakeLinkedIn(u => new HttpRisposta(200, "https://www.linkedin.com/authwall?x", "wall"));
        var s = Sessione(f);
        await Assert.ThrowsAsync<LinkedInException>(() => s.GetHtmlAsync("/a"));
        await Assert.ThrowsAsync<LinkedInException>(() => s.GetHtmlAsync("/b"));
        await Assert.ThrowsAsync<LinkedInAuthException>(() => s.GetHtmlAsync("/c"));

        // Pagine "gated" ma cookie vivo: nessun AuthError
        var g = new FakeLinkedIn(u => u.Contains("microsoft") ? new HttpRisposta(200, u, "ok") : new HttpRisposta(200, "https://www.linkedin.com/login", "w"));
        var s2 = Sessione(g);
        for (var i = 0; i < 5; i++)
        {
            var ex = await Assert.ThrowsAsync<LinkedInException>(() => s2.GetHtmlAsync($"/p{i}"));
            Assert.IsNotType<LinkedInAuthException>(ex);
        }
    }

    [Fact]
    public async Task Sessione_RedirectNonRisolti_DiFilaSonoCookieScaduto()
    {
        // Con li_at morto ogni richiesta rimbalza in un 302 finale: i primi sono errori generici, al terzo di fila la sessione è morta.
        var f = new FakeLinkedIn(u => new HttpRisposta(302, u, ""));
        var s = Sessione(f);
        for (var i = 0; i < LinkedInSession.RedirectNonRisoltiTolleranza - 1; i++)
        {
            var ex = await Assert.ThrowsAsync<LinkedInException>(() => s.GetHtmlAsync($"/p{i}"));
            Assert.IsNotType<LinkedInAuthException>(ex);
        }
        var auth = await Assert.ThrowsAsync<LinkedInAuthException>(() => s.GetHtmlAsync("/ultima"));
        Assert.Contains("li_at", auth.Message);

        // Una risposta valida in mezzo azzera la serie: un redirect isolato non ferma il job.
        var ok = false;
        var g = new FakeLinkedIn(u => ok ? new HttpRisposta(200, u, "<html>ok</html>") : new HttpRisposta(302, u, ""));
        var s2 = Sessione(g);
        for (var i = 0; i < 2; i++) await Assert.ThrowsAsync<LinkedInException>(() => s2.GetHtmlAsync($"/a{i}"));
        ok = true;
        await s2.GetHtmlAsync("/buona");
        ok = false;
        for (var i = 0; i < 2; i++)
        {
            var ex = await Assert.ThrowsAsync<LinkedInException>(() => s2.GetHtmlAsync($"/b{i}"));
            Assert.IsNotType<LinkedInAuthException>(ex);
        }
    }

    [Fact]
    public async Task Sessione_Cache()
    {
        var f = new FakeLinkedIn(u => new HttpRisposta(200, u, "<html>pagina</html>"));
        var s = Sessione(f);
        await s.GetHtmlAsync("/company/thron/");
        await s.GetHtmlAsync("/company/thron/");
        Assert.Single(f.Richieste);
        Assert.Equal(1, s.CacheHits);
    }

    [Fact]
    public async Task RisoluzioneDalLinkSulSito()
    {
        var company = Fixture("company.html");
        const string voyager = """{"data":{},"included":[{"entityUrn":"urn:li:fsd_company:640409","name":"THRON"}]}""";
        var f = new FakeLinkedIn(u =>
            u.Contains("voyagerOrganizationDashCompanies") ? new HttpRisposta(200, u, voyager)
            : u.Contains("/company/thron/") ? new HttpRisposta(200, u, company)
            : new HttpRisposta(404, u, ""));
        var r = new CompanyResolver(Sessione(f));
        var res = await r.ResolveAsync("https://www.thron.com", "THRON S.p.A.", ["thron"]);
        Assert.Equal("confident", res.Status);
        Assert.Equal("https://www.linkedin.com/company/thron/", res.Best!.LinkedInUrl);
        Assert.Equal("THRON", res.Best.Name);
        Assert.Equal("640409", res.Best.CompanyId);
        Assert.Equal(0.97, res.Best.Confidence);
        Assert.Contains("linked_from_website", res.Best.Reasons);
    }

    [Fact]
    public async Task ErroreTransitorioDellaRicerca_NonLaSpegneSubito()
    {
        var f = new FakeLinkedIn(u => new HttpRisposta(500, u, ""));
        var sessione = Sessione(f);
        var r = new CompanyResolver(sessione);
        await r.SearchCompaniesAsync("alfa");
        Assert.False(sessione.SearchDisabled);
        await r.SearchCompaniesAsync("beta");
        Assert.False(sessione.SearchDisabled);
        await r.SearchCompaniesAsync("gamma");
        Assert.True(sessione.SearchDisabled);
    }

    [Fact]
    public async Task RicercheInterne_PerAzienda_NonSuperanoIlCostoDichiarato()
    {
        // Ricerca che risponde ma senza risultati: il resolver prova più termini, mai più di MaxSearchTerms.
        var f = new FakeLinkedIn(u => u.Contains("/search/results/") ? new HttpRisposta(200, u, "<html></html>") : new HttpRisposta(404, u, ""));
        await new CompanyResolver(Sessione(f)).ResolveAsync("Alfa Beta Gamma Servizi S.r.l.", "Alfa Beta Gamma Servizi S.r.l.", []);
        Assert.InRange(f.Richieste.Count(u => u.Contains("/search/results/")), 0, CompanyResolver.MaxSearchTerms);
    }

    [Fact]
    public async Task SenzaRisultati_SearchUnavailable()
    {
        var f = new FakeLinkedIn(u => new HttpRisposta(404, u, ""));
        var res = await new CompanyResolver(Sessione(f)).ResolveAsync("https://www.thron.com", "THRON", []);
        Assert.Equal("search_unavailable", res.Status);
        Assert.Null(res.Best);
    }

    [Fact]
    public async Task RisoluzioneDallaRicercaWeb()
    {
        // Caso reale: azienda senza sito e slug LinkedIn diverso da quello ricavato dal nome,
        // trovata dalla ricerca web invece che dalla ricerca interna di LinkedIn.
        const string pagina = """
            <html><head><title>THINK ACADEMY S.R.L. | LinkedIn</title></head>
            <body><code>{"included":[{"entityUrn":"urn:li:fsd_company:7654321","name":"THINK ACADEMY S.R.L."}]}</code></body></html>
            """;
        var f = new FakeLinkedIn(u => u.Contains("/company/think-academy-srl/") ? new HttpRisposta(200, u, pagina) : new HttpRisposta(404, u, ""));
        var res = await new CompanyResolver(Sessione(f)).ResolveAsync("THINK ACADEMY S.R.L.", "THINK ACADEMY S.R.L.", [],
            _ => Task.FromResult<IReadOnlyList<string>>(["think-academy-srl"]));

        // Solo il nome, senza sito né sede da confrontare: mai «confident», al massimo una proposta da rivedere.
        Assert.Equal("uncertain", res.Status);
        Assert.Contains("solo_nome_distintivo", res.Best!.Reasons);
        Assert.Equal("https://www.linkedin.com/company/think-academy-srl/", res.Best!.LinkedInUrl);
        Assert.Equal("THINK ACADEMY S.R.L.", res.Best.Name);
        Assert.Equal("7654321", res.Best.CompanyId);
        Assert.Contains("web_search_hit", res.Best.Reasons);
    }

    [Fact]
    public async Task RicercaWebNonInterrogataSeIlSitoRisolve()
    {
        var company = Fixture("company.html");
        const string voyager = """{"data":{},"included":[{"entityUrn":"urn:li:fsd_company:640409","name":"THRON"}]}""";
        var f = new FakeLinkedIn(u =>
            u.Contains("voyagerOrganizationDashCompanies") ? new HttpRisposta(200, u, voyager)
            : u.Contains("/company/thron/") ? new HttpRisposta(200, u, company)
            : new HttpRisposta(404, u, ""));
        var interrogata = false;
        var res = await new CompanyResolver(Sessione(f)).ResolveAsync("https://www.thron.com", "THRON S.p.A.", ["thron"],
            _ => { interrogata = true; return Task.FromResult<IReadOnlyList<string>>([]); });

        Assert.Equal("confident", res.Status);
        Assert.Equal("https://www.linkedin.com/company/thron/", res.Best!.LinkedInUrl);
        Assert.False(interrogata);
    }

    [Fact]
    public async Task AboutWebsite_ConfermaIlDominio()
    {
        // La pagina aziendale non dichiara il sito: si legge dal tab «Informazioni» (about),
        // che è la conferma che la pagina è quella dell'azienda.
        const string paginaSenzaSito = """
            <html><head><title>THRON | LinkedIn</title></head>
            <body><code>{"included":[{"entityUrn":"urn:li:fsd_company:640409","name":"THRON"}]}</code></body></html>
            """;
        const string about = """
            <html><body><section data-test-id="about-us__website"><dl><dd><a href="https://www.thron.com" target="_blank">thron.com</a></dd></dl></section></body></html>
            """;
        var f = new FakeLinkedIn(u =>
            u.Contains("/about/") ? new HttpRisposta(200, u, about)
            : u.Contains("/company/thron/") ? new HttpRisposta(200, u, paginaSenzaSito)
            : new HttpRisposta(404, u, ""));
        var res = await new CompanyResolver(Sessione(f)).ResolveAsync("https://www.thron.com", "THRON", [],
            _ => Task.FromResult<IReadOnlyList<string>>(["thron"]));

        Assert.Equal("confident", res.Status);
        Assert.Equal("thron.com", res.Best!.Website);
        Assert.Contains("domain_exact", res.Best.Reasons);
        Assert.Contains(f.Richieste, u => u.Contains("/company/thron/about/"));
    }

    [Fact]
    public void AboutWebsite_LayoutLinkedInCorrente()
    {
        const string about = """
            <html><body><div><div><p>Website</p></div><div>
            <a href="https://www.linkedin.com/safety/go/?url=http%3A%2F%2Fwww%2Etykelab%2Eit&amp;urlhash=i9Iz">
            <p>http://www.tykelab.it</p></a></div></div></body></html>
            """;

        var campi = CompanyResolver.ParseAboutFields(about);

        Assert.Equal("http://www.tykelab.it", campi["website"]);
    }

    [Fact]
    public void AboutWebsite_DalJsonIncorporato_QuandoMancaLEtichetta()
    {
        const string about = """
            <html><body><code id="bpr-guid-1">{&quot;data&quot;:{},&quot;included&quot;:[
            {&quot;entityUrn&quot;:&quot;urn:li:fsd_company:1&quot;,&quot;universalName&quot;:&quot;altra&quot;,&quot;websiteUrl&quot;:&quot;http://www.altra.it&quot;},
            {&quot;entityUrn&quot;:&quot;urn:li:fsd_company:2187937&quot;,&quot;universalName&quot;:&quot;wisa&quot;,&quot;websiteUrl&quot;:&quot;http://www.wisa.be&quot;}]}</code></body></html>
            """;

        Assert.Equal("http://www.wisa.be", CompanyResolver.WebsiteDaJson(about, "wisa"));
        Assert.Equal("", CompanyResolver.WebsiteDaJson(about, "assente"));
    }

    [Fact]
    public void AboutWebsite_DalJson_SoloCallToAction()
    {
        // Forma reale (pagine «concrete», «mercurial-world»): nessun websiteUrl, il sito è nel pulsante «Visit website».
        const string about = """
            <html><body><code id="bpr-guid-2">{&quot;data&quot;:{},&quot;included&quot;:[
            {&quot;entityUrn&quot;:&quot;urn:li:fsd_company:5369450&quot;,&quot;universalName&quot;:&quot;topsolid-italia&quot;,
             &quot;callToAction&quot;:{&quot;displayText&quot;:&quot;Visit website&quot;,&quot;visible&quot;:false,&quot;type&quot;:&quot;VIEW_WEBSITE&quot;,&quot;url&quot;:&quot;http://www.topsolid.it&quot;}}]}</code></body></html>
            """;

        Assert.Equal("http://www.topsolid.it", CompanyResolver.WebsiteDaJson(about, "topsolid-italia"));
    }

    [Fact]
    public async Task SitoNonConfermato_LimitaLaConfidenza()
    {
        var company = Fixture("company.html");
        const string voyager = """{"data":{},"included":[{"entityUrn":"urn:li:fsd_company:640409","name":"THRON"}]}""";
        var f = new FakeLinkedIn(u =>
            u.Contains("voyagerOrganizationDashCompanies") ? new HttpRisposta(200, u, voyager)
            : u.Contains("/company/thron/") ? new HttpRisposta(200, u, company)
            : new HttpRisposta(404, u, ""));
        var r = new CompanyResolver(Sessione(f));

        // Senza tetto il link dal sito è una conferma piena; col tetto (sito non confermato) resta una proposta.
        var piena = await r.ResolveAsync("https://www.thron.com", "THRON S.p.A.", ["thron"]);
        Assert.Equal("confident", piena.Status);
        Assert.True(piena.Best!.Confidence >= CompanyResolver.Confident);

        var limitata = await r.ResolveAsync("https://www.thron.com", "THRON S.p.A.", ["thron"], null, CompanyResolver.TettoSitoNonConfermato);
        Assert.Equal("uncertain", limitata.Status);
        Assert.Equal(CompanyResolver.TettoSitoNonConfermato, limitata.Best!.Confidence);
        Assert.Contains("linked_from_website", limitata.Best.Reasons);
    }

    [Fact]
    public void SlugDaiRisultatiDiRicerca()
    {
        var slugs = SiteChecker.LinkedInSlugsInResults([
            "https://it.linkedin.com/company/think-academy-srl/",
            "https://www.linkedin.com/company/THINK-ACADEMY-SRL?trk=abcd",
            "https://www.linkedin.com/jobs/view/123",
            "https://www.linkedin.com/in/qualcuno",
            "https://www.thinkacademy.it/azienda",
            "",
        ]);
        Assert.Equal(["think-academy-srl"], slugs);
    }
}
