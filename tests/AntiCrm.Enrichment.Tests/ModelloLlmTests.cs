using System.Net;
using System.Text.Json;
using AntiCrm.Enrichment.Company;
using AntiCrm.Enrichment.Http;
using AntiCrm.Enrichment.Web;

namespace AntiCrm.Enrichment.Tests;

/// <summary>HttpClient con risposte preconfezionate: registra le richieste per controllare cosa viene inviato.</summary>
internal sealed class FakeHttp(Func<HttpRequestMessage, HttpResponseMessage> risposta) : HttpMessageHandler
{
    public List<(string Url, string Corpo, string? Autorizzazione)> Richieste { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var corpo = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
        Richieste.Add((request.RequestUri!.ToString(), corpo, request.Headers.Authorization?.ToString()));
        return risposta(request);
    }
}

/// <summary>Fetcher finto: restituisce la pagina indicata dalla funzione (per le POST riceve anche la query), senza rete.</summary>
internal sealed class FakeFetcher : IWebFetcher
{
    private readonly Func<string, string, string> _pagina;

    public FakeFetcher(Func<string, string, string> pagina) => _pagina = pagina;
    public FakeFetcher(Func<string, string> pagina) : this((url, _) => pagina(url)) { }
    public FakeFetcher(string html) : this(_ => html) { }

    public Task<HttpRisposta> GetAsync(string url, IReadOnlyDictionary<string, string>? headers = null, TimeSpan? timeout = null,
        bool insecure = false, CancellationToken ct = default) => Task.FromResult(new HttpRisposta(200, url, _pagina(url, "")));

    public Task<HttpRisposta> PostFormAsync(string url, IReadOnlyDictionary<string, string> form, TimeSpan? timeout = null, CancellationToken ct = default)
        => Task.FromResult(new HttpRisposta(200, url, _pagina(url, form.TryGetValue("q", out var q) ? q : "")));
}

/// <summary>Modello linguistico finto: registra i messaggi e restituisce il JSON indicato.</summary>
internal sealed class ModelloFinto(string risposta) : IModelloLlm
{
    public string Nome => "modello-finto";
    public string Provider => "Finto";
    public string Modello => "modello-finto";
    public string? Endpoint => null;
    public string? Sistema { get; private set; }
    public string? Utente { get; private set; }

    public Task<string> CompletaJsonAsync(string sistema, string utente, IReadOnlyDictionary<string, JsonElement> schema, CancellationToken ct)
    {
        Sistema = sistema;
        Utente = utente;
        return Task.FromResult(risposta);
    }
}

public class ModelloLlmTests
{
    private static readonly Dictionary<string, JsonElement> Schema = new()
    {
        ["type"] = JsonSerializer.SerializeToElement("object"),
        ["properties"] = JsonSerializer.SerializeToElement(new { descrizione_servizi = new { type = new[] { "string", "null" } } }),
    };

    [Fact]
    public void Scelta_SenzaChiave_NonDisponibile()
    {
        Assert.Null(ModelloLlmScelta.Crea(new ModelloLlmConfig(), () => new HttpClient()));
        Assert.Null(ModelloLlmScelta.Crea(new ModelloLlmConfig(Provider: "openai", AnthropicApiKey: "a"), () => new HttpClient()));
        Assert.Null(ModelloLlmScelta.Crea(new ModelloLlmConfig(Provider: "anthropic", OpenAiApiKey: "b"), () => new HttpClient()));
        Assert.Null(ModelloLlmScelta.Crea(new ModelloLlmConfig(Provider: "altro", OpenAiApiKey: "b"), () => new HttpClient()));
        // Chiave vuota (variabile impostata a stringa vuota) = non configurata
        Assert.Null(ModelloLlmScelta.Crea(new ModelloLlmConfig(AnthropicApiKey: "", OpenAiApiKey: ""), () => new HttpClient()));
    }

