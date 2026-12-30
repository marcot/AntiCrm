using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

/// <summary>Un sito pubblico e un'app finti in una cartella temporanea, al posto di wwwroot.</summary>
public sealed class SitoApp : TestApp
{
    private readonly string _web = Path.Combine(Path.GetTempPath(), "anticrm-tests-web", Guid.NewGuid().ToString("N"));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        void Scrivi(string percorso, string contenuto)
        {
            var f = Path.Combine(_web, percorso);
            Directory.CreateDirectory(Path.GetDirectoryName(f)!);
            File.WriteAllText(f, contenuto);
        }
        Scrivi("index.html", "<html>SITO-LANDING</html>");
        Scrivi("privacy/index.html", "<html>SITO-PRIVACY</html>");
        Scrivi("404.html", "<html>SITO-NON-TROVATO</html>");
        Scrivi("robots.txt", "User-agent: *\nDisallow: /app/");
        Scrivi("app/index.html", "<html>APP-SPA</html>");
        Scrivi("app/assets/x.js", "console.log('app')");
        builder.UseWebRoot(_web);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        try { Directory.Delete(_web, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

/// <summary>Rotte del sito pubblico e dell'app: il sito alla radice, l'app sotto /app, l'API sotto /api.</summary>
public class SitoPubblicoTests(SitoApp app) : IClassFixture<SitoApp>
{
    private HttpClient Client() => app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private static async Task<string> Corpo(HttpResponseMessage r) => await r.Content.ReadAsStringAsync();

    [Fact]
    public async Task La_radice_e_la_landing_del_sito_e_non_si_indicizza_l_app()
    {
        var r = await Client().GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Contains("SITO-LANDING", await Corpo(r));
        Assert.False(r.Headers.Contains("X-Robots-Tag"));                     // il sito si indicizza
        Assert.Contains("Disallow: /app/", await Corpo(await Client().GetAsync("/robots.txt")));
    }

    [Fact]
    public async Task La_radice_con_il_cookie_di_sessione_rimanda_all_app()
    {
        var conCookie = new HttpRequestMessage(HttpMethod.Get, "/");
        conCookie.Headers.Add("Cookie", "anticrm.auth=qualcosa");
        var r = await Client().SendAsync(conCookie);
        Assert.Equal(HttpStatusCode.Found, r.StatusCode);                      // temporaneo: dipende dal cookie
        Assert.Equal("/app/", r.Headers.Location!.OriginalString);
        Assert.Contains("Cookie", r.Headers.Vary);

        // Senza cookie (o con un altro cookie) resta la landing, sempre con Vary: Cookie.
        var altro = new HttpRequestMessage(HttpMethod.Get, "/");
        altro.Headers.Add("Cookie", "anticrm.af=x");
        var landing = await Client().SendAsync(altro);
        Assert.Equal(HttpStatusCode.OK, landing.StatusCode);
        Assert.Contains("SITO-LANDING", await Corpo(landing));
        Assert.Contains("Cookie", landing.Headers.Vary);

        // Le altre pagine del sito non sono toccate: la privacy resta leggibile anche con la sessione.
        var privacy = new HttpRequestMessage(HttpMethod.Get, "/privacy/");
        privacy.Headers.Add("Cookie", "anticrm.auth=qualcosa");
        Assert.Equal(HttpStatusCode.OK, (await Client().SendAsync(privacy)).StatusCode);
    }

    [Fact]
    public async Task Le_cartelle_del_sito_si_aprono_con_la_barra_finale()
    {
        var senza = await Client().GetAsync("/privacy?x=1");
        Assert.Equal(HttpStatusCode.MovedPermanently, senza.StatusCode);
        Assert.Equal("/privacy/?x=1", senza.Headers.Location!.OriginalString);
        var con = await Client().GetAsync("/privacy/");
        Assert.Equal(HttpStatusCode.OK, con.StatusCode);
        Assert.Contains("SITO-PRIVACY", await Corpo(con));
    }

    [Theory]
    [InlineData("/sign-in", "/app/sign-in")]
    [InlineData("/sign-in?redirect=%2Faziende", "/app/sign-in?redirect=%2Faziende")]
    [InlineData("/reset-password?email=a%40b.it&token=XYZ&invito=1", "/app/reset-password?email=a%40b.it&token=XYZ&invito=1")]
    [InlineData("/forgot-password", "/app/forgot-password")]
    [InlineData("/companies/12", "/app/companies/12")]
    [InlineData("/setup/sharepoint?collegato=1", "/app/setup/sharepoint?collegato=1")]
    [InlineData("/objects/3/7", "/app/objects/3/7")]
    [InlineData("/activities", "/app/activities")]
    [InlineData("/suggestions?job=4", "/app/suggestions?job=4")]
    [InlineData("/403", "/app/403")]
    public async Task I_vecchi_indirizzi_dell_app_portano_sotto_app_conservando_la_query(string vecchio, string nuovo)
    {
        var r = await Client().GetAsync(vecchio);
        Assert.Equal(HttpStatusCode.Found, r.StatusCode);
        Assert.Equal(nuovo, r.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task Solo_le_letture_dei_vecchi_indirizzi_si_reindirizzano_e_l_API_non_si_tocca()
    {
        var post = await Client().PostAsync("/sign-in", new StringContent(""));
        Assert.NotEqual(HttpStatusCode.Found, post.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Client().GetAsync("/api/health")).StatusCode);
        var api = await Client().GetAsync("/api/non-esiste");
        Assert.Equal(HttpStatusCode.NotFound, api.StatusCode);
        Assert.Equal("application/json", api.Content.Headers.ContentType!.MediaType);   // non una pagina HTML con stato 200
    }

    [Fact]
    public async Task L_app_vive_sotto_app_con_il_fallback_della_SPA_e_noindex()
    {
        var senza = await Client().GetAsync("/app");
        Assert.Equal(HttpStatusCode.MovedPermanently, senza.StatusCode);
        Assert.Equal("/app/", senza.Headers.Location!.OriginalString);

        foreach (var percorso in new[] { "/app/", "/app/aziende/12", "/app/sign-in", "/app/setup/sharepoint" })
        {
            var r = await Client().GetAsync(percorso);
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
            Assert.Contains("APP-SPA", await Corpo(r));
            Assert.Contains("noindex", r.Headers.GetValues("X-Robots-Tag").Single());
        }
        var js = await Client().GetAsync("/app/assets/x.js");
        Assert.Equal(HttpStatusCode.OK, js.StatusCode);
        Assert.Contains("console.log", await Corpo(js));
        Assert.Contains("noindex", js.Headers.GetValues("X-Robots-Tag").Single());
    }

    [Fact]
    public async Task Un_file_mancante_sotto_app_e_un_404_e_non_la_pagina_dell_app()
    {
        var r = await Client().GetAsync("/app/assets/non-c-e.js");
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        Assert.DoesNotContain("APP-SPA", await Corpo(r));
    }

    [Fact]
    public async Task Il_resto_e_la_pagina_404_del_sito_con_stato_404()
    {
        var r = await Client().GetAsync("/blog/qualcosa");
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        Assert.Contains("SITO-NON-TROVATO", await Corpo(r));
    }

    [Theory]
    [InlineData("//privacy")]
    [InlineData("//app")]
    [InlineData("//sign-in")]
    [InlineData("/%2Fprivacy")]
    [InlineData("/%5Cprivacy")]
    [InlineData("/sign-in%5Cevil.example")]
    public async Task I_redirect_non_producono_mai_un_indirizzo_di_un_altro_sito(string percorso)
    {
        var r = await Client().GetAsync(percorso);
        if (r.Headers.Location is { } l)
        {
            var testo = l.OriginalString;
            Assert.StartsWith("/", testo);
            Assert.False(testo.StartsWith("//") || testo.StartsWith("/\\"), $"Location pericolosa: {testo}");
            Assert.DoesNotContain("\\", testo);
            Assert.False(l.IsAbsoluteUri && l.Host != "localhost", testo);
        }
    }
}

/// <summary>Link brevi alle schede (<c>/c/3278</c>): reindirizzano all'app senza rivelare nulla del record.</summary>
public class LinkBreviTests(SitoApp app) : IClassFixture<SitoApp>
{
    private HttpClient Client() => app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    [Theory]
    [InlineData("/c/3278", "/app/contacts/3278")]
    [InlineData("/a/12", "/app/companies/12")]
    [InlineData("/j/7", "/app/jobs/7")]
    [InlineData("/o/attivita/4", "/app/objects/attivita/4")]
    public async Task IlLinkBreve_PortaAllaSchedaNellApp(string breve, string atteso)
    {
        var r = await Client().GetAsync(breve);

        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        Assert.Equal(atteso, r.Headers.Location!.OriginalString);
    }

    [Theory]
    [InlineData("/c/0")]
    [InlineData("/c/abc")]
    [InlineData("/o/..%2Fx/4")]
    [InlineData("/o/a.b/4")]
    public async Task IdOCodiceNonValidi_NonReindirizzano(string breve)
    {
        var r = await Client().GetAsync(breve);

        Assert.NotEqual(HttpStatusCode.Redirect, r.StatusCode);
    }
}
