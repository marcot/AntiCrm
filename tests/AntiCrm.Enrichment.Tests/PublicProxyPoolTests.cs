using System.Net;
using System.Net.Http;
using AntiCrm.Enrichment.Email;

namespace AntiCrm.Enrichment.Tests;

public class PublicProxyPoolTests
{
    private sealed class ListHandler(string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
    }

    private sealed class FakeSpamhaus(HashSet<string> listed, bool enabled = true) : ISpamhausProxyChecker
    {
        private int _checked;
        public int Checked => _checked;
        public List<string> Indirizzi { get; } = [];
        public Task<bool> IsEnabledAsync(CancellationToken ct) => Task.FromResult(enabled);

        public Task<SpamhausProxyCheckResult> CheckAsync(string proxy, CancellationToken ct)
        {
            Interlocked.Increment(ref _checked);
            return Task.FromResult(listed.Contains(proxy)
                ? new SpamhausProxyCheckResult(SpamhausProxyVerdict.Listed, 1, 1)
                : new SpamhausProxyCheckResult(SpamhausProxyVerdict.Clean, 1, 0));
        }

        public Task<SpamhausProxyCheckResult> CheckAddressAsync(IPAddress address, CancellationToken ct)
        {
            Interlocked.Increment(ref _checked);
            lock (Indirizzi) Indirizzi.Add(address.ToString());
            return Task.FromResult(listed.Contains(address.ToString())
                ? new SpamhausProxyCheckResult(SpamhausProxyVerdict.Listed, 1, 1)
                : new SpamhausProxyCheckResult(SpamhausProxyVerdict.Clean, 1, 0));
        }
    }

    private static string NuovoPercorso() => Path.Combine(Path.GetTempPath(), $"anticrm-proxy-{Guid.NewGuid():N}.txt");

    private static void Pulisci(string path)
    {
        File.Delete(path);
        File.Delete(path + ".quarantined");
    }

