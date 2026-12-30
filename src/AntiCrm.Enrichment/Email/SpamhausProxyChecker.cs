using System.Net;
using System.Net.Http.Headers;
using AntiCrm.Enrichment.Http;

namespace AntiCrm.Enrichment.Email;

public enum SpamhausProxyVerdict
{
    Clean,
    Listed,
}

public sealed record SpamhausProxyCheckResult(
    SpamhausProxyVerdict Verdict,
    int AddressesChecked,
    int ListedAddresses);

/// <summary>Controlla l'indirizzo pubblico di un proxy SOCKS5 tramite Spamhaus ZEN.</summary>
public interface ISpamhausProxyChecker
{
    /// <summary>True quando l'opzione è attiva e la query key è disponibile.</summary>
    Task<bool> IsEnabledAsync(CancellationToken ct);

    Task<SpamhausProxyCheckResult> CheckAsync(string proxy, CancellationToken ct);

    /// <summary>
    /// Controlla un indirizzo già noto, tipicamente l'IP di uscita del proxy: è quello che vedono i server SMTP,
    /// e non sempre coincide con l'IP a cui ci si collega.
    /// </summary>
    Task<SpamhausProxyCheckResult> CheckAddressAsync(IPAddress address, CancellationToken ct) =>
        CheckAsync(address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6
            ? $"socks5://[{address}]:1080"
            : $"socks5://{address}:1080", ct);
}

/// <summary>Errore di configurazione o disponibilità dell'API Spamhaus, distinto da un IP listato.</summary>
public sealed class SpamhausApiException : Exception
{
    public int? StatusCode { get; }

    public SpamhausApiException(string message, int? statusCode = null, Exception? inner = null)
        : base(message, inner) => StatusCode = statusCode;
}

/// <summary>
/// Client per la Spamhaus Web Query Service API. Una risposta 200 significa che l'IP è
/// presente in ZEN; 404 significa che non è presente. Il client non usa il Reputation Checker HTML.
/// </summary>
public sealed class SpamhausProxyChecker(
    HttpClient http,
    Func<CancellationToken, Task<string?>> queryKey,
    Func<CancellationToken, Task<bool>>? enabled = null) : ISpamhausProxyChecker
{
    private const string LookupPath = "lookup/v1/ZEN/";
    private const string ApiOrigin = "https://apibl.spamhaus.net/";
    private static readonly TimeSpan ResolveTimeout = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan ApiTimeout = TimeSpan.FromSeconds(10);

    public async Task<bool> IsEnabledAsync(CancellationToken ct)
    {
        if (enabled is not null && !await enabled(ct)) return false;
        return !string.IsNullOrWhiteSpace(await queryKey(ct));
    }

    public async Task<SpamhausProxyCheckResult> CheckAsync(string proxy, CancellationToken ct)
    {
        var key = await queryKey(ct);
        if (string.IsNullOrWhiteSpace(key))
            throw new SpamhausApiException("La query key Spamhaus non è configurata.");

        if (!Uri.TryCreate(proxy, UriKind.Absolute, out var proxyUri) ||
            proxyUri.Scheme is not ("socks5" or "socks5h") || proxyUri.Host.Length == 0 ||
            proxyUri.Port is <= 0 or > 65535 || proxyUri.UserInfo.Length > 0)
            throw new SpamhausApiException("Indirizzo proxy SOCKS5 non valido.");

        IPAddress[] addresses;
        using (var resolveTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            resolveTimeout.CancelAfter(ResolveTimeout);
            try
            {
                addresses = await PublicNetworkPolicy.ResolvePublicAddressesAsync(proxyUri.DnsSafeHost, resolveTimeout.Token);
            }
            catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
            {
                throw new SpamhausApiException("Timeout nella risoluzione dell'indirizzo del proxy per Spamhaus.", inner: ex);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                throw new SpamhausApiException("Impossibile risolvere l'indirizzo del proxy per Spamhaus.", inner: ex);
            }
        }

        return await LookupAsync(addresses, key, ct);
    }

    public async Task<SpamhausProxyCheckResult> CheckAddressAsync(IPAddress address, CancellationToken ct)
    {
        var key = await queryKey(ct);
        if (string.IsNullOrWhiteSpace(key))
            throw new SpamhausApiException("La query key Spamhaus non è configurata.");
        if (!PublicNetworkPolicy.IsPublicAddress(address))
            throw new SpamhausApiException("L'indirizzo da controllare su Spamhaus non è pubblico.");
        return await LookupAsync([address], key, ct);
    }

    private async Task<SpamhausProxyCheckResult> LookupAsync(IReadOnlyList<IPAddress> addresses, string key,
        CancellationToken ct)
    {
        var checkedAddresses = 0;
        var listedAddresses = 0;
        foreach (var address in addresses)
        {
            var path = LookupPath + Uri.EscapeDataString(address.ToString());
            var requestUri = http.BaseAddress is null
                ? new Uri(ApiOrigin + path)
                : new Uri(path, UriKind.Relative);
            using var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key.Trim());
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            HttpResponseMessage response;
            using var apiTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            apiTimeout.CancelAfter(ApiTimeout);
            try
            {
                response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, apiTimeout.Token);
            }
            catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
            {
                throw new SpamhausApiException("Timeout nella richiesta all'API Spamhaus.", inner: ex);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                throw new SpamhausApiException("Richiesta all'API Spamhaus non riuscita.", inner: ex);
            }

            using (response)
            {
                checkedAddresses++;
                if (response.StatusCode == HttpStatusCode.OK)
                {
                    listedAddresses++;
                    // Un solo indirizzo listato rende il proxy non utilizzabile; non servono altre query.
                    return new SpamhausProxyCheckResult(SpamhausProxyVerdict.Listed, checkedAddresses, listedAddresses);
                }

                if (response.StatusCode == HttpStatusCode.NotFound)
                    continue;

                var status = (int)response.StatusCode;
                var reason = response.StatusCode switch
                {
                    HttpStatusCode.Unauthorized => "query key Spamhaus non valida",
                    HttpStatusCode.Forbidden => "accesso all'API Spamhaus negato",
                    (HttpStatusCode)429 => "limite di frequenza dell'API Spamhaus raggiunto",
                    _ when status >= 500 => "API Spamhaus temporaneamente non disponibile",
                    _ => $"risposta HTTP {status} dall'API Spamhaus",
                };
                throw new SpamhausApiException(reason, status);
            }
        }

        return new SpamhausProxyCheckResult(SpamhausProxyVerdict.Clean, checkedAddresses, listedAddresses);
    }
}
