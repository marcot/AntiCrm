using System.Text.Json;
using Polly;
using Polly.CircuitBreaker;
using Polly.Retry;
using Polly.Timeout;

namespace AntiCrm.Enrichment.Web;

/// <summary>Parametri di resilienza per un <see cref="ISearchBackend"/>. Valori pensati per una ricerca interattiva.</summary>
public sealed record ResilienzaOpzioni(
    TimeSpan Timeout,
    int TentativiExtra,
    TimeSpan RitardoBase,
    double SogliaGuasti,
    int MinimoCampione,
    TimeSpan DurataApertura)
{
    public static readonly ResilienzaOpzioni Predefinite = new(
        Timeout: TimeSpan.FromSeconds(8),      // oltre, il backend è considerato appeso
        TentativiExtra: 2,                      // 1 tentativo + 2 ritentativi su errori di rete transitori
        RitardoBase: TimeSpan.FromMilliseconds(300),
        SogliaGuasti: 0.5,                      // apre il circuito se ≥50% dei tentativi fallisce…
        MinimoCampione: 4,                      // …su almeno 4 tentativi nella finestra
        DurataApertura: TimeSpan.FromSeconds(30));
}

/// <summary>
/// Decoratore che avvolge un <see cref="ISearchBackend"/> con una pipeline Polly: timeout per tentativo,
/// ritentativi con backoff esponenziale e jitter sugli errori di rete transitori, e circuit-breaker che
/// esclude temporaneamente un backend che continua a fallire — così non se ne paga il timeout a ogni
/// ricerca.
/// </summary>
/// <remarks>
/// La pipeline gestisce solo le eccezioni di I/O <b>transitorie</b> (rete, timeout): un
/// <see cref="JsonException"/> (risposta malformata) <b>non</b> viene ritentato — riprovare lo stesso corpo
/// è inutile — ma concorre comunque all'apertura del circuito. La cancellazione del chiamante
/// (<see cref="OperationCanceledException"/> sul token passato) si propaga e non conta come guasto.
/// </remarks>
public sealed class ResilientSearchBackend : ISearchBackend
{
    private readonly ISearchBackend _inner;
    private readonly ResiliencePipeline _pipeline;

    public ResilientSearchBackend(ISearchBackend inner, ResilienzaOpzioni? opzioni = null)
    {
        _inner = inner;
        var o = opzioni ?? ResilienzaOpzioni.Predefinite;

        // Errori di I/O transitori: ritentabili e rilevanti per il circuito.
        static bool ÈTransitorio(Exception ex) =>
            ex is HttpRequestException or TimeoutException or IOException or TimeoutRejectedException;

        var builder = new ResiliencePipelineBuilder()
            // Circuito più esterno: quando è aperto cortocircuita subito, prima di ritentativi e timeout.
            .AddCircuitBreaker(new CircuitBreakerStrategyOptions
            {
                ShouldHandle = new PredicateBuilder()
                    .Handle<Exception>(ex => ÈTransitorio(ex) || ex is JsonException or MotoreBloccatoException),
                FailureRatio = o.SogliaGuasti,
                MinimumThroughput = o.MinimoCampione,
                BreakDuration = o.DurataApertura,
            });

        // Retry solo se richiesto (Polly esige MaxRetryAttempts ≥ 1): 0 ⇒ nessun ritentativo.
        if (o.TentativiExtra >= 1)
            builder.AddRetry(new RetryStrategyOptions
            {
                ShouldHandle = new PredicateBuilder().Handle<Exception>(ÈTransitorio),
                MaxRetryAttempts = o.TentativiExtra,
                Delay = o.RitardoBase,
                BackoffType = DelayBackoffType.Exponential,
                UseJitter = true,
            });

        // Timeout più interno: vale per ogni singolo tentativo.
        _pipeline = builder.AddTimeout(o.Timeout).Build();
    }

    public string Nome => _inner.Nome;

    public ValueTask<bool> DisponibileAsync(CancellationToken ct) => _inner.DisponibileAsync(ct);

    public async Task<(List<RisultatoRicerca> Risultati, string Errore)> CercaAsync(string query, int limit, CancellationToken ct)
    {
        try
        {
            return await _pipeline.ExecuteAsync(
                async token => await _inner.CercaAsync(query, limit, token), ct);
        }
        // Circuito aperto o timeout: non sono fallimenti della catena, solo motivi per passare al motore dopo.
        catch (BrokenCircuitException) { return ([], "temporaneamente escluso (circuito aperto)"); }
        catch (TimeoutRejectedException) { return ([], "timeout"); }
        // Blocco anti-bot / rate limit: si passa al motore dopo e, ripetuto, il circuito esclude questo motore.
        catch (MotoreBloccatoException ex) { return ([], ex.Message); }
        // La cancellazione del chiamante si propaga; qualsiasi altra eccezione (es. JsonException dopo i
        // ritentativi) risale alla catena di WebSearch, che la annota e prosegue, come senza resilienza.
    }
}
