using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Anthropic;
using Anthropic.Models.Beta.Messages;

namespace AntiCrm.Enrichment.Company;

/// <summary>Errore temporaneo del provider (limite di richieste, 5xx, rete): il job può ritentare.</summary>
public sealed class ModelloTransitorioException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Il modello linguistico che sintetizza il materiale raccolto dal CRM. Due implementazioni: Claude (SDK Anthropic)
/// e gli endpoint compatibili con l'API OpenAI (chat completions). Lo schema JSON resta uno solo.
/// </summary>
public interface IModelloLlm
{
    /// <summary>Modello e provider, per log, evidenze e messaggi di indisponibilità.</summary>
    string Nome { get; }

    /// <summary>Provider in uso (es. "Anthropic", "OpenAI-compatibile"), per la diagnostica.</summary>
    string Provider { get; }

    /// <summary>Identificativo del modello in uso (es. "claude-opus-5-5", "gpt-4o").</summary>
    string Modello { get; }

    /// <summary>Indirizzo del servizio (per gli endpoint compatibili), se applicabile.</summary>
    string? Endpoint { get; }

    /// <summary>Una risposta JSON conforme allo schema, dalle istruzioni di sistema e dal materiale nel messaggio utente.</summary>
    Task<string> CompletaJsonAsync(string sistema, string utente, IReadOnlyDictionary<string, JsonElement> schema, CancellationToken ct);
}

/// <summary>Claude con output strutturato (stesso schema JSON degli altri provider).</summary>
public sealed class AnthropicModello(AnthropicClient client, string model) : IModelloLlm
{
    public const string ModelloPredefinito = "claude-opus-5-5";

    public string Nome => $"Claude ({model})";
    public string Provider => "Anthropic";
    public string Modello => model;
    public string? Endpoint => "https://api.anthropic.com";

    public async Task<string> CompletaJsonAsync(string sistema, string utente, IReadOnlyDictionary<string, JsonElement> schema, CancellationToken ct)
    {
        try
        {
            var response = await client.Beta.Messages.Create(new MessageCreateParams
            {
                Model = model,
                MaxTokens = 16000,
                System = sistema,
                OutputConfig = new BetaOutputConfig
                {
                    Effort = Effort.Low,
                    Format = new BetaJsonOutputFormat { Schema = new Dictionary<string, JsonElement>(schema) },
                },
                Betas = ["server-side-fallback-2026-07-01"],
                Fallbacks = new BetaFallbacksParam(JsonSerializer.SerializeToElement("default")),
                Messages = [new() { Role = Role.User, Content = utente }],
            }, ct);
            if (response.StopReason == BetaStopReason.Refusal) throw new InvalidOperationException("Il modello ha rifiutato la richiesta");
            return string.Concat(response.Content.Select(b => b.Value).OfType<BetaTextBlock>().Select(t => t.Text));
        }
        catch (Anthropic.Exceptions.AnthropicRateLimitException ex) { throw new ModelloTransitorioException(ex.Message, ex); }
        catch (Anthropic.Exceptions.Anthropic5xxException ex) { throw new ModelloTransitorioException(ex.Message, ex); }
        catch (HttpRequestException ex) { throw new ModelloTransitorioException(ex.Message, ex); }
    }
}

/// <summary>
/// Endpoint compatibili con l'API OpenAI (OpenAI, gateway aziendali, vLLM, Ollama…). L'output strutturato usa
/// <c>response_format: json_object</c> con lo schema nelle istruzioni: non tutti i server compatibili supportano
/// <c>json_schema</c>. La richiesta resta minima (niente parametri che alcuni modelli rifiutano).
/// </summary>
public sealed class OpenAiModello(HttpClient http, string apiKey, string baseUrl, string model) : IModelloLlm
{
    public const string BaseUrlPredefinito = "https://api.openai.com/v1";
    public const string ModelloPredefinito = "gpt-4o";

    public string Nome => $"OpenAI ({model})";
    public string Provider => baseUrl.Contains("api.openai.com") ? "OpenAI" : "OpenAI-compatibile";
    public string Modello => model;
    public string? Endpoint => baseUrl;

