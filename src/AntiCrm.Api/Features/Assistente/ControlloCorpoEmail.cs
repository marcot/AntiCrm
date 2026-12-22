using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace AntiCrm.Api.Features.Assistente;

/// <summary>
/// Controllo sul corpo di una bozza scritta dal modello: meglio nessuna bozza di una bozza con il nome sbagliato.
/// Rifiuta il testo se il saluto cita un nome diverso da quello del destinatario o se resta un segnaposto non risolto.
/// </summary>
public static partial class ControlloCorpoEmail
{
    private static readonly HashSet<string> ParoleNeutre = new(StringComparer.Ordinal)
    {
        "a", "tutti", "tutte", "team", "signori", "signore", "signor", "signora", "dottore", "dottoressa", "ingegnere", "avvocato",
        "professore", "professoressa", "cliente", "partner", "collega", "colleghi", "direzione", "ufficio", "staff", "dott", "dr", "ing",
        "avv", "prof", "sig", "dott.ssa", "sig.ra", "there", "all", "everyone",
    };

    private static readonly HashSet<string> SegnapostoNoti = new(StringComparer.Ordinal)
    {
        "nome", "cognome", "azienda", "email", "contact.firstName", "contact.lastName", "company.name",
    };

    /// <summary>
    /// Da chiamare sul testo del modello PRIMA di compilare i segnaposto (che quelli sconosciuti li svuotano in silenzio):
    /// rifiuta se ne compare uno che non esiste.
    /// </summary>
    public static string? VerificaSegnaposto(params string[] testi)
    {
        foreach (var t in testi)
            foreach (Match m in SegnapostoResiduo().Matches(t))
                if (!SegnapostoNoti.Contains(m.Value[2..^2].Trim()))
                    return $"Il testo contiene il segnaposto {m.Value}, che non esiste: usa solo {{{{nome}}}}, {{{{cognome}}}}, {{{{azienda}}}}, {{{{email}}}}";
        return null;
    }

    /// <summary>Messaggio di rifiuto, oppure null se il saluto è coerente con il destinatario.</summary>
    public static string? Verifica(string corpoHtml, string? nome, string? cognome)
    {
        var testo = ComeTesto(corpoHtml);
        var validi = new HashSet<string>(StringComparer.Ordinal);
        foreach (var parte in $"{nome} {cognome}".Split([' ', '\'', '’', '-'], StringSplitOptions.RemoveEmptyEntries))
            validi.Add(Normalizza(parte));

        foreach (Match saluto in Saluto().Matches(testo))
        {
            foreach (Capture parola in saluto.Groups["nome"].Captures)
            {
                var p = Normalizza(parola.Value);
                if (p.Length == 0 || ParoleNeutre.Contains(p) || validi.Contains(p)) continue;
                return $"Il saluto cita «{parola.Value}», che non corrisponde al destinatario ({nome} {cognome}). Non preparo la bozza: riformula usando {{{{nome}}}}";
            }
        }
        return null;
    }

    private static string ComeTesto(string html) =>
        WebUtility.HtmlDecode(Regex.Replace(Regex.Replace(html, @"<(br|/p|/div|/li)\s*/?>", " ", RegexOptions.IgnoreCase), "<[^>]*>", " "));

    private static string Normalizza(string testo)
    {
        var scomposto = testo.Trim().TrimEnd('.', ',', ';', ':', '!').ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (var c in scomposto)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
        return sb.ToString();
    }

    [GeneratedRegex(@"\{\{[^{}]*\}\}")]
    private static partial Regex SegnapostoResiduo();

    // Parola di saluto, titoli facoltativi e fino a due parole con l'iniziale maiuscola (il nome citato).
    [GeneratedRegex(@"(?i:\b(?:buongiorno|buonasera|buon pomeriggio|buondì|salve|ciao|gentile|egregio|egregia|spettabile|caro|cara|dear|hello|hi)\b)\s+(?:(?i:(?:dott\.ssa|dott|dr|ing|avv|prof|sig\.ra|sig)\.?)\s+)*(?<nome>\p{Lu}[\p{L}'’-]*)(?:\s+(?<nome>\p{Lu}[\p{L}'’-]*))?")]
    private static partial Regex Saluto();
}
