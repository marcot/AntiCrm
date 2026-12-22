using System.Text.Json;
using AntiCrm.Enrichment.Http;
using AntiCrm.Enrichment.LinkedIn;

namespace AntiCrm.Enrichment.Tests;

/// <summary>
/// Caso reale (EUROSTEP COMMERCE, 2026-11-06): «Trova referenti» non trovava il CEO perché la ricerca mirata ai ruoli di
/// vertice aveva 8 termini in OR e LinkedIn la rifiutava sempre con HTTP 413, errore ignorato in silenzio; e il CEO, con
/// un secondo incarico in corso nel board del gruppo, sarebbe risultato «presso un'altra azienda».
/// </summary>
public class ReferentiVerticeEIncarichiTests
{
    private static string? Keywords(string url)
    {
        var i = url.IndexOf("keywords:", StringComparison.Ordinal);
        if (i < 0) return null;
        var fine = url.IndexOf(',', i);
        return Uri.UnescapeDataString(url[(i + 9)..(fine < 0 ? url.Length : fine)]);
    }

    private static string Pagina(params (string Nome, string Ruolo, string Slug)[] persone) =>
        "{ \"elements\": [ { \"items\": [" + string.Join(",", persone.Select(p =>
            $$"""{ "itemUnion": { "entityResult": { "title": { "text": "{{p.Nome}}" }, "primarySubtitle": { "text": "{{p.Ruolo}}" }, "navigationContext": { "url": "https://www.linkedin.com/in/{{p.Slug}}" } } } }""")) +
        "] } ], \"paging\": { \"total\": 12, \"count\": 10, \"start\": 0 } }";

    /// <summary>LinkedIn finto che, come quello reale, risponde 413 alle ricerche con più di 6 termini in OR.</summary>
    private static FakeLinkedIn LinkedInCon413(Func<string, HttpRisposta?> altro) => new(url =>
    {
        if (url.Contains("voyagerOrganizationDashCompanies"))
            return new HttpRisposta(200, url, "{ \"elements\": [ { \"entityUrn\": \"urn:li:fsd_company:1169718\", \"name\": \"Eurostep Commerce\" } ] }");
        if (url.Contains("flagshipSearchIntent") && Keywords(url) is { } kw && People.TerminiRicerca(kw) > People.TerminiMassimiRicerca)
            return new HttpRisposta(413, url, "");
        return altro(url) ?? new HttpRisposta(404, url, "");
    });

    [Theory]
    [InlineData("CEO", 1)]
    [InlineData("CEO OR Founder", 2)]
    [InlineData("CEO OR \"Managing Director\" OR \"Direttore Generale\"", 3)]
    public void TerminiRicerca_ContaLeFrasiComeUnTermine(string keywords, int attesi) =>
        Assert.Equal(attesi, People.TerminiRicerca(keywords));

    [Fact]
    public void RicercheMirate_RestanoEntroIlLimiteDiLinkedIn()
    {
        Assert.All(People.RuoliVerticeKeywords, k => Assert.InRange(People.TerminiRicerca(k), 1, People.TerminiMassimiRicerca));
        // Nessun ruolo di vertice perso nella divisione in gruppi.
        var termini = People.RuoliVerticeKeywords.SelectMany(k => k.Split(" OR ")).ToList();
        foreach (var t in new[] { "CEO", "\"Chief Executive Officer\"", "Founder", "Owner", "Titolare", "Presidente", "Amministratore", "\"Managing Director\"", "\"Direttore Generale\"" })
            Assert.Contains(t, termini);
    }

