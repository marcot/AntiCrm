using System.Text.Json;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Admin;
using AntiCrm.Enrichment.Email;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

public sealed class PoolDiagnosticaFinto : IEmailProxyPool, IEmailProxyPoolDiagnostics
{
    public const string Proxy = "socks5://198.51.100.20:1080";
    private bool _preparato;

    public Task<IReadOnlyList<string>> PrepareAsync(CancellationToken ct)
    {
        _preparato = true;
        return Task.FromResult<IReadOnlyList<string>>([Proxy]);
    }

    public string? Acquire(IReadOnlySet<string>? exclude = null) =>
        exclude?.Contains(Proxy) == true ? null : Proxy;

    public void Report(string proxy, bool ok) { }
    public void Quarantine(string proxy, string reason) { }

    public ProxyPoolDiagnostics Diagnostics() => _preparato
        ? new(true, 1, true, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow,
            new ProxyRefreshStats(1, 1, 0, 1, 0, true, TimeSpan.FromMilliseconds(2)))
        : new(false, 0, false, null, null, null);
}

public sealed class PoolDiagnosticaLento : IEmailProxyPool, IEmailProxyPoolDiagnostics
{
    public async Task<IReadOnlyList<string>> PrepareAsync(CancellationToken ct)
    {
        await Task.Delay(Timeout.InfiniteTimeSpan, ct);
        return [];
    }

    public string? Acquire(IReadOnlySet<string>? exclude = null) => null;
    public void Report(string proxy, bool ok) { }
    public void Quarantine(string proxy, string reason) { }
    public ProxyPoolDiagnostics Diagnostics() => new(false, 0, false, DateTimeOffset.UtcNow, null, null);
}

public sealed class DiagnosticaEmailApp : TestApp
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("SPAMHAUS_QUERY_KEY", "diagnostic-query-key");
        builder.ConfigureTestServices(s =>
        {
            s.AddSingleton<ISmtpTransport, SmtpFinto>();
            s.AddSingleton<IMxResolver, MxFinto>();
            s.AddSingleton(new EmailVerifierOptions { ConnectGap = TimeSpan.Zero, CatchAllSamples = 1 });
            s.AddSingleton<IEmailProxyPool, PoolDiagnosticaFinto>();
        });
    }
}

public sealed class DiagnosticaEmailTimeoutApp : TestApp
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(s =>
        {
            s.AddSingleton<ISmtpTransport, SmtpFinto>();
            s.AddSingleton<IMxResolver, MxFinto>();
            s.AddSingleton(new EmailVerifierOptions { ConnectGap = TimeSpan.Zero });
            s.AddSingleton<IEmailProxyPool, PoolDiagnosticaLento>();
            s.AddSingleton(new DiagnosticaEmailOptions
            {
                ProxyPreparationWait = TimeSpan.FromMilliseconds(25),
                BackgroundRefreshTimeout = TimeSpan.FromMilliseconds(100),
                MaxDuration = TimeSpan.FromSeconds(2),
            });
        });
    }
}

