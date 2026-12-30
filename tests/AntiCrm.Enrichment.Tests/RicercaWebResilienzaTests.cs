using AntiCrm.Enrichment.Web;

namespace AntiCrm.Enrichment.Tests;

/// <summary>
/// Resilienza dei backend di ricerca: il decoratore <see cref="ResilientSearchBackend"/> applica
/// timeout per tentativo, ritentativi sugli errori di rete transitori e un circuit-breaker che esclude
/// temporaneamente un backend che continua a fallire, così non se ne paga il timeout a ogni ricerca.
/// </summary>
public class RicercaWebResilienzaTests
{
    /// <summary>Backend finto: per ogni tentativo esegue l'azione indicata (può lanciare, ritardare o rispondere).
    /// L'azione riceve il token di Polly, così un ritardo può onorare il timeout cooperativo.</summary>
    private sealed class BackendFinto(string nome, Func<int, CancellationToken, Task<(List<RisultatoRicerca>, string)>> azione) : ISearchBackend
    {
        public int Tentativi;
        public string Nome => nome;
        public ValueTask<bool> DisponibileAsync(CancellationToken ct) => ValueTask.FromResult(true);
        public Task<(List<RisultatoRicerca> Risultati, string Errore)> CercaAsync(string query, int limit, CancellationToken ct)
            => azione(Interlocked.Increment(ref Tentativi), ct);
    }

    private static readonly List<RisultatoRicerca> UnRisultato = [new("Titolo", "https://example.com/", "")];

    // Ritardi minimi e nessun timeout stretto se non richiesto: i test restano nell'ordine dei millisecondi.
    private static ResilienzaOpzioni Opzioni(TimeSpan? timeout = null, int tentativiExtra = 2, int minimoCampione = 4)
        => ResilienzaOpzioni.Predefinite with
        {
            Timeout = timeout ?? TimeSpan.FromSeconds(5),
            TentativiExtra = tentativiExtra,
            RitardoBase = TimeSpan.FromMilliseconds(1),
            MinimoCampione = minimoCampione,
        };

    [Fact]
    public async Task Timeout_RestituisceErroreTimeout_SenzaPropagare()
    {
        // Il backend non risponde entro il timeout: il decoratore torna con un errore "timeout", così la catena
        // può passare al motore successivo invece di restare appesa.
        // L'inner non termina MAI da solo: completa solo quando Polly annulla il token per timeout. Così non c'è
        // corsa tra timer (un Task.Delay a durata fissa era flaky su runner lenti): il timeout scatta sempre.
        var inner = new BackendFinto("lento", async (_, token) => { await Task.Delay(Timeout.InfiniteTimeSpan, token); return (UnRisultato, ""); });
        var backend = new ResilientSearchBackend(inner, Opzioni(timeout: TimeSpan.FromMilliseconds(100), tentativiExtra: 0));

        var (risultati, errore) = await backend.CercaAsync("x", 5, default);

        Assert.Empty(risultati);
        Assert.Equal("timeout", errore);
    }

    [Fact]
    public async Task Ritenta_SuErroreTransitorio_EPoiRiesce()
    {
        // Primo tentativo: errore di rete transitorio; secondo tentativo: risposta valida. Il retry recupera.
        var inner = new BackendFinto("intermittente", (tentativo, _) => tentativo == 1
            ? throw new HttpRequestException("rete giù")
            : Task.FromResult((UnRisultato, "")));
        var backend = new ResilientSearchBackend(inner, Opzioni(tentativiExtra: 2));

        var (risultati, errore) = await backend.CercaAsync("x", 5, default);

        Assert.Single(risultati);
        Assert.Equal("", errore);
        Assert.Equal(2, inner.Tentativi); // 1 fallito + 1 riuscito
    }

    [Fact]
    public async Task NonRitenta_SuRispostaMalformata()
    {
        // Un JSON malformato non è transitorio: riprovare lo stesso corpo è inutile, quindi niente ritentativi.
        var inner = new BackendFinto("rotto", (_, _) => throw new System.Text.Json.JsonException("corpo non JSON"));
        var backend = new ResilientSearchBackend(inner, Opzioni(tentativiExtra: 3));

        // L'eccezione risale (come senza resilienza): la gestisce la catena di WebSearch.
        await Assert.ThrowsAsync<System.Text.Json.JsonException>(() => backend.CercaAsync("x", 5, default));
        Assert.Equal(1, inner.Tentativi); // nessun ritentativo
    }

    [Fact]
    public async Task CircuitoSiApre_DopoFallimentiRipetuti_EEscludeIlBackend()
    {
        // Backend sempre in errore transitorio: dopo abbastanza fallimenti il circuito si apre e le chiamate
        // successive vengono escluse subito, senza nemmeno interrogare il backend.
        var inner = new BackendFinto("giu", (_, _) => throw new HttpRequestException("sempre giù"));
        var backend = new ResilientSearchBackend(inner, Opzioni(timeout: TimeSpan.FromSeconds(5), tentativiExtra: 0, minimoCampione: 4));

        // Quattro chiamate che falliscono riempiono la finestra di campionamento e aprono il circuito.
        for (var i = 0; i < 4; i++)
            await Assert.ThrowsAsync<HttpRequestException>(() => backend.CercaAsync("x", 5, default));

        var tentativiPrima = inner.Tentativi;
        var (risultati, errore) = await backend.CercaAsync("x", 5, default);

        Assert.Empty(risultati);
        Assert.Contains("escluso", errore);
        Assert.Equal(tentativiPrima, inner.Tentativi); // a circuito aperto il backend non viene interrogato
    }
}
