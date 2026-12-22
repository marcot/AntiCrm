using System.Text.RegularExpressions;

namespace AntiCrm.Enrichment.LinkedIn;

/// <summary>
/// Cache persistente delle risposte LinkedIn, condivisa fra le sessioni e i riavvii. Sta sotto la cache in
/// memoria di <see cref="LinkedInSession"/>: una risposta ancora valida evita la richiesta con il cookie.
/// Un'implementazione non deve lanciare per un guasto proprio: la sessione lo tollera, ma un'eccezione costa tempo.
/// </summary>
public interface ILinkedInCacheStore
{
    /// <summary>Il corpo salvato per <paramref name="chiave"/>, se non è scaduto; altrimenti null.</summary>
    Task<string?> LeggiAsync(string chiave, CancellationToken ct);

    /// <summary>Salva (o sostituisce) il corpo per <paramref name="chiave"/>, valido per <paramref name="validita"/>.</summary>
    Task ScriviAsync(string chiave, string url, string corpo, TimeSpan validita, CancellationToken ct);
}

/// <summary>
/// Per quanto tempo una risposta LinkedIn resta valida, secondo il tipo di URL. I dati che cambiano di rado (identità
/// dell'azienda) durano mesi; i profili pochi giorni, perché «Verifica impiego» e «Traccia cambi di impiego» devono
/// vedere un cambio di lavoro in fretta. Gli URL non riconosciuti non si salvano.
/// </summary>
public static partial class ValiditaCacheLinkedIn
{
    public static readonly TimeSpan IdentitaAzienda = TimeSpan.FromDays(90);
    public static readonly TimeSpan PaginaAzienda = TimeSpan.FromDays(30);
    public static readonly TimeSpan PersoneAzienda = TimeSpan.FromDays(7);
    public static readonly TimeSpan Ricerca = TimeSpan.FromDays(3);
    public static readonly TimeSpan Profilo = TimeSpan.FromDays(2);

    public static TimeSpan? Per(string url)
    {
        var u = url ?? "";
        if (u.Contains("/voyager/api/voyagerOrganizationDashCompanies", StringComparison.OrdinalIgnoreCase)
            || u.Contains("/voyager/api/organization/companies", StringComparison.OrdinalIgnoreCase)) return IdentitaAzienda;
        if (u.Contains("/voyager/api/search/", StringComparison.OrdinalIgnoreCase)
            || u.Contains("/search/results/", StringComparison.OrdinalIgnoreCase)) return Ricerca;
        if (u.Contains("/voyager/api/identity/", StringComparison.OrdinalIgnoreCase) || ProfiloRegex().IsMatch(u)) return Profilo;
        if (PersoneAziendaRegex().IsMatch(u)) return PersoneAzienda;
        if (PaginaAziendaRegex().IsMatch(u)) return PaginaAzienda;
        return null;
    }

    [GeneratedRegex(@"linkedin\.com/in/[^/?#]+/?(?:[?#]|$)", RegexOptions.IgnoreCase)] private static partial Regex ProfiloRegex();
    [GeneratedRegex(@"linkedin\.com/company/[^/?#]+/people/?(?:[?#]|$)", RegexOptions.IgnoreCase)] private static partial Regex PersoneAziendaRegex();
    [GeneratedRegex(@"linkedin\.com/company/[^/?#]+/(?:about/?)?(?:[?#]|$)", RegexOptions.IgnoreCase)] private static partial Regex PaginaAziendaRegex();
}
