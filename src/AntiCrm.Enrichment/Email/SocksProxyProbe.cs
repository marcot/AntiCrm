using System.Net;
using System.Net.Sockets;
using System.Text;
using AntiCrm.Enrichment.Http;

namespace AntiCrm.Enrichment.Email;

/// <summary>Fase della verifica di un proxy in cui il candidato è stato scartato (o <see cref="Ok"/>).</summary>
public enum ProxyProbeStage
{
    Ok,
    /// <summary>Il proxy non risponde o non apre il tunnel SOCKS5 verso la porta 25.</summary>
    Tunnel,
    /// <summary>Il tunnel si apre ma dal server SMTP non arriva il banner 220: il proxy non trasporta dati.</summary>
    Smtp,
    /// <summary>Non è stato possibile leggere l'IP di uscita da un servizio di eco.</summary>
    Exit,
}

/// <summary>Esito della verifica: con <see cref="ExitAddress"/> l'IP che vedono davvero i server remoti.</summary>
public sealed record ProxyProbeResult(ProxyProbeStage Stage, IPAddress? ExitAddress = null)
{
    public bool Ok => Stage == ProxyProbeStage.Ok;
    public static readonly ProxyProbeResult Accettato = new(ProxyProbeStage.Ok);
    public static readonly ProxyProbeResult SenzaTunnel = new(ProxyProbeStage.Tunnel);
}

/// <summary>
/// Verifica end-to-end di un proxy SOCKS5 pubblico, pensata per l'uso reale del pool:
/// <list type="number">
/// <item>tunnel verso la porta 25 di un MX noto e lettura del banner <c>220</c> (molti proxy rifiutano la 25,
/// altri rispondono «tunnel aperto» al CONNECT ma poi non trasportano un byte);</item>
/// <item>richiesta HTTP a un servizio di eco per conoscere l'IP di uscita, che spesso non coincide con quello
/// d'ingresso (catene, nodi Tor, gateway): è quello da controllare su Spamhaus e su cui deduplicare.</item>
/// </list>
/// Gli host di prova vengono risolti una sola volta per refresh: migliaia di candidati non devono generare
/// migliaia di query DNS (in container il resolver non ha cache e i timeout DNS diventavano scarti).
/// </summary>
internal sealed class SocksProxyProbe
{
    public static readonly string[] DefaultSmtpHosts =
        ["gmail-smtp-in.l.google.com", "alt1.gmail-smtp-in.l.google.com", "alt2.gmail-smtp-in.l.google.com"];

    /// <summary>Servizi di eco in chiaro (porta 80) che restituiscono solo l'IP del chiamante.</summary>
    public static readonly string[] DefaultEchoHosts = ["checkip.amazonaws.com", "icanhazip.com", "api.ipify.org"];

    private static readonly TimeSpan TunnelTimeout = TimeSpan.FromSeconds(7);
    private static readonly TimeSpan BannerTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan EchoTimeout = TimeSpan.FromSeconds(8);

    private readonly IPAddress[] _smtp;
    private readonly (string Host, IPAddress Address)[] _echo;
    private int _turno;

    private SocksProxyProbe(IPAddress[] smtp, (string, IPAddress)[] echo)
    {
        _smtp = smtp;
        _echo = echo;
    }

    public static async Task<SocksProxyProbe> CreateAsync(IReadOnlyList<string> smtpHosts, IReadOnlyList<string> echoHosts,
        CancellationToken ct)
    {
        var smtp = new List<IPAddress>();
        foreach (var host in smtpHosts)
            if (await ResolveIPv4Async(host, ct) is { } address) smtp.Add(address);
        var echo = new List<(string, IPAddress)>();
        foreach (var host in echoHosts)
            if (await ResolveIPv4Async(host, ct) is { } address) echo.Add((host, address));
        if (smtp.Count == 0)
            throw new InvalidOperationException("Impossibile risolvere gli MX di prova per la verifica dei proxy: controlla il DNS del server.");
        if (echo.Count == 0)
            throw new InvalidOperationException("Impossibile risolvere i servizi di eco per la verifica dei proxy: controlla il DNS del server.");
        return new SocksProxyProbe([.. smtp], [.. echo]);
    }