    [Fact]
    public async Task PersoneDellAzienda_TrovaIlCeoOltreIPrimiRisultatiDellaRicercaGenerica()
    {
        var f = LinkedInCon413(url =>
            Keywords(url) is { } kw && kw.Contains("Chief Executive Officer")
                // Caso Quadrata: la ricerca trova il titolo nelle esperienze, ma la scheda espone solo il marchio.
                ? new HttpRisposta(200, url, Pagina(("Simone Bettini", "Eurostep Commerce", "simonebettini")))
                : Keywords(url) is not null
                    ? new HttpRisposta(200, url, Pagina())
                    : url.Contains("flagshipSearchIntent")
                        ? new HttpRisposta(200, url, Pagina(("Filippo Tessari", "Web Architect", "filippo-tessari"), ("Alessandro Giacomella", "Analyst", "alessandrogiacomella")))
                        : null);
        var errori = new List<(string Url, int Status)>();
        var sessione = new LinkedInSession(f, TimeSpan.Zero, TimeSpan.Zero) { ErroreRichiesta = (u, s, _) => errori.Add((u, s)) };

        var esito = await new People(sessione, new CompanyResolver(sessione)).FetchCompanyPeopleAsync("eurostep-ecommerce-experience", 5);

        Assert.Equal("Simone Bettini", esito.AllPeople[0].Name);
        Assert.Equal("Chief Executive Officer", esito.AllPeople[0].RoleHint);
        Assert.True(esito.AllPeople[0].DaRicercaVertice);
        Assert.Empty(esito.Avvisi);
        Assert.Empty(errori);
        Assert.All(f.Richieste.Select(Keywords).OfType<string>(), k => Assert.True(People.TerminiRicerca(k) <= People.TerminiMassimiRicerca, k));
    }

    [Fact]
    public async Task RicercaMirataRifiutata_FiniscaNegliAvvisiENelLog()
    {
        // Se LinkedIn rifiuta una ricerca mirata si prosegue con la generica, ma l'errore non deve restare invisibile.
        var f = new FakeLinkedIn(url =>
            url.Contains("voyagerOrganizationDashCompanies")
                ? new HttpRisposta(200, url, "{ \"elements\": [ { \"entityUrn\": \"urn:li:fsd_company:1\", \"name\": \"Acme\" } ] }")
                : Keywords(url) is not null
                    ? new HttpRisposta(413, url, "")
                    : new HttpRisposta(200, url, Pagina(("Anna Rossi", "Impiegata", "anna-rossi"))));
        var errori = new List<int>();
        var sessione = new LinkedInSession(f, TimeSpan.Zero, TimeSpan.Zero) { ErroreRichiesta = (_, s, _) => errori.Add(s) };

        var esito = await new People(sessione, new CompanyResolver(sessione)).FetchCompanyPeopleAsync("acme", 5);

        Assert.Equal("Anna Rossi", Assert.Single(esito.AllPeople).Name);
        Assert.Equal(People.RuoliVerticeKeywords.Length, esito.Avvisi.Count);
        Assert.All(esito.Avvisi, a => Assert.Contains("413", a));
        Assert.Equal(Enumerable.Repeat(413, People.RuoliVerticeKeywords.Length), errori);
    }

    [Fact]
    public async Task RedirectNonRisolto_EUnErroreSegnalato_NonUnaPaginaVuota()
    {
        var f = new FakeLinkedIn(url => new HttpRisposta(302, url, ""));
        var errori = new List<int>();
        var sessione = new LinkedInSession(f, TimeSpan.Zero, TimeSpan.Zero) { ErroreRichiesta = (_, s, _) => errori.Add(s) };

        var ex = await Assert.ThrowsAsync<LinkedInException>(() => sessione.GetHtmlAsync("/in/qualcuno/"));
        Assert.Contains("302", ex.Message);
        Assert.Equal([302], errori);
    }

