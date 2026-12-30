using AntiCrm.Enrichment.Http;
using AntiCrm.Enrichment.LinkedIn;

namespace AntiCrm.Enrichment.Tests;

/// <summary>
/// «Trova pagina LinkedIn»: la pagina si propone solo se qualcosa oltre al nome la lega all'azienda, e le
/// contraddizioni evidenti la scartano. I casi vengono dalle proposte rifiutate (o accettate per errore) dagli
/// utenti: nel benchmark enrich.py la stessa disciplina la applica il modello («match senza prova di dominio =
/// non confermato»), qui sta nel codice.
/// </summary>
public class CorroboraPaginaLinkedInTests
{
    private static Candidate Valuta(string query, string ragione, string nomePagina, string sitoPagina = "", string paese = "",
        string citta = "", string provincia = "", CompanyResolver.ContestoAzienda? ctx = null, string? paeseAtteso = "IT", string? esito = null)
    {
        var mode = CompanyResolver.ClassifyInput(query);
        var c = new Candidate { UniversalName = "x", Name = nomePagina, Website = sitoPagina, Paese = paese, Citta = citta, Provincia = provincia };
        CompanyResolver.ScoreCandidate(c, query, mode, ragione, paeseAtteso);
        CompanyResolver.Corrobora(c, mode, query, ragione, paeseAtteso, ctx, esito);
        return c;
    }

    [Theory]
    [InlineData("CONTROL SYSTEM ENGINEERING S.R.L.", "CONTROL SYSTEM ENGINEERING, L.L.C.")]
    [InlineData("SOFTSERVICE S.R.L.", "Softservice Ltda")]
    [InlineData("LOTUS LABS S.R.L.", "Lotus Labs LLC")]
    [InlineData("Karma Lab S.r.l.", "Good Karma Lab, LTD")]
    [InlineData("INGSOFT S.R.L.", "IngSoft Consult, s.r.o.")]
    [InlineData("AVANTGARDE PROJECT S.R.L.", "AVANTGARDE Project Inc")]
    public void FormaGiuridicaEstera_PaginaScartata(string ragione, string nomePagina)
    {
        var c = Valuta(ragione, ragione, nomePagina);

        Assert.True(c.Confidence < CompanyResolver.Uncertain, $"{nomePagina}: {c.Confidence}");
        Assert.Contains(c.Reasons, r => r.StartsWith("forma_estera"));
    }

    [Fact]
    public void FormaEsteraGiaNelNomeDellAzienda_NonPenalizza()
    {
        var c = Valuta("ACME LTD", "ACME LTD", "ACME Ltd", ctx: new("Milano", "MI"), citta: "Milan");

        Assert.DoesNotContain(c.Reasons, r => r.StartsWith("forma_estera"));
    }

    [Theory]
    [InlineData("Obiettivomarketing S.r.l.", "Marketing Espresso")]
    [InlineData("PIANETA DIGITALE S.R.L.", "Planet Digital")]
    [InlineData("TECH-LA S.P.A.", "Tech Mahindra")]
    [InlineData("AON TELECOMUNICAZIONI S.R.L.", "Aon Italia")]
    [InlineData("E-NET SERVIZI DI PRESIDIO E ASSISTENZA TECNICA", "Italia Net Services SpA")]
    public void NomeSoloVagamenteSimile_NonDiventaProposta(string ragione, string nomePagina)
    {
        var c = Valuta(ragione, ragione, nomePagina);

        Assert.True(c.Confidence < CompanyResolver.Uncertain, $"{nomePagina}: {c.Confidence}");
    }

    [Fact]
    public void SitoDichiaratoDiverso_PaginaDiUnAltraAzienda()
    {
        // INTEGRA S.R.L. (integra-aq.it): la pagina «Integra» dichiara allstream.com.
        var c = Valuta("https://www.integra-aq.it", "INTEGRA S.R.L.", "Integra", sitoPagina: "https://allstream.com/");

        Assert.True(c.Confidence < CompanyResolver.Uncertain, $"{c.Confidence}");
        Assert.Contains("sito_dichiarato_diverso", c.Reasons);
    }

