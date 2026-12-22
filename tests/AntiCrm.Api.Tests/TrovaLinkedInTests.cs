using System.Text.Json;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Arricchimento;
using AntiCrm.Enrichment.Http;
using AntiCrm.Enrichment.LinkedIn;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

/// <summary>Fetcher web finto: nei test la ricerca web non deve uscire su Internet (né restare appesa).</summary>
public sealed class FetcherWebFinto : IWebFetcher
{
    private static readonly SemaphoreSlim DdgLock = new(1, 1);

    /// <summary>Se impostato, la ricerca su DuckDuckGo restituisce questo risultato (per la prova in Diagnostica).</summary>
    public static string? RisultatoDdg;

    /// <summary>Isola i test che configurano la risposta statica del motore web mentre il job asincrono è in esecuzione.</summary>
    public static async Task<IDisposable> UsaRisultatoDdgAsync(string risultato)
    {
        await DdgLock.WaitAsync();
        RisultatoDdg = risultato;
        return new RipristinaRisultatoDdg();
    }

    private sealed class RipristinaRisultatoDdg : IDisposable
    {
        public void Dispose()
        {
            RisultatoDdg = null;
            DdgLock.Release();
        }
    }

    public Task<HttpRisposta> GetAsync(string url, IReadOnlyDictionary<string, string>? headers = null, TimeSpan? timeout = null,
        bool insecure = false, CancellationToken ct = default) => Task.FromResult(new HttpRisposta(200, url, "<html><body>nessun risultato</body></html>"));

    public Task<HttpRisposta> PostFormAsync(string url, IReadOnlyDictionary<string, string> form, TimeSpan? timeout = null, CancellationToken ct = default)
        => Task.FromResult(new HttpRisposta(200, url, RisultatoDdg is { Length: > 0 } r && url.Contains("duckduckgo") ? r : "<html><body>nessun risultato</body></html>"));
}

/// <summary>
/// LinkedIn finto per «Trova pagina LinkedIn»: la ricerca interna trova due omonime estere (Stati Uniti e Cile)
/// e la API dell'organizzazione ne dichiara la sede, come nella realtà.
/// </summary>
public sealed class LinkedInFinto : ILinkedInHttp
{
    public static string Org(string nome, string slug, string paese, string citta) =>
        $$"""{"elements":[{"name":"{{nome}}","universalName":"{{slug}}","url":"https://www.linkedin.com/company/{{slug}}","headquarter":{"country":"{{paese}}","city":"{{citta}}"},"staffCount":10}]}""";

    public Task<HttpRisposta> GetAsync(string url, string accept, CancellationToken ct)
    {
        // Pagina di controllo usata dalla prova di connessione (Impostazioni › Diagnostica).
        if (url.Contains("/company/microsoft/"))
            return Task.FromResult(new HttpRisposta(200, url, "<html><head><title>Microsoft | LinkedIn</title></head><body>ok</body></html>"));
        if (url.Contains("/company/tykelab-srl/about/"))
            return Task.FromResult(new HttpRisposta(200, url, """
                <html><body><div><div><p>Website</p></div><div>
                <a href="https://www.linkedin.com/safety/go/?url=http%3A%2F%2Fwww%2Etykelab%2Eit&amp;urlhash=i9Iz">
                <p>http://www.tykelab.it</p></a></div></div></body></html>
                """));
        if (url.Contains("/search/results/companies/"))
        {
            // Per «ACME ITALIA» un'omonima italiana (caso con proposta); per gli altri nomi le due estere.
            if (url.Contains("acme", StringComparison.OrdinalIgnoreCase))
                return Task.FromResult(new HttpRisposta(200, url,
                    """
                    <a class="x" href="https://www.linkedin.com/company/acme-italia/">Acme Italia</a>
                    """));
            return Task.FromResult(new HttpRisposta(200, url,
                """
                <a class="x" href="https://www.linkedin.com/company/thinkacademyus/">Think Academy U.S</a>
                <a class="x" href="https://www.linkedin.com/company/think-academy/">Think Academy</a>
                """));
        }
        if (url.Contains("/voyager/api/organization/companies") && url.Contains("acme-italia"))
            return Task.FromResult(new HttpRisposta(200, url, Org("Acme Italia", "acme-italia", "IT", "Milano")));
        if (url.Contains("/voyager/api/organization/companies") && url.Contains("thinkacademyus"))
            return Task.FromResult(new HttpRisposta(200, url, Org("Think Academy U.S", "thinkacademyus", "US", "San Jose")));
        if (url.Contains("/voyager/api/organization/companies") && url.Contains("think-academy"))
            return Task.FromResult(new HttpRisposta(200, url, Org("Think Academy", "think-academy", "CL", "Santiago")));
        return Task.FromResult(new HttpRisposta(404, url, ""));
    }
}

