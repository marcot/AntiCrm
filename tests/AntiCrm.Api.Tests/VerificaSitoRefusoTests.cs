using System.Text.Json;
using AntiCrm.Enrichment.Http;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

/// <summary>
/// Sito che pubblica la partita IVA con una cifra in meno (caso reale: paprika-software.it scrive
/// «C.F. P.IVA 0887310967» invece di 08874310967) e ricerca web che propone quel dominio.
/// </summary>
public sealed class FetcherRefuso : IWebFetcher
{
    private const string Ricerca = """<a rel="nofollow" class="result__a" href="https://paprika-software.it/">Paprika - Il gestionale per agenzie di comunicazione</a>""";
    private const string Refuso = """
        <html><head><title>Paprika - Il gestionale per agenzie di comunicazione</title></head>
        <body><footer>Paprika Software S.r.l. Unipersonale Via Stradivari 6 – 20131 Milano | C.F. P.IVA 0887310967</footer></body></html>
        """;
    private const string SenzaPiva = """
        <html><head><title>Paprika | Your agency, all joined up</title></head>
        <body><footer>Paprika Software</footer></body></html>
        """;

    public Task<HttpRisposta> GetAsync(string url, IReadOnlyDictionary<string, string>? headers = null, TimeSpan? timeout = null,
        bool insecure = false, CancellationToken ct = default) => Task.FromResult(new HttpRisposta(200, url, Pagina(url)));

    public Task<HttpRisposta> PostFormAsync(string url, IReadOnlyDictionary<string, string> form, TimeSpan? timeout = null, CancellationToken ct = default)
        => Task.FromResult(new HttpRisposta(200, url, Pagina(url)));

    private static string Pagina(string url) =>
        url.Contains("duckduckgo") ? Ricerca : url.Contains("paprika-software.it") ? Refuso : SenzaPiva;
}

public sealed class RefusoApp : TestApp
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("ANTICRM_WORKER_ENABLED", "true");
        builder.ConfigureTestServices(s => s.AddSingleton<IWebFetcher, FetcherRefuso>());
    }
}

public class VerificaSitoRefusoTests(RefusoApp app) : IClassFixture<RefusoApp>
{
    [Fact]
    public async Task RefusoPiva_PropostaDaRivedere_NonApplicata()
    {
        var c = await app.ClientAsync();
        var id = await c.CreaAziendaAsync("PAPRIKA SOFTWARE S.R.L.",
            new() { ["sito"] = "https://paprika-software.com", ["partitaIva"] = "08874310967", ["citta"] = "Milano" });
        var r = await c.PostJsonAsync("/api/jobs", new { tipo = "azienda.verifica-sito", selezione = new { ids = new[] { id } } });
        var jobId = r.GetProperty("job").GetProperty("id").GetInt32();
        var job = default(JsonElement);
        for (var i = 0; i < 300; i++)
        {
            job = (await c.GetJsonAsync($"/api/jobs/{jobId}")).GetProperty("job");
            if (job.GetProperty("stato").GetString() is "Completato" or "Fallito") break;
            await Task.Delay(100);
        }
        Assert.Equal("Completato", job.GetProperty("stato").GetString());
        Assert.Equal(1, job.GetProperty("completati").GetInt32());

        // Il sito pubblica una P.IVA diversa da quella attesa (anche solo per una cifra): confidenza sotto 50, nessuna proposta.
        var p = await c.GetJsonAsync($"/api/proposte?jobId={jobId}");
        Assert.Equal(0, p.GetProperty("total").GetInt32());
        var a = await c.GetJsonAsync($"/api/aziende/{id}");
        Assert.Equal("https://paprika-software.com", a.GetProperty("campi").GetProperty("sito").GetString());
        Assert.Equal("not_found", a.GetProperty("customFields").GetProperty("stato_verifica_sito").GetString());
        // L'item del job riporta il risultato scartato con la sua confidenza.
        var pannello = await c.GetJsonAsync($"/api/jobs/record?entita=Azienda&id={id}");
        var esito = pannello.EnumerateArray().First(x => x.GetProperty("job").GetProperty("id").GetInt32() == jobId);
        var riepilogo = esito.GetProperty("riepilogo").GetString();
        Assert.Contains("scartato", riepilogo);
        Assert.Contains("paprika-software.it", riepilogo);
        Assert.Contains("confidenza 49", riepilogo);
    }
}
