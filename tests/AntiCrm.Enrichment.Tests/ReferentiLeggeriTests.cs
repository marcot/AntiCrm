using System.Text.Json;
using AntiCrm.Enrichment.Http;
using AntiCrm.Enrichment.LinkedIn;
using AntiCrm.Enrichment.Web;

namespace AntiCrm.Enrichment.Tests;

/// <summary>«Trova referenti Light» cerca i Ruoli cercati con al massimo due ricerche LinkedIn.</summary>
public class ReferentiLeggeriTests
{
    private const string Slug = "acme-leggera";

    private static RicercaWebProfili.Cerca Web(params RisultatoRicerca[] risultati) =>
        (_, _) => Task.FromResult<IReadOnlyList<RisultatoRicerca>>(risultati);

    private static RisultatoRicerca Profilo(string nome, string ruolo, string slug, string azienda = "Acme Leggera") =>
        new($"{nome} - {ruolo} - {azienda} | LinkedIn", $"https://it.linkedin.com/in/{slug}", "");

    private static string Persone(params (string Nome, string Ruolo, string Slug)[] persone) => JsonSerializer.Serialize(new
    {
        elements = new[]
        {
            new
            {
                items = persone.Select(p => new
                {
                    itemUnion = new
                    {
                        entityResult = new
                        {
                            title = new { text = p.Nome },
                            primarySubtitle = new { text = p.Ruolo },
                            navigationUrl = $"https://www.linkedin.com/in/{p.Slug}?trk=search",
                        },
                    },
                }),
            },
        },
        paging = new { total = persone.Length, count = 10, start = 0 },
    });

    /// <summary>LinkedIn finto: identità dell'azienda, ricerca mirata (con parole chiave) e ricerca generica.</summary>
    private static FakeLinkedIn LinkedIn(string mirata, string generica) => new(url =>
        url.Contains("voyagerOrganizationDashCompanies")
            ? new HttpRisposta(200, url, "{ \"elements\": [ { \"entityUrn\": \"urn:li:fsd_company:777\", \"name\": \"Acme Leggera\" } ] }")
            : url.Contains("flagshipSearchIntent")
                ? new HttpRisposta(200, url, url.Contains("keywords:") ? mirata : generica)
                : new HttpRisposta(404, url, ""));

    private static Task<ReferentiLeggeri.Esito> CercaAsync(FakeLinkedIn f, RicercaWebProfili.Cerca? web, IReadOnlyList<int>? ordine = null,
        Func<PersonEntry, bool>? giaPresente = null)
    {
        var s = new LinkedInSession(f, TimeSpan.Zero, TimeSpan.Zero);
        return new ReferentiLeggeri(new People(s, new CompanyResolver(s)), new CompanyResolver(s))
            .CercaAsync(Slug, "Acme Leggera S.r.l.", 3, ordine, giaPresente ?? (_ => false), web, CancellationToken.None);
    }

    private static int Ricerche(FakeLinkedIn f) => f.Richieste.Count(u => u.Contains("flagshipSearchIntent"));

    [Fact]
    public async Task ID_aziendale_non_leggibile_si_cerca_solo_sul_web()
    {
        // MiniCompany in un ciclo di redirect: il web non usa il cookie e trova comunque i candidati.
        var f = new FakeLinkedIn(url => url.Contains("voyagerOrganizationDashCompanies")
            ? new HttpRisposta(302, url, "")
            : new HttpRisposta(200, url, Persone(("Non Dovrebbe", "CEO", "non-dovrebbe"))));
        var web = Web(Profilo("Anna Verdi", "Head of Partnerships", "anna-verdi"), Profilo("Paola Blu", "CEO", "paola-blu"));

        var r = await CercaAsync(f, web);

        Assert.True(r.SoloWeb);
        Assert.Equal(0, Ricerche(f));
        Assert.Equal(0, r.RicercheLinkedIn);
        Assert.Equal(["Anna Verdi", "Paola Blu"], r.Candidati.Select(c => c.Persona.Name));
        Assert.Contains(r.Avvisi, a => a.Contains("ricerca solo sul web") && a.Contains("redirect non risolto"));
        Assert.Contains("HTTP 302", r.MotivoSoloWeb);
        Assert.Contains("cookie li_at", r.MotivoSoloWeb);
    }