    [Fact]
    public async Task ProxyListatoDaSpamhaus_VieneSostituitoDaUnCandidatoSuccessivo()
    {
        var p1 = "socks5://1.1.1.1:1080";
        var p2 = "socks5://1.1.1.2:1080";
        var p3 = "socks5://1.1.1.3:1080";
        var body = $"{p1}\n{p2}\n{p3}\n";
        var path = Path.Combine(Path.GetTempPath(), $"anticrm-proxy-{Guid.NewGuid():N}.txt");
        try
        {
            using var http = new HttpClient(new ListHandler(body));
            var checker = new FakeSpamhaus([p1]);
            var pool = new PublicProxyPool(
                http,
                new PublicProxyPoolOptions(path, ValidationSample: 0, ValidationWorkers: 1, MaxSpamhausDiscards: 50),
                _ => Task.FromResult(2),
                spamhaus: checker,
                validateProxy: (_, _) => Task.FromResult(true));

            var ready = await pool.PrepareAsync(default);

            Assert.Equal(2, ready.Count);
            Assert.DoesNotContain(p1, ready);
            Assert.Contains(p2, ready);
            Assert.Contains(p3, ready);
            // L'ordine fra candidati equivalenti è casuale: p1 può essere controllato o no prima del target.
            Assert.InRange(checker.Checked, 2, 3);
            Assert.DoesNotContain(p1, File.ReadAllLines(path));
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".quarantined");
        }
    }

    [Fact]
    public async Task DieciPulitiFraSessantaCandidati_LascianoIlPoolUtilizzabileAncheSottoIlTarget()
    {
        var proxies = Enumerable.Range(1, 60).Select(i => $"socks5://1.1.4.{i}:1080").ToList();
        var path = NuovoPercorso();
        try
        {
            using var http = new HttpClient(new ListHandler(string.Join('\n', proxies)));
            var checker = new FakeSpamhaus(proxies.Skip(10).ToHashSet());
            var pool = new PublicProxyPool(
                http,
                new PublicProxyPoolOptions(path, ValidationSample: 0, ValidationWorkers: 1, MaxSpamhausDiscards: 100),
                _ => Task.FromResult(20),
                spamhaus: checker,
                validateProxy: (_, _) => Task.FromResult(true));

            var ready = await pool.PrepareAsync(default);

            Assert.Equal(10, ready.Count);
            Assert.Equal(60, checker.Checked);
            Assert.Equal("candidati esauriti", pool.Diagnostics().LastRefreshStats!.Funnel!.StopReason);
        }
        finally { Pulisci(path); }
    }

    [Fact]
    public async Task ProxyIrraggiungibili_NonConsumanoIlLimiteDegliScartiSpamhaus()
    {
        // Prima il contatore degli scarti partiva dagli irraggiungibili (di norma l'80% dei provati): superava
        // subito il limite, i sostituti non venivano cercati e il pool restava vuoto.
        var morti = Enumerable.Range(1, 80).Select(i => $"socks5://2.2.1.{i}:1080").ToList();
        var listati = Enumerable.Range(1, 5).Select(i => $"socks5://2.2.2.{i}:1080").ToList();
        var puliti = Enumerable.Range(1, 3).Select(i => $"socks5://2.2.3.{i}:1080").ToList();
        var path = NuovoPercorso();
        try
        {
            using var http = new HttpClient(new ListHandler(string.Join('\n', [.. morti, .. listati, .. puliti])));
            var checker = new FakeSpamhaus(listati.ToHashSet());
            var pool = new PublicProxyPool(
                http,
                new PublicProxyPoolOptions(path, ValidationSample: 0, ValidationWorkers: 4, MaxSpamhausDiscards: 10),
                _ => Task.FromResult(3),
                spamhaus: checker,
                validateProxy: (p, _) => Task.FromResult(!morti.Contains(p)),
                minimumReadyAfterSpamhaus: _ => Task.FromResult(3));

            var ready = await pool.PrepareAsync(default);

            Assert.Equal(puliti.Order(), ready.Order());
            // L'ordine è casuale: il target può arrivare prima di aver provato tutti i candidati.
            var stats = pool.Diagnostics().LastRefreshStats!;
            Assert.InRange(stats.SpamhausBlocked, 0, 5);
            Assert.Null(stats.Error);
        }
        finally { Pulisci(path); }
    }

    [Fact]
    public async Task LimiteDeiListati_FermaLaRicercaEFaFallireIlRefresh()
    {
        var proxies = Enumerable.Range(1, 60).Select(i => $"socks5://1.1.2.{i}:1080").ToList();
        var path = NuovoPercorso();
        try
        {
            using var http = new HttpClient(new ListHandler(string.Join('\n', proxies)));
            var checker = new FakeSpamhaus(proxies.ToHashSet());
            var pool = new PublicProxyPool(
                http,
                new PublicProxyPoolOptions(path, ValidationSample: 0, ValidationWorkers: 1, MaxSpamhausDiscards: 50),
                _ => Task.FromResult(2),
                spamhaus: checker,
                validateProxy: (_, _) => Task.FromResult(true));

            var ex = await Assert.ThrowsAsync<ProxyPoolValidationException>(() => pool.PrepareAsync(default));

            Assert.Equal(0, ex.Stats.Ready);
            Assert.Equal(50, ex.Stats.SpamhausBlocked);
            Assert.Equal(50, checker.Checked);
            Assert.Contains("50 listati", ex.Message);
        }
        finally { Pulisci(path); }
    }

    [Fact]
    public async Task RefreshSpamhausFallito_SiRipresentaSubitoSenzaRifareLaRicerca()
    {
        var proxies = Enumerable.Range(1, 5).Select(i => $"socks5://1.1.7.{i}:1080").ToList();
        var path = NuovoPercorso();
        try
        {
            var handler = new CountingHandler(string.Join('\n', proxies));
            using var http = new HttpClient(handler);
            var checker = new FakeSpamhaus(proxies.ToHashSet());
            var pool = new PublicProxyPool(
                http,
                new PublicProxyPoolOptions(path, ValidationSample: 0, ValidationWorkers: 1),
                _ => Task.FromResult(2),
                spamhaus: checker,
                validateProxy: (_, _) => Task.FromResult(true));

            await Assert.ThrowsAsync<ProxyPoolValidationException>(() => pool.PrepareAsync(default));
            var chiamate = handler.Calls;
            var controlli = checker.Checked;

            var ex = await Assert.ThrowsAsync<ProxyPoolValidationException>(() => pool.PrepareAsync(default));

            Assert.Equal(chiamate, handler.Calls);
            Assert.Equal(controlli, checker.Checked);
            Assert.Contains("Spamhaus", ex.Message);

            // Rigenera (Invalidate) permette di ritentare subito.
            Assert.True(pool.Invalidate());
            await Assert.ThrowsAsync<ProxyPoolValidationException>(() => pool.PrepareAsync(default));
            Assert.True(handler.Calls > chiamate);
        }
        finally { Pulisci(path); }
    }

    [Fact]
    public async Task Spamhaus_ControllaLIpDiUscita_ENonQuelloDIngresso()
    {
        var ingresso = "socks5://3.3.3.1:1080";
        var path = NuovoPercorso();
        try
        {
            using var http = new HttpClient(new ListHandler(ingresso));
            var checker = new FakeSpamhaus(["9.9.9.9"]);
            var pool = new PublicProxyPool(
                http,
                new PublicProxyPoolOptions(path, ValidationSample: 0, ValidationWorkers: 1),
                _ => Task.FromResult(1),
                spamhaus: checker,
                minimumReadyAfterSpamhaus: _ => Task.FromResult(1),
                probeProxy: (_, _) => Task.FromResult(new ProxyProbeResult(ProxyProbeStage.Ok, IPAddress.Parse("9.9.9.9"))));

            await Assert.ThrowsAsync<ProxyPoolValidationException>(() => pool.PrepareAsync(default));

            Assert.Equal(["9.9.9.9"], checker.Indirizzi);
        }
        finally { Pulisci(path); }
    }

    [Fact]
    public async Task ProxyConLoStessoIpDiUscita_ValgonoUnoSolo()
    {
        var proxies = Enumerable.Range(1, 6).Select(i => $"socks5://4.4.4.{i}:1080").ToList();
        var path = NuovoPercorso();
        try
        {
            using var http = new HttpClient(new ListHandler(string.Join('\n', proxies)));
            var pool = new PublicProxyPool(
                http,
                new PublicProxyPoolOptions(path, ValidationSample: 0, ValidationWorkers: 1),
                _ => Task.FromResult(5),
                // Tutti escono da due soli IP: un gateway con molti ingressi non moltiplica gli IP.
                probeProxy: (p, _) => Task.FromResult(new ProxyProbeResult(ProxyProbeStage.Ok,
                    IPAddress.Parse(p.EndsWith("1:1080") || p.EndsWith("2:1080") ? "8.8.4.4" : "8.8.8.8"))));

            var ready = await pool.PrepareAsync(default);

            Assert.Equal(2, ready.Count);
            Assert.Equal(4, pool.Diagnostics().LastRefreshStats!.Funnel!.DuplicateExit);
        }
        finally { Pulisci(path); }
    }

    [Fact]
    public async Task DelloStessoIp_SiProvanoAlMassimoDuePorte()
    {
        var proxies = Enumerable.Range(1, 50).Select(i => $"socks5://5.5.5.5:{2000 + i}").Append("socks5://5.5.5.6:1080").ToList();
        var path = NuovoPercorso();
        var provati = new List<string>();
        try
        {
            using var http = new HttpClient(new ListHandler(string.Join('\n', proxies)));
            var pool = new PublicProxyPool(
                http,
                new PublicProxyPoolOptions(path, ValidationSample: 0, ValidationWorkers: 1),
                _ => Task.FromResult(10),
                validateProxy: (p, _) =>
                {
                    lock (provati) provati.Add(p);
                    return Task.FromResult(false);
                });

            await pool.PrepareAsync(default);

            Assert.Equal(3, provati.Count);
            Assert.Equal(2, provati.Count(p => p.Contains("5.5.5.5:")));
        }
        finally { Pulisci(path); }
    }

    [Fact]
    public async Task IProxyGiaValidati_SiRiprovanoPerPrimi()
    {
        var vecchio = "socks5://6.6.6.1:1080";
        var nuovi = Enumerable.Range(2, 30).Select(i => $"socks5://6.6.6.{i}:1080").ToList();
        var path = NuovoPercorso();
        var provati = new List<string>();
        try
        {
            File.WriteAllLines(path, ["# lista precedente", vecchio]);
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-1));
            using var http = new HttpClient(new ListHandler(string.Join('\n', nuovi)));
            var pool = new PublicProxyPool(
                http,
                new PublicProxyPoolOptions(path, ValidationSample: 0, ValidationWorkers: 1),
                _ => Task.FromResult(1),
                validateProxy: (p, _) =>
                {
                    lock (provati) provati.Add(p);
                    return Task.FromResult(true);
                });

            var ready = await pool.PrepareAsync(default);

            Assert.Equal(vecchio, provati[0]);
            Assert.Equal([vecchio], ready);
        }
        finally { Pulisci(path); }
    }

    [Fact]
    public async Task PoolSottoLaSoglia_SiRifornisceSenzaAttendereLaScadenza()
    {
        var proxies = Enumerable.Range(1, 4).Select(i => $"socks5://7.7.7.{i}:1080").ToList();
        var path = NuovoPercorso();
        try
        {
            var handler = new CountingHandler(string.Join('\n', proxies));
            using var http = new HttpClient(handler);
            var pool = new PublicProxyPool(
                http,
                new PublicProxyPoolOptions(path, ValidationSample: 0, ValidationWorkers: 1, LowWaterPercent: 50,
                    MinRefreshIntervalMinutes: 0),
                _ => Task.FromResult(4),
                validateProxy: (_, _) => Task.FromResult(true));

            Assert.Equal(4, (await pool.PrepareAsync(default)).Count);
            var chiamate = handler.Calls;

            pool.Quarantine(proxies[0], "test");
            await pool.PrepareAsync(default);
            Assert.Equal(chiamate, handler.Calls); // 3 su 4: sopra la soglia del 50%

            pool.Quarantine(proxies[1], "test");
            pool.Quarantine(proxies[2], "test");
            await pool.PrepareAsync(default);
            Assert.True(handler.Calls > chiamate); // 1 su 4: si rifornisce
        }
        finally { Pulisci(path); }
    }

    [Fact]
    public void ParseSource_RiconosceIFormatiDegliAggregatori_EScartaGliAltriProtocolli()
    {
        var text = """
            1.2.3.4:1080
            socks5://5.6.7.8:9050
            socks5h://9.9.9.9:1081
            http://10.0.0.1:8080
            socks4://11.11.11.11:4145
            {"ip":"x","proxy":"socks5://12.12.12.12:7777"}
            13.13.13.13:1080 IT elite
            """;

        var found = PublicProxyPool.ParseSource(text);

        Assert.Equal(
            ["socks5://1.2.3.4:1080", "socks5://12.12.12.12:7777", "socks5://13.13.13.13:1080", "socks5://5.6.7.8:9050", "socks5://9.9.9.9:1081"],
            found.Order());
    }

    [Fact]
    public async Task SogliaMinimaSpamhausPersonalizzata_DeterminaSeIlPoolRestaUtilizzabile()
    {
        var proxies = Enumerable.Range(1, 12).Select(i => $"socks5://1.1.5.{i}:1080").ToList();
        var path = Path.Combine(Path.GetTempPath(), $"anticrm-proxy-{Guid.NewGuid():N}.txt");
        try
        {
            using var http = new HttpClient(new ListHandler(string.Join('\n', proxies)));
            var checker = new FakeSpamhaus(proxies.Skip(2).ToHashSet());
            var pool = new PublicProxyPool(
                http,
                new PublicProxyPoolOptions(path, ValidationSample: 0, ValidationWorkers: 1),
                _ => Task.FromResult(10),
                spamhaus: checker,
                validateProxy: (_, _) => Task.FromResult(true),
                minimumReadyAfterSpamhaus: _ => Task.FromResult(2));

            var ready = await pool.PrepareAsync(default);

            Assert.Equal(2, ready.Count);
            Assert.Equal(2, pool.Diagnostics().LastRefreshStats!.Ready);
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".quarantined");
        }
    }

    [Fact]
    public async Task SogliaMinimaSpamhausPersonalizzata_SeNonRaggiuntaFaFallireIlRefresh()
    {
        var proxies = Enumerable.Range(1, 12).Select(i => $"socks5://1.1.6.{i}:1080").ToList();
        var path = Path.Combine(Path.GetTempPath(), $"anticrm-proxy-{Guid.NewGuid():N}.txt");
        try
        {
            using var http = new HttpClient(new ListHandler(string.Join('\n', proxies)));
            var checker = new FakeSpamhaus(proxies.Skip(2).ToHashSet());
            var pool = new PublicProxyPool(
                http,
                new PublicProxyPoolOptions(path, ValidationSample: 0, ValidationWorkers: 1),
                _ => Task.FromResult(10),
                spamhaus: checker,
                validateProxy: (_, _) => Task.FromResult(true),
                minimumReadyAfterSpamhaus: _ => Task.FromResult(3));

            var ex = await Assert.ThrowsAsync<ProxyPoolValidationException>(() => pool.PrepareAsync(default));

            Assert.Equal(2, ex.Stats.Ready);
            Assert.Contains("almeno 3", ex.Message);
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".quarantined");
        }
    }

    [Fact]
    public async Task FiltroDisattivato_NonInterrogaSpamhaus()
    {
        var p = "socks5://1.1.3.1:1080";
        var path = Path.Combine(Path.GetTempPath(), $"anticrm-proxy-{Guid.NewGuid():N}.txt");
        try
        {
            using var http = new HttpClient(new ListHandler(p));
            var checker = new FakeSpamhaus([p], enabled: false);
            var pool = new PublicProxyPool(
                http,
                new PublicProxyPoolOptions(path, ValidationSample: 0, ValidationWorkers: 1),
                _ => Task.FromResult(1),
                spamhaus: checker,
                validateProxy: (_, _) => Task.FromResult(true));

            var ready = await pool.PrepareAsync(default);

            Assert.Single(ready);
            Assert.Equal(0, checker.Checked);
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".quarantined");
        }
    }

    private sealed class CountingHandler(string body) : HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        }
    }

    [Fact]
    public async Task Invalidate_SvuotaIlPoolECancellaLaLista_ELaPreparazioneRiscaricaLeFonti()
    {
        var p = "socks5://1.1.4.1:1080";
        var bloccato = "socks5://1.1.4.2:1080";
        var path = Path.Combine(Path.GetTempPath(), $"anticrm-proxy-{Guid.NewGuid():N}.txt");
        try
        {
            var handler = new CountingHandler($"{p}\n{bloccato}\n");
            using var http = new HttpClient(handler);
            var pool = new PublicProxyPool(
                http,
                new PublicProxyPoolOptions(path, ValidationSample: 0, ValidationWorkers: 1),
                _ => Task.FromResult(5),
                validateProxy: (_, _) => Task.FromResult(true));

            await pool.PrepareAsync(default);
            pool.Quarantine(bloccato, "test");
            await pool.PrepareAsync(default);
            var chiamatePrima = handler.Calls;
            Assert.True(File.Exists(path));

            Assert.True(pool.Invalidate());

            Assert.False(File.Exists(path));
            Assert.False(pool.Diagnostics().Loaded);
            Assert.Equal(0, pool.Diagnostics().Ready);
            Assert.Null(pool.Acquire());

            var ready = await pool.PrepareAsync(default);

            Assert.True(handler.Calls > chiamatePrima);
            Assert.Equal([p], ready);
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".quarantined");
        }
    }

    [Fact]
    public async Task Invalidate_ConRefreshInCorso_NonToccaNulla()
    {
        var p = "socks5://1.1.5.1:1080";
        var path = Path.Combine(Path.GetTempPath(), $"anticrm-proxy-{Guid.NewGuid():N}.txt");
        var avviato = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sblocca = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            using var http = new HttpClient(new ListHandler(p));
            var pool = new PublicProxyPool(
                http,
                new PublicProxyPoolOptions(path, ValidationSample: 0, ValidationWorkers: 1),
                _ => Task.FromResult(1),
                validateProxy: async (_, _) =>
                {
                    avviato.TrySetResult();
                    await sblocca.Task;
                    return true;
                });

            var refresh = pool.PrepareAsync(default);
            await avviato.Task.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.False(pool.Invalidate());
            Assert.True(pool.Diagnostics().Refreshing);

            sblocca.SetResult();
            Assert.Equal([p], await refresh);
            Assert.True(File.Exists(path));
            Assert.False(pool.Diagnostics().Refreshing);
            Assert.Equal(1, pool.Diagnostics().Ready);
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".quarantined");
        }
    }
}
