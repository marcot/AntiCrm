using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace AntiCrm.Api.Domain;

/// <summary>
/// Unica implementazione delle normalizzazioni di chiavi e valori di confronto.
/// Usata in scrittura, nell'import e nei filtri: due valori equivalenti producono sempre la stessa stringa.
/// </summary>
public static partial class KeyNormalizer
{
    /// <summary>
    /// P.IVA: toglie prefisso IT, spazi e punteggiatura; se solo cifre e più corta di 11, completa con zeri
    /// (Excel perde gli zeri iniziali). Restituisce null se vuota.
    /// </summary>
    public static string? PartitaIva(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var s = value.Trim();
        // Numero letto da Excel come double: "7207120010.0" / "7207120010,0"
        var m = TrailingZeroDecimal().Match(s);
        if (m.Success) s = m.Groups[1].Value;
        s = NonAlphanumeric().Replace(s, "").ToUpperInvariant();
        if (s.StartsWith("IT") && s.Length > 2 && s[2..].All(char.IsAsciiDigit)) s = s[2..];
        if (s.Length == 0) return null;
        if (s.All(char.IsAsciiDigit) && s.Length < 11) s = s.PadLeft(11, '0');
        return s;
    }

    /// <summary>P.IVA italiana valida: 11 cifre con cifra di controllo corretta.</summary>
    public static bool IsPartitaIvaValida(string? normalized)
    {
        if (normalized is null || normalized.Length != 11 || !normalized.All(char.IsAsciiDigit)) return false;
        var sum = 0;
        for (var i = 0; i < 10; i++)
        {
            var d = normalized[i] - '0';
            if (i % 2 == 1) { d *= 2; if (d > 9) d -= 9; }
            sum += d;
        }
        return (10 - sum % 10) % 10 == normalized[10] - '0';
    }

    public static string? Testo(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim().ToLowerInvariant();

    /// <summary>URL: minuscolo, senza schema, senza www., senza query/fragment, senza slash finale.</summary>
    public static string? Url(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var s = value.Trim().ToLowerInvariant();
        s = SchemeRegex().Replace(s, "");
        if (s.StartsWith("www.")) s = s[4..];
        var cut = s.IndexOfAny(['?', '#']);
        if (cut >= 0) s = s[..cut];
        s = s.TrimEnd('/');
        // Un URL deve avere almeno un host con un punto: "non trovato", "n/d" non sono chiavi.
        var host = s.Split('/')[0];
        return s.Length == 0 || !host.Contains('.') || host.Contains(' ') ? null : s;
    }

    /// <summary>Dominio: solo host, senza www. e senza porta.</summary>
    public static string? Dominio(string? value)
    {
        var u = Url(value);
        if (u is null) return null;
        var slash = u.IndexOf('/');
        if (slash >= 0) u = u[..slash];
        var at = u.LastIndexOf('@');
        if (at >= 0) u = u[(at + 1)..];
        var colon = u.IndexOf(':');
        if (colon >= 0) u = u[..colon];
        return u.Length == 0 ? null : u;
    }

    public static string? Applica(Normalizzazione tipo, string? value) => tipo switch
    {
        Normalizzazione.Url => Url(value),
        Normalizzazione.Dominio => Dominio(value),
        _ => Testo(value),
    };

    public static string? Email(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var s = value.Trim().ToLowerInvariant();
        if (s.StartsWith("mailto:")) s = s[7..];
        return s;
    }

    /// <summary>Confronto di nomi: minuscolo, senza accenti, spazi compattati.</summary>
    public static string? Nome(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var s = SenzaAccenti(value.Trim().ToLowerInvariant());
        s = Spaces().Replace(s, " ");
        return s;
    }

    /// <summary>Confronto di intestazioni di colonna: come Nome, senza punteggiatura.</summary>
    public static string Intestazione(string? value)
    {
        var s = Nome(value) ?? "";
        s = NonAlphanumericSpace().Replace(s, " ");
        return Spaces().Replace(s, " ").Trim();
    }

    public static string SenzaAccenti(string value)
    {
        var d = value.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var c in d)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    /// <summary>
    /// Separa un nome completo in nome e cognome: prima parola = nome, il resto = cognome
    /// ("Alberto De Gaspari" → "Alberto", "De Gaspari").
    /// </summary>
    public static (string Nome, string? Cognome) SeparaNome(string full)
    {
        var parts = Spaces().Replace(full.Trim(), " ").Split(' ', 2);
        return parts.Length == 1 ? (parts[0], null) : (parts[0], parts[1]);
    }

    [GeneratedRegex(@"^(\d+)[.,]0+$")] private static partial Regex TrailingZeroDecimal();
    [GeneratedRegex(@"[^A-Za-z0-9]")] private static partial Regex NonAlphanumeric();
    [GeneratedRegex(@"[^a-z0-9 ]")] private static partial Regex NonAlphanumericSpace();
    [GeneratedRegex(@"^[a-z][a-z0-9+.-]*://")] private static partial Regex SchemeRegex();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
}

public static class NumeriItaliani
{
    /// <summary>
    /// Interpreta numeri in formato italiano ("4.044.958", "1.234,56") o invariante ("2960454", "1234.5").
    /// </summary>
    public static decimal? Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var s = value.Trim().Replace("€", "").Replace(" ", "").Replace(" ", "");
        if (s.Length == 0) return null;
        var hasComma = s.Contains(',');
        var dots = s.Count(c => c == '.');
        if (hasComma)
            s = s.Replace(".", "").Replace(',', '.');
        else if (dots > 1 || (dots == 1 && s.Length - s.IndexOf('.') - 1 == 3 && !s.StartsWith("0.")))
            // "4.044.958" oppure "1.234": punto come separatore delle migliaia
            s = s.Replace(".", "");
        return decimal.TryParse(s, NumberStyles.Number | NumberStyles.AllowExponent, CultureInfo.InvariantCulture, out var d)
            ? d : null;
    }
}
