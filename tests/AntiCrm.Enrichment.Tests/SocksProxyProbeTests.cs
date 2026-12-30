using AntiCrm.Enrichment.Email;

namespace AntiCrm.Enrichment.Tests;

public class SocksProxyProbeTests
{
    [Theory]
    [InlineData("HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\n\r\n93.184.216.34\n", "93.184.216.34")]
    [InlineData("HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\n\r\nd\r\n93.184.216.34\r\n0\r\n\r\n", "93.184.216.34")]
    [InlineData("HTTP/1.1 200 OK\r\n\r\n2604:a880:2:d0::2185:9001\n", "2604:a880:2:d0::2185:9001")]
    public void ParseEcho_LeggeLIpDiUscita(string risposta, string atteso) =>
        Assert.Equal(atteso, SocksProxyProbe.ParseEcho(risposta)?.ToString());

    [Theory]
    [InlineData("HTTP/1.1 429 Too Many Requests\r\n\r\n{\"error\": \"Too Many Requests\"}")]
    [InlineData("HTTP/1.1 200 OK\r\n\r\n<html>captive portal</html>")]
    [InlineData("HTTP/1.1 200 OK\r\n\r\n10.0.0.1")]
    [InlineData("SSH-2.0-OpenSSH_9.6")]
    [InlineData("")]
    public void ParseEcho_RifiutaRisposteSenzaUnIpPubblico(string risposta) =>
        Assert.Null(SocksProxyProbe.ParseEcho(risposta));
}
