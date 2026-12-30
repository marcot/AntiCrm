using AntiCrm.Enrichment.Email;

namespace AntiCrm.Enrichment.Reportaziende;

/// <summary>
/// Lettura delle schede reportaziende.it tramite il pool di proxy pubblici della verifica email (stessa logica).
/// Ogni lettura passa sempre da un proxy: senza proxy non si legge nulla. Il proxy e la sua sessione (con i cookie)
/// restano in uso per <see cref="RichiestePerProxy"/> schede, poi si cambia IP e si fa un nuovo login: così nessun
/// IP accumula troppe letture sull'abbonamento. Su errore di rete il proxy viene segnalato e si passa al successivo
/// (con una nuova sessione). Se il sito rifiuta l'IP, il proxy va in quarantena.
/// </summary>
public sealed class ClientReportaziende(IEmailProxyPool pool, Func<string, SessioneReportaziende> sessioneSu, int tentativi = 3)
    : IDisposable
{
    /// <summary>Schede lette con lo stesso proxy prima di passare al successivo.</summary>
    public const int RichiestePerProxy = 5;

    private readonly SemaphoreSlim _lock = new(1, 1);
    private string? _proxy;
    private SessioneReportaziende? _sessione;
    private int _richieste;
    /// <summary>Ultimo proxy lasciato per il ciclo: alla scelta successiva si prova a non riusarlo.</summary>
    private string? _ultimoProxy;

    public async Task<LetturaReportaziende> LeggiAsync(string url, CancellationToken ct)
    {
        await _lock.WaitAsync(ct);
        try
        {
            var provati = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < tentativi; i++)
            {
                await pool.PrepareAsync(ct);
                if (_sessione is null || _proxy is null)
                {
                    var proxy = Scegli(provati);
                    if (proxy is null) return new(StatoLetturaReportaziende.NessunProxy, "");
                    provati.Add(proxy);
                    _proxy = proxy;
                    _sessione = sessioneSu(proxy);
                }

                var lettura = await _sessione.LeggiAsync(url, ct);
                switch (lettura.Stato)
                {
                    case StatoLetturaReportaziende.NonRaggiungibile:
                        pool.Report(_proxy, false);
                        Scarta();
                        break;
                    case StatoLetturaReportaziende.Bloccato:
                        pool.Quarantine(_proxy, "reportaziende.it ha rifiutato il proxy");
                        Scarta();
                        break;
                    default:
                        // Il proxy ha risposto: successo, o errore delle credenziali/del piano, che non dipendono dal proxy.
                        pool.Report(_proxy, true);
                        _richieste++;
                        if (_richieste >= RichiestePerProxy)
                        {
                            _ultimoProxy = _proxy;
                            Scarta();
                        }
                        return lettura;
                }
            }
            return new(StatoLetturaReportaziende.NonRaggiungibile, "");
        }
        finally { _lock.Release(); }
    }

    /// <summary>Preferisce un proxy diverso dall'ultimo usato; riusa quello se è l'unico disponibile.</summary>
    private string? Scegli(HashSet<string> provati)
    {
        var escludi = new HashSet<string>(provati, StringComparer.Ordinal);
        if (_ultimoProxy is not null) escludi.Add(_ultimoProxy);
        return pool.Acquire(escludi) ?? pool.Acquire(provati);
    }

    private void Scarta()
    {
        _sessione?.Dispose();
        _sessione = null;
        _proxy = null;
        _richieste = 0;
    }

    public void Dispose()
    {
        Scarta();
        _lock.Dispose();
    }
}