    /// <summary>
    /// Caso reale (cucina-evolution, 2026-11-09): la scheda /people/ risponde 302 non risolto. «Trova referenti» falliva
    /// per l'intera azienda invece di passare al blocco dipendenti della pagina aziendale.
    /// </summary>
    [Fact]
    public async Task SchedaPersoneConRedirectNonRisolto_SiPassaAllaPaginaAziendale()
    {
        const string paginaAziendale = "<html><section data-test-id=\"employees-at\"><ul><li><a href=\"https://it.linkedin.com/in/mario-rossi?trk=a\">"
            + "<h3 class=\"base-main-card__title\">Mario Rossi</h3><h4 class=\"base-main-card__subtitle\">Titolare</h4></a></li></ul></section></html>";
        var f = new FakeLinkedIn(url =>
            url.Contains("voyagerOrganizationDashCompanies") ? new HttpRisposta(404, url, "")
            : url.EndsWith("/people/") ? new HttpRisposta(302, url, "")
            : url.EndsWith("/company/cucina-evolution/") ? new HttpRisposta(200, url, paginaAziendale)
            : new HttpRisposta(404, url, ""));
        var sessione = new LinkedInSession(f, TimeSpan.Zero, TimeSpan.Zero);

        var esito = await new People(sessione, new CompanyResolver(sessione)).FetchCompanyPeopleAsync("cucina-evolution", 5);

        Assert.Equal("company_page", esito.Source);
        Assert.Equal("Mario Rossi", Assert.Single(esito.AllPeople).Name);
        Assert.Contains(esito.Avvisi, a => a.Contains("Scheda Persone") && a.Contains("302"));
    }

    /// <summary>
    /// Caso reale (venicecom-s-r-l-, 2026-11-13): scheda Persone e pagina aziendale rispondono entrambe 302 non risolto.
    /// L'azienda deve finire senza persone e con gli avvisi, non far fallire il job.
    /// </summary>
    [Fact]
    public async Task PaginaAziendaleConRedirectNonRisolto_NessunaPersonaConAvviso()
    {
        var f = new FakeLinkedIn(url =>
            url.Contains("voyagerOrganizationDashCompanies") ? new HttpRisposta(404, url, "")
            : url.Contains("/company/venicecom-s-r-l-/") ? new HttpRisposta(302, url, "")
            : new HttpRisposta(404, url, ""));
        var sessione = new LinkedInSession(f, TimeSpan.Zero, TimeSpan.Zero);

        var esito = await new People(sessione, new CompanyResolver(sessione)).FetchCompanyPeopleAsync("venicecom-s-r-l-", 5);

        Assert.Empty(esito.AllPeople);
        Assert.Contains(esito.Avvisi, a => a.Contains("Pagina aziendale") && a.Contains("302"));
    }

    [Fact]
    public async Task PaginaAziendaleBloccata_FaFallire()
    {
        var f = new FakeLinkedIn(url =>
            url.Contains("voyagerOrganizationDashCompanies") ? new HttpRisposta(404, url, "")
            : url.EndsWith("/people/") ? new HttpRisposta(404, url, "")
            : url.EndsWith("/company/acme/") ? new HttpRisposta(429, url, "")
            : new HttpRisposta(404, url, ""));
        var sessione = new LinkedInSession(f, TimeSpan.Zero, TimeSpan.Zero);

        await Assert.ThrowsAsync<LinkedInBlockedException>(() =>
            new People(sessione, new CompanyResolver(sessione)).FetchCompanyPeopleAsync("acme", 5));
    }

    [Fact]
    public async Task Error404Atteso_NonVieneSegnalato()
    {
        var f = new FakeLinkedIn(url => new HttpRisposta(404, url, ""));
        var errori = 0;
        var sessione = new LinkedInSession(f, TimeSpan.Zero, TimeSpan.Zero) { ErroreRichiesta = (_, _, _) => errori++ };
        Assert.Equal("", await sessione.GetHtmlAsync("/company/inesistente/", allow404: true));
        Assert.Equal(0, errori);
    }

