using System.Text;
using System.Text.RegularExpressions;

namespace AntiCrm.Api.Features.Import;

/// <summary>
/// Traduce una formula di Excel in un'espressione di campo calcolato. I riferimenti di cella
/// diventano riferimenti ai campi del CRM passando per il mapping delle colonne: la formula resta quella del
/// foglio, ma legge i dati che l'import ha scritto nelle colonne corrispondenti.
/// Le funzioni sono un sottoinsieme di quelle di Excel: VLOOKUP, intervalli e riferimenti fra fogli non sono
/// supportati e vengono rifiutati con un messaggio esplicito.
/// </summary>
public static partial class FormulaExcel
{
    /// <summary>Un riferimento di cella in notazione R1C1: R[0]C[-1], RC1, R2C3, C[-2]…</summary>
    [GeneratedRegex(@"(?<![A-Za-z0-9_])R?(\[(?<roff>-?\d+)\]|(?<rabs>\d+))?C(\[(?<coff>-?\d+)\]|(?<cabs>\d+))")]
    private static partial Regex Cella();

    /// <summary>Esito della risoluzione di una colonna citata dalla formula: la chiave nel catalogo
    /// (null se non è utilizzabile sull'entità richiesta) e l'entità a cui appartiene il campo mappato.</summary>
    public readonly record struct ColonnaRisolta(string? Chiave, string? Entita);

    public sealed record Traduzione(string? Espressione, string? Errore, IReadOnlyList<int> Colonne, string? EntitaSuggerita = null);

    /// <summary>
    /// <paramref name="targetDellaColonna"/> riceve l'indice di colonna (1 = A) e restituisce il campo del CRM
    /// associato, oppure la sola entità quando quel campo non è utilizzabile (es. una colonna del Contatto in un
    /// campo calcolato dell'Azienda). <paramref name="colonnaCorrente"/> è la colonna della formula (1 = A):
    /// serve perché i riferimenti relativi contano da lì (RC[-1] = la precedente).
    /// </summary>
    public static Traduzione Traduci(string? formula, int colonnaCorrente, Func<int, ColonnaRisolta> targetDellaColonna)
    {
        if (string.IsNullOrWhiteSpace(formula)) return new Traduzione(null, "Nessuna formula da tradurre in questa colonna", []);
        var testo = formula.Trim();
        if (testo.StartsWith('=')) testo = testo[1..];
        testo = testo.Replace("_xlfn.", "", StringComparison.Ordinal);
        if (testo.Contains('!')) return new Traduzione(null, "I riferimenti a un altro foglio non sono supportati", []);
        if (testo.Contains(':')) return new Traduzione(null, "I riferimenti a intervalli di celle non sono supportati: la formula deve usare celle singole", []);

        var colonne = new List<int>();
        var errore = (string?)null;
        var entitaSuggerita = (string?)null;
        var espressione = Cella().Replace(testo, m =>
        {
            // Un riferimento con riga fissa (R2C1) o a un'altra riga (R[-1]C) non ha senso su un record.
            if (m.Groups["rabs"].Success || (m.Groups["roff"].Success && m.Groups["roff"].Value != "0"))
            {
                errore ??= $"La formula legge un'altra riga ({m.Value}): si possono usare solo celle della stessa riga";
                return m.Value;
            }
            var colonna = m.Groups["cabs"].Success
                ? int.Parse(m.Groups["cabs"].Value)
                : colonnaCorrente + int.Parse(m.Groups["coff"].Value);
            var risolta = targetDellaColonna(colonna);
            if (risolta.Chiave is null)
            {
                if (risolta.Entita is not null)
                {
                    errore ??= $"La colonna {Colonna(colonna)} è associata a un campo del {risolta.Entita}: crea il campo calcolato sul {risolta.Entita}";
                    entitaSuggerita ??= risolta.Entita;
                }
                else
                {
                    errore ??= $"La colonna {Colonna(colonna)} è usata dalla formula ma non è associata a nessun campo";
                }
                return m.Value;
            }
            colonne.Add(colonna);
            return $"[{risolta.Chiave}]";
        });

        if (errore is not null) return new Traduzione(null, errore, colonne, entitaSuggerita);
        return new Traduzione(espressione, null, colonne);
    }

    /// <summary>Lettera di colonna di Excel (1 → A), per i messaggi.</summary>
    public static string Colonna(int indice)
    {
        var s = new StringBuilder();
        while (indice > 0)
        {
            var r = (indice - 1) % 26;
            s.Insert(0, (char)('A' + r));
            indice = (indice - 1) / 26;
        }
        return s.Length == 0 ? "?" : s.ToString();
    }

    /// <summary>
    /// La chiave di colonna del catalogo corrispondente a una destinazione di import.
    /// Sui Contatti la colonna dell'azienda resta qualificata («azienda.ragioneSociale»); su un campo Azienda
    /// le colonne del Contatto non sono disponibili (e l'entità suggerita diventa il Contatto).
    /// </summary>
    public static ColonnaRisolta ChiaveCatalogo(string target, string entita)
    {
        const string azienda = "azienda.";
        const string contatto = "contatto.";
        if (target.StartsWith(azienda, StringComparison.Ordinal))
            return new ColonnaRisolta(entita == "Azienda" ? target[azienda.Length..] : target, "Azienda");
        if (target.StartsWith(contatto, StringComparison.Ordinal))
            return new ColonnaRisolta(entita == "Contatto" ? target[contatto.Length..] : null, "Contatto");
        return new ColonnaRisolta(null, null);
    }
}