    [Fact]
    public async Task Web_con_tre_candidati_fa_comunque_la_ricerca_LinkedIn_mirata()
    {
        var f = LinkedIn(Persone(), Persone());
        var web = Web(
            Profilo("Anna Verdi", "Head of Partnerships", "anna-verdi"),
            Profilo("Marco Gialli", "Direttore Commerciale", "marco-gialli"),
            Profilo("Paola Blu", "CEO", "paola-blu"),
            // Fuori: ruolo non cercato, oppure un'altra azienda.
            Profilo("Luca Neri", "Software Engineer", "luca-neri"),
            Profilo("Mario Rossi", "CEO", "mario-rossi", "Altra Spa"));

        var r = await CercaAsync(f, web);

        Assert.Equal(1, Ricerche(f));
        Assert.Equal(1, r.RicercheLinkedIn);
        Assert.Equal(1, r.QueryWeb);
        Assert.Equal(["Anna Verdi", "Marco Gialli", "Paola Blu"], r.Candidati.Select(c => c.Persona.Name));
        Assert.All(r.Candidati, c => Assert.True(c.Persona.DalWeb));
    }

    [Fact]
    public async Task Il_vertice_resta_nei_primi_tre_anche_se_i_ruoli_commerciali_hanno_priorita_maggiore()
    {
        var f = LinkedIn(Persone(), Persone());
        RicercaWebProfili.Cerca web = (query, _) => Task.FromResult<IReadOnlyList<RisultatoRicerca>>(
            query.Contains("Chief Executive Officer", StringComparison.Ordinal)
                ? [Profilo("Paola Blu", "CEO", "paola-blu")]
                :
                [
                    Profilo("Anna Verdi", "Head of Partnerships", "anna-verdi"),
                    Profilo("Bruno Bianchi", "Partner", "bruno-bianchi"),
                    Profilo("Carla Neri", "Business Development Manager", "carla-neri"),
                ]);

        var r = await CercaAsync(f, web);

        Assert.Equal(1, Ricerche(f));
        Assert.Equal(1, r.RicercheLinkedIn);
        Assert.Equal(2, r.QueryWeb);
        Assert.Contains(r.Candidati.Take(3), c => c.Persona.Name == "Paola Blu");
        Assert.Equal("Paola Blu", r.Candidati[2].Persona.Name);
    }

    [Fact]
    public async Task Web_insufficiente_fa_una_sola_ricerca_mirata()
    {
        var f = LinkedIn(Persone(("Marco Gialli", "Direttore Commerciale at Acme Leggera", "marco-gialli"),
            ("Paola Blu", "CEO at Acme Leggera", "paola-blu")), Persone(("Luca Neri", "CEO at Acme Leggera", "luca-neri")));

        var r = await CercaAsync(f, Web());

        Assert.Equal(1, Ricerche(f));
        Assert.Equal(1, r.RicercheLinkedIn);
        var mirata = Assert.Single(f.Richieste, u => u.Contains("flagshipSearchIntent"));
        Assert.Contains("keywords:", mirata);
        Assert.Contains("currentCompany:List(777)", mirata);
        Assert.Equal(["Marco Gialli", "Paola Blu"], r.Candidati.Select(c => c.Persona.Name));
        // Due query web: Ruoli cercati e vertici, poi LinkedIn.
        Assert.Equal(2, r.QueryWeb);
    }

    [Fact]
    public async Task Senza_ruoli_espliciti_dalla_mirata_legge_una_pagina_generica_e_si_ferma()
    {
        var f = LinkedIn(Persone(("Luca Neri", "Software Engineer at Acme Leggera", "luca-neri")),
            Persone(("Paola Blu", "Founder at Acme Leggera", "paola-blu")));

        var r = await CercaAsync(f, null);

        Assert.Equal(2, Ricerche(f));
        Assert.Equal(ReferentiLeggeri.RicercheMassime, r.RicercheLinkedIn);
        Assert.Equal("Paola Blu", r.Candidati[0].Persona.Name);
        var luca = r.Candidati.Single(c => c.Persona.Name == "Luca Neri");
        Assert.True(luca.RuoloDaVerificare); // può essere un risultato accessorio: decide il profilo.
        Assert.Equal(0, r.QueryWeb);
    }

