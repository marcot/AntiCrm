using System.Net;
using AntiCrm.Enrichment.Email;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

public sealed class PoolRigenerabileFinto : IEmailProxyPool, IEmailProxyPoolReset
{
    public bool RefreshInCorso { get; set; }
    public int Invalidazioni { get; private set; }
    public TaskCompletionSource Preparato { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public bool Invalidate()
    {
        if (RefreshInCorso) return false;
        Invalidazioni++;
        return true;
    }

    public Task<IReadOnlyList<string>> PrepareAsync(CancellationToken ct)
    {
        Preparato.TrySetResult();
        return Task.FromResult<IReadOnlyList<string>>([]);
    }

    public void Azzera() => Preparato = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public string? Acquire(IReadOnlySet<string>? exclude = null) => null;
    public void Report(string proxy, bool ok) { }
    public void Quarantine(string proxy, string reason) { }
}

public sealed class RigeneraProxyApp : TestApp
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(s =>
        {
            s.AddSingleton<PoolRigenerabileFinto>();
            s.AddSingleton<IEmailProxyPool>(sp => sp.GetRequiredService<PoolRigenerabileFinto>());
        });
    }
}

/// <summary>Setup › Arricchimenti: l'Admin scarta i proxy pronti e ne fa ripartire l'individuazione.</summary>
public class RigeneraProxyTests(RigeneraProxyApp app) : IClassFixture<RigeneraProxyApp>
{
    private const string Url = "/api/admin/arricchimenti/proxy/rigenera";

    [Fact]
    public async Task Rigenera_InvalidaIlPoolEAvviaLIndividuazione()
    {
        var c = await app.ClientAsync();
        var pool = app.Services.GetRequiredService<PoolRigenerabileFinto>();
        pool.RefreshInCorso = false;
        pool.Azzera();
        var prima = pool.Invalidazioni;

        var risposta = await c.PostAsync(Url, new { });

        Assert.Equal(HttpStatusCode.Accepted, risposta.StatusCode);
        Assert.Equal(prima + 1, pool.Invalidazioni);
        await pool.Preparato.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Rigenera_ConRefreshInCorso_RispondeConflitto()
    {
        var c = await app.ClientAsync();
        var pool = app.Services.GetRequiredService<PoolRigenerabileFinto>();
        pool.RefreshInCorso = true;
        try
        {
            var risposta = await c.PostAsync(Url, new { });
            Assert.Equal(HttpStatusCode.Conflict, risposta.StatusCode);
        }
        finally { pool.RefreshInCorso = false; }
    }

    [Fact]
    public async Task Rigenera_RiservatoAgliAdmin()
    {
        var anonimo = app.CreateClient();
        var risposta = await anonimo.PostAsync(Url, null);
        Assert.True(risposta.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.BadRequest,
            $"Atteso rifiuto, ricevuto {risposta.StatusCode}");
    }
}
