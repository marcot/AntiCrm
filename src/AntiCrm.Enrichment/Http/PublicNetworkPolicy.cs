using System.Net;
using System.Net.Sockets;

namespace AntiCrm.Enrichment.Http;

/// <summary>Il target di rete non è consentito dalla policy di egress.</summary>
public sealed class UnsafeNetworkDestinationException(string message, Exception? innerException = null)
    : HttpRequestException(message, innerException);

/// <summary>
/// Policy condivisa per evitare connessioni verso indirizzi non pubblici. La risoluzione restituisce
/// solo IP approvati: i chiamanti devono connettersi direttamente a uno di questi IP, senza una
/// seconda risoluzione DNS, per evitare DNS rebinding.
/// </summary>
public static class PublicNetworkPolicy
{
    private static readonly (IPAddress Network, int Prefix)[] NonPublicIpv4 =
    [
        (IPAddress.Parse("0.0.0.0"), 8),
        (IPAddress.Parse("10.0.0.0"), 8),
        (IPAddress.Parse("100.64.0.0"), 10),
        (IPAddress.Parse("127.0.0.0"), 8),
        (IPAddress.Parse("169.254.0.0"), 16),
        (IPAddress.Parse("172.16.0.0"), 12),
        (IPAddress.Parse("192.0.0.0"), 24),
        (IPAddress.Parse("192.0.2.0"), 24),
        (IPAddress.Parse("192.88.99.0"), 24),
        (IPAddress.Parse("192.168.0.0"), 16),
        (IPAddress.Parse("198.18.0.0"), 15),
        (IPAddress.Parse("198.51.100.0"), 24),
        (IPAddress.Parse("203.0.113.0"), 24),
        (IPAddress.Parse("224.0.0.0"), 4),
        (IPAddress.Parse("240.0.0.0"), 4),
    ];

    private static readonly (IPAddress Network, int Prefix)[] NonPublicIpv6 =
    [
        (IPAddress.Parse("2001::"), 23), // assegnazioni speciali IETF, incluse Teredo e ORCHID
        (IPAddress.Parse("2001:db8::"), 32), // documentazione
        (IPAddress.Parse("2002::"), 16), // 6to4: può incapsulare indirizzi IPv4 privati
    ];

    public static bool IsPublicAddress(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();

        if (address.AddressFamily == AddressFamily.InterNetwork)
            return !NonPublicIpv4.Any(range => Contains(range.Network, range.Prefix, address));

        if (address.AddressFamily != AddressFamily.InterNetworkV6 || !Contains(IPAddress.Parse("2000::"), 3, address))
            return false;

        return !NonPublicIpv6.Any(range => Contains(range.Network, range.Prefix, address));
    }

    public static async Task<IPAddress[]> ResolvePublicAddressesAsync(string host, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(host))
            throw new UnsafeNetworkDestinationException("Il nome host di destinazione è vuoto.");

        if (IPAddress.TryParse(host, out var literal))
        {
            if (IsPublicAddress(literal)) return [literal];
            throw new UnsafeNetworkDestinationException($"L'indirizzo di destinazione '{host}' non è pubblico.");
        }

        IPAddress[] resolved;
        try
        {
            resolved = await Dns.GetHostAddressesAsync(host, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is SocketException or ArgumentException)
        {
            throw new UnsafeNetworkDestinationException($"Impossibile risolvere l'host '{host}'.", ex);
        }

        var approved = resolved
            .Where(IsPublicAddress)
            .Distinct()
            .OrderBy(ip => ip.AddressFamily == AddressFamily.InterNetwork ? 0 : 1)
            .ThenBy(ip => Convert.ToHexString(ip.GetAddressBytes()), StringComparer.Ordinal)
            .ToArray();

        if (approved.Length == 0)
            throw new UnsafeNetworkDestinationException($"L'host '{host}' non risolve a nessun indirizzo IP pubblico.");

        return approved;
    }

    public static Uri ValidatePublicHttpUri(string address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri))
            throw new UnsafeNetworkDestinationException("URL assoluto non valido.");
        return ValidateHttpUri(uri);
    }

    internal static Uri ValidateHttpUri(Uri uri, Uri? trustedOrigin = null)
    {
        if (!uri.IsAbsoluteUri || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            throw new UnsafeNetworkDestinationException("Sono consentiti solo URL HTTP e HTTPS.");
        if (uri.UserInfo.Length > 0)
            throw new UnsafeNetworkDestinationException("Gli URL con credenziali incorporate non sono consentiti.");

        if (trustedOrigin is not null)
        {
            if (!trustedOrigin.IsAbsoluteUri ||
                (trustedOrigin.Scheme != Uri.UriSchemeHttp && trustedOrigin.Scheme != Uri.UriSchemeHttps) ||
                trustedOrigin.UserInfo.Length > 0 || !SameOrigin(uri, trustedOrigin))
                throw new UnsafeNetworkDestinationException("La richiesta ha lasciato l'origine del servizio configurato.");
            return uri;
        }

        var defaultPort = uri.Scheme == Uri.UriSchemeHttps ? 443 : 80;
        if (uri.Port != defaultPort)
            throw new UnsafeNetworkDestinationException("Le richieste web pubbliche sono consentite solo sulle porte 80 e 443.");

        if (IPAddress.TryParse(uri.DnsSafeHost, out var address) && !IsPublicAddress(address))
            throw new UnsafeNetworkDestinationException($"L'indirizzo di destinazione '{address}' non è pubblico.");

        return uri;
    }

    internal static bool SameOrigin(Uri left, Uri right) =>
        left.Scheme.Equals(right.Scheme, StringComparison.OrdinalIgnoreCase) &&
        left.IdnHost.Equals(right.IdnHost, StringComparison.OrdinalIgnoreCase) &&
        left.Port == right.Port;

    private static bool Contains(IPAddress network, int prefix, IPAddress address)
    {
        var networkBytes = network.GetAddressBytes();
        var addressBytes = address.GetAddressBytes();
        if (networkBytes.Length != addressBytes.Length) return false;

        var wholeBytes = prefix / 8;
        var remainingBits = prefix % 8;
        for (var i = 0; i < wholeBytes; i++)
            if (networkBytes[i] != addressBytes[i]) return false;

        if (remainingBits == 0) return true;
        var mask = (byte)(0xff << (8 - remainingBits));
        return (networkBytes[wholeBytes] & mask) == (addressBytes[wholeBytes] & mask);
    }
}
