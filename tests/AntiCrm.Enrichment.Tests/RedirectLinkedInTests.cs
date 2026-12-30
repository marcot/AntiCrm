using System.Net;
using AntiCrm.Enrichment.Http;
using AntiCrm.Enrichment.LinkedIn;

namespace AntiCrm.Enrichment.Tests;

/// <summary>
/// Redirect verso LinkedIn: l'URL finale dev'essere quello vero (un rimando a una pagina di login è un login wall, non la
/// pagina chiesta) e un li_at cancellato da LinkedIn è un cookie revocato, non un errore transitorio da riprovare.
/// </summary>
public class RedirectLinkedInTests
{
    /// <summary>Server locale: /start rimanda a /authwall (200), /ciclo rimanda a sé stesso, /revoca cancella li_at e rimanda a sé.</summary>
    private static (HttpListener Listener, string Base, List<string> Richieste) Server()
    {
        var porta = Random.Shared.Next(20000, 50000);
        var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{porta}/");
        listener.Start();
        var richieste = new List<string>();
        _ = Task.Run(async () =>
        {
            while (listener.IsListening)
            {
                HttpListenerContext ctx;
                try { ctx = await listener.GetContextAsync(); }
                catch (Exception) { return; }
                var path = ctx.Request.Url!.AbsolutePath;
                lock (richieste) richieste.Add(path);
                switch (path)
                {
                    case "/start":
                        ctx.Response.StatusCode = 302;
                        ctx.Response.Headers.Add("Location", "/authwall?trk=x");
                        break;
                    case "/ciclo":
                        ctx.Response.StatusCode = 302;
                        ctx.Response.Headers.Add("Location", "/ciclo");
                        break;
                    case "/revoca":
                        ctx.Response.StatusCode = 302;
                        ctx.Response.Headers.Add("Set-Cookie", "li_at=delete me; Path=/; Expires=Thu, 01 Jan 1970 00:00:00 GMT");
                        ctx.Response.Headers.Add("Location", "/revoca");
                        break;
                    default:
                        ctx.Response.StatusCode = 200;
                        break;
                }
                ctx.Response.Close();
            }
        });
        return (listener, $"http://127.0.0.1:{porta}", richieste);
    }

    [Fact]
    public async Task CurlWebFetcher_riporta_l_url_finale_dopo_i_redirect()
    {
        var (listener, b, _) = Server();
        using var _l = listener;
        using var f = new CurlWebFetcher(new CookieContainer());

        var r = await f.GetAsync($"{b}/start");

        Assert.Equal(200, r.Status);
        Assert.Equal($"{b}/authwall?trk=x", r.Url);
    }

    [Fact]
    public async Task CurlWebFetcher_si_ferma_al_numero_di_redirect_indicato()
    {
        var (listener, b, richieste) = Server();
        using var _l = listener;
        using var f = new CurlWebFetcher(new CookieContainer(), maxRedirects: 2);

        var r = await f.GetAsync($"{b}/ciclo");

        Assert.Equal(302, r.Status);
        Assert.Equal(3, richieste.Count);
    }

    /// <summary>Trasporto finto che, come il vero client, applica al contenitore il li_at cancellato da LinkedIn.</summary>
    private sealed class Revoca(CookieContainer cookies) : IWebFetcher
    {
        public int Richieste { get; private set; }

        public Task<HttpRisposta> GetAsync(string url, IReadOnlyDictionary<string, string>? headers = null, TimeSpan? timeout = null,
            bool insecure = false, CancellationToken ct = default)
        {
            Richieste++;
            if (url.Contains("/voyager/"))
            {
                cookies.Add(new Cookie("li_at", "delete me", "/", ".linkedin.com") { Expires = DateTime.UtcNow.AddYears(-50) });
                return Task.FromResult(new HttpRisposta(302, url, ""));
            }
            return Task.FromResult(new HttpRisposta(200, url, "<html></html>"));
        }

        public Task<HttpRisposta> PostFormAsync(string url, IReadOnlyDictionary<string, string> form, TimeSpan? timeout = null, CancellationToken ct = default) =>
            throw new NotSupportedException();
    }

