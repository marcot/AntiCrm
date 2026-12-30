using System.Text.RegularExpressions;

namespace AntiCrm.Api.Infrastructure;

/// <summary>
/// Link brevi alle schede, pensati per i messaggi di testo (WhatsApp): <c>/c/3278</c> porta al contatto 3278,
/// <c>/a/12</c> all'azienda, <c>/o/&lt;oggetto&gt;/4</c> a un record custom e <c>/j/7</c> a un job. Reindirizzano a una pagina
/// dell'app, che chiede l'accesso come sempre: il redirect non dice nulla del record, esiste o no.
/// </summary>
public static partial class LinkBrevi
{
    /// <summary>Percorso breve di un record; null se il tipo non è riconosciuto o il codice dell'oggetto non è un nome valido.</summary>
    public static string? Percorso(string? tipo, long id, string? oggetto = null)
    {
        if (id <= 0) return null;
        return tipo?.ToLowerInvariant() switch
        {
            "azienda" => $"/a/{id}",
            "contatto" => $"/c/{id}",
            "job" => $"/j/{id}",
            "oggetto" when oggetto is not null && CodiceOggetto().IsMatch(oggetto) => $"/o/{oggetto}/{id}",
            _ => null,
        };
    }

    public static void MapLinkBrevi(this WebApplication app)
    {
        // Percorsi relativi alla radice, costruiti solo da segmenti validati: nessun valore dell'utente finisce in un indirizzo esterno.
        app.MapGet("/c/{id:int:min(1)}", (int id) => Results.Redirect($"/app/contacts/{id}")).AllowAnonymous();
        app.MapGet("/a/{id:int:min(1)}", (int id) => Results.Redirect($"/app/companies/{id}")).AllowAnonymous();
        app.MapGet("/j/{id:int:min(1)}", (int id) => Results.Redirect($"/app/jobs/{id}")).AllowAnonymous();
        app.MapGet("/o/{codice}/{id:int:min(1)}", (string codice, int id) =>
            CodiceOggetto().IsMatch(codice) ? Results.Redirect($"/app/objects/{codice}/{id}") : Results.NotFound()).AllowAnonymous();
    }

    [GeneratedRegex("^[A-Za-z0-9_-]{1,64}$")]
    private static partial Regex CodiceOggetto();
}