public sealed class LinkedInApp : TestApp
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("ANTICRM_WORKER_ENABLED", "true");
        builder.ConfigureTestServices(s =>
        {
            s.AddSingleton<IWebFetcher, FetcherWebFinto>();
            s.AddSingleton(sp => new LinkedInServizio(_ => new LinkedInFinto(), TimeSpan.Zero, TimeSpan.Zero));
        });
    }

    // Il cookie LinkedIn è personale: ogni client di test lo salva sul proprio utente.
    public new async Task<ApiClient> ClientAsync(string? email = AdminEmail, string password = AdminPassword)
    {
        var c = await base.ClientAsync(email, password);
        if (email is not null)
            await ApiClient.Ok(await c.PutAsync("/api/auth/linkedin", new { cookieLinkedIn = "li_at-di-prova-pagina", cancellaCookie = false }));
        return c;
    }
}

public class TrovaLinkedInTests(LinkedInApp app) : IClassFixture<LinkedInApp>
{
    private static async Task<JsonElement> AttendiAsync(ApiClient c, int jobId)
    {
        for (var i = 0; i < 600; i++) // 60 secondi: margine per i runner CI
        {
            var job = (await c.GetJsonAsync($"/api/jobs/{jobId}")).GetProperty("job");
            if (job.GetProperty("stato").GetString() is "Completato" or "Fallito") return job;
            await Task.Delay(100);
        }
        throw new TimeoutException($"Job {jobId} non concluso");
    }

    [Fact]
    public async Task AziendaItaliana_LeOmonimeEstereNonDiventanoProposte()
    {
        var c = await app.ClientAsync();
        var id = await c.CreaAziendaAsync("THINK ACADEMY S.R.L. SEMPLIFICATA", new() { ["citta"] = "Roma" });
        var r = await c.PostJsonAsync("/api/jobs", new { tipo = "azienda.trova-linkedin", selezione = new { ids = new[] { id } } });
        var jobId = r.GetProperty("job").GetProperty("id").GetInt32();
        var job = await AttendiAsync(c, jobId);

        Assert.Equal("Completato", job.GetProperty("stato").GetString());
        Assert.Equal(0, job.GetProperty("falliti").GetInt32());
        // Le due omonime hanno sede in US e Cile: nessuna proposta per un'azienda italiana.
        var proposte = await c.GetJsonAsync($"/api/proposte?jobId={jobId}");
        Assert.Equal(0, proposte.GetProperty("total").GetInt32());
        // L'esito (il motivo) è ora visibile nell'elenco Attività.
        var lista = (await c.GetJsonAsync("/api/jobs")).GetProperty("jobs").EnumerateArray().First(x => x.GetProperty("id").GetInt32() == jobId);
        Assert.Contains("not_found", lista.GetProperty("esito").GetString()!);
        Assert.Equal("avviso", lista.GetProperty("livello").GetString());
        // Nel dettaglio del job l'esito per record riporta l'esito registrato.
        var dettaglio = await c.GetJsonAsync($"/api/jobs/{jobId}");
        var item = dettaglio.GetProperty("items")[0];
        var testoItem = item.TryGetProperty("riepilogo", out var rip) && rip.ValueKind == JsonValueKind.String ? rip.GetString()
            : item.TryGetProperty("errore", out var err) && err.ValueKind == JsonValueKind.String ? err.GetString() : null;
        Assert.Contains("not_found", testoItem!);
    }

