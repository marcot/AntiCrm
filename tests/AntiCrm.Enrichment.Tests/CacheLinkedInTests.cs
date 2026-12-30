using AntiCrm.Enrichment.Http;
using AntiCrm.Enrichment.LinkedIn;

namespace AntiCrm.Enrichment.Tests;

/// <summary>Cache persistente delle risposte LinkedIn, con durata per tipo di URL.</summary>
public class CacheLinkedInTests
{
    private sealed class CacheFinta : ILinkedInCacheStore
    {
        public Dictionary<string, (string Corpo, TimeSpan Validita)> Righe { get; } = [];
        public bool Guasta { get; set; }

        public Task<string?> LeggiAsync(string chiave, CancellationToken ct)
        {
            if (Guasta) throw new InvalidOperationException("db giù");
            return Task.FromResult(Righe.TryGetValue(chiave, out var r) ? r.Corpo : null);
        }

        public Task ScriviAsync(string chiave, string url, string corpo, TimeSpan validita, CancellationToken ct)
        {
            if (Guasta) throw new InvalidOperationException("db giù");
            Righe[chiave] = (corpo, validita);
            return Task.CompletedTask;
        }
    }

    private static LinkedInSession Sessione(FakeLinkedIn f, ILinkedInCacheStore cache) =>
        new(f, TimeSpan.Zero, TimeSpan.Zero, cacheStore: cache);

    [Theory]
    [InlineData("https://www.linkedin.com/voyager/api/voyagerOrganizationDashCompanies?q=universalName&universalName=x", 90)]
    [InlineData("https://www.linkedin.com/voyager/api/organization/companies?q=universalName&universalName=x", 90)]
    [InlineData("https://www.linkedin.com/company/insoft/", 30)]
    [InlineData("https://www.linkedin.com/company/insoft/about/", 30)]
    [InlineData("https://www.linkedin.com/company/insoft/people/", 7)]
    [InlineData("https://www.linkedin.com/voyager/api/search/dash/clusters?q=all", 3)]
    [InlineData("https://www.linkedin.com/search/results/companies/?keywords=x", 3)]
    [InlineData("https://www.linkedin.com/voyager/api/identity/dash/profiles?q=memberIdentity&memberIdentity=x", 2)]
    [InlineData("https://www.linkedin.com/in/ugo-gallini/", 2)]
    public void Validita_PerTipoDiUrl(string url, int giorni) => Assert.Equal(TimeSpan.FromDays(giorni), ValiditaCacheLinkedIn.Per(url));

    [Theory]
    [InlineData("https://www.linkedin.com/feed/")]
    [InlineData("https://www.linkedin.com/company/insoft/jobs/")]
    public void Validita_UrlNonRiconosciutiNonSiSalvano(string url) => Assert.Null(ValiditaCacheLinkedIn.Per(url));

    [Fact]
    public async Task UnaSecondaSessione_LeggeDallaCachePersistente()
    {
        var cache = new CacheFinta();
        var f1 = new FakeLinkedIn(u => new HttpRisposta(200, u, "<html>insoft</html>"));
        Assert.Equal("<html>insoft</html>", await Sessione(f1, cache).GetHtmlAsync("/company/insoft/"));
        Assert.Equal(ValiditaCacheLinkedIn.PaginaAzienda, Assert.Single(cache.Righe).Value.Validita);

        // Un riavvio (nuova sessione, cache in memoria vuota) non rifà la richiesta.
        var f2 = new FakeLinkedIn(u => new HttpRisposta(500, u, ""));
        var s2 = Sessione(f2, cache);
        Assert.Equal("<html>insoft</html>", await s2.GetHtmlAsync("/company/insoft/"));
        Assert.Empty(f2.Richieste);
        Assert.Equal(1, s2.CacheHitsPersistenti);
    }

    [Fact]
    public async Task Json_ValidoSiSalva_NonJsonNo()
    {
        var cache = new CacheFinta();
        var url = "/voyager/api/organization/companies?q=universalName&universalName=x";
        var ok = Sessione(new FakeLinkedIn(u => new HttpRisposta(200, u, "{\"a\":1}")), cache);
        using (await ok.GetJsonAsync(url)) { }
        Assert.True(cache.Righe.ContainsKey("json https://www.linkedin.com" + url));

        var cache2 = new CacheFinta();
        var ko = Sessione(new FakeLinkedIn(u => new HttpRisposta(200, u, "<html>muro</html>")), cache2);
        await Assert.ThrowsAsync<LinkedInException>(() => ko.GetJsonAsync(url));
        Assert.Empty(cache2.Righe);
    }

    [Fact]
    public async Task Pagina404_NonSiSalva()
    {
        var cache = new CacheFinta();
        Assert.Equal("", await Sessione(new FakeLinkedIn(u => new HttpRisposta(404, u, "")), cache).GetHtmlAsync("/company/x/", allow404: true));
        Assert.Empty(cache.Righe);
    }

    [Fact]
    public async Task UrlNonRiconosciuto_NonSiSalva()
    {
        var cache = new CacheFinta();
        await Sessione(new FakeLinkedIn(u => new HttpRisposta(200, u, "ok")), cache).GetHtmlAsync("/feed/");
        Assert.Empty(cache.Righe);
    }

