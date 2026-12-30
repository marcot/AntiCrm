using System.Diagnostics;
using AntiCrm.Enrichment.Http;
using AntiCrm.Enrichment.LinkedIn;

namespace AntiCrm.Enrichment.Tests;

public class LinkedInCooldownTests
{
    /// <summary>Registra l'istante di inizio di ogni richiesta di rete.</summary>
    private sealed class FakeTemporizzato : ILinkedInHttp
    {
        private readonly Stopwatch _orologio = Stopwatch.StartNew();
        public Dictionary<string, TimeSpan> Inizi { get; } = [];
        public Task<HttpRisposta> GetAsync(string url, string accept, CancellationToken ct)
        {
            lock (Inizi) Inizi[url] = _orologio.Elapsed;
            return Task.FromResult(new HttpRisposta(200, url, "<html>ok</html>"));
        }
    }

    [Fact]
    public async Task Cooldown_NonBloccaIlWorkerSuccessivo()
    {
        var http = new FakeTemporizzato();
        // Pacing di 1 ms, cooldown fisso di 1.5 s: il secondo worker non deve aspettare il cooldown del primo.
        var sessione = new LinkedInSession(http, TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(1),
            TimeSpan.FromSeconds(1.5), TimeSpan.FromSeconds(1.5));

        var primo = sessione.GetHtmlAsync("/company/a/");
        await Task.Delay(100); // il primo entra nel lock e fa la richiesta
        var secondo = sessione.GetHtmlAsync("/company/b/");
        await Task.WhenAll(primo, secondo);

        var inizioA = http.Inizi[LinkedInSession.Base + "/company/a/"];
        var inizioB = http.Inizi[LinkedInSession.Base + "/company/b/"];
        // Se il cooldown tenesse il lock, B partirebbe solo dopo ~1.5 s dall'inizio di A.
        Assert.True(inizioB - inizioA < TimeSpan.FromSeconds(1),
            $"B è partito {(inizioB - inizioA).TotalSeconds:F2}s dopo A: il cooldown occupa il lock");
    }

    [Fact]
    public async Task Cooldown_ApplicatoDopoUnaRichiestaDiRete()
    {
        var http = new FakeTemporizzato();
        var sessione = new LinkedInSession(http, TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(1),
            TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));

        var sw = Stopwatch.StartNew();
        await sessione.GetHtmlAsync("/company/a/");
        sw.Stop();

