using System.Net;
using AntiCrm.Api.Features.Odoo;

namespace AntiCrm.Api.Tests;

/// <summary>Il controllo di link-local avviene sull'indirizzo di connessione, non solo sull'URL.</summary>
public class OdooConnessioneTests
{
    [Theory]
    [InlineData("169.254.169.254", true)]
    [InlineData("169.254.0.1", true)]
    [InlineData("::ffff:169.254.169.254", true)]
    [InlineData("fe80::1", true)]
    [InlineData("10.0.0.5", false)]
    [InlineData("192.168.1.20", false)]
    [InlineData("93.184.216.34", false)]
    [InlineData("::1", false)]
    public void NonConsentito_RiconosceIIndirizziDiLinkLocal(string ip, bool atteso)
    {
        Assert.Equal(atteso, OdooConnessione.NonConsentito(IPAddress.Parse(ip)));
    }

    [Fact]
    public async Task Connetti_RifiutaIlLinkLocalPrimaDiConnettersi()
    {
        var destinazione = new System.Net.DnsEndPoint("169.254.169.254", 80);

        await Assert.ThrowsAsync<HttpRequestException>(() => OdooConnessione.ConnettiAsync(destinazione, CancellationToken.None).AsTask());
    }
}
