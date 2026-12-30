using System.Net;
using System.Net.Sockets;

namespace AntiCrm.Api.Features.Odoo;

/// <summary>
/// Connessioni verso Odoo. Il controllo avviene sull'indirizzo a cui ci si connette davvero, dopo la risoluzione DNS:
/// così un nome host che punta a un indirizzo di link-local (metadati cloud) non passa, né con un redirect né con un
/// DNS che cambia risposta. Gli indirizzi di rete privata restano consentiti: le istanze self-hosted spesso sono lì.
/// </summary>
public static class OdooConnessione
{
    public static SocketsHttpHandler CreaHandler() => new()
    {
        ConnectCallback = (ctx, ct) => ConnettiAsync(ctx.DnsEndPoint, ct),
    };

    public static async ValueTask<Stream> ConnettiAsync(DnsEndPoint destinazione, CancellationToken ct)
    {
        var indirizzi = IPAddress.TryParse(destinazione.Host, out var letterale)
            ? [letterale]
            : await Dns.GetHostAddressesAsync(destinazione.Host, ct);
        if (indirizzi.Length == 0 || indirizzi.Any(NonConsentito))
            throw new HttpRequestException("Indirizzo di Odoo non consentito");

        Exception? ultimo = null;
        foreach (var ip in indirizzi)
        {
            var socket = new Socket(ip.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(ip, destinazione.Port, ct);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (SocketException ex)
            {
                socket.Dispose();
                ultimo = ex;
            }
        }
        throw new HttpRequestException("Odoo non raggiungibile", ultimo);
    }

    /// <summary>Link-local IPv4 (169.254.0.0/16), anche se incapsulato in IPv6, e IPv6 fe80::/10.</summary>
    public static bool NonConsentito(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        return ip.AddressFamily == AddressFamily.InterNetwork
            ? ip.GetAddressBytes() is [169, 254, ..]
            : ip.IsIPv6LinkLocal;
    }
}
