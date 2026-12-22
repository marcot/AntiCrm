using AntiCrm.Enrichment.Email;
using AntiCrm.Enrichment.Http;
using AntiCrm.Enrichment.Reportaziende;

namespace AntiCrm.Enrichment.Tests;

/// <summary>
/// Rotazione dei proxy pubblici per reportaziende.it: stessa logica della verifica email. Il proxy resta in uso per
/// <see cref="ClientReportaziende.RichiestePerProxy"/> schede, poi si cambia; su errore di rete si segnala e si passa
/// al successivo; su blocco del sito va in quarantena.
/// </summary>
public class ClientReportaziendeTests
{
    private const string Sbloccata = "<div id=\"web\"><a href=\"https://www.acme-esempio.it/\">Sito</a></div>";
    private const string Url = "https://www.reportaziende.it/acme";

    [Fact]
    public async Task Errore_di_rete_segnala_il_proxy_e_passa_al_successivo()
    {
        var pool = new PoolFinto("socks5://a:1080", "socks5://b:1080");
        using var client = Client(pool, p => p.EndsWith("a:1080") ? new FetcherRotto() : new FetcherSbloccato());

        var lettura = await client.LeggiAsync(Url, CancellationToken.None);

        Assert.Equal(StatoLetturaReportaziende.Ok, lettura.Stato);
        Assert.Contains(("socks5://a:1080", false), pool.Esiti);
        Assert.Contains(("socks5://b:1080", true), pool.Esiti);
        Assert.Empty(pool.Quarantenati);
    }

    [Fact]
    public async Task Sito_che_rifiuta_l_ip_mette_il_proxy_in_quarantena()
    {
        var pool = new PoolFinto("socks5://c:1080", "socks5://b:1080");
        using var client = Client(pool, p => p.EndsWith("c:1080") ? new FetcherRifiuta() : new FetcherSbloccato());

        var lettura = await client.LeggiAsync(Url, CancellationToken.None);

        Assert.Equal(StatoLetturaReportaziende.Ok, lettura.Stato);
        Assert.Equal(["socks5://c:1080"], pool.Quarantenati);
    }

    [Fact]
    public async Task Proxy_resta_in_uso_per_cinque_schede()
    {
        var pool = new PoolFinto("socks5://a:1080", "socks5://b:1080");
        var usati = new List<string>();
        using var client = ClientConRegistro(pool, usati);

        for (var i = 0; i < ClientReportaziende.RichiestePerProxy; i++)
            Assert.Equal(StatoLetturaReportaziende.Ok, (await client.LeggiAsync(Url, CancellationToken.None)).Stato);

        Assert.Equal(["socks5://a:1080"], usati);
    }

    [Fact]
    public async Task Dopo_cinque_schede_passa_a_un_altro_proxy()
    {
        var pool = new PoolFinto("socks5://a:1080", "socks5://b:1080");
        var usati = new List<string>();
        using var client = ClientConRegistro(pool, usati);

        for (var i = 0; i < ClientReportaziende.RichiestePerProxy + 1; i++)
            await client.LeggiAsync(Url, CancellationToken.None);

        Assert.Equal(["socks5://a:1080", "socks5://b:1080"], usati);
    }

    [Fact]
    public async Task Con_un_solo_proxy_il_ciclo_riusa_lo_stesso_senza_fermarsi()
    {
        var pool = new PoolFinto("socks5://a:1080");
        var usati = new List<string>();
        using var client = ClientConRegistro(pool, usati);

        for (var i = 0; i < ClientReportaziende.RichiestePerProxy * 2; i++)
            Assert.Equal(StatoLetturaReportaziende.Ok, (await client.LeggiAsync(Url, CancellationToken.None)).Stato);

        Assert.Equal(["socks5://a:1080", "socks5://a:1080"], usati);
    }

    [Fact]
    public async Task Pool_vuoto_non_legge_nulla()
    {
        var pool = new PoolFinto();
        using var client = Client(pool, _ => new FetcherSbloccato());

        var lettura = await client.LeggiAsync(Url, CancellationToken.None);

        Assert.Equal(StatoLetturaReportaziende.NessunProxy, lettura.Stato);
    }

    private static ClientReportaziende Client(IEmailProxyPool pool, Func<string, IWebFetcher> fetcherPer) =>
        new(pool, proxy => new SessioneReportaziende(fetcherPer(proxy), "utente", "segreto"));

    /// <summary>Client che registra, in ordine, il proxy di ogni nuova sessione (cioè ogni cambio di IP).</summary>
    private static ClientReportaziende ClientConRegistro(IEmailProxyPool pool, List<string> usati) =>
        new(pool, proxy =>
        {
            usati.Add(proxy);
            return new SessioneReportaziende(new FetcherSbloccato(), "utente", "segreto");
        });

    /// <summary>Pool finto: restituisce i proxy in ordine, senza quelli già provati, e registra gli esiti.</summary>
    private sealed class PoolFinto(params string[] proxies) : IEmailProxyPool
    {
        public readonly List<(string Proxy, bool Ok)> Esiti = [];
        public readonly List<string> Quarantenati = [];
        public int Acquisizioni;

        public Task<IReadOnlyList<string>> PrepareAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<string>>(proxies);

        public string? Acquire(IReadOnlySet<string>? exclude = null)
        {
            Acquisizioni++;
            return proxies.FirstOrDefault(p => exclude is null || !exclude.Contains(p));
        }

        public void Report(string proxy, bool ok) => Esiti.Add((proxy, ok));

        public void Quarantine(string proxy, string reason) => Quarantenati.Add(proxy);
    }

    private sealed class FetcherRotto : IWebFetcher
    {
        public Task<HttpRisposta> GetAsync(string url, IReadOnlyDictionary<string, string>? headers = null, TimeSpan? timeout = null,
            bool insecure = false, CancellationToken ct = default) => throw new HttpRequestException("proxy non raggiungibile");

        public Task<HttpRisposta> PostFormAsync(string url, IReadOnlyDictionary<string, string> form, TimeSpan? timeout = null, CancellationToken ct = default) =>
            throw new HttpRequestException("proxy non raggiungibile");
    }

    private sealed class FetcherRifiuta : IWebFetcher
    {
        public Task<HttpRisposta> GetAsync(string url, IReadOnlyDictionary<string, string>? headers = null, TimeSpan? timeout = null,
            bool insecure = false, CancellationToken ct = default) => Task.FromResult(new HttpRisposta(403, url, ""));

        public Task<HttpRisposta> PostFormAsync(string url, IReadOnlyDictionary<string, string> form, TimeSpan? timeout = null, CancellationToken ct = default) =>
            Task.FromResult(new HttpRisposta(403, url, ""));
    }

    private sealed class FetcherSbloccato : IWebFetcher
    {
        public Task<HttpRisposta> GetAsync(string url, IReadOnlyDictionary<string, string>? headers = null, TimeSpan? timeout = null,
            bool insecure = false, CancellationToken ct = default) => Task.FromResult(new HttpRisposta(200, url, Sbloccata));

        public Task<HttpRisposta> PostFormAsync(string url, IReadOnlyDictionary<string, string> form, TimeSpan? timeout = null, CancellationToken ct = default) =>
            Task.FromResult(new HttpRisposta(200, url, "{\"success\":true}"));
    }
}
