using System.Net;
using AntiCrm.Enrichment.Http;
using AntiCrm.Enrichment.LinkedIn;

namespace AntiCrm.Enrichment.Tests;

/// <summary>Header da browser vero e JSESSIONID assegnato da LinkedIn.</summary>
public class ImprontaLinkedInTests
{
    /// <summary>
    /// Trasporto finto: registra URL e header di ogni richiesta e, come il vero client, applica i Set-Cookie al
    /// contenitore della sessione (qui: il JSESSIONID sulle URL indicate).
    /// </summary>
    private sealed class Finto(CookieContainer cookies, Func<string, string?> jsessionPer) : IWebFetcher
    {
        public List<(string Url, IReadOnlyDictionary<string, string> Header)> Richieste { get; } = [];

        public Task<HttpRisposta> GetAsync(string url, IReadOnlyDictionary<string, string>? headers = null, TimeSpan? timeout = null,
            bool insecure = false, CancellationToken ct = default)
        {
            Richieste.Add((url, headers ?? new Dictionary<string, string>()));
            if (jsessionPer(url) is { } j) cookies.Add(new Cookie(CurlLinkedInHttp.JsessionCookie, $"\"{j}\"", "/", ".www.linkedin.com"));
            return Task.FromResult(new HttpRisposta(200, url, "{}"));
        }

        public Task<HttpRisposta> PostFormAsync(string url, IReadOnlyDictionary<string, string> form, TimeSpan? timeout = null, CancellationToken ct = default) =>
            throw new NotSupportedException();
    }

    private static (CurlLinkedInHttp Http, Finto Finto) Crea(Func<string, string?> jsessionPer)
    {
        var cookies = new CookieContainer();
        var finto = new Finto(cookies, jsessionPer);
        return (new CurlLinkedInHttp("li-at-di-prova", finto, cookies), finto);
    }

    private const string Voyager = "https://www.linkedin.com/voyager/api/identity/dash/profiles?q=memberIdentity&memberIdentity=x";

    [Fact]
    public async Task PaginaHtml_NavigazioneInternaSenzaCsrf()
    {
        var (http, finto) = Crea(_ => null);
        await http.GetAsync("https://www.linkedin.com/company/insoft/", LinkedInSession.HtmlAccept, default);
        var h = Assert.Single(finto.Richieste).Header;
        Assert.Equal("same-origin", h["Sec-Fetch-Site"]);
        Assert.Equal("https://www.linkedin.com/feed/", h["Referer"]);
        Assert.False(h.ContainsKey("csrf-token"));
        // L'Accept di navigazione resta quello del browser imitato.
        Assert.False(h.ContainsKey("Accept"));
    }

    [Fact]
    public async Task PrimaChiamataVoyager_SenzaJsession_ApreIlFeedEUsaQuelloDiLinkedIn()
    {
        var (http, finto) = Crea(u => u.EndsWith("/feed/") ? "ajax:4242" : null);
        await http.GetAsync(Voyager, LinkedInSession.JsonAccept, default);

        Assert.Equal(2, finto.Richieste.Count);
        var (urlFeed, hFeed) = finto.Richieste[0];
        Assert.Equal("https://www.linkedin.com/feed/", urlFeed);
        // Apertura diretta del sito: niente Referer.
        Assert.Empty(hFeed);

        var h = finto.Richieste[1].Header;
        Assert.Equal("ajax:4242", h["csrf-token"]);
        Assert.Equal(LinkedInSession.JsonAccept, h["Accept"]);
        Assert.Equal("cors", h["Sec-Fetch-Mode"]);
        Assert.Equal("empty", h["Sec-Fetch-Dest"]);
        Assert.Equal("same-origin", h["Sec-Fetch-Site"]);
        Assert.Equal("2.0.0", h["x-restli-protocol-version"]);
        // I valori vuoti tolgono gli header di navigazione del browser imitato.
        Assert.Equal("", h["Upgrade-Insecure-Requests"]);
        Assert.Equal("", h["Sec-Fetch-User"]);
        Assert.Equal("ajax:4242", http.Jsession);
        Assert.Equal(0, http.JsessionGenerati);
    }

    [Fact]
    public async Task JsessionGiaAssegnatoDaUnaPagina_NessunaAperturaDelFeed()
    {
        var (http, finto) = Crea(u => u.Contains("/company/") ? "ajax:777" : null);
        await http.GetAsync("https://www.linkedin.com/company/insoft/", LinkedInSession.HtmlAccept, default);
        await http.GetAsync(Voyager, LinkedInSession.JsonAccept, default);
        Assert.Equal(2, finto.Richieste.Count);
        Assert.Equal("ajax:777", finto.Richieste[1].Header["csrf-token"]);
    }

    [Fact]
    public async Task LinkedInNonLoAssegna_SeNeGeneraUno_UnaVoltaSola()
    {
        var (http, finto) = Crea(_ => null);
        await http.GetAsync(Voyager, LinkedInSession.JsonAccept, default);
        await http.GetAsync(Voyager, LinkedInSession.JsonAccept, default);

        // Feed, Voyager, Voyager: il feed si apre solo la prima volta.
        Assert.Equal(3, finto.Richieste.Count);
        var csrf = finto.Richieste[1].Header["csrf-token"];
        Assert.StartsWith("ajax:", csrf);
        Assert.Equal(csrf, finto.Richieste[2].Header["csrf-token"]);
        Assert.Equal(1, http.JsessionGenerati);
    }
}