    /// <summary>Risposta Voyager identity/dash/profiles nella forma reale (entità normalizzate in `included`), ridotta.</summary>
    private const string ProfiloVoyager = """
        {
          "data": { "entityUrn": "urn:li:collectionResponse:x", "paging": { "count": 10, "start": 0, "links": [] },
                    "*elements": ["urn:li:fsd_profile:ACoAAB"], "$type": "com.linkedin.restli.common.CollectionResponse" },
          "included": [
            { "$type": "com.linkedin.voyager.dash.common.Geo", "entityUrn": "urn:li:fsd_geo:101754889", "defaultLocalizedName": "Montebelluna, Veneto, Italia" },
            { "$type": "com.linkedin.voyager.dash.organization.Company", "entityUrn": "urn:li:fsd_company:107878950",
              "universalName": "orvian-group", "name": "Orvian", "url": "https://www.linkedin.com/company/orvian-group/" },
            { "$type": "com.linkedin.voyager.dash.organization.Company", "entityUrn": "urn:li:fsd_company:1169718",
              "universalName": "eurostep-ecommerce-experience", "name": "Eurostep Commerce" },
            { "$type": "com.linkedin.voyager.dash.organization.Company", "entityUrn": "urn:li:fsd_company:1466",
              "universalName": "teradata", "name": "Teradata" },
            { "$type": "com.linkedin.voyager.dash.identity.profile.Profile", "entityUrn": "urn:li:fsd_profile:ACoAAB",
              "publicIdentifier": "simonebettini", "firstName": "Simone", "lastName": "Bettini",
              "headline": "CEO and Founder at Eurostep Commerce - Partner and Board Member at Orvian",
              "geoLocation": { "*geo": "urn:li:fsd_geo:101754889" } },
            { "$type": "com.linkedin.voyager.dash.identity.profile.Position", "title": "Partner and Board Member", "companyName": "Orvian",
              "companyUrn": "urn:li:fsd_company:107878950", "locationName": "Greater Milan Metropolitan Area",
              "dateRange": { "start": { "month": 6, "year": 2025, "$type": "com.linkedin.common.Date" } } },
            { "$type": "com.linkedin.voyager.dash.identity.profile.Position", "title": "Analyst", "companyName": "Teradata",
              "companyUrn": "urn:li:fsd_company:1466",
              "dateRange": { "start": { "month": 1, "year": 2003 }, "end": { "month": 10, "year": 2006 } } },
            { "$type": "com.linkedin.voyager.dash.identity.profile.Position", "title": "CEO", "companyName": "Eurostep Commerce",
              "companyUrn": "urn:li:fsd_company:1169718", "locationName": "Treviso, Italia",
              "dateRange": { "start": { "month": 11, "year": 2006 } } },
            { "$type": "com.linkedin.voyager.dash.identity.profile.Position", "title": "Consulente", "companyName": "Studio senza pagina",
              "dateRange": { "start": { "year": 2001 }, "end": { "year": 2002 } } }
          ]
        }
        """;

    [Fact]
    public void ProfiloVoyager_LeggeTuttiGliIncarichiInCorso()
    {
        using var doc = JsonDocument.Parse(ProfiloVoyager);
        var p = PersonFinder.ParseProfileVoyager(doc.RootElement, "https://www.linkedin.com/in/simonebettini/")!;

        Assert.Equal("Simone Bettini", p.Nome);
        Assert.StartsWith("CEO and Founder", p.Headline);
        Assert.Equal("Montebelluna, Veneto, Italia", p.Localita);
        Assert.Equal(4, p.Esperienze.Count);
        // In corso = senza data di fine; vengono prima, dalla più recente.
        Assert.Equal(["Orvian", "Eurostep Commerce"], p.Attuali.Select(e => e.Azienda));
        var eurostep = p.Esperienze.Single(e => e.Azienda == "Eurostep Commerce");
        Assert.Equal("https://www.linkedin.com/company/eurostep-ecommerce-experience/", eurostep.AziendaLinkedInUrl);
        Assert.Equal(("CEO", "2006-11", (string?)null), (eurostep.Ruolo, eurostep.Inizio, eurostep.Fine));
        var teradata = p.Esperienze.Single(e => e.Azienda == "Teradata");
        Assert.False(teradata.Attuale);
        Assert.Equal("2006-10", teradata.Fine);
        // Senza pagina aziendale niente URL (un id numerico non sarebbe confrontabile con lo slug del CRM); data solo anno.
        var studio = p.Esperienze.Single(e => e.Azienda == "Studio senza pagina");
        Assert.Null(studio.AziendaLinkedInUrl);
        Assert.Equal("2002", studio.Fine);
    }