    [Fact]
    public void Scelta_Provider()
    {
        Assert.Equal("Claude (claude-opus-5-5)", ModelloLlmScelta.Crea(new ModelloLlmConfig(AnthropicApiKey: "a"), () => new HttpClient())!.Nome);
        Assert.Equal("Claude (claude-x)", ModelloLlmScelta.Crea(new ModelloLlmConfig(AnthropicApiKey: "a", AnthropicModel: "claude-x"), () => new HttpClient())!.Nome);
        Assert.Equal("OpenAI (gpt-4o)", ModelloLlmScelta.Crea(new ModelloLlmConfig(OpenAiApiKey: "b"), () => new HttpClient())!.Nome);
        Assert.Equal("OpenAI (llama3)", ModelloLlmScelta.Crea(new ModelloLlmConfig(OpenAiApiKey: "b", OpenAiModel: "llama3"), () => new HttpClient())!.Nome);
        // Con entrambe le chiavi l'ordine predefinito è Claude; LLM_PROVIDER forza l'altro provider.
        var entrambe = new ModelloLlmConfig(AnthropicApiKey: "a", OpenAiApiKey: "b");
        Assert.StartsWith("Claude", ModelloLlmScelta.Crea(entrambe, () => new HttpClient())!.Nome);
        Assert.StartsWith("OpenAI", ModelloLlmScelta.Crea(entrambe with { Provider = "openai" }, () => new HttpClient())!.Nome);
        Assert.StartsWith("Claude", ModelloLlmScelta.Crea(entrambe with { Provider = "anthropic" }, () => new HttpClient())!.Nome);
    }