    [Fact]
    public void SitoDiversoMaNomeECittaCoincidono_RestaProposta()
    {
        // CWNET S.R.L. (Massa, cheapnet.it): la pagina «CWNET S.R.L.» è a Massa e dichiara cpn.it.
        var c = Valuta("https://www.cheapnet.it", "CWNET S.R.L.", "CWNET S.R.L.", sitoPagina: "https://cpn.it/", paese: "IT", citta: "MASSA", ctx: new("Massa", "MS"));

        Assert.InRange(c.Confidence, CompanyResolver.Uncertain, 0.70);
        Assert.Contains("sito_dichiarato_diverso", c.Reasons);
    }

    [Fact]
    public void SitoDichiaratoDelloStessoMarchio_NonContraddice()
    {
        // nextdigitalwave.com e ndw.it non sono lo stesso dominio, ma icon.com e iconlab.it sì (etichetta contenuta).
        var c = Valuta("https://www.iconlab.it", "ICON LAB S.R.L.", "Icon Lab", sitoPagina: "https://icon.com", ctx: new("Roma", "RM"), citta: "Rome", paese: "IT");

        Assert.DoesNotContain("sito_dichiarato_diverso", c.Reasons);
        Assert.Contains("sede_coincide", c.Reasons);
    }

    [Fact]
    public void DominioEsatto_RestaConfidente()
    {
        var c = Valuta("https://www.cyberoo.com", "CYBEROO DOCETZ SRL", "CYBEROO", sitoPagina: "https://www.cyberoo.com", ctx: new("Reggio nell'Emilia", "RE"), citta: "Milano");

        Assert.True(c.Confidence >= CompanyResolver.Confident);
        Assert.Contains("domain_exact", c.Reasons);
    }

    [Theory]
    [InlineData("Milano", "Milan", true)]
    [InlineData("MILANO (MI)", "Milano", true)]
    [InlineData("Reggio nell'Emilia", "Reggio Emilia", true)]
    [InlineData("ROMA", "Rome", true)]
    [InlineData("Torino", "Turin", true)]
    [InlineData("Castel San Pietro Terme", "Castel San Pietro Terme", true)]
    [InlineData("Milano", "Parma", false)]
    [InlineData("Bologna", "Modena", false)]
    [InlineData("", "Milano", false)]
    [InlineData("Milano", "", false)]
    public void StessaCitta(string a, string b, bool atteso) => Assert.Equal(atteso, CompanyResolver.StessaCitta(a, b));

    [Fact]
    public void NomeUgualeInAltraCitta_Scartato()
    {
        // IL TROVATORE S.R.L. (Milano): la pagina «Il Trovatore» è a Parma.
        var c = Valuta("IL TROVATORE S.R.L.", "IL TROVATORE S.R.L.", "Il Trovatore", paese: "IT", citta: "Parma", ctx: new("Milano", "MI"));

        Assert.True(c.Confidence < CompanyResolver.Uncertain);
        Assert.Contains("sede_diversa", c.Reasons);
    }

    [Fact]
    public void NomeUgualeNellaStessaCitta_ProponibileMaMaiConfident()
    {
        var c = Valuta("FUTURE HORIZONS SRL", "FUTURE HORIZONS SRL", "Future Horizons", paese: "IT", citta: "Milan", ctx: new("Milano", "MI"));

        Assert.InRange(c.Confidence, CompanyResolver.Uncertain, CompanyResolver.Confident - 0.01);
        Assert.Contains("sede_coincide", c.Reasons);
    }

    [Fact]
    public void StessaProvinciaDiversaCitta_ConfidenzaPiuBassa()
    {
        var c = Valuta("FUTURE HORIZONS SRL", "FUTURE HORIZONS SRL", "Future Horizons", paese: "IT", citta: "Segrate", provincia: "MI", ctx: new("Milano", "MI"));

        Assert.Contains("provincia_coincide", c.Reasons);
        Assert.InRange(c.Confidence, CompanyResolver.Uncertain, 0.72);
    }

    [Theory]
    [InlineData("ICON S.R.L.", "Icon")]
    [InlineData("INTEGRA S.R.L.", "Integra Srl")]
    [InlineData("CONCRETE S.R.L.", "Concrete")]
    [InlineData("ROBIN S.R.L.", "ROBIN SRL")]
    [InlineData("DGM S.r.l.", "DGM srl")]
    public void NomeComuneSenzaSede_NonBastaDaSolo(string ragione, string nomePagina)
    {
        // Una parola comune o una sigla, senza dominio né città da confrontare, non identifica l'azienda.
        var c = Valuta(ragione, ragione, nomePagina, paese: "IT");

        Assert.True(c.Confidence < CompanyResolver.Uncertain, $"{nomePagina}: {c.Confidence}");
        Assert.Contains("solo_nome_generico", c.Reasons);
    }

