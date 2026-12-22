using System.IO.Compression;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;

namespace AntiCrm.Enrichment.Http;

/// <summary>
/// Accesso esplicito a un endpoint configurato dall'operatore (attualmente SearXNG). Può essere
/// interno e usare una porta non standard, ma non può seguire redirect verso un'altra origine.
/// </summary>
public interface IConfiguredEndpointWebFetcher
{
    Task<HttpRisposta> GetConfiguredAsync(string url, string configuredBaseUrl, TimeSpan? timeout = null,
        CancellationToken ct = default);
}

/// <summary>
/// Fetcher per siti e motori di ricerca pubblici. Ogni hop viene validato e ogni socket viene
/// connesso all'IP pubblico già risolto, evitando redirect verso reti private e DNS rebinding.
/// </summary>
public sealed class SafeWebFetcher : IWebFetcher, IConfiguredEndpointWebFetcher, IDisposable
{
    private const int MaxRedirects = 10;
    private const long MaxResponseBytes = 8 * 1024 * 1024;
    private static readonly HashSet<string> SensitiveHeaders = new(StringComparer.OrdinalIgnoreCase)
        { "Authorization", "Cookie", "Proxy-Authorization" };

    private readonly HttpClient _strict;
    private readonly HttpClient _insecure;
    private readonly HttpClient _configured;

    public SafeWebFetcher() : this(CreateHandler(rejectPrivateAddresses: true),
        CreateHandler(rejectPrivateAddresses: true, insecure: true),
        CreateHandler(rejectPrivateAddresses: false)) { }

    internal SafeWebFetcher(HttpMessageHandler strictHandler, HttpMessageHandler insecureHandler,
        HttpMessageHandler configuredHandler)
    {
        _strict = CreateClient(strictHandler);
        _insecure = CreateClient(insecureHandler);
        _configured = CreateClient(configuredHandler);
    }

    public Task<HttpRisposta> GetAsync(string url, IReadOnlyDictionary<string, string>? headers = null,
        TimeSpan? timeout = null, bool insecure = false, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Get, url, headers, null, timeout, insecure ? _insecure : _strict, null, ct);

    public Task<HttpRisposta> PostFormAsync(string url, IReadOnlyDictionary<string, string> form,
        TimeSpan? timeout = null, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, url, null, form, timeout, _strict, null, ct);

    public Task<HttpRisposta> GetConfiguredAsync(string url, string configuredBaseUrl,
        TimeSpan? timeout = null, CancellationToken ct = default)
    {
        if (!Uri.TryCreate(configuredBaseUrl, UriKind.Absolute, out var configuredOrigin))
            throw new UnsafeNetworkDestinationException("L'URL del servizio configurato non è assoluto.");
        return SendAsync(HttpMethod.Get, url, null, null, timeout, _configured, configuredOrigin, ct);
    }

    private static HttpClient CreateClient(HttpMessageHandler handler) => new(handler, disposeHandler: true)
    {
        Timeout = Timeout.InfiniteTimeSpan,
    };

    private static SocketsHttpHandler CreateHandler(bool rejectPrivateAddresses, bool insecure = false)
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
            ConnectTimeout = TimeSpan.FromSeconds(10),
            PooledConnectionLifetime = TimeSpan.FromMinutes(1),
            UseProxy = false,
        };

        if (rejectPrivateAddresses) handler.ConnectCallback = ConnectPublicAddressAsync;
        if (insecure)
            handler.SslOptions = new SslClientAuthenticationOptions
            {
                RemoteCertificateValidationCallback = (_, _, _, _) => true,
            };
        return handler;
    }

    private static async ValueTask<Stream> ConnectPublicAddressAsync(SocketsHttpConnectionContext context, CancellationToken ct)
    {
        var addresses = await PublicNetworkPolicy.ResolvePublicAddressesAsync(context.DnsEndPoint.Host, ct);
        Exception? lastError = null;

        foreach (var address in addresses)
        {
            var client = new TcpClient(address.AddressFamily);
            try
            {
                await client.ConnectAsync(address, context.DnsEndPoint.Port, ct);
                return client.GetStream();
            }
            catch (SocketException ex) when (!ct.IsCancellationRequested)
            {
                lastError = ex;
                client.Dispose();
            }
            catch
            {
                client.Dispose();
                throw;
            }
        }

        throw new HttpRequestException(
            $"Connessione non riuscita verso gli IP pubblici di '{context.DnsEndPoint.Host}'.", lastError);
    }

    private static async Task<HttpRisposta> SendAsync(HttpMethod initialMethod, string address,
        IReadOnlyDictionary<string, string>? headers, IReadOnlyDictionary<string, string>? form,
        TimeSpan? timeout, HttpClient client, Uri? trustedOrigin, CancellationToken ct)
    {
        var current = Uri.TryCreate(address, UriKind.Absolute, out var uri)
            ? PublicNetworkPolicy.ValidateHttpUri(uri, trustedOrigin)
            : throw new UnsafeNetworkDestinationException("URL assoluto non valido.");
        var method = initialMethod;
        var body = form;
        var requestHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (headers is not null)
            foreach (var (name, value) in headers) requestHeaders[name] = value;

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout ?? TimeSpan.FromSeconds(30));

        try
        {
            for (var redirect = 0; ; redirect++)
            {
                using var request = new HttpRequestMessage(method, current);
                foreach (var (name, value) in requestHeaders)
                    request.Headers.TryAddWithoutValidation(name, value);
                if (body is not null) request.Content = new FormUrlEncodedContent(body);

                using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cts.Token);
                if (IsRedirect(response.StatusCode) && response.Headers.Location is { } location)
                {
                    if (redirect >= MaxRedirects)
                        throw new HttpRequestException($"Superato il limite di {MaxRedirects} redirect.");

                    Uri target;
                    try { target = new Uri(current, location); }
                    catch (UriFormatException ex)
                    {
                        throw new UnsafeNetworkDestinationException("Il redirect contiene un URL non valido.", ex);
                    }
                    target = PublicNetworkPolicy.ValidateHttpUri(target, trustedOrigin);

                    if (!PublicNetworkPolicy.SameOrigin(current, target))
                        foreach (var name in SensitiveHeaders) requestHeaders.Remove(name);

                    if (method == HttpMethod.Post && response.StatusCode is (HttpStatusCode.MovedPermanently
                        or HttpStatusCode.Redirect or HttpStatusCode.SeeOther))
                    {
                        method = HttpMethod.Get;
                        body = null;
                    }
                    current = target;
                    continue;
                }

                await response.Content.LoadIntoBufferAsync(MaxResponseBytes, cts.Token);
                var responseBody = await response.Content.ReadAsStringAsync(cts.Token);
                return new HttpRisposta((int)response.StatusCode, current.ToString(), responseBody);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException($"timeout su {current}");
        }
    }

    private static bool IsRedirect(HttpStatusCode status) => status is
        HttpStatusCode.MovedPermanently or HttpStatusCode.Redirect or HttpStatusCode.SeeOther or
        HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect;

    public void Dispose()
    {
        _strict.Dispose();
        _insecure.Dispose();
        _configured.Dispose();
    }
}