    [Fact]
    public async Task ProvaDiagnostica_NonUsaLeCache()
    {
        var cache = new CacheFinta();
        var f = new FakeLinkedIn(u => new HttpRisposta(200, u, "<html>microsoft</html>"));
        var s = Sessione(f, cache);
        await s.ProvaAsync();
        await s.ProvaAsync();
        // Ogni prova legge la pagina di controllo e la ricerca interna, sempre dalla rete.
        Assert.Equal(4, f.Richieste.Count);
        Assert.Equal(2, f.Richieste.Count(u => u.Contains("/company/microsoft/")));
        Assert.Empty(cache.Righe);
    }

    /// <summary>
    /// Caso reale (job #4241, 2026-11-25): la pagina aziendale si leggeva ma la ricerca interna rispondeva 302 non
    /// risolto, e la Diagnostica dava il cookie per buono. Ora la prova fallisce e dice di rinnovare il cookie.
    /// </summary>
    [Fact]
    public async Task ProvaDiagnostica_RicercaInRedirect_Fallisce()
    {
        var f = new FakeLinkedIn(u => u.Contains("/search/results/")
            ? new HttpRisposta(302, u, "")
            : new HttpRisposta(200, u, "<html>microsoft</html>"));
        var s = Sessione(f, new CacheFinta());

        var ex = await Assert.ThrowsAsync<LinkedInException>(() => s.ProvaAsync());

        Assert.Contains("ricerca interna", ex.Message);
        Assert.Contains("li_at", ex.Message);
        Assert.Contains("302", ex.Message);
    }

    [Fact]
    public async Task CacheGuasta_SiVaInRete()
    {
        var cache = new CacheFinta { Guasta = true };
        var f = new FakeLinkedIn(u => new HttpRisposta(200, u, "<html>insoft</html>"));
        Assert.Equal("<html>insoft</html>", await Sessione(f, cache).GetHtmlAsync("/company/insoft/"));
        Assert.Single(f.Richieste);
    }
}

/// <summary>Ogni richiesta di rete si conta per tipo; le letture dalle cache no.</summary>
public class ConteggioRichiesteLinkedInTests
{
    [Theory]
    [InlineData("https://www.linkedin.com/voyager/api/search/dash/clusters?q=all", TipiRichiestaLinkedIn.Ricerca)]
    [InlineData("https://www.linkedin.com/search/results/companies/?keywords=x", TipiRichiestaLinkedIn.Ricerca)]
    [InlineData("https://www.linkedin.com/voyager/api/identity/dash/profiles?q=memberIdentity", TipiRichiestaLinkedIn.Profilo)]
    [InlineData("https://www.linkedin.com/in/ugo/", TipiRichiestaLinkedIn.Profilo)]
    [InlineData("https://www.linkedin.com/company/insoft/", TipiRichiestaLinkedIn.Altra)]
    public void Tipo_DallUrl(string url, string tipo) => Assert.Equal(tipo, TipiRichiestaLinkedIn.Di(url));

    [Fact]
    public async Task SiContanoLeRichiesteDiRete_NonLeCache()
    {
        var contate = new List<string>();
        var f = new FakeLinkedIn(u => u.Contains("/in/") ? new HttpRisposta(429, u, "") : new HttpRisposta(200, u, "<html/>"));
        var s = new LinkedInSession(f, TimeSpan.Zero, TimeSpan.Zero) { RichiestaFatta = (t, _) => { contate.Add(t); return Task.CompletedTask; } };
        await s.GetHtmlAsync("/company/insoft/");
        await s.GetHtmlAsync("/company/insoft/"); // dalla cache in memoria
        // Anche una richiesta respinta (429) è arrivata a LinkedIn e conta.
        await Assert.ThrowsAsync<LinkedInBlockedException>(() => s.GetHtmlAsync("/in/ugo/"));
        Assert.Equal([TipiRichiestaLinkedIn.Altra, TipiRichiestaLinkedIn.Profilo], contate);
    }

    [Fact]
    public async Task UnaRichiestaInTimeout_ContaComunque()
    {
        var contate = new List<string>();
        var f = new FakeLinkedIn(u => throw new TimeoutException("nessuna risposta"));
        var s = new LinkedInSession(f, TimeSpan.Zero, TimeSpan.Zero) { RichiestaFatta = (t, _) => { contate.Add(t); return Task.CompletedTask; } };
        await Assert.ThrowsAsync<LinkedInException>(() => s.GetHtmlAsync("/in/ugo/"));
        Assert.Equal([TipiRichiestaLinkedIn.Profilo], contate);
    }

    [Fact]
    public async Task UnContatoreGuasto_NonRompeLaLettura()
    {
        var f = new FakeLinkedIn(u => new HttpRisposta(200, u, "<html/>"));
        var s = new LinkedInSession(f, TimeSpan.Zero, TimeSpan.Zero) { RichiestaFatta = (_, _) => throw new InvalidOperationException("db giù") };
        Assert.Equal("<html/>", await s.GetHtmlAsync("/company/insoft/"));
    }
}