    [Fact]
    public void NomeSpecificoSenzaSede_PropostaDaRivedere()
    {
        var c = Valuta("NEXT DIGITAL WAVE S.R.L.", "NEXT DIGITAL WAVE S.R.L.", "Next Digital Wave", paese: "IT");

        Assert.Equal(0.60, c.Confidence);
        Assert.Contains("solo_nome_distintivo", c.Reasons);
    }

    [Fact]
    public void StessaEtichettaAltraEstensioneInAltroPaese_Scartata()
    {
        // sistel.it / «Fundação Sistel» (sistel.com.br, Brasile).
        var c = Valuta("https://www.sistel.it", "SISTEL S.R.L.", "Sistel", sitoPagina: "http://www.sistel.com.br", paese: "BR");

        Assert.True(c.Confidence < CompanyResolver.Uncertain);
    }

    [Fact]
    public void PivaSulSitoDellaPagina_ConfermaAncheSenzaSitoInAnagrafica()
    {
        // Nome generico, nessuna sede: da solo non basterebbe. La P.IVA sul sito che la pagina dichiara lo conferma.
        var c = Valuta("ROBIN S.R.L.", "ROBIN S.R.L.", "Robin Srl", sitoPagina: "https://robin.example", paese: "IT", esito: CompanyResolver.SitoPaginaConfermato);

        Assert.True(c.Confidence >= CompanyResolver.Confident);
        Assert.Contains("sito_pagina_conferma_piva", c.Reasons);
    }

    [Fact]
    public void AltraPivaSulSitoDellaPagina_PaginaDiUnAltraAzienda()
    {
        var c = Valuta("ROBIN S.R.L.", "ROBIN S.R.L.", "Robin Srl", sitoPagina: "https://robin.example", paese: "IT", citta: "Busto Arsizio",
            ctx: new("Busto Arsizio", "VA"), esito: CompanyResolver.SitoPaginaAltraAzienda);

        Assert.True(c.Confidence < CompanyResolver.Uncertain);
        Assert.Contains("sito_pagina_altra_piva", c.Reasons);
    }

    [Fact]
    public void NomeESedeSulSitoDellaPagina_PropostaAlta_MaNonConfident()
    {
        var c = Valuta("KITE LABS S.R.L.", "KITE LABS S.R.L.", "Kite Labs", sitoPagina: "https://kitelabs.example", paese: "IT", esito: CompanyResolver.SitoPaginaNomeESede);

        Assert.InRange(c.Confidence, 0.72, 0.78);
    }

    [Fact]
    public void DominioDellaPaginaGiaUsatoDallAzienda_ValeComeDominio()
    {
        // Il sito in anagrafica manca, ma le email dei contatti sono @kitelabs.it e la pagina dichiara kitelabs.it.
        var c = Valuta("KITE LABS S.R.L.", "KITE LABS S.R.L.", "Kite Labs", sitoPagina: "https://www.kitelabs.it", paese: "IT",
            ctx: new("Jesi", "AN", ["https://kitelabs.it/"]));

        Assert.Contains("dominio_noto", c.Reasons);
        Assert.True(c.Confidence >= 0.90);
    }

    [Fact]
    public async Task LaPivaSulSitoDellaPagina_NonSubisceIlTettoDelSitoNonConfermato()
    {
        const string pagina = """<html><head><title>KITE LABS S.R.L. | LinkedIn</title></head><body><code>{"included":[{"entityUrn":"urn:li:fsd_company:5","name":"KITE LABS S.R.L.","websiteUrl":"https://kitelabs.example"}]}</code></body></html>""";
        var org = """{"elements":[{"name":"KITE LABS S.R.L.","universalName":"kite-labs","headquarter":{"country":"IT","city":"Ancona"}}]}""";
        var f = new FakeLinkedIn(u =>
            u.Contains("/voyager/api/organization/companies") ? new HttpRisposta(200, u, org)
            : u.Contains("/company/kite-labs/") ? new HttpRisposta(200, u, pagina)
            : new HttpRisposta(404, u, ""));
        var interrogati = new List<string>();
        Task<string> Conferma(string sito, CancellationToken _) { interrogati.Add(sito); return Task.FromResult(CompanyResolver.SitoPaginaConfermato); }
        var res = await new CompanyResolver(new LinkedInSession(f, TimeSpan.Zero, TimeSpan.Zero))
            .ResolveAsync("KITE LABS S.R.L.", "KITE LABS S.R.L.", [], _ => Task.FromResult<IReadOnlyList<string>>(["kite-labs"]),
                CompanyResolver.TettoSitoNonConfermato, "IT", confermaSito: Conferma);

        Assert.Equal(["https://kitelabs.example"], interrogati);
        Assert.Equal("confident", res.Status);
        Assert.True(res.Best!.Confidence >= 0.93);
    }

