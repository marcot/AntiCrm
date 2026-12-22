using System.Text.Json;
using AntiCrm.Enrichment.Company;
using AntiCrm.Enrichment.Http;
using AntiCrm.Enrichment.LinkedIn;
using AntiCrm.Enrichment.Text;

namespace AntiCrm.Enrichment.Tests;

/// <summary>Parità con enrich.py su fixture reali e casi sintetici (tools/parity/dump_golden_linkedin.py).</summary>
public class LinkedInParitaTests
{
    private static readonly JsonElement G = Golden.Load("linkedin.json");
    private static string Fixture(string n) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", n));

    // Stesso HTML sintetico usato dal generatore dei golden
    private const string SiteHtml = """
        <html><head><title>ACME Informatica S.r.l. | Home</title><meta content="ACME Informatica" property="og:site_name">
        <script>var x = "P.IVA 99999999999";</script><style>.a{}</style></head><body><div>Benvenuti</div>
        <footer>ACME INFORMATICA SRL &ndash; P.IVA IT 072.071.200.10 - C.F. 07207120010<br>
        Cod. Fisc. e Partita IVA: 01234567890</footer><a href="/contatti/">Contatti</a><a href="https://www.acme.it/privacy-policy">Privacy</a>
        <a href="https://altro.it/contact">x</a><a href="mailto:a@b.it">m</a><a href="/chi-siamo">Chi siamo</a><a href="/azienda">Azienda</a>
        <a href="https://www.linkedin.com/company/acme-informatica/">LinkedIn</a><a href="https://linkedin.com/company/setup">s</a>
        <a href="https://it.linkedin.com/company/ACME-Group?x=1">g</a></body></html>
        """;

    [Fact]
    public void NormalizeCompanyName()
    {
        foreach (var p in G.GetProperty("normalize_company_name").EnumerateObject())
            Assert.True(p.Value.GetString() == TextUtil.NormalizeCompanyName(p.Name), $"{p.Name}: {p.Value} ≠ {TextUtil.NormalizeCompanyName(p.Name)}");
    }

    [Fact]
    public void NameSimilarity_DifflibIdentico()
    {
        foreach (var c in G.GetProperty("name_similarity").EnumerateArray())
            Assert.Equal(c[2].GetDouble(), TextUtil.NameSimilarity(c[0].GetString(), c[1].GetString()), 12);
    }

    [Fact]
    public void Domini()
    {
        foreach (var p in G.GetProperty("registrable_domain").EnumerateObject())
            Assert.True(p.Value.GetString() == Text.Domini.Registrabile(p.Name), $"{p.Name}: {p.Value} ≠ {Text.Domini.Registrabile(p.Name)}");
        foreach (var p in G.GetProperty("domain_label").EnumerateObject())
            Assert.Equal(p.Value.GetString(), Text.Domini.Label(p.Name));
        foreach (var p in G.GetProperty("classify_input").EnumerateObject())
            Assert.True(p.Value.GetString() == CompanyResolver.ClassifyInput(p.Name), p.Name);
    }

    [Fact]
    public void SlugTerminiEUrl()
    {
        foreach (var p in G.GetProperty("slug_candidates").EnumerateObject())
            Assert.Equal(p.Value.Strs(), CompanyResolver.SlugCandidates(p.Name, 3));
        foreach (var c in G.GetProperty("search_terms").EnumerateArray())
            Assert.Equal(c[3].Strs(), CompanyResolver.SearchTerms(c[0].GetString()!, c[1].GetString()!, c[2].GetString()!));
        foreach (var p in G.GetProperty("canonical_company_url").EnumerateObject())
            Assert.Equal(p.Value.GetString(), CompanyResolver.CanonicalCompanyUrl(p.Name));
        foreach (var p in G.GetProperty("extract_universal_name").EnumerateObject())
            Assert.Equal(p.Value.GetString(), CompanyResolver.ExtractUniversalName(p.Name));
    }

    [Fact]
    public void PunteggioCandidati()
    {
        foreach (var c in G.GetProperty("score").EnumerateArray())
        {
            var cand = new Candidate { UniversalName = "x", Name = c.GetProperty("name").GetString()!, Website = c.GetProperty("website").GetString()!, Rank = c.GetProperty("rank").GetInt32() };
            CompanyResolver.ScoreCandidate(cand, c.GetProperty("query").GetString()!, c.GetProperty("mode").GetString()!, c.GetProperty("hint").GetString()!);
            Assert.Equal(c.GetProperty("confidence").GetDouble(), cand.Confidence, 10);
            Assert.Equal(c.GetProperty("reasons").Strs(), cand.Reasons);
        }
    }

