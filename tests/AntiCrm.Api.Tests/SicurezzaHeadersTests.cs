using AntiCrm.Api.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;

namespace AntiCrm.Api.Tests;

/// <summary>CSP e header di sicurezza: valgono per l'app sotto /app, non per il sito pubblico né per l'API.</summary>
public class SicurezzaHeadersTests(SitoApp app) : IClassFixture<SitoApp>
{
    private HttpClient Client() => app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private static string? Csp(HttpResponseMessage r) =>
        r.Headers.TryGetValues("Content-Security-Policy", out var v) ? v.Single() : null;

    [Theory]
    [InlineData("/app/")]
    [InlineData("/app/aziende/12")]
    [InlineData("/app/assets/x.js")]
    public async Task L_app_ha_la_CSP_e_gli_header_di_base(string percorso)
    {
        var r = await Client().GetAsync(percorso);

        var csp = Csp(r);
        Assert.NotNull(csp);
        Assert.Contains("script-src 'self'", csp);
        Assert.Contains("img-src 'self' data: blob:", csp);
        Assert.Contains("frame-ancestors 'none'", csp);
        Assert.DoesNotContain("unsafe-eval", csp);
        Assert.Equal("nosniff", r.Headers.GetValues("X-Content-Type-Options").Single());
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/privacy/")]
    [InlineData("/api/health")]
    public async Task Sito_pubblico_e_API_non_hanno_la_CSP_dell_app(string percorso)
    {
        Assert.Null(Csp(await Client().GetAsync(percorso)));
    }

    [Fact]
    public void Gli_host_delle_immagini_si_normalizzano_e_quelli_troppo_larghi_si_scartano()
    {
        var host = SicurezzaHeaders.HostImmagini("cdn.Esempio.it, https://*.loghi.example.com:8443 http://img.local.test * https: data: evil.com;script-src x 'unsafe-inline'");

        Assert.Equal(["https://cdn.esempio.it", "https://*.loghi.example.com:8443", "http://img.local.test", "https://evil.com"], host);
        Assert.Contains("img-src 'self' data: blob: https://cdn.esempio.it", SicurezzaHeaders.Policy(host));
        Assert.Empty(SicurezzaHeaders.HostImmagini(null));
    }
}
