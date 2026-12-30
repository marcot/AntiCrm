using System.Text.RegularExpressions;

namespace AntiCrm.Api.Features.EmailTemplates;

/// <summary>
/// Sanifica l'HTML di un template senza alterarlo: il contenuto resta 1:1 come scritto dall'utente (nessun contenitore,
/// nessun attributo aggiunto a tabelle o immagini). Si rimuove solo il markup attivo (script, iframe, gestori on*, javascript:).
/// </summary>
public static partial class EmailHtmlNormalizer
{
    public static string Normalize(string html)
    {
        var result = html.Trim();
        result = DangerousTags().Replace(result, string.Empty);
        result = EventAttributes().Replace(result, string.Empty);
        result = JavascriptUrls().Replace(result, "#");
        return result;
    }

    private const string PrefissoLegacy = "<!doctype html><html><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1.0\"><style>@media screen and (max-width: 620px) { .email-container { width: 100% !important; } .email-content { padding: 20px !important; }}</style></head><body style=\"margin:0;padding:0;background-color:#f5f7f8;\"><table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" style=\"width:100%;border-collapse:collapse;background-color:#f5f7f8;\"><tr><td align=\"center\" style=\"padding:24px 12px;\"><table role=\"presentation\" class=\"email-container\" width=\"600\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" style=\"width:100%;max-width:600px;border-collapse:collapse;background-color:#ffffff;\"><tr><td class=\"email-content\" style=\"padding:28px;font-family:Arial,Helvetica,sans-serif;font-size:16px;line-height:1.5;color:#1f2933;\">";
    private const string SuffissoLegacy = "</td></tr></table></td></tr></table></body></html>";

    /// <summary>
    /// I template salvati prima di questa correzione erano avvolti in un contenitore aggiunto dal server: lo si toglie in lettura,
    /// così l'utente rivede e usa il proprio HTML originale (il contenitore era aggiunto in modo identico a ogni salvataggio).
    /// Dalle immagini e tabelle restano gli attributi aggiunti allora, innocui.
    /// </summary>
    public static string RimuoviContenitoreLegacy(string html) =>
        html.StartsWith(PrefissoLegacy, StringComparison.Ordinal) && html.EndsWith(SuffissoLegacy, StringComparison.Ordinal)
            ? html[PrefissoLegacy.Length..^SuffissoLegacy.Length]
            : html;

    [GeneratedRegex("<(script|iframe|object|embed|base|form)\\b[^>]*>(?:.*?</\\1>)?", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex DangerousTags();

    [GeneratedRegex("\\s+on[a-z]+\\s*=\\s*(?:\"[^\"]*\"|'[^']*'|[^\\s>]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex EventAttributes();

    [GeneratedRegex("(?:href|src)\\s*=\\s*(?:\"|')?\\s*javascript:[^\"' >]+(?:\"|')?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex JavascriptUrls();
}
