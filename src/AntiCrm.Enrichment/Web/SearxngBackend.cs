using System.Text.Json;
using AntiCrm.Enrichment.Http;

namespace AntiCrm.Enrichment.Web;

/// <summary>
/// Backend SearXNG via API JSON (<c>/search?format=json</c>). Estrae la logica che oggi vive in
/// <c>WebSearch.SearxngAsync</c>. L'URL può arrivare staticamente o da un provider dinamico (le
/// Impostazioni dell'app, lette a ogni ricerca), come in <c>FeatureSetup</c>.
/// </summary>
public sealed class SearxngBackend(IWebFetcher http, Func<CancellationToken, Task<string?>> risolviBaseUrl) : ISearchBackend
{
    public string Nome => "searxng";

    public async ValueTask<bool> DisponibileAsync(CancellationToken ct)
        => !string.IsNullOrWhiteSpace(await risolviBaseUrl(ct));

    public async Task<(List<RisultatoRicerca> Risultati, string Errore)> CercaAsync(string query, int limit, CancellationToken ct)
    {
        var baseUrl = (await risolviBaseUrl(ct))?.Trim();
        // Non configurato: errore vuoto ⇒ la catena lo salta in silenzio (non lo conta tra gli errori dei motori).
        if (string.IsNullOrWhiteSpace(baseUrl)) return ([], "");

        var url = $"{baseUrl.TrimEnd('/')}/search?q={Uri.EscapeDataString(query)}&format=json&language=it-IT&categories=general";
        // L'origine configurata consente host interni e porte non standard, senza seguire redirect altrove.
        var r = http is IConfiguredEndpointWebFetcher configured
            ? await configured.GetConfiguredAsync(url, baseUrl, ct: ct)
            : await http.GetAsync(url, ct: ct);
        if (r.Status != 200) return ([], $"HTTP {r.Status}");

        using var doc = JsonDocument.Parse(r.Body);
        var results = new List<RisultatoRicerca>();
        if (doc.RootElement.TryGetProperty("results", out var arr) && arr.ValueKind == JsonValueKind.Array)
            foreach (var item in arr.EnumerateArray())
            {
                var u = (item.TryGetProperty("url", out var x) ? x.GetString() : "")?.Trim() ?? "";
                if (!u.StartsWith("http://") && !u.StartsWith("https://")) continue;
                results.Add(new RisultatoRicerca(
                    (item.TryGetProperty("title", out var t) ? t.GetString() : "")?.Trim() ?? "", u,
                    (item.TryGetProperty("content", out var c) ? c.GetString() : "")?.Trim() ?? ""));
                if (results.Count >= limit) break;
            }
        return (results, results.Count > 0 ? "" : "nessun risultato");
    }
}
