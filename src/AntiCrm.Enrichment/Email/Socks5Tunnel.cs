using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using AntiCrm.Enrichment.Http;

namespace AntiCrm.Enrichment.Email;

/// <summary>Socket TCP aperta attraverso un proxy SOCKS5 senza autenticazione.</summary>
internal static class Socks5Tunnel
{
    public static async Task<(TcpClient Client, IPAddress? BoundAddress)> OpenAsync(
        string proxy, string host, int port, TimeSpan timeout, CancellationToken ct)
    {
        if (!Uri.TryCreate(proxy, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("socks5" or "socks5h") || uri.Host.Length == 0 || uri.Port is <= 0 or > 65535 ||
            uri.UserInfo.Length > 0)
            throw new InvalidOperationException("Indirizzo proxy SOCKS5 non valido.");
        if (string.IsNullOrWhiteSpace(host) || port is <= 0 or > 65535)
            throw new ArgumentOutOfRangeException(nameof(host));

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);
        TcpClient? client = null;
        try
        {
            var proxyAddresses = await PublicNetworkPolicy.ResolvePublicAddressesAsync(uri.DnsSafeHost, timeoutCts.Token);
            var targetAddresses = await PublicNetworkPolicy.ResolvePublicAddressesAsync(host.Trim().TrimEnd('.'), timeoutCts.Token);
            Exception? last = null;
            foreach (var address in proxyAddresses)
            foreach (var targetAddress in targetAddresses)
            {
                client = new TcpClient(address.AddressFamily);
                try
                {
                    await client.ConnectAsync(address, uri.Port, timeoutCts.Token);
                    // L'MX viene validato anche nel percorso proxy; si invia l'IP al proxy
                    // per evitare che una seconda risoluzione DNS riapra il DNS rebinding.
                    var bound = await HandshakeAsync(client.GetStream(), targetAddress.ToString(), port, timeoutCts.Token);
                    return (client, bound);
                }
                catch (Exception ex) when ((ex is SocketException or IOException) && !ct.IsCancellationRequested)
                {
                    last = ex;
                    client.Dispose();
                    client = null;
                }
            }
            throw new IOException($"Il proxy SOCKS5 non è raggiungibile: {proxy}", last);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            client?.Dispose();
            throw new TimeoutException("timed out");
        }
        catch
        {
            client?.Dispose();
            throw;
        }
    }

    private static async Task<IPAddress?> HandshakeAsync(Stream stream, string host, int port, CancellationToken ct)
    {
        // Metodo 0x00: il pool contiene proxy pubblici anonimi senza credenziali.
        await stream.WriteAsync(new byte[] { 0x05, 0x01, 0x00 }, ct);
        var hello = await ReadExactAsync(stream, 2, ct);
        if (hello[0] != 0x05 || hello[1] != 0x00)
            throw new IOException("Il proxy SOCKS5 non accetta connessioni senza autenticazione.");

        byte[] request;
        if (IPAddress.TryParse(host, out var address))
        {
            var bytes = address.GetAddressBytes();
            request = new byte[4 + bytes.Length + 2];
            request[0] = 0x05; // versione
            request[1] = 0x01; // CONNECT
            request[2] = 0x00;
            request[3] = address.AddressFamily == AddressFamily.InterNetwork ? (byte)0x01 : (byte)0x04;
            bytes.CopyTo(request, 4);
            request[^2] = (byte)(port >> 8);
            request[^1] = (byte)port;
        }
        else
        {
            var asciiHost = new IdnMapping().GetAscii(host.TrimEnd('.'));
            var hostBytes = Encoding.ASCII.GetBytes(asciiHost);
            if (hostBytes.Length is 0 or > 255)
                throw new IOException("Nome host SMTP non valido per SOCKS5.");
            request = new byte[7 + hostBytes.Length];
            request[0] = 0x05; // versione
            request[1] = 0x01; // CONNECT
            request[2] = 0x00;
            request[3] = 0x03; // nome DNS
            request[4] = (byte)hostBytes.Length;
            hostBytes.CopyTo(request, 5);
            request[^2] = (byte)(port >> 8);
            request[^1] = (byte)port;
        }
        await stream.WriteAsync(request, ct);

        var response = await ReadExactAsync(stream, 4, ct);
        if (response[0] != 0x05 || response[1] != 0x00)
            throw new IOException($"Il proxy SOCKS5 ha rifiutato il tunnel (codice {response[1]}).");

        var bound = response[3] switch
        {
            0x01 => new IPAddress(await ReadExactAsync(stream, 4, ct)),
            0x04 => new IPAddress(await ReadExactAsync(stream, 16, ct)),
            0x03 => await ReadBoundHostAsync(stream, ct),
            _ => throw new IOException("Risposta SOCKS5 con indirizzo non valido."),
        };
        _ = await ReadExactAsync(stream, 2, ct); // porta associata
        return bound;
    }

    private static async Task<IPAddress?> ReadBoundHostAsync(Stream stream, CancellationToken ct)
    {
        var length = (await ReadExactAsync(stream, 1, ct))[0];
        _ = await ReadExactAsync(stream, length, ct);
        return null;
    }

    private static async Task<byte[]> ReadExactAsync(Stream stream, int count, CancellationToken ct)
    {
        var buffer = new byte[count];
        var read = 0;
        while (read < count)
        {
            var n = await stream.ReadAsync(buffer.AsMemory(read, count - read), ct);
            if (n == 0) throw new EndOfStreamException("Il proxy SOCKS5 ha chiuso la connessione.");
            read += n;
        }
        return buffer;
    }
}
