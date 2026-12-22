using System.Net;
using AntiCrm.Enrichment.Http;

namespace AntiCrm.Enrichment.Tests;

public sealed class EgressPolicyTests
{
    [Theory]
    [InlineData("127.0.0.1", false)]
    [InlineData("10.1.2.3", false)]
    [InlineData("172.16.0.1", false)]
    [InlineData("192.168.1.1", false)]
    [InlineData("169.254.169.254", false)]
    [InlineData("100.64.0.1", false)]
    [InlineData("::1", false)]
    [InlineData("fc00::1", false)]
    [InlineData("fe80::1", false)]
    [InlineData("::ffff:127.0.0.1", false)]
    [InlineData("8.8.8.8", true)]
    [InlineData("2606:4700:4700::1111", true)]
    public void IsPublicAddress_ClassificaGliIndirizzi(string address, bool expected) =>
        Assert.Equal(expected, PublicNetworkPolicy.IsPublicAddress(IPAddress.Parse(address)));

    [Theory]
    [InlineData("http://127.0.0.1/")]
    [InlineData("http://169.254.169.254/latest/meta-data/")]
    [InlineData("https://10.0.0.2/")]
    [InlineData("http://example.com:8080/")]
    [InlineData("ftp://example.com/")]
    [InlineData("https://user:password@example.com/")]
    public void ValidatePublicHttpUri_RifiutaDestinazioniNonConsentite(string url) =>
        Assert.Throws<UnsafeNetworkDestinationException>(() => PublicNetworkPolicy.ValidatePublicHttpUri(url));

    [Fact]
    public async Task Fetcher_BloccaRedirectVersoIpPrivatoPrimaDelSecondoHop()
    {
        var calls = 0;
        HttpMessageHandler Handler() => new DelegateHandler((_, _) =>
        {
            calls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Redirect)
            {
                Headers = { Location = new Uri("http://127.0.0.1/admin") },
                Content = new StringContent("redirect"),
            });
        });
        using var fetcher = new SafeWebFetcher(Handler(), Handler(), Handler());

        await Assert.ThrowsAsync<UnsafeNetworkDestinationException>(() => fetcher.GetAsync("https://public.example/"));
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task Fetcher_SearxngInternoAccettaSoloRedirectSullaStessaOrigine()
    {
        var calls = 0;
        HttpMessageHandler Handler() => new DelegateHandler((_, _) =>
        {
            calls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Redirect)
            {
                Headers = { Location = new Uri("http://169.254.169.254/latest/meta-data/") },
                Content = new StringContent("redirect"),
            });
        });
        using var fetcher = new SafeWebFetcher(Handler(), Handler(), Handler());

        await Assert.ThrowsAsync<UnsafeNetworkDestinationException>(() =>
            fetcher.GetConfiguredAsync("http://searxng:8080/search?q=test", "http://searxng:8080"));
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task SmtpTransport_RifiutaIndirizzoPrivatoSenzaAprireUnaConnessione()
    {
        var transport = new AntiCrm.Enrichment.Email.TcpSmtpTransport();

        await Assert.ThrowsAsync<UnsafeNetworkDestinationException>(() =>
            transport.ConnectAsync("127.0.0.1", 25, TimeSpan.FromSeconds(1), CancellationToken.None));
    }

    private sealed class DelegateHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            send(request, cancellationToken);
    }
}
