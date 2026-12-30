using System.Net;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

namespace AntiCrm.Api.Tests;

public sealed class SessioneAutenticazioneApp : TestApp
{
    public OrologioSessione Orologio { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(s =>
        {
            s.ConfigureApplicationCookie(o => o.TimeProvider = Orologio);
            s.Configure<SecurityStampValidatorOptions>(o => o.TimeProvider = Orologio);
        });
    }

    public sealed class OrologioSessione : TimeProvider
    {
        private DateTimeOffset _ora = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => _ora;
        public void Avanza(TimeSpan intervallo) => _ora += intervallo;
    }
}

public class SessioneAutenticazioneTests(SessioneAutenticazioneApp app) : IClassFixture<SessioneAutenticazioneApp>
{
    [Theory]
    [InlineData(false, 8)]
    [InlineData(true, 30 * 24)]
    public async Task Login_CookieETicketRispettanoRicordami(bool ricordami, int ore)
    {
        var (_, cookie) = await LoginAsync(ricordami);
        var ticket = Ticket(cookie);

        Assert.Equal(ricordami, ticket.Properties.IsPersistent);
        Assert.Equal(TimeSpan.FromHours(ore), ticket.Properties.ExpiresUtc - ticket.Properties.IssuedUtc);
        Assert.Equal(ricordami, cookie.Expires.HasValue);
        if (ricordami) Assert.Equal(ticket.Properties.ExpiresUtc, cookie.Expires);
        Assert.True(cookie.HttpOnly);
        Assert.Equal(SameSiteMode.Lax, cookie.SameSite);
        Assert.Equal("/", cookie.Path.ToString());
    }

    [Theory]
    [InlineData(false, HttpStatusCode.Unauthorized)]
    [InlineData(true, HttpStatusCode.OK)]
    public async Task RiaperturaBrowser_ConservaSoloIlCookiePersistente(bool ricordami, HttpStatusCode atteso)
    {
        var (_, cookie) = await LoginAsync(ricordami);
        using var riaperto = app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        // Simula la chiusura del browser: si conserva solo il cookie con scadenza esplicita.
        if (cookie.Expires.HasValue)
            riaperto.DefaultRequestHeaders.Add("Cookie", $"{cookie.Name}={cookie.Value}");

        using var risposta = await riaperto.GetAsync("/api/auth/me");
        Assert.Equal(atteso, risposta.StatusCode);
    }

    [Theory]
    [InlineData(false, 9, HttpStatusCode.Unauthorized)]
    [InlineData(true, 9, HttpStatusCode.OK)]
    [InlineData(true, 13 * 24, HttpStatusCode.OK)]
    [InlineData(true, 31 * 24, HttpStatusCode.Unauthorized)]
    public async Task Inattivita_ScadenzaControllataAncheDalServer(bool ricordami, int ore, HttpStatusCode atteso)
    {
        var (client, _) = await LoginAsync(ricordami);
        app.Orologio.Avanza(TimeSpan.FromHours(ore));

        using var risposta = await client.GetAsync("/api/auth/me");
        Assert.Equal(atteso, risposta.StatusCode);
    }

    [Theory]
    [InlineData(false, 8)]
    [InlineData(true, 30 * 24)]
    public async Task RinnovoSecurityStamp_ConservaDurataEPersistenza(bool ricordami, int ore)
    {
        var (client, _) = await LoginAsync(ricordami);
        app.Orologio.Avanza(TimeSpan.FromMinutes(2));

        using var risposta = await client.GetAsync("/api/auth/me");
        await ApiClient.Ok(risposta);
        var cookie = CookieAuth(risposta);
        var ticket = Ticket(cookie);
        Assert.Equal(ricordami, ticket.Properties.IsPersistent);
        Assert.Equal(ricordami, cookie.Expires.HasValue);
        Assert.Equal(TimeSpan.FromHours(ore), ticket.Properties.ExpiresUtc - ticket.Properties.IssuedUtc);
        Assert.InRange((app.Orologio.GetUtcNow() - ticket.Properties.IssuedUtc!.Value).TotalSeconds, 0, 1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Logout_CancellaAncheIlCookiePersistente(bool ricordami)
    {
        var (client, _) = await LoginAsync(ricordami);
        await client.CsrfAsync();

        using var risposta = await client.PostAsync("/api/auth/logout", new { });
        await ApiClient.Ok(risposta);
        var cookie = CookieAuth(risposta);
        Assert.Equal("", cookie.Value.ToString());
        Assert.True(cookie.Expires < DateTimeOffset.UtcNow);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
    }

    private async Task<(ApiClient Client, SetCookieHeaderValue Cookie)> LoginAsync(bool ricordami)
    {
        var client = await app.ClientAsync(email: null);
        using var risposta = await client.PostAsync("/api/auth/login", new
        {
            email = TestApp.AdminEmail, password = TestApp.AdminPassword, ricordami,
        });
        await ApiClient.Ok(risposta);
        return (client, CookieAuth(risposta));
    }

    private static SetCookieHeaderValue CookieAuth(HttpResponseMessage risposta) =>
        Assert.Single(SetCookieHeaderValue.ParseList(risposta.Headers.GetValues("Set-Cookie").ToList()), c => c.Name == "anticrm.auth");

    private AuthenticationTicket Ticket(SetCookieHeaderValue cookie)
    {
        var opzioni = app.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(IdentityConstants.ApplicationScheme);
        return Assert.IsType<AuthenticationTicket>(opzioni.TicketDataFormat.Unprotect(cookie.Value.ToString()));
    }
}
