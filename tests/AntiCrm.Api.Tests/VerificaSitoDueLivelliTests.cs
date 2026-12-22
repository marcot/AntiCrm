using System.Text.Json;
using AntiCrm.Enrichment.Http;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

/// <summary>
/// Verifica a due livelli: quando i motori di ricerca non rispondono, il dominio si costruisce dalla
/// ragione sociale; se la pagina non pubblica la partita IVA ma riporta il nome dell'azienda e la città, l'esito
/// è una proposta da rivedere (confidenza 75), mai un'applicazione automatica.
/// </summary>
public sealed class FetcherDueLivelli : IWebFetcher
{
    private const string SenzaPivaConSede = """
        <html><head><title>Kebula — software e dati</title></head>
        <body><footer>Kebula S.r.l. — Viale Filanda 3, Pellezzano (SA)</footer></body></html>
        """;

    public Task<HttpRisposta> GetAsync(string url, IReadOnlyDictionary<string, string>? headers = null, TimeSpan? timeout = null,
        bool insecure = false, CancellationToken ct = default)
        => Task.FromResult(url.Contains("sito-muto") ? new HttpRisposta(500, url, "") : new HttpRisposta(200, url, Pagina(url)));

    public Task<HttpRisposta> PostFormAsync(string url, IReadOnlyDictionary<string, string> form, TimeSpan? timeout = null, CancellationToken ct = default)
        => Task.FromResult(new HttpRisposta(200, url, Pagina(url)));

    private static string Pagina(string url) =>
        url.Contains("kebula.it") ? SenzaPivaConSede
        : url.Contains("mutolab.it") ? "<html><head><title>Mutolab — laboratorio</title></head><body>Mutolab S.r.l. soluzioni</body></html>"
        : url.Contains("sito-storico.it") ? "<html><head><title>Azienda Storica</title></head><body>P.IVA 01700490020</body></html>"
        : "<html><body>nessun risultato</body></html>";
}

public sealed class DueLivelliApp : TestApp
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("ANTICRM_WORKER_ENABLED", "true");
        builder.ConfigureTestServices(s => s.AddSingleton<IWebFetcher, FetcherDueLivelli>());
    }
}

public class VerificaSitoDueLivelliTests(DueLivelliApp app) : IClassFixture<DueLivelliApp>
{
    [Fact]
    public async Task SenzaPiva_NomeECitta_PropostaDaRivedere_NonApplicata()
    {
        var c = await app.ClientAsync();
        var id = await c.CreaAziendaAsync("KEBULA S.R.L.",
            new() { ["partitaIva"] = "09577271217", ["citta"] = "Pellezzano" });
        var r = await c.PostJsonAsync("/api/jobs", new { tipo = "azienda.verifica-sito", selezione = new { ids = new[] { id } } });
        var jobId = r.GetProperty("job").GetProperty("id").GetInt32();
        var job = default(JsonElement);
        for (var i = 0; i < 1200; i++)
        {
            job = (await c.GetJsonAsync($"/api/jobs/{jobId}")).GetProperty("job");
            if (job.GetProperty("stato").GetString() is "Completato" or "Fallito") break;
            await Task.Delay(100);
        }
        Assert.Equal("Completato", job.GetProperty("stato").GetString());

        // La P.IVA non c'è: la proposta resta in attesa (75 < soglia 95) con l'evidenza di nome e sede.
        var p = await c.GetJsonAsync($"/api/proposte?jobId={jobId}");
        var riga = Assert.Single(p.GetProperty("rows").EnumerateArray());
        Assert.Equal("sito", riga.GetProperty("campo").GetString());
        Assert.Equal("https://kebula.it/", riga.GetProperty("valoreProposto").GetString());
        Assert.Equal(75, riga.GetProperty("confidenza").GetInt32());
        Assert.Contains("Pellezzano", riga.GetProperty("evidenze").GetString());

        var a = await c.GetJsonAsync($"/api/aziende/{id}");
        Assert.Null(a.GetProperty("campi").GetProperty("sito").GetString());
        Assert.Equal("unverified", a.GetProperty("customFields").GetProperty("stato_verifica_sito").GetString());
    }

