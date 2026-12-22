using System.Net;
using AntiCrm.Enrichment.Email;

namespace AntiCrm.Enrichment.Tests;

public class SpamhausProxyCheckerTests
{
    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> response) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request);
            return Task.FromResult(response(request));
        }
    }

    [Fact]
    public async Task IpListato_RisultaBloccatoEEsponeLaQueryKeySoloNellHeader()
    {
        var handler = new Handler(request =>
        {
            Assert.Equal("Bearer query-key", request.Headers.Authorization?.ToString());
            Assert.Equal("https://spamhaus.test/lookup/v1/ZEN/8.8.8.8", request.RequestUri?.ToString());
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://spamhaus.test/") };
        var checker = new SpamhausProxyChecker(http, _ => Task.FromResult<string?>("query-key"));

        var result = await checker.CheckAsync("socks5://8.8.8.8:1080", default);

        Assert.Equal(SpamhausProxyVerdict.Listed, result.Verdict);
        Assert.Equal(1, result.AddressesChecked);
        Assert.Null(handler.Requests.Single().Content);
    }

    [Fact]
    public async Task IpNonListato_Con404ERisultaPulito()
    {
        var handler = new Handler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://spamhaus.test/") };
        var checker = new SpamhausProxyChecker(http, _ => Task.FromResult<string?>("query-key"));

        var result = await checker.CheckAsync("socks5://1.1.1.1:1080", default);

        Assert.Equal(SpamhausProxyVerdict.Clean, result.Verdict);
        Assert.Equal(1, result.AddressesChecked);
        Assert.Equal(0, result.ListedAddresses);
    }

    [Fact]
    public async Task KeyMancante_DisabilitaIlFiltroEErroreSeSiInterroga()
    {
        var handler = new Handler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://spamhaus.test/") };
        var checker = new SpamhausProxyChecker(http, _ => Task.FromResult<string?>(null));

        Assert.False(await checker.IsEnabledAsync(default));
        var ex = await Assert.ThrowsAsync<SpamhausApiException>(() => checker.CheckAsync("socks5://8.8.8.8:1080", default));
        Assert.Contains("query key", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Unauthorized_NonVieneScambiatoPerProxyListato()
    {
        var handler = new Handler(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized));
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://spamhaus.test/") };
        var checker = new SpamhausProxyChecker(http, _ => Task.FromResult<string?>("query-key"));

        var ex = await Assert.ThrowsAsync<SpamhausApiException>(() => checker.CheckAsync("socks5://8.8.8.8:1080", default));

        Assert.Equal(401, ex.StatusCode);
        Assert.Contains("non valida", ex.Message);
    }
}
