namespace AntiCrm.Enrichment.Web;

/// <summary>Il motore ha risposto con un blocco anti-bot o un rate limit (es. DuckDuckGo 202, 403, 429).</summary>
/// <remarks>Non è un errore di rete ritentabile: ritentare peggiora il blocco. Conta però per aprire il circuito.</remarks>
public sealed class MotoreBloccatoException(string message) : Exception(message);

/// <summary>Backend che incapsula uno scraper HTML (DuckDuckGo, Bing) dietro <see cref="ISearchBackend"/>.</summary>
public sealed class HtmlSearchBackend(string nome, Func<string, int, CancellationToken, Task<(List<RisultatoRicerca>, string)>> cerca) : ISearchBackend
{
    public string Nome => nome;
    public ValueTask<bool> DisponibileAsync(CancellationToken ct) => ValueTask.FromResult(true);
    public Task<(List<RisultatoRicerca> Risultati, string Errore)> CercaAsync(string query, int limit, CancellationToken ct)
        => cerca(query, limit, ct);
}
