using System.Net;
using DnsClient;
using DnsClient.Protocol;

namespace AntiCrm.Enrichment.Email;

public interface IMxResolver
{
    /// <summary>Host MX ordinati per preferenza. Lista vuota se il dominio non ha MX o non esiste.</summary>
    /// <exception cref="MxLookupFailedException">Errore transitorio (timeout, rete): non significa "nessun MX".</exception>
    Task<List<string>> ResolveAsync(string domain, CancellationToken ct);
}

/// <summary>
/// verify_email._resolve_mx: resolver di sistema, poi resolver pubblici (1.1.1.1, 8.8.8.8, 9.9.9.9),
/// 3 tentativi con backoff 0,4 s × tentativo. NXDOMAIN e "nessuna risposta" sono definitivi.
/// </summary>
public sealed class DnsMxResolver : IMxResolver
{
    private const int Tentativi = 3;
    private static readonly TimeSpan Backoff = TimeSpan.FromMilliseconds(400);
    private readonly LookupClient[] _chain;

    public DnsMxResolver(TimeSpan? timeout = null)
    {
        var t = timeout ?? TimeSpan.FromSeconds(5);
        LookupClient Client(LookupClientOptions o)
        {
            o.Timeout = t;
            o.Retries = 0;
            o.UseCache = true;
            o.ThrowDnsErrors = false;
            return new LookupClient(o);
        }
        _chain =
        [
            Client(new LookupClientOptions()),
            Client(new LookupClientOptions(IPAddress.Parse("1.1.1.1"), IPAddress.Parse("8.8.8.8"), IPAddress.Parse("9.9.9.9"))),
        ];
    }

    public async Task<List<string>> ResolveAsync(string domain, CancellationToken ct)
    {
        Exception? last = null;
        for (var attempt = 0; attempt < Tentativi; attempt++)
        {
            foreach (var client in _chain)
            {
                try
                {
                    var r = await client.QueryAsync(domain, QueryType.MX, cancellationToken: ct);
                    if (r.HasError)
                    {
                        if (r.Header.ResponseCode is DnsHeaderResponseCode.NotExistentDomain or DnsHeaderResponseCode.NoError) return [];
                        last = new DnsResponseException(r.ErrorMessage);
                        continue;
                    }
                    return r.Answers.OfType<MxRecord>()
                        .OrderBy(m => m.Preference).ThenBy(m => m.Exchange.Value, StringComparer.Ordinal)
                        .Select(m => m.Exchange.Value.TrimEnd('.'))
                        .ToList();
                }
                catch (DnsResponseException ex) { last = ex; }
                catch (System.Net.Sockets.SocketException ex) { last = ex; }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { last = new TimeoutException(); }
            }
            if (attempt < Tentativi - 1) await Task.Delay(Backoff * (attempt + 1), ct);
        }
        throw new MxLookupFailedException(
            $"risoluzione MX non riuscita per {domain} dopo {Tentativi} tentativi ({last?.GetType().Name ?? "errore sconosciuto"})");
    }
}
