using AntiCrm.Enrichment.Http;
using AntiCrm.Enrichment.LinkedIn;
using AntiCrm.Enrichment.Web;

namespace AntiCrm.Enrichment.Tests;

/// <summary>Profili cercati con i motori di ricerca prima della ricerca persone di LinkedIn (che usa il cookie).</summary>
public class RicercaWebProfiliTests
{
    private static RicercaWebProfili.Cerca Web(params RisultatoRicerca[] risultati)
    {
        return (_, _) => Task.FromResult<IReadOnlyList<RisultatoRicerca>>(risultati);
    }

    private static LinkedInSession Sessione(FakeLinkedIn f) => new(f, TimeSpan.Zero, TimeSpan.Zero);

    [Theory]
    [InlineData("Ugo Gallini - Responsabile Commerciale - Insoft Osra | LinkedIn", "Ugo Gallini", "Responsabile Commerciale - Insoft Osra")]
    [InlineData("Ugo Gallini – Insoft Osra | LinkedIn", "Ugo Gallini", "Insoft Osra")]
    [InlineData("Ugo Gallini - Insoft Osra - LinkedIn", "Ugo Gallini", "Insoft Osra")]
    [InlineData("Ugo Gallini | LinkedIn", "Ugo Gallini", "")]
    public void Persona_DalTitoloDeiMotori(string titolo, string nome, string ruolo)
    {
        var p = RicercaWebProfili.Persona(new RisultatoRicerca(titolo, "https://it.linkedin.com/in/ugo-gallini-123?trk=x", ""))!.Value;
        Assert.Equal(nome, p.Persona.Name);
        Assert.Equal(ruolo, p.Persona.Role);
        Assert.Equal("https://www.linkedin.com/in/ugo-gallini-123/", p.Persona.LinkedInUrl);
    }

    [Theory]
    [InlineData("https://www.linkedin.com/company/insoft/")]
    [InlineData("https://www.linkedin.com/pub/dir/Ugo/Gallini")]
    [InlineData("https://example.com/linkedin.com/in/ugo")]
    [InlineData("https://www.linkedin.com/posts/ugo-gallini_activity")]
    public void Persona_SoloProfiliLinkedIn(string url) =>
        Assert.Null(RicercaWebProfili.Persona(new RisultatoRicerca("Ugo Gallini - Insoft | LinkedIn", url, "")));

    [Fact]
    public void Candidati_LEsperienzaDelloSnippetProvaLAzienda()
    {
        var r = new RisultatoRicerca("Ugo Gallini - Responsabile Commerciale | LinkedIn", "https://www.linkedin.com/in/ugo",
            "Esperienza: Insoft Osra · Formazione: Politecnico di Milano · Località: Torino");
        var c = Assert.Single(RicercaWebProfili.Candidati([r], "Ugo Gallini", "INSOFT OSRA S.R.L."));
        Assert.Equal(RicercaWebProfili.PunteggioMassimo, c.Punteggio);
        // La persona proposta conserva il ruolo del titolo, non lo snippet.
        Assert.Equal("Responsabile Commerciale", c.Persona.Role);
    }

    [Fact]
    public void Candidati_SenzaAziendaNonBastano()
    {
        var r = new RisultatoRicerca("Ugo Gallini - Avvocato - Studio Rossi | LinkedIn", "https://www.linkedin.com/in/ugo", "");
        Assert.True(RicercaWebProfili.Candidati([r], "Ugo Gallini", "INSOFT OSRA S.R.L.")[0].Punteggio < PersonFinder.PunteggioSufficiente);
    }

    [Fact]
    public void Scoperta_AccettaIlMarchioBreve_SenzaUsarloComeConfermaDiretta()
    {
        var r = new RisultatoRicerca("Dimitri Berlini - Quadrata | LinkedIn", "https://www.linkedin.com/in/dimitri-berlini/", "");
        var p = RicercaWebProfili.Persona(r)!.Value;

        Assert.False(RicercaWebProfili.CitaAzienda(p, "QUADRATA SERVICE GROUP S.R.L."));
        Assert.True(RicercaWebProfili.CitaAziendaPerScoperta(p, "QUADRATA SERVICE GROUP S.R.L."));
    }

    [Theory]
    [InlineData("Claus Carrizo - Managing partner Proteam Trading Ltd / Proteam Nordic ... | LinkedIn", false)]
    [InlineData("Sandy Marston - Owner of ProTeam Cleaning inc | LinkedIn", false)]
    [InlineData("Parool Duggal - Partner @ Maxinor - Sr. Hr Consultant @Proteam I ... | LinkedIn", false)]
    [InlineData("Mario Rossi - Sales Manager @ Proteam | LinkedIn", true)]
    [InlineData("Mario Rossi - Direttore commerciale - Proteam S.r.l. | LinkedIn", true)]
    [InlineData("Mario Rossi - CEO, Proteam Italia | LinkedIn", true)]
    public void Scoperta_MarchioDiUnaParola_NonAccettaLeOmonimie(string titolo, bool atteso)
    {
        var r = new RisultatoRicerca(titolo, "https://www.linkedin.com/in/mario-rossi-1/", "");
        Assert.Equal(atteso, RicercaWebProfili.CitaAziendaPerScoperta(RicercaWebProfili.Persona(r)!.Value, "PROTEAM S.R.L."));
    }

