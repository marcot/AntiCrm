using System.Text.Json;
using AntiCrm.Enrichment.Http;
using AntiCrm.Enrichment.LinkedIn;

namespace AntiCrm.Enrichment.Tests;

/// <summary>
/// «Trova pagina LinkedIn» su più esempi reali di azienda: il sito che linka la pagina, la pagina trovata per
/// nome ma senza conferma di dominio, le omonime estere (che non devono diventare proposte) e il caso senza
/// pagina. Le risposte della API LinkedIn e una pagina aziendale reale sono registrate in `fixtures/`: i test
/// girano senza rete.
/// </summary>
public class EsempiAziendeLinkedInTests
{
    private static string Fixture(string n) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", n));

    /// <summary>Risultati della ricerca interna di LinkedIn: un'ancora per azienda trovata.</summary>
    private static string Serp(params (string Slug, string Nome)[] aziende) =>
        string.Concat(aziende.Select(a => $"""<a class="x" href="https://www.linkedin.com/company/{a.Slug}/">{a.Nome}</a>"""));

    /// <summary>Sessione LinkedIn finta: risultati di ricerca e API dell'organizzazione, pagine aziendali senza dati.</summary>
    private static LinkedInSession Sessione(string serp, params (string Slug, string Fixture)[] organizzazioni)
    {
        var org = organizzazioni.ToDictionary(x => x.Slug, x => x.Fixture);
        var f = new FakeLinkedIn(url =>
        {
            if (url.Contains("/search/results/companies/")) return new HttpRisposta(200, url, serp);
            if (url.Contains("/voyager/api/organization/companies"))
                foreach (var (slug, file) in org)
                    if (url.Contains(slug)) return new HttpRisposta(200, url, Fixture(file));
            return new HttpRisposta(404, url, "");
        });
        return new LinkedInSession(f, TimeSpan.Zero, TimeSpan.Zero);
    }

    // I quattro esempi reali, con i dati dell'API LinkedIn registrati nei fixture.
    private const string Insoft = "linkedin-org-insoft.json";
    private const string ThinkUs = "linkedin-org-thinkacademyus.json";
    private const string ThinkCl = "linkedin-org-think-academy.json";
    private const string Paprika = "linkedin-org-paprika-italia.json";

    [Fact]
    public void ParseOrganizzazione_DatiRealiDelleQuattroAziende()
    {
        var insoft = CompanyResolver.ParseOrganizzazione(JsonDocument.Parse(Fixture(Insoft)).RootElement)!;
        Assert.Equal("INSOFT OSRA S.R.L.", insoft.Nome);
        Assert.Equal("insoft-osra-s.r.l.", insoft.UniversalName);
        Assert.Equal("IT", insoft.Paese);
        Assert.Equal("VENARIA REALE", insoft.Citta);
        Assert.Equal(13, insoft.Dipendenti);
        Assert.Contains("Electronics", insoft.Settore);

        var thinkUs = CompanyResolver.ParseOrganizzazione(JsonDocument.Parse(Fixture(ThinkUs)).RootElement)!;
        Assert.Equal("Think Academy U.S", thinkUs.Nome);
        Assert.Equal("US", thinkUs.Paese);
        Assert.Equal("San Jose", thinkUs.Citta);
        Assert.True(thinkUs.Dipendenti > 100);

        var thinkCl = CompanyResolver.ParseOrganizzazione(JsonDocument.Parse(Fixture(ThinkCl)).RootElement)!;
        Assert.Equal("think-academy", thinkCl.UniversalName);
        Assert.Equal("CL", thinkCl.Paese);

        var paprika = CompanyResolver.ParseOrganizzazione(JsonDocument.Parse(Fixture(Paprika)).RootElement)!;
        Assert.Equal("Paprika Software Italia", paprika.Nome);
        Assert.Equal("", paprika.Paese); // la pagina non dichiara la sede
        Assert.Contains("Software", paprika.Settore);
    }

    [Fact]
    public void PaeseAtteso_LeAnagraficheItaliane()
    {
        Assert.Equal("IT", CompanyResolver.PaeseAtteso("08874310967", null, null));
        Assert.Equal("IT", CompanyResolver.PaeseAtteso(null, "Milano", null));
        Assert.Equal("IT", CompanyResolver.PaeseAtteso(null, null, "MI"));
        Assert.Null(CompanyResolver.PaeseAtteso(null, null, null));
    }

