using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using AntiCrm.Enrichment.Http;

namespace AntiCrm.Enrichment.Email;

/// <summary>Connessione SMTP a basso livello: astrazione per poter simulare i server nei test.</summary>
public interface ISmtpConnection : IAsyncDisposable
{
    Task SendAsync(string line, CancellationToken ct);
    /// <summary>Legge una risposta SMTP completa (anche multi-riga). Null se scade il timeout.</summary>
    Task<string?> ReadReplyAsync(CancellationToken ct);
    /// <summary>Avvia TLS sulla connessione (dopo "220" a STARTTLS) e restituisce le informazioni del certificato.</summary>
    Task<TlsCertInfo?> StartTlsAsync(string host, CancellationToken ct);
}

public interface ISmtpTransport
{
    Task<ISmtpConnection> ConnectAsync(string host, int port, TimeSpan timeout, CancellationToken ct);
}

/// <summary>Capacità opzionale del trasporto SMTP di aprire il tunnel tramite SOCKS5.</summary>
public interface ISmtpProxyTransport
{
    Task<ISmtpConnection> ConnectViaProxyAsync(string host, int port, string proxy, TimeSpan timeout, CancellationToken ct);
}

public sealed class TcpSmtpTransport : ISmtpTransport, ISmtpProxyTransport
{
    public async Task<ISmtpConnection> ConnectAsync(string host, int port, TimeSpan timeout, CancellationToken ct)
    {
        if (port != 25)
            throw new UnsafeNetworkDestinationException("La verifica SMTP può connettersi solo alla porta 25.");

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try
        {
            var addresses = await PublicNetworkPolicy.ResolvePublicAddressesAsync(host.Trim().TrimEnd('.'), cts.Token);
            Exception? lastError = null;
            foreach (var address in addresses)
            {
                var client = new TcpClient(address.AddressFamily);
                try
                {
                    // Connessione diretta all'IP validato: non si ripete la risoluzione DNS del nome MX.
                    await client.ConnectAsync(address, port, cts.Token);
                    return new TcpSmtpConnection(client, timeout);
                }
                catch (SocketException ex) when (!ct.IsCancellationRequested)
                {
                    lastError = ex;
                    client.Dispose();
                }
                catch
                {
                    client.Dispose();
                    throw;
                }
            }

            throw new HttpRequestException($"Connessione SMTP non riuscita verso '{host}'.", lastError);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException("timed out");
        }
    }

    public async Task<ISmtpConnection> ConnectViaProxyAsync(string host, int port, string proxy, TimeSpan timeout, CancellationToken ct)
    {
        if (port != 25)
            throw new UnsafeNetworkDestinationException("La verifica SMTP può connettersi solo alla porta 25.");
        var (client, boundAddress) = await Socks5Tunnel.OpenAsync(proxy, host, port, timeout, ct);
        return new TcpSmtpConnection(client, timeout, boundAddress);
    }
}

internal sealed class TcpSmtpConnection : ISmtpConnection
{
    private readonly TcpClient _client;
    private readonly string? _serverIp;
    private readonly TimeSpan _timeout;
    private Stream _stream;
    private readonly StringBuilder _buffer = new();
    private readonly byte[] _read = new byte[4096];

    public TcpSmtpConnection(TcpClient client, TimeSpan timeout, IPAddress? serverIp = null)
    {
        _client = client;
        _timeout = timeout;
        _serverIp = serverIp?.ToString() ?? (client.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString();
        _stream = client.GetStream();
    }

    public async Task SendAsync(string line, CancellationToken ct)
    {
        var bytes = Encoding.ASCII.GetBytes(line + "\r\n");
        using var cts = Timeout(ct);
        await _stream.WriteAsync(bytes, cts.Token);
    }

    private CancellationTokenSource Timeout(CancellationToken ct)
    {
        var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(_timeout);
        return cts;
    }

    public async Task<string?> ReadReplyAsync(CancellationToken ct)
    {
        using var cts = Timeout(ct);
        var lines = new List<string>();
        try
        {
            while (true)
            {
                var line = await ReadLineAsync(cts.Token);
                if (line is null) break;
                lines.Add(line);
                // Ultima riga di una risposta: "250 testo" (spazio dopo il codice) o riga corta
                if (line.Length < 4 || line[3] != '-') break;
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return lines.Count == 0 ? null : string.Join("\r\n", lines);
        }
        return lines.Count == 0 ? null : string.Join("\r\n", lines);
    }

    private async Task<string?> ReadLineAsync(CancellationToken ct)
    {
        while (true)
        {
            var s = _buffer.ToString();
            var i = s.IndexOf("\r\n", StringComparison.Ordinal);
            if (i < 0) i = s.IndexOf('\n');
            if (i >= 0)
            {
                var sepLen = s[i] == '\r' ? 2 : 1;
                _buffer.Remove(0, i + sepLen);
                return s[..i];
            }
            var n = await _stream.ReadAsync(_read, ct);
            if (n == 0)
            {
                if (_buffer.Length == 0) return null;
                var rest = _buffer.ToString();
                _buffer.Clear();
                return rest;
            }
            _buffer.Append(Encoding.ASCII.GetString(_read, 0, n));
        }
    }

    public async Task<TlsCertInfo?> StartTlsAsync(string host, CancellationToken ct)
    {
        // Come verify_email.py: niente verifica del certificato (server di posta aziendali mal configurati).
        var ssl = new SslStream(_stream, leaveInnerStreamOpen: false, (_, _, _, _) => true);
        using var cts = Timeout(ct);
        await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = host }, cts.Token);
        _stream = ssl;
        _buffer.Clear();
        return ssl.RemoteCertificate is null ? null : CertInfo(new X509Certificate2(ssl.RemoteCertificate), _serverIp);
    }

    private static TlsCertInfo CertInfo(X509Certificate2 cert, string? serverIp)
    {
        var info = new TlsCertInfo
        {
            Cn = cert.GetNameInfo(X509NameType.SimpleName, false),
            Issuer = cert.Issuer,
            IsSelfSigned = cert.Subject == cert.Issuer && cert.Issuer.Length > 0,
            ServerIp = serverIp ?? "",
        };
        var san = cert.Extensions.OfType<X509SubjectAlternativeNameExtension>().FirstOrDefault();
        if (san is not null)
        {
            info.SanDomains = san.EnumerateDnsNames().ToList();
            info.HasSan = info.SanDomains.Count > 0 || san.EnumerateIPAddresses().Any();
        }
        info.IsWildcard = info.Cn.StartsWith("*.") || info.SanDomains.Any(d => d.StartsWith("*."));
        return info;
    }

    public async ValueTask DisposeAsync()
    {
        await _stream.DisposeAsync();
        _client.Dispose();
    }
}
