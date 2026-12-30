using System.Collections.Concurrent;

namespace AntiCrm.Enrichment.Web;

/// <summary>
/// Cache in-memory degli esiti di ricerca con TTL: riduce il carico sui backend e il rischio di
/// rate-limiting quando la stessa query si ripete. Si memorizzano solo gli esiti con risultati (il chiamante
/// decide), così un fallimento transitorio non resta congelato per tutto il TTL.
/// </summary>
/// <remarks>
/// Thread-safe tramite <see cref="ConcurrentDictionary{TKey,TValue}"/>. Il clock è iniettabile per i test.
/// La capienza è limitata: quando viene superata si eliminano prima le voci scadute e, se serve ancora spazio,
/// quelle con scadenza più vicina. È una cache best-effort, non una fonte di verità.
/// </remarks>
public sealed class RicercaCache
{
    private readonly ConcurrentDictionary<string, Voce> _voci = new(StringComparer.Ordinal);
    private readonly TimeSpan _ttl;
    private readonly int _capienzaMax;
    private readonly Func<DateTimeOffset> _adesso;

    private readonly record struct Voce(DateTimeOffset Scadenza, EsitoRicerca Esito);

    public RicercaCache(TimeSpan ttl, int capienzaMax = 512, Func<DateTimeOffset>? adesso = null)
    {
        if (ttl <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(ttl), "Il TTL deve essere positivo.");
        if (capienzaMax < 1) throw new ArgumentOutOfRangeException(nameof(capienzaMax), "La capienza deve essere ≥ 1.");
        _ttl = ttl;
        _capienzaMax = capienzaMax;
        _adesso = adesso ?? (() => DateTimeOffset.UtcNow);
    }

    /// <summary>Restituisce l'esito in cache se presente e non scaduto; rimuove la voce scaduta.</summary>
    public bool TryGet(string chiave, out EsitoRicerca esito)
    {
        if (_voci.TryGetValue(chiave, out var voce))
        {
            if (voce.Scadenza > _adesso()) { esito = voce.Esito; return true; }
            _voci.TryRemove(chiave, out _); // scaduta: pulizia pigra
        }
        esito = default!;
        return false;
    }

    /// <summary>Memorizza l'esito con scadenza <c>adesso + ttl</c>, applicando il tetto di capienza.</summary>
    public void Set(string chiave, EsitoRicerca esito)
    {
        _voci[chiave] = new Voce(_adesso() + _ttl, esito);
        if (_voci.Count > _capienzaMax) Sfoltisci();
    }

    private void Sfoltisci()
    {
        var ora = _adesso();
        foreach (var kv in _voci)
            if (kv.Value.Scadenza <= ora) _voci.TryRemove(kv.Key, out _);

        // Se ancora oltre il tetto, rimuove le voci con scadenza più vicina finché rientra.
        while (_voci.Count > _capienzaMax)
        {
            var piuVicina = _voci.OrderBy(kv => kv.Value.Scadenza).Select(kv => kv.Key).FirstOrDefault();
            if (piuVicina is null || !_voci.TryRemove(piuVicina, out _)) break;
        }
    }
}