    [Fact]
    public async Task CandidatoStorico_ConLaPiva_VieneConfermatoEProposto()
    {
        // Il campo «Siti candidati» porta i domini annotati dalle ricerche precedenti: si verificano senza
        // consumare query ai motori e, se pubblicano la P.IVA attesa, correggono il sito.
        var c = await app.ClientAsync();
        var id = await c.CreaAziendaAsync("AZIENDA STORICA S.R.L.", new()
        {
            ["partitaIva"] = "01700490020",
            ["citta"] = "Milano",
            ["custom.siti_candidati"] = "sito-storico.it; altra-nota.example",
        });
        var r = await c.PostJsonAsync("/api/jobs", new { tipo = "azienda.verifica-sito", selezione = new { ids = new[] { id } } });
        var jobId = r.GetProperty("job").GetProperty("id").GetInt32();
        var job = default(JsonElement);
        for (var i = 0; i < 1200; i++)
        {
            job = (await c.GetJsonAsync($"/api/jobs/{jobId}")).GetProperty("job");
            if (job.GetProperty("stato").GetString() is "Completato" or "Fallito") break;
            await Task.Delay(100);
        }
        Assert.Equal("Completato", job.GetProperty("stato").GetString());

        // Confidenza 100 ≥ soglia: la proposta si applica da sola, quindi la si legge tra le applicate.
        var p = await c.GetJsonAsync($"/api/proposte?jobId={jobId}&stato=Applicata");
        var riga = Assert.Single(p.GetProperty("rows").EnumerateArray());
        Assert.Equal("sito", riga.GetProperty("campo").GetString());
        Assert.Equal("https://sito-storico.it/", riga.GetProperty("valoreProposto").GetString());
        Assert.Equal(100, riga.GetProperty("confidenza").GetInt32());

        var a = await c.GetJsonAsync($"/api/aziende/{id}");
        Assert.Equal("https://sito-storico.it/", a.GetProperty("campi").GetProperty("sito").GetString());
        Assert.Equal("corrected", a.GetProperty("customFields").GetProperty("stato_verifica_sito").GetString());
    }

    [Fact]
    public async Task SitoIndicatoCheNonRisponde_CandidatoConIlNome_PropostaDaConfermare()
    {
        // Il sito indicato dà HTTP 500 e non si può verificare; il dominio costruito dal nome riporta il nome
        // dell'azienda ma non la P.IVA né la città: dominio uguale al nome, senza controllo della lingua,
        // è un'ipotesi debole (50, dominio .it) da far vedere a una persona.
        var c = await app.ClientAsync();
        var id = await c.CreaAziendaAsync("MUTOLAB S.R.L.",
            new() { ["partitaIva"] = "04367580232", ["citta"] = "Torino", ["sito"] = "https://sito-muto.it/" });
        var r = await c.PostJsonAsync("/api/jobs", new { tipo = "azienda.verifica-sito", selezione = new { ids = new[] { id } } });
        var jobId = r.GetProperty("job").GetProperty("id").GetInt32();
        var job = default(JsonElement);
        for (var i = 0; i < 1200; i++)
        {
            job = (await c.GetJsonAsync($"/api/jobs/{jobId}")).GetProperty("job");
            if (job.GetProperty("stato").GetString() is "Completato" or "Fallito") break;
            await Task.Delay(100);
        }
        Assert.Equal("Completato", job.GetProperty("stato").GetString());

        var p = await c.GetJsonAsync($"/api/proposte?jobId={jobId}");
        var riga = Assert.Single(p.GetProperty("rows").EnumerateArray());
        Assert.Equal("sito", riga.GetProperty("campo").GetString());
        Assert.Equal("https://mutolab.it/", riga.GetProperty("valoreProposto").GetString());
        Assert.Equal(50, riga.GetProperty("confidenza").GetInt32());

        var a = await c.GetJsonAsync($"/api/aziende/{id}");
        Assert.Equal("https://sito-muto.it/", a.GetProperty("campi").GetProperty("sito").GetString());
    }
}