    [Fact]
    public void PaginaAziendale_FixtureReale()
    {
        var html = Fixture("company.html");
        Assert.Equal(G.GetProperty("company_shell").ValueKind == JsonValueKind.Null, CompanyResolver.ParseCompanyShell(html, "thron") is null);
        var atteso = G.GetProperty("company_page");
        var c = CompanyResolver.ParseCompanyPage(html, "thron")!;
        Assert.Equal(atteso.GetProperty("name").GetString(), c.Name);
        Assert.Equal(atteso.GetProperty("company_id").GetString(), c.CompanyId);
        Assert.Equal(atteso.GetProperty("website").GetString(), c.Website);
        foreach (var p in atteso.GetProperty("about").EnumerateObject())
            Assert.Equal(p.Value.GetString(), c.About[p.Name]);
        Assert.Equal(atteso.GetProperty("about").EnumerateObject().Count(), c.About.Count);
    }

    [Fact]
    public void RicercaAziende()
    {
        const string html = "<a href=\"https://www.linkedin.com/company/thron/\" class=\"x\">THRON</a>"
            + "<a href=\"https://it.linkedin.com/company/thron-inc\">Thron &amp; Co</a>"
            + "<a href=\"https://www.linkedin.com/company/thron/\">THRON again</a>"
            + "<a href=\"https://www.linkedin.com/company/abc/\">{bad}</a>";
        var reale = CompanyResolver.ParseSearchHtml(html);
        var atteso = G.GetProperty("search_html").EnumerateArray().ToList();
        Assert.Equal(atteso.Count, reale.Count);
        for (var i = 0; i < reale.Count; i++)
        {
            Assert.Equal(atteso[i].GetProperty("universal_name").GetString(), reale[i].UniversalName);
            Assert.Equal(atteso[i].GetProperty("name").GetString(), reale[i].Name);
            Assert.Equal(atteso[i].GetProperty("rank").GetInt32(), reale[i].Rank);
        }
    }

    private static void StessePersone(JsonElement atteso, List<PersonEntry> reale)
    {
        var a = atteso.EnumerateArray().ToList();
        Assert.Equal(a.Count, reale.Count);
        for (var i = 0; i < a.Count; i++)
        {
            Assert.Equal(a[i].GetProperty("name").GetString(), reale[i].Name);
            Assert.Equal(a[i].GetProperty("role").GetString(), reale[i].Role);
            Assert.Equal(a[i].GetProperty("linkedin_url").GetString(), reale[i].LinkedInUrl);
        }
    }

    [Fact]
    public void RicercaPersone_FixtureReale()
    {
        using var doc = JsonDocument.Parse(Fixture("people_search.json"));
        StessePersone(G.GetProperty("people_search"), People.ParsePeopleSearch(doc.RootElement));
    }

    // LinkedIn serve oggi la ricerca persone senza l'involucro `data` e con l'entità inline in `itemUnion.entityResult`
    // (prima era un riferimento `*entityResult` risolto in `included`): verificato dal vivo il 3 ottobre 2026.
    [Fact]
    public void RicercaPersone_FormatoNuovo()
    {
        const string html = """
            {
              "metadata": { "primaryResultType": "PEOPLE", "totalResultCount": 2 },
              "elements": [
                { "position": 1, "items": [
                  { "position": 1, "itemUnion": { "entityResult": {
                    "title": { "text": "Massimiliano Rigoni" },
                    "primarySubtitle": { "text": "Founder and Executive Director at Trelos Srl" },
                    "secondarySubtitle": { "text": "Milan" },
                    "navigationUrl": "https://www.linkedin.com/in/massimiliano-rigoni-215843?miniProfileUrn=urn%3Ali%3Afs_miniProfile%3AACoAA8d8bff90372960cfb67023be5524c226"
                  } } },
                  { "position": 2, "itemUnion": { "feedbackCard": { "entityUrn": "urn:li:fsd_feedbackCard:SRP_FEEDBACK_PEOPLE" } } }
                ] },
                { "position": 2, "items": [
                  { "position": 1, "itemUnion": { "entityResult": {
                    "title": { "text": "Edoardo De Sanctis" },
                    "primarySubtitle": { "text": "Founder and Technical Director at Trelos Srl" },
                    "secondarySubtitle": { "text": "Rome" },
                    "navigationContext": { "url": "https://www.linkedin.com/in/edoardo-de-sanctis-491a77c2?miniProfileUrn=x" }
                  } } }
                ] }
              ],
              "paging": { "total": 2, "count": 10, "start": 0 }
            }
            """;
        using var doc = JsonDocument.Parse(html);
        var attesi = People.ParsePeopleSearch(doc.RootElement);
        Assert.Equal(2, attesi.Count);
        Assert.Equal("Massimiliano Rigoni", attesi[0].Name);
        Assert.Equal("Founder and Executive Director at Trelos Srl", attesi[0].Role);
        Assert.Equal("https://www.linkedin.com/in/massimiliano-rigoni-215843/", attesi[0].LinkedInUrl);
        Assert.Equal("Milan", attesi[0].Location);
        Assert.Equal("Edoardo De Sanctis", attesi[1].Name);
        Assert.Equal("https://www.linkedin.com/in/edoardo-de-sanctis-491a77c2/", attesi[1].LinkedInUrl);
    }