public class DiagnosticaEmailTests(DiagnosticaEmailApp app) : IClassFixture<DiagnosticaEmailApp>
{
    [Fact]
    public async Task ProvaEmail_MostraSessioniEScriveIlLogSenzaEmailInChiaro()
    {
        var c = await app.ClientAsync();
        await ApiClient.Ok(await c.PutAsync("/api/admin/arricchimenti", new
        {
            soglie = new Dictionary<string, int?>(),
            limiti = new { smtp = 4, linkedIn = 1, llm = 2, web = 2, linkedInGiornaliero = 400 },
            proxyEmailPubblici = false,
            verificaProxySpamhaus = false,
        }));
        // Setup › Arricchimenti mostra sempre quanti proxy validi sono pronti.
        var impostazioni = await c.GetJsonAsync("/api/admin/arricchimenti");
        var statoPool = impostazioni.GetProperty("proxyPool");
        Assert.True(statoPool.TryGetProperty("pronti", out _));
        Assert.False(statoPool.GetProperty("inCorso").GetBoolean());
        var dati = await c.GetJsonAsync("/api/diagnostica");
        var config = dati.GetProperty("email");
        Assert.False(config.GetProperty("proxyPubblici").GetBoolean());
        Assert.False(config.GetProperty("spamhaus").GetProperty("attivo").GetBoolean());
        Assert.Equal(config.GetProperty("proxyPubblici").GetBoolean(),
            (await c.GetJsonAsync("/api/diagnostica/email")).GetProperty("proxyPubblici").GetBoolean());
        Assert.True(config.GetProperty("diagnosticaTimeoutSecondi").GetInt32() > 0);

        const string indirizzo = "ugo.gallini@diagnostic.test";
        var esito = await c.PostJsonAsync("/api/diagnostica/email", new { email = indirizzo });

        Assert.True(esito.GetProperty("ok").GetBoolean());
        Assert.Equal("safe", esito.GetProperty("esito").GetString());
        Assert.NotEmpty(esito.GetProperty("tentativi").EnumerateArray());
        Assert.All(esito.GetProperty("tentativi").EnumerateArray(), t => Assert.Equal(JsonValueKind.Null, t.GetProperty("proxy").ValueKind));

        var log = app.WithDb(db => db.LogSistema
            .Where(x => x.Evento == "verifica-email.diagnostica")
            .OrderByDescending(x => x.Id)
            .First());
        Assert.Contains("Spamhaus non attivo", log.Messaggio);
        Assert.Contains("tentativi", log.Dettagli);
        Assert.Contains("diagnostic.test", log.Dettagli);
        Assert.DoesNotContain(indirizzo, log.Dettagli);
    }

    [Fact]
    public async Task ProvaEmail_ConProxyAttiviMostraUtilizzoSpamhaus()
    {
        var c = await app.ClientAsync();
        await ApiClient.Ok(await c.PutAsync("/api/admin/arricchimenti", new
        {
            soglie = new Dictionary<string, int?>(),
            limiti = new { smtp = 4, linkedIn = 1, llm = 2, web = 2, linkedInGiornaliero = 400 },
            proxyEmailPubblici = true,
            verificaProxySpamhaus = true,
        }));

        var esito = await c.PostJsonAsync("/api/diagnostica/email", new { email = "ugo.gallini@diagnostic.test" });
        var proxy = esito.GetProperty("proxy");
        var spamhaus = proxy.GetProperty("spamhaus");

        Assert.True(proxy.GetProperty("abilitati").GetBoolean());
        Assert.Equal(1, proxy.GetProperty("pronti").GetInt32());
        Assert.True(spamhaus.GetProperty("configurato").GetBoolean());
        Assert.True(spamhaus.GetProperty("attivo").GetBoolean());
        Assert.True(spamhaus.GetProperty("utilizzato").GetBoolean());
        Assert.Equal(1, spamhaus.GetProperty("controllati").GetInt32());
        Assert.Equal(PoolDiagnosticaFinto.Proxy, esito.GetProperty("tentativi")[0].GetProperty("proxy").GetString());
    }
}

public class DiagnosticaEmailTimeoutTests(DiagnosticaEmailTimeoutApp app) : IClassFixture<DiagnosticaEmailTimeoutApp>
{
    [Fact]
    public async Task ProvaEmail_RefreshProxyLento_RicadeSuConnessioneDirettaESpiegaIlFallback()
    {
        var c = await app.ClientAsync();
        await ApiClient.Ok(await c.PutAsync("/api/admin/arricchimenti", new
        {
            soglie = new Dictionary<string, int?>(),
            limiti = new { smtp = 4, linkedIn = 1, llm = 2, web = 2, linkedInGiornaliero = 400 },
            proxyEmailPubblici = true,
            verificaProxySpamhaus = false,
        }));

        var esito = await c.PostJsonAsync("/api/diagnostica/email", new { email = "ugo.gallini@diagnostic.test" });

        Assert.True(esito.GetProperty("ok").GetBoolean());
        var proxy = esito.GetProperty("proxy");
        Assert.Equal("timeout", proxy.GetProperty("preparazione").GetString());
        Assert.True(proxy.GetProperty("fallbackDiretto").GetBoolean());
        Assert.Equal(JsonValueKind.Null, esito.GetProperty("tentativi")[0].GetProperty("proxy").ValueKind);
        Assert.Contains("connessione diretta", esito.GetProperty("messaggio").GetString());
    }
}
