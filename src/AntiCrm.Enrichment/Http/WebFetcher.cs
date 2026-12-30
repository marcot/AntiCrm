using System.Net;
using CurlImpersonate.Enums;
using CurlImpersonate.Http;

namespace AntiCrm.Enrichment.Http;

/// <summary>Risposta HTTP ridotta all'essenziale: stato, URL finale (dopo i redirect), corpo.</summary>
public sealed record HttpRisposta(int Status, string Url, string Body);

/// <summary>
/// Richieste HTTP con impronta TLS/HTTP2 di Chrome (Appendice A: CurlImpersonate.Http).
/// Astrazione per poter usare risposte registrate nei test.
/// </summary>
public interface IWebFetcher
{
    Task<HttpRisposta> GetAsync(string url, IReadOnlyDictionary<string, string>? headers = null, TimeSpan? timeout = null,
        bool insecure = false, CancellationToken ct = default);

    Task<HttpRisposta> PostFormAsync(string url, IReadOnlyDictionary<string, string> form, TimeSpan? timeout = null, CancellationToken ct = default);
}

public sealed class CurlWebFetcher : IWebFetcher, IDisposable
{
    public const BrowserProfile Profilo = BrowserProfile.Chrome146;
    private readonly HttpClient _strict;
    private readonly HttpClient _insecure;

    /// <param name="proxyUri">Proxy per tutte le richieste di questo client (http, https o socks5); null = connessione diretta.</param>
    /// <param name="headerPolicy">Come gli header passati alla richiesta si combinano con quelli del browser imitato. Con il
    /// predefinito gli header del browser (Accept, Sec-Fetch-*, …) vincono e quelli passati con lo stesso nome si perdono;
    /// con <see cref="BrowserHeaderPolicy.AllowUserOverride"/> vincono quelli passati, e un valore vuoto toglie l'header.</param>
    /// <param name="maxRedirects">Redirect seguiti al massimo: ognuno è una richiesta in più al sito.</param>
    public CurlWebFetcher(CookieContainer? cookies = null, Uri? proxyUri = null, BrowserHeaderPolicy headerPolicy = BrowserHeaderPolicy.PreserveImpersonatedDefaults,
        int maxRedirects = 10)
    {
        HttpClient Client(bool insecure) => new(new CurlHandler(new CurlHandlerOptions
        {
            BrowserProfile = Profilo,
            InsecureSkipVerify = insecure,
            CookieContainer = cookies ?? new CookieContainer(),
            UseCookies = cookies is not null,
            FollowRedirects = true,
            MaxRedirects = maxRedirects,
            ProxyUri = proxyUri,
            HeaderPolicy = headerPolicy,
        }))
        { Timeout = Timeout.InfiniteTimeSpan };
        _strict = Client(false);
        _insecure = Client(true);
    }

    public async Task<HttpRisposta> GetAsync(string url, IReadOnlyDictionary<string, string>? headers = null, TimeSpan? timeout = null,
        bool insecure = false, CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        foreach (var (k, v) in headers ?? new Dictionary<string, string>()) req.Headers.TryAddWithoutValidation(k, v);
        return await SendAsync(insecure ? _insecure : _strict, req, timeout, ct);
    }

    public async Task<HttpRisposta> PostFormAsync(string url, IReadOnlyDictionary<string, string> form, TimeSpan? timeout = null, CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = new FormUrlEncodedContent(form) };
        return await SendAsync(_strict, req, timeout, ct);
    }

    private static async Task<HttpRisposta> SendAsync(HttpClient client, HttpRequestMessage req, TimeSpan? timeout, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout ?? TimeSpan.FromSeconds(30));
        try
        {
            using var resp = await client.SendAsync(req, cts.Token);
            var body = await resp.Content.ReadAsStringAsync(cts.Token);
            // L'URL finale lo dà curl: RequestMessage.RequestUri resta quello richiesto anche dopo i redirect, e un rimando a
            // una pagina di login o di blocco passerebbe per una risposta della pagina chiesta.
            var finale = CurlResponseMetadata.TryGetEffectiveUri(resp, out var effettivo) ? effettivo
                : resp.RequestMessage?.RequestUri ?? req.RequestUri!;
            return new HttpRisposta((int)resp.StatusCode, finale.ToString(), body);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException($"timeout su {req.RequestUri}");
        }
    }

    public void Dispose()
    {
        _strict.Dispose();
        _insecure.Dispose();
    }
}
