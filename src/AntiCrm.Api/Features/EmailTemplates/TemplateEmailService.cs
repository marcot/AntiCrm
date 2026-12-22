using System.Net;
using System.Text.RegularExpressions;
using AntiCrm.Api.Domain;

namespace AntiCrm.Api.Features.EmailTemplates;

/// <summary>Interpreta classificazioni e contenuti dei modelli email.</summary>
public static partial class TemplateEmailService
{
    /// <summary>Sceglie il modello attivo specifico, poi il modello predefinito generico.</summary>
    public static ModelloEmailPersonale? Seleziona(IEnumerable<ModelloEmailPersonale> templates, TipoAzienda? tipo)
    {
        var attivi = templates.Where(x => x.Attivo).ToList();
        return (tipo is not null ? attivi.Where(x => x.TipoAzienda == tipo).OrderByDescending(x => x.Predefinito).ThenByDescending(x => x.UpdatedAt).ThenBy(x => x.Id).FirstOrDefault() : null)
            ?? attivi.Where(x => x.TipoAzienda is null && x.Predefinito).OrderByDescending(x => x.UpdatedAt).ThenBy(x => x.Id).FirstOrDefault();
    }

    /// <summary>Sostituisce i segnaposto, escapando i valori nella variante HTML.</summary>
    public static TemplateEmailInterpolato Interpola(string html, IReadOnlyDictionary<string, string?> values)
    {
        var result = Placeholder().Replace(Script().Replace(html, ""), match =>
        {
            var key = match.Groups[1].Value;
            return WebUtility.HtmlEncode(values.GetValueOrDefault(key) ?? "");
        });
        var text = ScriptStyle().Replace(result, " ");
        text = Breaks().Replace(text, "\n");
        text = Tag().Replace(text, " ");
        text = WebUtility.HtmlDecode(text);
        return new TemplateEmailInterpolato(result, Regex.Replace(text, @"\s+", " ").Trim());
    }

    [GeneratedRegex(@"\{\{\s*([^{}]+?)\s*\}\}")]
    private static partial Regex Placeholder();

    [GeneratedRegex("<[^>]*>", RegexOptions.Singleline)]
    private static partial Regex Tag();

    [GeneratedRegex(@"<(script|style)\b[^>]*>.*?</\1>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex ScriptStyle();

    [GeneratedRegex(@"<script\b[^>]*>.*?</script\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex Script();

    [GeneratedRegex(@"<\s*(br|/p|/div|/li|/h[1-6])\s*/?\s*>", RegexOptions.IgnoreCase)]
    private static partial Regex Breaks();
}

/// <summary>Versioni HTML e testo di un modello interpolato.</summary>
public sealed record TemplateEmailInterpolato(string Html, string Text);