    [Fact]
    public async Task Ricerca_mirata_tiene_il_ceo_con_headline_che_mostra_solo_il_marchio()
    {
        var f = LinkedIn(Persone(("Dimitri Berlini", "Quadrata", "dimitri-berlini")), Persone());

        var r = await CercaAsync(f, null);

        var candidato = Assert.Single(r.Candidati);
        Assert.Equal("Dimitri Berlini", candidato.Persona.Name);
        Assert.Equal("Chief Executive Officer", candidato.Persona.RoleHint);
        Assert.True(candidato.RuoloDaVerificare);
        var mirata = Assert.Single(f.Richieste, u => u.Contains("keywords:"));
        Assert.Contains(Uri.EscapeDataString("\"Chief Executive Officer\""), mirata);
    }

    [Fact]
    public async Task Le_persone_gia_presenti_non_sono_candidati()
    {
        var f = LinkedIn(Persone(("Marco Gialli", "Direttore Commerciale at Acme Leggera", "marco-gialli"),
            ("Paola Blu", "CEO at Acme Leggera", "paola-blu")), Persone());

        var r = await CercaAsync(f, null, giaPresente: p => p.Name == "Paola Blu");

        Assert.Equal("Marco Gialli", Assert.Single(r.Candidati).Persona.Name);
        // C'era già qualcuno nei Ruoli cercati: la pagina generica non serve.
        Assert.Equal(1, Ricerche(f));
    }

    [Fact]
    public async Task Ordine_dei_ruoli_cercati_e_LinkedIn_prevale_sul_web()
    {
        var ceoPrima = new[] { 8 }; // «CEO, fondatore, proprietario» in cima
        var f = LinkedIn(Persone(("Marco Gialli", "Direttore Commerciale at Acme Leggera", "marco-gialli")), Persone());
        // Marco Gialli dal web e da LinkedIn: resta una persona sola, quella di LinkedIn (non serve leggerne il profilo).
        var web = Web(Profilo("Marco Gialli", "Direttore Commerciale", "marco-gialli"), Profilo("Paola Blu", "CEO", "paola-blu"));

        var r = await CercaAsync(f, web, ceoPrima);

        Assert.Equal(["Paola Blu", "Marco Gialli"], r.Candidati.Select(c => c.Persona.Name));
        Assert.Equal(1, r.Candidati[0].Priorita);
        Assert.False(r.Candidati[1].Persona.DalWeb);
    }

    [Fact]
    public async Task Motore_web_guasto_passa_a_LinkedIn_con_un_avviso()
    {
        var f = LinkedIn(Persone(("Paola Blu", "CEO at Acme Leggera", "paola-blu")), Persone());
        RicercaWebProfili.Cerca guasto = (_, _) => throw new HttpRequestException("motore giù");

        var r = await CercaAsync(f, guasto);

        Assert.Equal("Paola Blu", Assert.Single(r.Candidati).Persona.Name);
        Assert.Contains(r.Avvisi, a => a.Contains("motore giù"));
        Assert.Equal(1, r.QueryWeb);
    }

    [Fact]
    public void Termini_seguono_l_ordine_senza_doppioni_ed_entro_il_massimo_di_LinkedIn()
    {
        var predefiniti = People.TerminiInOrdine(null, People.TerminiMassimiRicerca);
        Assert.Equal(["Partnership", "Alliances", "Partner", "\"Business Development\"", "Commerciale", "Vendite"], predefiniti);
        Assert.True(People.TerminiRicerca(string.Join(" OR ", predefiniti)) <= People.TerminiMassimiRicerca);
        var conVertice = People.TerminiConVerticeInOrdine(null, People.TerminiMassimiRicerca);
        Assert.Equal(["CEO", "\"Chief Executive Officer\"", "Partnership", "Alliances", "Partner", "\"Business Development\""], conVertice);
        Assert.True(People.TerminiRicerca(string.Join(" OR ", conVertice)) <= People.TerminiMassimiRicerca);

        Assert.Equal(["CEO", "Founder", "Titolare"], People.TerminiInOrdine([People.CategoriaVertice], 3));
        Assert.Equal(People.RoleCategories.Length, People.TerminiCategorie.Length);
    }

    [Fact]
    public void Query_web_dei_ruoli()
    {
        Assert.Equal("site:linkedin.com/in \"acme leggera\" (CEO OR Founder)", RicercaWebProfili.QueryRuoli("Acme Leggera", ["CEO", "Founder"]));
        Assert.Equal("site:linkedin.com/in \"acme leggera\"", RicercaWebProfili.QueryRuoli("Acme Leggera", []));
        Assert.Contains("\"Chief Executive Officer\"", RicercaWebProfili.QueryVertice("Acme Leggera"));
    }
}