    public async Task<string> CompletaJsonAsync(string sistema, string utente, IReadOnlyDictionary<string, JsonElement> schema, CancellationToken ct)
    {
        var istruzioni = $"{sistema}\n\nRispondi soltanto con un oggetto JSON conforme a questo schema, senza testo prima o dopo:\n{JsonSerializer.Serialize(schema)}";
        var corpo = new
        {
            model,
            messages = new object[]
            {
                new { role = "system", content = istruzioni },
                new { role = "user", content = utente },
            },
            response_format = new { type = "json_object" },
        };
        using var richiesta = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl.TrimEnd('/')}/chat/completions") { Content = JsonContent.Create(corpo) };
        richiesta.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        string testo;
        int stato;
        try
        {
            using var risposta = await http.SendAsync(richiesta, ct);
            stato = (int)risposta.StatusCode;
            testo = await risposta.Content.ReadAsStringAsync(ct);
        }
        catch (HttpRequestException ex) { throw new ModelloTransitorioException(ex.Message, ex); }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested) { throw new ModelloTransitorioException("Timeout del provider", ex); }
        if (stato is 429 or >= 500) throw new ModelloTransitorioException($"Modello {model}: HTTP {stato} {Tronca(testo)}");
        if (stato is < 200 or >= 300) throw new InvalidOperationException($"Modello {model}: HTTP {stato} {Tronca(testo)}");

        var contenuto = "";
        try
        {
            using var doc = JsonDocument.Parse(testo);
            if (doc.RootElement.TryGetProperty("choices", out var scelte) && scelte.ValueKind == JsonValueKind.Array && scelte.GetArrayLength() > 0
                && scelte[0].TryGetProperty("message", out var messaggio) && messaggio.TryGetProperty("content", out var c) && c.ValueKind == JsonValueKind.String)
                contenuto = c.GetString() ?? "";
        }
        catch (JsonException ex) { throw new InvalidOperationException($"Modello {model}: risposta non leggibile ({ex.Message})", ex); }
        contenuto = SenzaRecinto(contenuto);
        if (contenuto.Trim().Length == 0) throw new InvalidOperationException($"Modello {model}: risposta vuota dal provider");
        return contenuto;
    }

    /// <summary>Alcuni endpoint incapsulano il JSON in un blocco markdown ```json … ```.</summary>
    public static string SenzaRecinto(string testo)
    {
        var t = (testo ?? "").Trim();
        if (!t.StartsWith("```")) return t;
        var inizio = t.IndexOf('\n');
        var fine = t.LastIndexOf("```", StringComparison.Ordinal);
        return inizio > 0 && fine > inizio ? t[(inizio + 1)..fine].Trim() : t;
    }

    private static string Tronca(string testo) => OscuraLog.Estratto(testo);
}

/// <summary>Configurazione dei provider (da variabili d'ambiente: vedi .env.example).</summary>
public sealed record ModelloLlmConfig(
    string? Provider = null,
    string? AnthropicApiKey = null,
    string? AnthropicModel = null,
    string? OpenAiApiKey = null,
    string? OpenAiBaseUrl = null,
    string? OpenAiModel = null);

/// <summary>
/// Scelta del provider: con <c>LLM_PROVIDER=anthropic|openai</c> si forza quello indicato (e senza la chiave
/// corrispondente non c'è modello); senza indicazione si preferisce Claude, altrimenti OpenAI o un endpoint
/// compatibile. Restituisce null se non c'è nessuna chiave: l'arricchimento risulta non disponibile.
/// </summary>
public static class ModelloLlmScelta
{
    /// <summary>Tempo massimo di una singola richiesta al provider: oltre, il job può ritentare (errore transitorio).</summary>
    public static readonly TimeSpan TimeoutRichiesta = TimeSpan.FromSeconds(60);

    public static IModelloLlm? Crea(ModelloLlmConfig cfg, Func<HttpClient> http)
    {
        string? Env(string? v) => v is { Length: > 0 } x ? x : null;
        var chiaveAnthropic = Env(cfg.AnthropicApiKey);
        var chiaveOpenAi = Env(cfg.OpenAiApiKey);
        var provider = Env(cfg.Provider)?.Trim().ToLowerInvariant();
        if (provider is not null and not ("anthropic" or "openai")) return null;
        var usaAnthropic = provider is null ? chiaveAnthropic is not null : provider == "anthropic" && chiaveAnthropic is not null;
        if (usaAnthropic)
            return new AnthropicModello(new AnthropicClient { ApiKey = chiaveAnthropic, Timeout = TimeoutRichiesta },
                Env(cfg.AnthropicModel) ?? AnthropicModello.ModelloPredefinito);
        var usaOpenAi = provider is null ? chiaveOpenAi is not null : provider == "openai" && chiaveOpenAi is not null;
        if (usaOpenAi)
            return new OpenAiModello(http(), chiaveOpenAi!,
                Env(cfg.OpenAiBaseUrl) ?? OpenAiModello.BaseUrlPredefinito,
                Env(cfg.OpenAiModel) ?? OpenAiModello.ModelloPredefinito);
        return null;
    }
}

/// <summary>Testo del provider per il log: una riga, oscurate email e sequenze simili a chiavi o token, accorciato.</summary>
public static partial class OscuraLog
{
    public const int Massimo = 2_000;

    [System.Text.RegularExpressions.GeneratedRegex(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}")]
    private static partial System.Text.RegularExpressions.Regex Email();

    // Prefissi noti (sk-, key-, xox…, ghp_, AIza…, Bearer …) o qualunque sequenza lunga senza spazi, anche mascherata («sk-…abcd»).
    [System.Text.RegularExpressions.GeneratedRegex(@"(?i)\b(?:bearer\s+\S+|(?:sk|pk|key|tok|xox[a-z]?|ghp|gho|AIza)[-_][A-Za-z0-9_\-.…*]{4,}|[A-Za-z0-9_\-]{32,})")]
    private static partial System.Text.RegularExpressions.Regex Segreto();

    public static string Estratto(string? testo)
    {
        var t = (testo ?? "").ReplaceLineEndings(" ");
        t = Segreto().Replace(Email().Replace(t, "[email]"), "[oscurato]");
        return t.Length > Massimo ? t[..Massimo] + "…" : t;
    }
}