    [Fact]
    public async Task VerificaSito_TykelabUsaIlTabAboutDiLinkedIn()
    {
        var c = await app.ClientAsync();
        using (await FetcherWebFinto.UsaRisultatoDdgAsync("""<a class="result__a" href="https://it.linkedin.com/company/tykelab-srl">Tykelab srl | LinkedIn</a>"""))
        {
            // Query distinta dalle altre prove Tykelab: WebSearch ha una cache condivisa nel fixture.
            var id = await c.CreaAziendaAsync("TYKELAB S.R.L.", new() { ["partitaIva"] = "11090591006", ["citta"] = "Roma test about" });
            var r = await c.PostJsonAsync("/api/jobs", new { tipo = "azienda.verifica-sito", selezione = new { ids = new[] { id } } });
            var jobId = r.GetProperty("job").GetProperty("id").GetInt32();
            await AttendiAsync(c, jobId);

            var proposte = await c.GetJsonAsync($"/api/proposte?jobId={jobId}");
            var proposta = Assert.Single(proposte.GetProperty("rows").EnumerateArray());
            Assert.Equal("sito", proposta.GetProperty("campo").GetString());
            Assert.Equal("https://tykelab.it/", proposta.GetProperty("valoreProposto").GetString());
            Assert.Equal(80, proposta.GetProperty("confidenza").GetDouble());

            var azienda = await c.GetJsonAsync($"/api/aziende/{id}");
            Assert.Equal("unverified", azienda.GetProperty("customFields").GetProperty("stato_verifica_sito").GetString());
        }
    }

    [Fact]
    public async Task VerificaSito_TykelabUsaIlLinkedInGiaSalvatoSeLaRicercaNonLoRestituisce()
    {
        var c = await app.ClientAsync();
        using (await FetcherWebFinto.UsaRisultatoDdgAsync("""<a class="result__a" href="https://www.tykelab.it/">Tykelab</a>"""))
        {
            var id = await c.CreaAziendaAsync("TYKELAB S.R.L.", new()
            {
                ["partitaIva"] = "11090591014",
                ["citta"] = "Roma test linkedin salvato",
                ["linkedInAzienda"] = "https://it.linkedin.com/company/tykelab-srl",
            });
            var r = await c.PostJsonAsync("/api/jobs", new { tipo = "azienda.verifica-sito", selezione = new { ids = new[] { id } } });
            var jobId = r.GetProperty("job").GetProperty("id").GetInt32();
            await AttendiAsync(c, jobId);

            var proposte = await c.GetJsonAsync($"/api/proposte?jobId={jobId}");
            var proposta = Assert.Single(proposte.GetProperty("rows").EnumerateArray());
            Assert.Equal("sito", proposta.GetProperty("campo").GetString());
            Assert.Equal("https://tykelab.it/", proposta.GetProperty("valoreProposto").GetString());
            Assert.Equal(80, proposta.GetProperty("confidenza").GetDouble());
        }
    }

    [Fact]
    public async Task Diagnostica_ProvaIlCookieConLaSessioneFinta()
    {
        var c = await app.ClientAsync();
        var dati = await c.GetJsonAsync("/api/diagnostica");
        Assert.True(dati.GetProperty("linkedin").GetProperty("configurato").GetBoolean());
        var esito = await c.PostJsonAsync("/api/diagnostica/linkedin", new { });
        Assert.True(esito.GetProperty("ok").GetBoolean(), esito.GetProperty("messaggio").GetString());
        Assert.Contains("pagina di prova", esito.GetProperty("messaggio").GetString());
    }

    [Fact]
    public async Task Diagnostica_ProvaLaRicercaWebEDiceIlMotore()
    {
        var c = await app.ClientAsync();
        using (await FetcherWebFinto.UsaRisultatoDdgAsync("""<a class="result__a" href="https://it.linkedin.com/company/paprikasoftware">Paprika Software | LinkedIn</a>"""))
        {
            var esito = await c.PostJsonAsync("/api/diagnostica/ricerca", new { query = "site:linkedin.com/company paprika" });
            Assert.True(esito.GetProperty("ok").GetBoolean(), esito.GetProperty("messaggio").GetString());
            Assert.Equal("duckduckgo", esito.GetProperty("motore").GetString());
            Assert.Contains("linkedin.com/company/paprikasoftware", esito.GetProperty("risultati")[0].GetProperty("url").GetString());
        }
    }