    public async Task<ProxyProbeResult> ProbeAsync(string proxy, CancellationToken ct)
    {
        var turno = (uint)Interlocked.Increment(ref _turno);
        var smtp = _smtp[turno % _smtp.Length];
        TcpClient client;
        try
        {
            (client, _) = await Socks5Tunnel.OpenAsync(proxy, smtp.ToString(), 25, TunnelTimeout, ct);
        }
        catch (Exception) when (!ct.IsCancellationRequested) { return ProxyProbeResult.SenzaTunnel; }

        using (client)
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(BannerTimeout);
                var stream = client.GetStream();
                var line = await ReadLineAsync(stream, 512, timeout.Token);
                if (line is null || !line.StartsWith("220", StringComparison.Ordinal))
                    return new ProxyProbeResult(ProxyProbeStage.Smtp);
                try { await stream.WriteAsync("QUIT\r\n"u8.ToArray(), timeout.Token); }
                catch (Exception) when (!ct.IsCancellationRequested) { /* il banner basta */ }
            }
            catch (Exception) when (!ct.IsCancellationRequested) { return new ProxyProbeResult(ProxyProbeStage.Smtp); }
        }

        // Due servizi diversi: uno può limitare la frequenza (429) proprio sugli IP dei proxy più usati.
        for (var i = 0; i < Math.Min(2, _echo.Length); i++)
        {
            var (host, address) = _echo[(turno + i) % _echo.Length];
            if (await EchoAsync(proxy, host, address, ct) is { } exit) return new ProxyProbeResult(ProxyProbeStage.Ok, exit);
        }
        return new ProxyProbeResult(ProxyProbeStage.Exit);
    }

    private static async Task<IPAddress?> EchoAsync(string proxy, string host, IPAddress address, CancellationToken ct)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(EchoTimeout);
            var (client, _) = await Socks5Tunnel.OpenAsync(proxy, address.ToString(), 80, EchoTimeout, timeout.Token);
            using (client)
            {
                var stream = client.GetStream();
                var request = $"GET / HTTP/1.1\r\nHost: {host}\r\nUser-Agent: curl/8.5.0\r\nAccept: */*\r\nConnection: close\r\n\r\n";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(request), timeout.Token);
                var buffer = new byte[2048];
                var read = 0;
                while (read < buffer.Length)
                {
                    var n = await stream.ReadAsync(buffer.AsMemory(read), timeout.Token);
                    if (n == 0) break;
                    read += n;
                }
                return ParseEcho(Encoding.ASCII.GetString(buffer, 0, read));
            }
        }
        catch (Exception) when (!ct.IsCancellationRequested) { return null; }
    }

    /// <summary>Estrae l'IP dalla risposta di un servizio di eco; null se la risposta non è un 200 con un IP pubblico.</summary>
    internal static IPAddress? ParseEcho(string response)
    {
        if (!response.StartsWith("HTTP/1.", StringComparison.Ordinal)) return null;
        var status = response.Split(' ', 3);
        if (status.Length < 2 || status[1] != "200") return null;
        var separator = response.IndexOf("\r\n\r\n", StringComparison.Ordinal);
        if (separator < 0) return null;
        var body = response[(separator + 4)..].Trim();
        // Con Transfer-Encoding: chunked il corpo è «<lunghezza>\r\n<ip>\r\n0»: l'IP è la riga che si interpreta come tale.
        foreach (var line in body.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            if (line.Contains('.') || line.Contains(':'))
                if (IPAddress.TryParse(line, out var ip) && PublicNetworkPolicy.IsPublicAddress(ip)) return ip;
        return null;
    }

    private static async Task<string?> ReadLineAsync(Stream stream, int max, CancellationToken ct)
    {
        var buffer = new byte[max];
        var read = 0;
        while (read < max)
        {
            var n = await stream.ReadAsync(buffer.AsMemory(read, 1), ct);
            if (n == 0) break;
            if (buffer[read] == (byte)'\n') return Encoding.ASCII.GetString(buffer, 0, read).TrimEnd('\r');
            read++;
        }
        return read == 0 ? null : Encoding.ASCII.GetString(buffer, 0, read);
    }

    private static async Task<IPAddress?> ResolveIPv4Async(string host, CancellationToken ct)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            var addresses = await PublicNetworkPolicy.ResolvePublicAddressesAsync(host, timeout.Token);
            // I proxy pubblici sono quasi tutti solo IPv4: un target IPv6 li farebbe scartare tutti.
            return addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
        }
        catch (Exception) when (!ct.IsCancellationRequested) { return null; }
    }
}