    [Fact]
    public void PaginaPersoneEDipendenti()
    {
        const string peoplePage = "<ul><li data-test-id=\"employees-at\"><a href=\"https://it.linkedin.com/in/mario-rossi?trk=x\">"
            + "<h3>Mario Rossi</h3><span>· 2nd</span><span>He/Him</span><p>Head of Partnerships at ACME</p></a></li>"
            + "<li class=\"x\"><a href=\"https://www.linkedin.com/in/anna-b/\"><h3> Anna  Bianchi </h3><span>500+ connections</span>"
            + "<span>Connect</span></a></li><li>no link</li></ul>";
        const string employees = "<section data-test-id=\"employees-at\"><ul><li><a href=\"https://it.linkedin.com/in/davide-m-123?trk=a\">"
            + "<h3 class=\"base-main-card__title\">Davide M.</h3></a></li><li><a href=\"https://it.linkedin.com/in/luca\">"
            + "<h3 class=\"base-main-card__title\">Luca &amp; Co</h3></a></li></ul></section>";
        StessePersone(G.GetProperty("people_page"), People.ParsePeoplePage(peoplePage));
        StessePersone(G.GetProperty("employees"), People.ParseEmployeesSection(employees));
    }

    // Le schede della pagina Persone possono iniziare con «How you are connected» e «Connections»: erano finite come
    // nome e ruolo di contatti creati da «Trova referenti» (28 casi in produzione, ottobre 2026).
    [Fact]
    public void PaginaPersone_EtichetteInterfacciaNonSonoNomi()
    {
        const string html = "<ul><li><span>How you are connected</span><span>Connections</span>"
            + "<a href=\"https://www.linkedin.com/in/mario-mazzin-c1830d57/\"><h3>Mario Mazzin</h3><span>· 2nd</span>"
            + "<p>CEO at Soft System</p></a></li><li><span>How you're connected</span>"
            + "<a href=\"https://www.linkedin.com/in/solo-etichette/\"><span>Connections</span></a></li></ul>";
        var persone = People.ParsePeoplePage(html);
        var p = Assert.Single(persone);
        Assert.Equal("Mario Mazzin", p.Name);
        Assert.Equal("CEO at Soft System", p.Role);
        Assert.Equal("https://www.linkedin.com/in/mario-mazzin-c1830d57/", p.LinkedInUrl);

        Assert.True(People.EtichettaInterfaccia("How you are connected"));
        Assert.True(People.EtichettaInterfaccia("  how  you’re connected "));
        Assert.True(People.EtichettaInterfaccia("Connections"));
        Assert.True(People.EtichettaInterfaccia("3 mutual connections"));
        Assert.True(People.EtichettaInterfaccia("Come sei collegato"));
        Assert.False(People.EtichettaInterfaccia("Mario Mazzin"));
        Assert.False(People.EtichettaInterfaccia("Connie Howard"));

        using var doc = JsonDocument.Parse(PaginaPersone(("How you are connected", "Connections", "roberto-marini-61738295"), ("Roberto Marini", "CTO", "roberto-marini")));
        Assert.Equal(["Roberto Marini"], People.ParsePeopleSearch(doc.RootElement).Select(x => x.Name));
    }

    [Fact]
    public void HeadlineProfilo_FixtureReale()
    {
        var (n, h) = People.ParseProfileHeadline(Fixture("profile.html"));
        Assert.Equal(G.GetProperty("profile_headline")[0].GetString(), n);
        Assert.Equal(G.GetProperty("profile_headline")[1].GetString(), h);
    }

    [Fact]
    public void RuoliEOrdinamento()
    {
        foreach (var p in G.GetProperty("match_target_role").EnumerateObject())
            Assert.True((p.Value.ValueKind == JsonValueKind.Null ? null : p.Value.GetInt32()) == People.MatchTargetRole(p.Name), p.Name);
        var lista = new (string, string)[] { ("Zeta", "CEO"), ("alfa", "Software Engineer"), ("Beta", "Head of Partnerships"), ("Gamma", "Sales Manager"), ("delta", ""), ("Epsilon", "CEO"), ("ALFA", "Developer") }
            .Select((x, i) => new PersonEntry { Name = x.Item1, Role = x.Item2, LinkedInUrl = $"u{i}" });
        Assert.Equal(G.GetProperty("sorted").Strs(), People.Ordina(lista).Select(p => p.Name).ToList());
        foreach (var c in G.GetProperty("pick").EnumerateArray())
        {
            var (n, h) = People.PickNameAndHeadline(c[0].Strs());
            Assert.Equal(c[1][0].GetString(), n);
            Assert.Equal(c[1][1].GetString(), h);
        }
    }