    [Fact]
    public async Task OpenAi_RichiestaERisposta()
    {
        var f = new FakeHttp(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"choices":[{"message":{"content":"```json\n{\"descrizione_servizi\":\"Integrazione dati\"}\n```"}}]}"""),
        });
        var modello = new OpenAiModello(new HttpClient(f), "chiave", "http://localhost:1234/v1/", "llama3");
        var json = await modello.CompletaJsonAsync("istruzioni di sistema", "materiale aziendale", Schema, default);

        Assert.Equal("""{"descrizione_servizi":"Integrazione dati"}""", json);
        var (url, corpo, autorizzazione) = Assert.Single(f.Richieste);
        Assert.Equal("http://localhost:1234/v1/chat/completions", url);
        Assert.Equal("Bearer chiave", autorizzazione);
        Assert.Contains("\"model\":\"llama3\"", corpo);
        Assert.Contains("\"response_format\":{\"type\":\"json_object\"}", corpo);
        Assert.Contains("\"role\":\"system\"", corpo);
        Assert.Contains("\"role\":\"user\"", corpo);
        Assert.Contains("istruzioni di sistema", corpo);
        Assert.Contains("materiale aziendale", corpo);
    }

    [Fact]
    public async Task OpenAi_Errori()
    {
        static HttpClient Client(HttpStatusCode stato, string corpo) =>
            new(new FakeHttp(_ => new HttpResponseMessage(stato) { Content = new StringContent(corpo) }));
        var modello429 = new OpenAiModello(Client(HttpStatusCode.TooManyRequests, "rate limited"), "k", OpenAiModello.BaseUrlPredefinito, "gpt-4o");
        await Assert.ThrowsAsync<ModelloTransitorioException>(() => modello429.CompletaJsonAsync("s", "u", Schema, default));
        var modello500 = new OpenAiModello(Client(HttpStatusCode.InternalServerError, "boom"), "k", OpenAiModello.BaseUrlPredefinito, "gpt-4o");
        await Assert.ThrowsAsync<ModelloTransitorioException>(() => modello500.CompletaJsonAsync("s", "u", Schema, default));
        var modello400 = new OpenAiModello(Client(HttpStatusCode.BadRequest, "schema non valido"), "k", OpenAiModello.BaseUrlPredefinito, "gpt-4o");
        Assert.Contains("HTTP 400", (await Assert.ThrowsAsync<InvalidOperationException>(() => modello400.CompletaJsonAsync("s", "u", Schema, default))).Message);
        var modelloVuoto = new OpenAiModello(Client(HttpStatusCode.OK, """{"choices":[]}"""), "k", OpenAiModello.BaseUrlPredefinito, "gpt-4o");
        await Assert.ThrowsAsync<InvalidOperationException>(() => modelloVuoto.CompletaJsonAsync("s", "u", Schema, default));
    }

    [Fact]
    public void OpenAi_SenzaRecinto()
    {
        Assert.Equal("""{"a":1}""", OpenAiModello.SenzaRecinto("```json\n{\"a\":1}\n```"));
        Assert.Equal("""{"a":1}""", OpenAiModello.SenzaRecinto("""{"a":1}"""));
        Assert.Equal("```", OpenAiModello.SenzaRecinto("```"));
    }

    [Fact]
    public async Task ProfiloAziendale_ConModelloIniettato()
    {
        var fetcher = new FakeFetcher("<html><head><title>Acme</title></head><body><p>Servizi di integrazione dati</p></body></html>");
        var modello = new ModelloFinto("""
            {"descrizione_servizi":"Integrazione dati","competenze_data_e_database":null,"partnership_tecnologiche":null,
             "appartenenza_gruppo":null,"note":"poca documentazione","fonti":["https://acme.it/"]}
            """);
        var svc = new ProfiloAziendale(new SiteChecker(fetcher, new WebSearch(fetcher)), new WebSearch(fetcher));
        var r = await svc.GeneraAsync(modello, "Acme S.r.l.", "Milano", "https://acme.it", default);

        Assert.Equal("Integrazione dati", r.DescrizioneServizi);
        Assert.Null(r.CompetenzeDataDatabase);
        Assert.Null(r.PartnershipTecnologiche);
        Assert.Null(r.AppartenenzaGruppo);
        Assert.Equal("poca documentazione", r.Note);
        Assert.Equal(["https://acme.it/"], r.Fonti);
        Assert.Equal("modello-finto", modello.Nome);
        Assert.Contains("Acme S.r.l.", modello.Utente);
        Assert.Contains("""<pagina url="https://acme.it">""", modello.Utente);
        Assert.Contains("Servizi di integrazione dati", modello.Utente);
        Assert.Contains("Pagina partner sul sito: nessuna trovata", modello.Utente);
    }

    [Fact]
    public async Task ProfiloAziendale_SegnalaLaPaginaPartnerAlModello()
    {
        var fetcher = new FakeFetcher("""<html><body><a href="/partners/microsoft">MS</a> <a href="/partners?ref=menu">Partner</a><p>Servizi</p></body></html>""");
        var modello = new ModelloFinto("""
            {"descrizione_servizi":"Servizi","competenze_data_e_database":null,"partnership_tecnologiche":null,
             "appartenenza_gruppo":null,"note":null,"fonti":[]}
            """);
        var svc = new ProfiloAziendale(new SiteChecker(fetcher, new WebSearch(fetcher)), new WebSearch(fetcher));
        await svc.GeneraAsync(modello, "Acme S.r.l.", "Milano", "https://acme.it", default);

        Assert.Contains("Pagina partner sul sito: https://acme.it/partners", modello.Utente);
        Assert.Contains("processo strutturato per il rapporto con i partner", modello.Sistema);
    }

    [Theory]
    [InlineData("""<a href="/partners">x</a>""", "https://acme.it/partners")]
    [InlineData("""<a href="https://www.acme.it/diventa-partner#form">x</a>""", "https://www.acme.it/diventa-partner")]
    [InlineData("""<a href="/rivenditori/">x</a>""", "https://acme.it/rivenditori/")]
    [InlineData("""<a href="https://partner.example.com/acme">x</a>""", null)]
    [InlineData("""<a href="/chi-siamo?utm=partner">x</a>""", null)]
    public void PaginaPartner_GuardaSoloIlPercorsoInterno(string html, string? atteso) =>
        Assert.Equal(atteso, ProfiloAziendale.PaginaPartner("https://acme.it/", html));
}