    [Fact]
    public async Task CercaPersona_TrovataSulWeb_NonUsaLinkedIn()
    {
        var f = new FakeLinkedIn(u => new HttpRisposta(500, u, ""));
        var s = Sessione(f);
        var web = Web(new RisultatoRicerca("Ugo Gallini - Responsabile Commerciale presso Insoft Osra | LinkedIn", "https://it.linkedin.com/in/ugo-gallini", ""));

        var candidati = await new PersonFinder(s, new CompanyResolver(s))
            .SearchPersonAsync("Ugo Gallini", "INSOFT OSRA S.R.L.", "https://www.linkedin.com/company/insoft/", default, web);

        Assert.Equal("https://www.linkedin.com/in/ugo-gallini/", candidati[0].Persona.LinkedInUrl);
        Assert.Contains(candidati[0].Motivi, m => m.Contains("ricerca web"));
        Assert.Empty(f.Richieste);
    }

    [Fact]
    public async Task CercaPersona_WebInsufficiente_PassaALinkedIn()
    {
        var f = new FakeLinkedIn(u => u.Contains("flagshipSearchIntent")
            ? new HttpRisposta(200, u, File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "people_search.json")))
            : new HttpRisposta(404, u, ""));
        var s = Sessione(f);
        var web = Web(new RisultatoRicerca("Ugo Gallini - Avvocato - Studio Rossi | LinkedIn", "https://www.linkedin.com/in/altro-ugo", ""));

        await new PersonFinder(s, new CompanyResolver(s)).SearchPersonAsync("Ugo Gallini", "INSOFT OSRA S.R.L.", null, default, web);

        Assert.Contains(f.Richieste, u => u.Contains("flagshipSearchIntent"));
    }

    [Fact]
    public async Task CercaPersona_MotoreGuasto_PassaALinkedIn()
    {
        var f = new FakeLinkedIn(u => new HttpRisposta(200, u, "{ \"elements\": [] }"));
        var s = Sessione(f);
        RicercaWebProfili.Cerca guasto = (_, _) => throw new HttpRequestException("motore giù");

        await new PersonFinder(s, new CompanyResolver(s)).SearchPersonAsync("Ugo Gallini", "INSOFT OSRA S.R.L.", null, default, guasto);

        Assert.Contains(f.Richieste, u => u.Contains("flagshipSearchIntent"));
    }

    private static FakeLinkedIn LinkedInEurostep() => new(url =>
        url.Contains("voyagerOrganizationDashCompanies")
            ? new HttpRisposta(200, url, "{ \"elements\": [ { \"entityUrn\": \"urn:li:fsd_company:1169718\", \"name\": \"Eurostep Commerce\" } ] }")
            : url.Contains("flagshipSearchIntent")
                ? new HttpRisposta(200, url, "{ \"elements\": [ { \"items\": [] } ], \"paging\": { \"total\": 0 } }")
                : new HttpRisposta(404, url, ""));

    [Fact]
    public async Task Vertice_TrovatoSulWeb_NonSopprimeLeRicercheMirate()
    {
        var f = LinkedInEurostep();
        var s = Sessione(f);
        var web = Web(
            new RisultatoRicerca("Simone Bettini - CEO and Founder - Eurostep Commerce | LinkedIn", "https://it.linkedin.com/in/simonebettini", ""),
            // Un vertice di un'altra azienda resta fuori. Il non vertice dell'azienda resta invece candidato: la query
            // dei vertici può aver trovato il ruolo nelle esperienze mentre l'headline ne mostra un altro.
            new RisultatoRicerca("Mario Rossi - CEO - Altra Spa | LinkedIn", "https://it.linkedin.com/in/mariorossi", ""),
            new RisultatoRicerca("Filippo Tessari - Web Architect - Eurostep Commerce | LinkedIn", "https://it.linkedin.com/in/filippo-tessari", ""));

        var esito = await new People(s, new CompanyResolver(s)).FetchCompanyPeopleAsync("eurostep-ecommerce-experience", 5, ricercaWeb: web);

        Assert.Equal(["Filippo Tessari", "Simone Bettini"], esito.AllPeople.Select(p => p.Name).Order());
        var filippo = esito.AllPeople.Single(p => p.Name == "Filippo Tessari");
        Assert.Equal("Chief Executive Officer", filippo.RoleHint);
        Assert.True(filippo.DaRicercaVertice);
        Assert.Equal(People.RuoliVerticeKeywords.Length, f.Richieste.Count(u => u.Contains("keywords:")));
        Assert.Contains(f.Richieste, u => u.Contains("flagshipSearchIntent"));
    }

    [Fact]
    public async Task Vertice_NonTrovatoSulWeb_UsaLeRicercheMirate()
    {
        var f = LinkedInEurostep();
        var s = Sessione(f);

        await new People(s, new CompanyResolver(s)).FetchCompanyPeopleAsync("eurostep-ecommerce-experience", 5, ricercaWeb: Web());

        Assert.Equal(People.RuoliVerticeKeywords.Length, f.Richieste.Count(u => u.Contains("keywords:")));
    }
}
