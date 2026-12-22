using AntiCrm.Api.Infrastructure;

namespace AntiCrm.Api.Features.Beta;

/// <summary>
/// Limiti dell'iscrizione alla beta, tutti con memoria costante.
/// Dietro il proxy l'indirizzo di rete è quello del proxy per tutti i visitatori e `X-Forwarded-For` non è affidabile, quindi un limite
/// «per indirizzo» o collassa su un'unica chiave (un visitatore blocca gli altri) oppure si aggira cambiando intestazione, e una
/// partizione per ogni valore visto cresce senza fine. Qui l'indirizzo dichiarato si riduce a un numero fisso di partizioni, e a
/// proteggere davvero database e posta sono i tetti complessivi: iscrizioni all'ora, righe totali, email agli Admin all'ora.
/// Rischio residuo, accettato: chi falsifica l'intestazione sceglie le partizioni da saturare e può negare il modulo agli altri
/// (servono circa 256 × il limite per partizione richieste all'ora); non può riempire il database né la posta. La difesa piena
/// richiede un indirizzo del client affidabile (proxy fidato con `KnownProxies`) o un controllo esterno come Turnstile.
/// </summary>
public sealed class BetaLimite(AppSettings settings)
{
    public const int Partizioni = 256;
    private static readonly TimeSpan Finestra = TimeSpan.FromHours(1);

    private readonly object _lock = new();
    private readonly Dictionary<int, (DateTime Inizio, int N)> _perPartizione = [];
    private (DateTime Inizio, int N) _globale;
    private readonly Queue<DateTime> _email = new();

    /// <summary>L'orologio: i test lo spostano.</summary>
    public Func<DateTime> Adesso { get; set; } = () => DateTime.UtcNow;

    /// <summary>Riparte da zero (usato dalle prove).</summary>
    public void Azzera()
    {
        lock (_lock) { _perPartizione.Clear(); _globale = default; _email.Clear(); }
        Adesso = () => DateTime.UtcNow;
    }

    /// <summary>Partizioni in uso (non supera mai <see cref="Partizioni"/>).</summary>
    public int InUso { get { lock (_lock) return _perPartizione.Count; } }

    /// <summary>L'indirizzo dichiarato dal visitatore, come migliore stima: serve solo a distribuire i limiti, mai a garantirli.</summary>
    public static string Chiave(HttpContext ctx)
    {
        var dichiarato = ctx.Request.Headers["CF-Connecting-IP"].FirstOrDefault() ?? ctx.Request.Headers["X-Forwarded-For"].FirstOrDefault();
        // Un'intestazione può pesare decine di KB: serve solo a scegliere una partizione, ne bastano i primi caratteri.
        if (dichiarato is { Length: > 64 }) dichiarato = dichiarato[..64];
        return (dichiarato?.Split(',')[0] ?? ctx.Connection.RemoteIpAddress?.ToString() ?? "").Trim();
    }

    public static int Partizione(string chiave)
    {
        // FNV-1a: stabile tra i riavvii, a differenza di string.GetHashCode.
        uint h = 2166136261;
        foreach (var c in chiave) h = (h ^ c) * 16777619;
        return (int)(h % Partizioni);
    }

    /// <summary>Vero se l'invio può procedere: rispetta il tetto della propria partizione e quello complessivo. Chi lo ottiene deve chiamare <see cref="Rimborsa"/> se non registra un'iscrizione.</summary>
    public bool Consenti(string chiave)
    {
        var ora = Adesso();
        lock (_lock)
        {
            if (ora - _globale.Inizio >= Finestra) _globale = (ora, 0);
            var p = Partizione(chiave);
            var (inizio, n) = _perPartizione.GetValueOrDefault(p);
            if (ora - inizio >= Finestra) (inizio, n) = (ora, 0);
            if (n >= settings.BetaRateLimit || _globale.N >= settings.BetaRateGlobale) return false;
            _perPartizione[p] = (inizio, n + 1);
            _globale = (_globale.Inizio, _globale.N + 1);
            return true;
        }
    }

    /// <summary>
    /// Restituisce il posto preso nel tetto complessivo. Il tetto complessivo conta le iscrizioni vere (righe ed email agli Admin),
    /// non i tentativi: chi invia dati non validi, la trappola o un indirizzo già iscritto non toglie posti a nessuno.
    /// </summary>
    public void Rimborsa()
    {
        lock (_lock) if (_globale.N > 0) _globale = (_globale.Inizio, _globale.N - 1);
    }

    /// <summary>Al massimo qualche email agli Admin all'ora: oltre, l'elenco in app resta la fonte e nessuno viene sommerso.</summary>
    public bool PuoAvvisare()
    {
        var ora = Adesso();
        lock (_lock)
        {
            while (_email.Count > 0 && ora - _email.Peek() >= Finestra) _email.Dequeue();
            if (_email.Count >= settings.BetaEmailAdminOra) return false;
            _email.Enqueue(ora);
            return true;
        }
    }
}