    [Fact]
    public void ProfiloVoyager_SenzaProfilo_RestituisceNull()
    {
        using var doc = JsonDocument.Parse("""{ "data": {}, "included": [] }""");
        Assert.Null(PersonFinder.ParseProfileVoyager(doc.RootElement, "https://www.linkedin.com/in/x/"));
    }

    private static ProfiloLinkedIn Profilo(params Esperienza[] esperienze) => new("u", "id", "Simone Bettini", null, null, [.. esperienze]);
    private static Esperienza InCorso(string azienda, string? slug, string ruolo) =>
        new(azienda, slug is null ? null : $"https://www.linkedin.com/company/{slug}/", ruolo, "2020-01", null, true, null);

    [Fact]
    public void VerificaImpiego_BastaUnIncaricoInCorsoNellAzienda()
    {
        var p = Profilo(InCorso("Orvian", "orvian-group", "Partner and Board Member"), InCorso("Eurostep Commerce", "eurostep-ecommerce-experience", "CEO"));

        var v = PersonFinder.CheckEmployment(p, "EUROSTEP COMMERCE SRL", "https://www.linkedin.com/company/eurostep-ecommerce-experience/");

        Assert.Equal("Confermato", v.Stato);
        Assert.Equal("Eurostep Commerce", v.AziendaDichiarata);
        Assert.Equal("CEO", v.Esperienza!.Ruolo);
    }

    [Fact]
    public void VerificaImpiego_PreferisceIlCeoColMarchioBreveAlRuoloGenericoCollegatoAllaPagina()
    {
        var p = Profilo(
            InCorso("Quadrata", null, "Interim Chief Executive Officer"),
            InCorso("Quadrata Service Group s.r.l.", "quadrata", "System Integrator"));

        var v = PersonFinder.CheckEmployment(p, "QUADRATA SERVICE GROUP S.R.L.", "https://www.linkedin.com/company/quadrata/",
            People.CategoriaVertice);

        Assert.Equal("Confermato", v.Stato);
        Assert.Equal("Quadrata", v.AziendaDichiarata);
        Assert.Equal("Interim Chief Executive Officer", v.Esperienza!.Ruolo);
        Assert.Contains("marchio", v.Motivo);
    }

    [Fact]
    public void VerificaImpiego_ConfermaAncheSoloPerNome()
    {
        var p = Profilo(InCorso("Arbitri FIGC", "aia_it", "Arbitro di calcio"), InCorso("Eurostep Commerce", null, "IT Project Manager"));
        var v = PersonFinder.CheckEmployment(p, "EUROSTEP COMMERCE SRL", null);
        Assert.Equal("Confermato", v.Stato);
        Assert.Equal("IT Project Manager", v.Esperienza!.Ruolo);
    }

    [Fact]
    public void VerificaImpiego_CambiatoSoloSeTuttiGliIncarichiSonoAltrove()
    {
        var p = Profilo(InCorso("Orvian", "orvian-group", "Partner"), InCorso("Altra Srl", "altra-srl", "CEO"));
        var v = PersonFinder.CheckEmployment(p, "EUROSTEP COMMERCE SRL", "https://www.linkedin.com/company/eurostep-ecommerce-experience/");
        Assert.Equal("Cambiato", v.Stato);
        Assert.Contains("Orvian", v.Motivo);
        Assert.Contains("Altra Srl", v.Motivo);
    }

    [Fact]
    public void VerificaImpiego_UnIncaricoIncertoRendeIncertoLEsito()
    {
        // Pagina aziendale del CRM non nota: un incarico altrove e uno con nome solo in parte simile → non si può dire «Cambiato».
        var p = Profilo(InCorso("Orvian", "orvian-group", "Partner"), InCorso("Eurostep", null, "Consigliere"));
        var v = PersonFinder.CheckEmployment(p, "EUROSTEP COMMERCE SRL", null);
        Assert.Equal("Incerto", v.Stato);
        Assert.Equal("Eurostep", v.AziendaDichiarata);
    }
}
