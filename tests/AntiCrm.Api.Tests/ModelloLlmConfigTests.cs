using System.Text.Json;
using AntiCrm.Api.Features.Arricchimento;
using AntiCrm.Enrichment.Company;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

/// <summary>Applicazione con un endpoint compatibile OpenAI configurato (nessuna chiamata di rete nei test).</summary>
internal sealed class TestAppOpenAi : TestApp
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("OPENAI_API_KEY", "chiave-di-prova");
        builder.UseSetting("OPENAI_BASE_URL", "http://localhost:9/v1");
        builder.UseSetting("OPENAI_MODEL", "modello-di-prova");
    }
}

/// <summary>La scelta del provider LLM (ANTHROPIC_API_KEY, OPENAI_API_KEY, LLM_PROVIDER) arriva fino al contenitore.</summary>
public class ModelloLlmConfigTests
{
    [Fact]
    public async Task SenzaChiavi_ProfiloAziendaleNonDisponibile()
    {
        using var app = new TestApp();
        var fornitore = app.Services.GetRequiredService<ModelloLlmFornitore>();
        Assert.Null(await fornitore.ModelloAsync(default));

        var client = await app.ClientAsync();
        var tipi = await client.GetJsonAsync("/api/arricchimenti/tipi");
        var profilo = tipi.EnumerateArray().Single(t => t.GetProperty("tipo").GetString() == "azienda.profilo");
        Assert.NotEqual(JsonValueKind.Null, profilo.GetProperty("nonDisponibile").ValueKind);
    }

    [Fact]
    public async Task ConOpenAi_ProfiloAziendaleDisponibile()
    {
        using var app = new TestAppOpenAi();
        var fornitore = app.Services.GetRequiredService<ModelloLlmFornitore>();
        var modello = await fornitore.ModelloAsync(default);
        Assert.Equal("OpenAI (modello-di-prova)", modello!.Nome);

        var client = await app.ClientAsync();
        var tipi = await client.GetJsonAsync("/api/arricchimenti/tipi");
        var profilo = tipi.EnumerateArray().Single(t => t.GetProperty("tipo").GetString() == "azienda.profilo");
        Assert.Equal(JsonValueKind.Null, profilo.GetProperty("nonDisponibile").ValueKind);
    }
}