    [Fact]
    public void SitoAziendale()
    {
        Assert.Equal(G.GetProperty("html_to_text").GetString(), TextUtil.HtmlToText(SiteHtml));
        Assert.Equal(G.GetProperty("vat_numbers_in").Strs(), SiteChecker.VatNumbersIn(SiteHtml));
        foreach (var p in G.GetProperty("contains_vat").EnumerateObject())
            Assert.Equal(p.Value.GetBoolean(), SiteChecker.ContainsVat(SiteHtml, SiteChecker.NormalizeVat(p.Name).Length > 0 ? p.Name : p.Name));
        foreach (var p in G.GetProperty("normalize_vat").EnumerateObject())
            Assert.Equal(p.Value.GetString(), SiteChecker.NormalizeVat(p.Name));
        foreach (var c in G.GetProperty("name_on_page").EnumerateArray())
            Assert.True(c[2].GetString() == SiteChecker.NameOnPage(c[0].GetString(), SiteHtml, c[1].GetString()!), $"{c[0]} {c[1]}");
        Assert.Equal(G.GetProperty("page_titles").Strs(), SiteChecker.PageTitles(SiteHtml));
        Assert.Equal(G.GetProperty("contact_urls").Strs(), SiteChecker.ContactUrls("https://www.acme.it/", SiteHtml));
        foreach (var p in G.GetProperty("site_urls").EnumerateObject())
            Assert.Equal(p.Value.Strs(), SiteChecker.SiteUrls(p.Name));
        // Lo slug del sito è in minuscolo e senza setup/signup/admin (linkedin_slugs_on_site)
        var attesi = G.GetProperty("slugs_regex").Strs().Select(s => s.ToLowerInvariant()).Where(s => s is not ("setup" or "signup" or "admin")).Distinct();
        Assert.Equal(attesi, SiteChecker.SlugsIn(SiteHtml));
    }

    private static string PaginaPersone(params (string Nome, string Ruolo, string Slug)[] persone) =>
        "{ \"elements\": [ { \"items\": [" + string.Join(",", persone.Select(p =>
            $$"""{ "itemUnion": { "entityResult": { "title": { "text": "{{p.Nome}}" }, "primarySubtitle": { "text": "{{p.Ruolo}}" }, "navigationContext": { "url": "https://www.linkedin.com/in/{{p.Slug}}" } } } }""")) +
        "] } ], \"paging\": { \"total\": 3, \"count\": 10, \"start\": 0 } }";

    // La ricerca generica restituisce le persone per pertinenza: il CEO può non essere fra le prime. La ricerca mirata ai ruoli
    // di vertice lo porta in testa, e quindi dentro il limite, senza duplicare chi compare in entrambe.
    [Fact]
    public async Task PersoneDellAzienda_LaRicercaMirataPortaIlVerticeInTesta()
    {
        var richieste = new List<string>();
        var f = new FakeLinkedIn(url =>
        {
            richieste.Add(url);
            if (url.Contains("voyagerOrganizationDashCompanies"))
                return new HttpRisposta(200, url, "{ \"elements\": [ { \"entityUrn\": \"urn:li:fsd_company:123\", \"name\": \"Acme\" } ] }");
            if (url.Contains("flagshipSearchIntent") && url.Contains("keywords:"))
                return new HttpRisposta(200, url, PaginaPersone(("Gianluigi Martina", "Amministratore Unico", "gianluigi-martina-6132783")));
            if (url.Contains("flagshipSearchIntent"))
                return new HttpRisposta(200, url, PaginaPersone(
                    ("Anna Rossi", "Impiegata", "anna-rossi-1"), ("Gianluigi Martina", "Amministratore Unico", "gianluigi-martina-6132783"),
                    ("Luca Bianchi", "Operaio", "luca-bianchi-2")));
            return new HttpRisposta(404, url, "");
        });
        var sessione = new LinkedInSession(f, TimeSpan.Zero, TimeSpan.Zero);

        var (persone, nome) = await new People(sessione, new CompanyResolver(sessione)).SearchCompanyPeopleAsync("acme", 50, null, default);

        Assert.Equal("Acme", nome);
        Assert.Equal(3, persone.Count);
        Assert.Equal("Gianluigi Martina", persone[0].Name);
        Assert.Contains(richieste, u => u.Contains("keywords:") && u.Contains("CEO"));
    }
}