    [Fact]
    public async Task LiAt_cancellato_da_LinkedIn_e_un_cookie_revocato_e_ferma_le_richieste()
    {
        var cookies = new CookieContainer();
        cookies.Add(new Cookie(CurlLinkedInHttp.JsessionCookie, "\"ajax:1\"", "/", ".www.linkedin.com"));
        var finto = new Revoca(cookies);
        var http = new CurlLinkedInHttp("li-at-di-prova", finto, cookies);
        var s = new LinkedInSession(http, TimeSpan.Zero, TimeSpan.Zero);
        Assert.False(http.CookieRevocato);

        var ex = await Assert.ThrowsAsync<LinkedInAuthException>(() =>
            new CompanyResolver(s).ResolveCompanyIdAsync("innovery", CancellationToken.None));
        Assert.Contains("revocato", ex.Message);
        Assert.True(http.CookieRevocato);
        Assert.Equal(1, finto.Richieste);

        // Senza li_at le richieste successive non partono: finirebbero in un altro ciclo di redirect.
        await Assert.ThrowsAsync<LinkedInAuthException>(() => s.GetHtmlAsync("/company/innovery/", ct: CancellationToken.None));
        Assert.Equal(1, finto.Richieste);
    }

    /// <summary>Trasporto finto che applica al contenitore un li_at ruotato da LinkedIn (Set-Cookie con scadenza).</summary>
    private sealed class Rotazione(CookieContainer cookies, string nuovo, DateTime? scade) : IWebFetcher
    {
        public Task<HttpRisposta> GetAsync(string url, IReadOnlyDictionary<string, string>? headers = null, TimeSpan? timeout = null,
            bool insecure = false, CancellationToken ct = default)
        {
            var c = new Cookie("li_at", nuovo, "/", ".linkedin.com");
            if (scade is { } s) c.Expires = s;
            cookies.Add(c);
            return Task.FromResult(new HttpRisposta(200, url, "<html></html>"));
        }

        public Task<HttpRisposta> PostFormAsync(string url, IReadOnlyDictionary<string, string> form, TimeSpan? timeout = null, CancellationToken ct = default) =>
            throw new NotSupportedException();
    }

    [Fact]
    public async Task LiAt_ruotato_da_LinkedIn_e_esposto_con_la_scadenza()
    {
        var cookies = new CookieContainer();
        var scade = DateTime.UtcNow.AddDays(300);
        var http = new CurlLinkedInHttp("li-at-vecchio", new Rotazione(cookies, "\"li-at-nuovo\"", scade), cookies);
        Assert.Equal("li-at-vecchio", http.LiAtCorrente);
        Assert.Null(http.LiAtScadeIl);

        await http.GetAsync("https://www.linkedin.com/feed/", "text/html", CancellationToken.None);

        Assert.Equal("li-at-nuovo", http.LiAtCorrente);
        Assert.NotNull(http.LiAtScadeIl);
        Assert.InRange((http.LiAtScadeIl!.Value - scade).TotalSeconds, -5, 5);
    }

    [Fact]
    public async Task LiAt_cancellato_da_LinkedIn_non_e_esposto()
    {
        var cookies = new CookieContainer();
        var http = new CurlLinkedInHttp("li-at-di-prova", new Revoca(cookies), cookies);
        Assert.Equal("li-at-di-prova", http.LiAtCorrente);

        await Assert.ThrowsAsync<LinkedInAuthException>(() =>
            new CompanyResolver(new LinkedInSession(http, TimeSpan.Zero, TimeSpan.Zero)).ResolveCompanyIdAsync("innovery", CancellationToken.None));

        Assert.Null(http.LiAtCorrente);
        Assert.Null(http.LiAtScadeIl);
    }

    [Fact]
    public void Trasporto_senza_supporto_non_espone_il_cookie()
    {
        ILinkedInHttp http = new SenzaCookie();
        Assert.Null(http.LiAtCorrente);
        Assert.Null(http.LiAtScadeIl);
    }

    private sealed class SenzaCookie : ILinkedInHttp
    {
        public Task<HttpRisposta> GetAsync(string url, string accept, CancellationToken ct) => throw new NotSupportedException();
    }

    [Fact]
    public async Task Redirect_non_risolto_indica_l_ultimo_passo()
    {
        var s = new LinkedInSession(new FakeLinkedIn(url => new HttpRisposta(302, "https://www.linkedin.com/feed/", "")), TimeSpan.Zero, TimeSpan.Zero);

        var ex = await Assert.ThrowsAsync<LinkedInException>(() => s.GetHtmlAsync("/company/innovery/", ct: CancellationToken.None));

        Assert.Contains("ultimo passo https://www.linkedin.com/feed/", ex.Message);
    }
}