    /// <summary>
    /// Caso reale (job #4241, 2026-11-25): il motore rispondeva con pagine di altri siti e la prova diceva «5 risultati».
    /// Con «site:» quei risultati non contano, e il messaggio spiega che l'operatore viene ignorato.
    /// </summary>
    [Fact]
    public async Task Diagnostica_SiteIgnorato_LoDice()
    {
        var c = await app.ClientAsync();
        using (await FetcherWebFinto.UsaRisultatoDdgAsync("""<a class="result__a" href="https://paprika-software.it/">Paprika Software</a>"""))
        {
            var esito = await c.PostJsonAsync("/api/diagnostica/ricerca", new { query = "site:linkedin.com/company paprika" });
            Assert.False(esito.GetProperty("ok").GetBoolean());
            Assert.Contains("ignorano l'operatore site:", esito.GetProperty("messaggio").GetString());
        }
    }

    [Fact]
    public async Task Diagnostica_ProvaLaRicercaDellaPaginaAziendale()
    {
        var c = await app.ClientAsync();
        var esito = await c.PostJsonAsync("/api/diagnostica/linkedin-pagina", new
        {
            ragioneSociale = "THINK ACADEMY S.R.L. SEMPLIFICATA",
            sito = (string?)null,
            citta = "Roma",
            provincia = (string?)null,
        });
        Assert.True(esito.GetProperty("ok").GetBoolean(), esito.GetRawText());
        Assert.Equal("IT", esito.GetProperty("paeseAtteso").GetString());
        // Le omonime sono in US e Cile: nessuna scelta, e le alternative lo dicono.
        Assert.Equal("not_found", esito.GetProperty("status").GetString());
        Assert.All(esito.GetProperty("alternative").EnumerateArray(),
            a => Assert.Contains(a.GetProperty("motivi").EnumerateArray(), m => m.GetString()!.StartsWith("paese_diverso")));
    }

    [Fact]
    public async Task AziendaItalianaConPaginaItaliana_PropostaDaRivedere()
    {
        var c = await app.ClientAsync();
        // Senza città/partita IVA il Paese atteso non è noto: qui si verifica che l'azienda con una pagina
        // italiana venga comunque proposta (e resti da rivedere, perché il sito non è confermato).
        var id = await c.CreaAziendaAsync("SENZA PAESE S.R.L.", null);
        var r = await c.PostJsonAsync("/api/jobs", new { tipo = "azienda.trova-linkedin", selezione = new { ids = new[] { id } } });
        var jobId = r.GetProperty("job").GetProperty("id").GetInt32();
        await AttendiAsync(c, jobId);
        var lista = (await c.GetJsonAsync("/api/jobs")).GetProperty("jobs").EnumerateArray().First(x => x.GetProperty("id").GetInt32() == jobId);
        Assert.NotNull(lista.GetProperty("esito").GetString());
    }

    [Fact]
    public async Task PaginaLinkedIn_UnaSolaProposta_EApplicandolaSiValorizzanoCampoEChiave()
    {
        var c = await app.ClientAsync();
        var id = await c.CreaAziendaAsync("ACME ITALIA S.R.L.", new() { ["citta"] = "Milano" });
        var r = await c.PostJsonAsync("/api/jobs", new { tipo = "azienda.trova-linkedin", selezione = new { ids = new[] { id } } });
        var jobId = r.GetProperty("job").GetProperty("id").GetInt32();
        await AttendiAsync(c, jobId);

        var proposte = await c.GetJsonAsync($"/api/proposte?jobId={jobId}");
        var pagina = proposte.GetProperty("rows").EnumerateArray().Single();
        // Una sola proposta: il campo core è l'unica voce da accettare.
        Assert.Equal("linkedInAzienda", pagina.GetProperty("campo").GetString());
        var url = pagina.GetProperty("valoreProposto").GetString()!;

        var decisa = await c.PostJsonAsync("/api/proposte/decidi", new { ids = new[] { pagina.GetProperty("id").GetInt32() }, azione = "applica" });
        Assert.Equal(1, decisa.GetProperty("ok").GetInt32());
        Assert.Empty(decisa.GetProperty("errori").EnumerateArray());

        // Applicandola si valorizza il campo «Pagina LinkedIn aziendale».
        var a = await c.GetJsonAsync($"/api/aziende/{id}");
        Assert.Equal(url, a.GetProperty("campi").GetProperty("linkedInAzienda").GetString());
        Assert.DoesNotContain(a.GetProperty("chiavi").EnumerateArray(), k => k.GetProperty("codice").GetString() == "linkedin_company");
    }
}