    [Fact]
    public async Task IlSitoDellAziendaLinkaLaPagina_Confermata()
    {
        // THRON: la homepage pubblica il link linkedin.com/company/thron.
        var company = Fixture("company.html");
        const string voyager = """{"data":{},"included":[{"entityUrn":"urn:li:fsd_company:640409","name":"THRON"}]}""";
        var f = new FakeLinkedIn(u =>
            u.Contains("voyagerOrganizationDashCompanies") ? new HttpRisposta(200, u, voyager)
            : u.Contains("/company/thron/") ? new HttpRisposta(200, u, company)
            : new HttpRisposta(404, u, ""));
        var res = await new CompanyResolver(new LinkedInSession(f, TimeSpan.Zero, TimeSpan.Zero))
            .ResolveAsync("https://www.thron.com", "THRON S.p.A.", ["thron"], null, null, "IT");

        Assert.Equal("confident", res.Status);
        Assert.Equal("https://www.linkedin.com/company/thron/", res.Best!.LinkedInUrl);
        Assert.Contains("linked_from_website", res.Best.Reasons);
    }

    [Fact]
    public async Task InsoftOsra_NomeEsattoMaSenzaDominio_SoloProposta()
    {
        // La pagina si chiama esattamente come l'azienda (sede italiana) ma non dichiara il sito:
        // resta una proposta da rivedere, mai un'applicazione automatica.
        var res = await new CompanyResolver(Sessione(Serp(("insoft-osra-s.r.l.", "INSOFT OSRA S.R.L.")), ("insoft-osra-s.r.l.", Insoft)))
            .ResolveAsync("https://www.insoftosra.it", "INSOFT OSRA S.R.L.", [], null, 0.79, "IT");

        Assert.Equal("uncertain", res.Status);
        Assert.Equal("INSOFT OSRA S.R.L.", res.Best!.Name);
        Assert.Equal("IT", res.Best.Paese);
        Assert.Contains("no_domain_evidence", res.Best.Reasons);
        Assert.DoesNotContain(res.Best.Reasons, r => r.StartsWith("paese_diverso"));
        Assert.True(res.Best.Confidence <= 0.79, $"confidenza {res.Best.Confidence} oltre il tetto");
    }

    [Fact]
    public async Task ThinkAcademy_LeOmonimeEstereNonDiventanoProposte()
    {
        // Caso reale: per THINK ACADEMY S.R.L. SEMPLIFICATA (Italia) non esiste una pagina italiana: le uniche
        // omonime sono negli Stati Uniti e in Cile. La sede le scarta: nessuna proposta.
        var serp = Serp(("thinkacademyus", "Think Academy U.S"), ("think-academy", "Think Academy"));
        var res = await new CompanyResolver(Sessione(serp, ("thinkacademyus", ThinkUs), ("think-academy", ThinkCl)))
            .ResolveAsync("THINK ACADEMY S.R.L. SEMPLIFICATA", "THINK ACADEMY S.R.L. SEMPLIFICATA", [], null, 0.79, "IT");

        Assert.Equal("not_found", res.Status);
        Assert.Null(res.Best);
        Assert.All(res.Alternates!, a => Assert.Contains(a.Reasons, r => r is "paese_diverso=US" or "paese_diverso=CL"));
        Assert.All(res.Alternates!, a => Assert.True(a.Confidence < 0.50, $"alternativa {a.Name} a {a.Confidence}"));
    }

    [Fact]
    public async Task SenzaControlloSulPaese_L_OmonimaEsteraVerrebbeProposta()
    {
        // Controprova: senza sapere il Paese atteso l'omonima cilena (stesso nome, nessun'altra differenza) verrebbe
        // proposta; è il controllo sulla sede a scartarla.
        var serp = Serp(("think-academy", "Think Academy"));
        var res = await new CompanyResolver(Sessione(serp, ("think-academy", ThinkCl)))
            .ResolveAsync("THINK ACADEMY S.R.L. SEMPLIFICATA", "THINK ACADEMY S.R.L. SEMPLIFICATA", [], null, 0.79);

        Assert.Equal("uncertain", res.Status);
        Assert.Equal("Think Academy", res.Best!.Name);
        Assert.DoesNotContain(res.Best.Reasons, r => r.StartsWith("paese_diverso"));
    }

    [Fact]
    public async Task PaprikaSoftwareItalia_PaginaSenzaSede_SoloProposta()
    {
        var res = await new CompanyResolver(Sessione(Serp(("paprika-software-italia", "Paprika Software Italia")), ("paprika-software-italia", Paprika)))
            .ResolveAsync("https://paprika-software.com", "PAPRIKA SOFTWARE S.R.L.", [], null, 0.79, "IT");

        Assert.Equal("uncertain", res.Status);
        Assert.Equal("Paprika Software Italia", res.Best!.Name);
        Assert.Equal("", res.Best.Paese);
        Assert.True(res.Best.Confidence <= 0.79);
    }

    [Fact]
    public async Task AziendaSenzaPagina_Saltata()
    {
        var res = await new CompanyResolver(Sessione(Serp()))
            .ResolveAsync("AZIENDA SENZA PAGINA S.R.L.", "AZIENDA SENZA PAGINA S.R.L.", [], null, 0.79, "IT");

        Assert.Equal("not_found", res.Status);
        Assert.Null(res.Best);
    }
}