        Assert.True(sw.Elapsed >= TimeSpan.FromSeconds(0.9),
            $"la chiamata è durata {sw.Elapsed.TotalSeconds:F2}s: il cooldown non è stato applicato");
    }

    /// <summary>Conta quante richieste sono in volo nello stesso istante.</summary>
    private sealed class FakeConcorrenza : ILinkedInHttp
    {
        private int _inVolo;
        public int MassimoInVolo { get; private set; }
        public async Task<HttpRisposta> GetAsync(string url, string accept, CancellationToken ct)
        {
            var n = Interlocked.Increment(ref _inVolo);
            lock (this) MassimoInVolo = Math.Max(MassimoInVolo, n);
            await Task.Delay(80, ct);
            Interlocked.Decrement(ref _inVolo);
            return new HttpRisposta(200, url, "<html>ok</html>");
        }
    }

    [Fact]
    public async Task Gate_CondivisoSerializzaLeRichiesteDiSessioniDiverse()
    {
        var http = new FakeConcorrenza();
        var gate = new SemaphoreSlim(1, 1);
        // Due sessioni (due cookie, due utenti) con lo stesso gate di processo.
        var a = new LinkedInSession(http, TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(1), TimeSpan.Zero, TimeSpan.Zero, gate);
        var b = new LinkedInSession(http, TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(1), TimeSpan.Zero, TimeSpan.Zero, gate);

        await Task.WhenAll(
            a.GetHtmlAsync("/company/1/"), a.GetHtmlAsync("/company/2/"),
            b.GetHtmlAsync("/company/3/"), b.GetHtmlAsync("/company/4/"));

        Assert.Equal(1, http.MassimoInVolo);
    }

    [Fact]
    public async Task Gate_SenzaGateCondivisoLeSessioniSiSovrappongono()
    {
        // Controllo: senza gate condiviso le sessioni possono sovrapporsi, quindi il test sopra è significativo.
        var http = new FakeConcorrenza();
        var a = new LinkedInSession(http, TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(1), TimeSpan.Zero, TimeSpan.Zero);
        var b = new LinkedInSession(http, TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(1), TimeSpan.Zero, TimeSpan.Zero);

        await Task.WhenAll(a.GetHtmlAsync("/company/1/"), b.GetHtmlAsync("/company/3/"));

        Assert.Equal(2, http.MassimoInVolo);
    }

    /// <summary>Risponde 429 alla prima richiesta e 200 alle successive.</summary>
    private sealed class FakePrimoBloccato : ILinkedInHttp
    {
        private int _n;
        public Task<HttpRisposta> GetAsync(string url, string accept, CancellationToken ct)
        {
            var stato = Interlocked.Increment(ref _n) == 1 ? 429 : 200;
            return Task.FromResult(new HttpRisposta(stato, url, "<html>ok</html>"));
        }
    }

    [Fact]
    public async Task Gate_SiRilasciaDopoUnBloccoEPoiLaSessioneRiprende()
    {
        var sessione = new LinkedInSession(new FakePrimoBloccato(), TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(1),
            TimeSpan.Zero, TimeSpan.Zero);

        await Assert.ThrowsAsync<LinkedInBlockedException>(() => sessione.GetHtmlAsync("/company/a/"));
        // Se il gate fosse rimasto occupato, questa chiamata non tornerebbe mai.
        var html = await sessione.GetHtmlAsync("/company/b/").WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Contains("ok", html);
    }

    [Fact]
    public async Task Cooldown_CancellazioneDuranteLaPausaNonPerdeIlRisultato()
    {
        var http = new FakeTemporizzato();
        var sessione = new LinkedInSession(http, TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(1),
            TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));

        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        // La richiesta è già riuscita: la cancellazione arriva durante il cooldown e non deve far fallire la chiamata.
        var html = await sessione.GetHtmlAsync("/company/a/", ct: cts.Token);
        Assert.Contains("ok", html);
    }

    /// <summary>Non risponde mai: si ferma solo quando il token viene cancellato (come un tarpit senza timeout proprio).</summary>
    private sealed class FakeTarpit : ILinkedInHttp
    {
        public async Task<HttpRisposta> GetAsync(string url, string accept, CancellationToken ct)
        {
            await Task.Delay(Timeout.Infinite, ct);
            return new HttpRisposta(200, url, "");
        }
    }

    [Fact]
    public async Task Deadline_UnaRichiestaAppesaDiventaErroreDiRete()
    {
        // Deadline breve al posto dei 45 s di produzione: la richiesta deve chiudersi con un errore LinkedIn,
        // senza restare appesa.
        var sessione = new LinkedInSession(new FakeTarpit(), TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(1),
            TimeSpan.Zero, TimeSpan.Zero, richiestaDeadline: TimeSpan.FromMilliseconds(300));

        var sw = Stopwatch.StartNew();
        var ex = await Assert.ThrowsAsync<LinkedInException>(() => sessione.GetHtmlAsync("/company/a/"));
        sw.Stop();

        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), $"la deadline non è scattata: {sw.Elapsed.TotalSeconds:F1}s");
    }

    [Fact]
    public async Task Cooldown_CancellazioneDopoUnBloccoConservaLEccezioneDiBlocco()
    {
        // La richiesta fallisce con 429 e la cancellazione arriva durante la pausa: il chiamante deve vedere il blocco,
        // non una cancellazione che lo sostituisce.
        var sessione = new LinkedInSession(new FakePrimoBloccato(), TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(1),
            TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));

        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        await Assert.ThrowsAsync<LinkedInBlockedException>(() => sessione.GetHtmlAsync("/company/a/", ct: cts.Token));
    }

    [Fact]
    public async Task Cooldown_NonScattaSulleCacheHit()
    {
        var http = new FakeTemporizzato();
        var sessione = new LinkedInSession(http, TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(1),
            TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));

        await sessione.GetHtmlAsync("/company/a/");
        var sw = Stopwatch.StartNew();
        await sessione.GetHtmlAsync("/company/a/"); // cache hit: nessuna richiesta, nessun cooldown
        sw.Stop();

        Assert.Equal(1, sessione.CacheHits);
        Assert.True(sw.Elapsed < TimeSpan.FromMilliseconds(500),
            $"la cache hit ha impiegato {sw.Elapsed.TotalMilliseconds:F0} ms: non deve applicare il cooldown");
    }
}