    // ---- flusso completo

    private const string PaginaConNome = """<html><head><title>{0} | LinkedIn</title></head><body><code>{{"included":[{{"entityUrn":"urn:li:fsd_company:{1}","name":"{0}"}}]}}</code></body></html>""";

    [Fact]
    public async Task LaRicercaWebSbagliata_NonImpedisceLaRicercaInterna()
    {
        // Il web restituisce una pagina qualsiasi (un'altra azienda): prima bastava questo per non cercare oltre.
        var altra = string.Format(PaginaConNome, "Tutt'Altra Azienda Spa", "111");
        var serp = """<a class="x" href="https://www.linkedin.com/company/giusta-srl/">GIUSTA S.R.L.</a>""";
        var giusta = string.Format(PaginaConNome, "GIUSTA S.R.L.", "222");
        var org = """{"elements":[{"name":"GIUSTA S.R.L.","universalName":"giusta-srl","headquarter":{"country":"IT","city":"Torino","geographicArea":"TO"}}]}""";
        var f = new FakeLinkedIn(u =>
            u.Contains("/search/results/companies/") ? new HttpRisposta(200, u, serp)
            : u.Contains("/voyager/api/organization/companies") ? new HttpRisposta(200, u, u.Contains("giusta") ? org : """{"elements":[]}""")
            : u.Contains("/company/altra-azienda/") ? new HttpRisposta(200, u, altra)
            : u.Contains("/company/giusta-srl/") ? new HttpRisposta(200, u, giusta)
            : new HttpRisposta(404, u, ""));
        var res = await new CompanyResolver(new LinkedInSession(f, TimeSpan.Zero, TimeSpan.Zero))
            .ResolveAsync("GIUSTA S.R.L.", "GIUSTA S.R.L.", [], _ => Task.FromResult<IReadOnlyList<string>>(["altra-azienda"]),
                null, "IT", contesto: new("Torino", "TO"));

        Assert.NotNull(res.Best);
        Assert.Equal("https://www.linkedin.com/company/giusta-srl/", res.Best!.LinkedInUrl);
        Assert.Contains("sede_coincide", res.Best.Reasons);
    }

    [Fact]
    public async Task LaCapogruppoEsteraLinkataDalSito_NonDiventaLaPagina()
    {
        // Il footer linka la casa madre americana: la sede (US) la scarta e si prosegue con la pagina italiana.
        var madre = string.Format(PaginaConNome, "Aras Corporation", "1");
        var italiana = string.Format(PaginaConNome, "Aras Software", "2");
        var orgMadre = """{"elements":[{"name":"Aras Corporation","universalName":"aras-corp","headquarter":{"country":"US","city":"Andover"}}]}""";
        var orgItaliana = """{"elements":[{"name":"Aras Software","universalName":"aras-software","headquarter":{"country":"IT","city":"Legnano"}}],"website":"x"}""";
        var f = new FakeLinkedIn(u =>
            u.Contains("/voyager/api/organization/companies") ? new HttpRisposta(200, u, u.Contains("aras-corp") ? orgMadre : orgItaliana)
            : u.Contains("/company/aras-corp/") ? new HttpRisposta(200, u, madre)
            : u.Contains("/company/aras-software/") ? new HttpRisposta(200, u, italiana)
            : new HttpRisposta(404, u, ""));
        var res = await new CompanyResolver(new LinkedInSession(f, TimeSpan.Zero, TimeSpan.Zero))
            .ResolveAsync("https://www.aras-software.example", "ARAS SOFTWARE S.R.L.", ["aras-corp", "aras-software"], null, null, "IT");

        Assert.Equal("https://www.linkedin.com/company/aras-software/", res.Best!.LinkedInUrl);
    }
}
