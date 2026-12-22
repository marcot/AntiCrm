using System.Globalization;
using System.Text.Json;

namespace AntiCrm.Api.Features.Arricchimento;

/// <summary>
/// Pause graduate dopo un blocco LinkedIn. Un blocco (HTTP 429, 999, 403) ferma i job LinkedIn dell'utente per
/// un tempo che cresce con i blocchi ravvicinati: 30 minuti, 2 ore, 8 ore, poi 24 ore. Dopo 48 ore senza blocchi si riparte
/// dal primo gradino. I job riprendono da soli alla fine della pausa. Un cookie scaduto o rifiutato non è un blocco: resta
/// in pausa finché l'utente non aggiorna il cookie, come prima.
/// </summary>
public static class FermoLinkedIn
{
    /// <summary>Inizio del motivo di pausa: la ripresa automatica riconosce così i job fermati da un blocco.</summary>
    public const string PrefissoMotivo = "LinkedIn ha limitato le richieste del tuo account";

    public static readonly TimeSpan[] Pause = [TimeSpan.FromMinutes(30), TimeSpan.FromHours(2), TimeSpan.FromHours(8), TimeSpan.FromHours(24)];

    /// <summary>Dopo questo tempo senza blocchi la pausa successiva torna al primo gradino.</summary>
    public static readonly TimeSpan Memoria = TimeSpan.FromHours(48);

    /// <param name="Blocchi">Blocchi ravvicinati finora (1 = il primo).</param>
    /// <param name="UltimoIl">Quando è arrivato l'ultimo blocco (UTC).</param>
    /// <param name="RiprendeIl">Fine della pausa (UTC).</param>
    /// <param name="Dettaglio">Il messaggio di LinkedIn dell'ultimo blocco.</param>
    public sealed record Stato(int Blocchi, DateTime UltimoIl, DateTime RiprendeIl, string? Dettaglio = null)
    {
        public bool Attivo(DateTime ora) => RiprendeIl > ora;
    }

    /// <summary>Lo stato dopo un nuovo blocco: un gradino in più se il precedente è più recente di <see cref="Memoria"/>.</summary>
    public static Stato DopoBlocco(Stato? prima, DateTime ora, string? dettaglio = null)
    {
        var blocchi = prima is not null && ora - prima.UltimoIl < Memoria ? prima.Blocchi + 1 : 1;
        return new Stato(blocchi, ora, ora + Pause[Math.Min(blocchi, Pause.Length) - 1], dettaglio);
    }

    public static string Motivo(Stato s)
    {
        var durata = Pause[Math.Min(s.Blocchi, Pause.Length) - 1];
        var testoDurata = durata.TotalHours >= 1 ? $"{durata.TotalHours:0} ore" : $"{durata.TotalMinutes:0} minuti";
        if (durata == TimeSpan.FromHours(1)) testoDurata = "1 ora";
        var ripresa = s.RiprendeIl.ToString("dd/MM HH:mm", CultureInfo.InvariantCulture);
        var ordine = s.Blocchi == 1 ? "primo blocco" : $"{s.Blocchi}° blocco ravvicinato";
        return $"{PrefissoMotivo} ({ordine}): pausa di {testoDurata}, riprende da solo dopo le {ripresa} UTC."
            + (string.IsNullOrWhiteSpace(s.Dettaglio) ? "" : $" Dettaglio: {s.Dettaglio}");
    }

    public static string Serializza(Stato s) => JsonSerializer.Serialize(s);

    public static Stato? Leggi(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<Stato>(json); }
        catch (JsonException) { return null; }
    }
}
