using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AntiCrm.Api.Domain;

/// <summary>
/// Valori dei tipi Data, Booleano ed Email per i campi memorizzati (custom di Aziende e Contatti, campi degli
/// oggetti custom). Il valore salvato nel JSON è canonico: data ISO <c>yyyy-MM-dd</c>, booleano JSON, email
/// minuscola; così filtri, ordinamento ed export lo leggono come i campi core.
/// </summary>
public static class ValoriCampo
{
    public static string SanitizzaRichText(string html) => Regex.Replace(
        Regex.Replace(html, @"<\s*(script|style|iframe|object|embed)[^>]*>.*?<\s*/\s*\1\s*>", "", RegexOptions.IgnoreCase | RegexOptions.Singleline),
        @"\s+on[a-z]+\s*=\s*(""[^"" ]*""|'[^']*'|[^\s>]+)", "", RegexOptions.IgnoreCase);
    private static readonly string[] FormatiData =
    [
        "yyyy-MM-dd", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-ddTHH:mm:ssZ", "yyyy-MM-ddTHH:mm:ss.fffZ",
        "d/M/yyyy", "dd/MM/yyyy", "d-M-yyyy", "dd-MM-yyyy", "d.M.yyyy", "dd.MM.yyyy", "d/M/yyyy HH:mm:ss", "dd/MM/yyyy HH:mm",
    ];

    /// <summary>Data in formato ISO o italiano (anche con l'ora che arriva dalle celle Excel) → <c>yyyy-MM-dd</c>.</summary>
    public static string? Data(string? valore) =>
        DateTime.TryParseExact(valore?.Trim(), FormatiData, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var d)
            ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null;

    public static string? DataOra(string? valore) => DateTimeOffset.TryParse(valore?.Trim(), CultureInfo.InvariantCulture,
        DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var d)
        ? d.ToString("O", CultureInfo.InvariantCulture) : null;

    public static string? Ora(string? valore) => TimeSpan.TryParse(valore?.Trim(), CultureInfo.InvariantCulture, out var t)
        ? t.ToString("c", CultureInfo.InvariantCulture) : null;

    public static string? Geolocalizzazione(string? valore)
    {
        var parti = valore?.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parti is not [var latText, var lonText] || !double.TryParse(latText, NumberStyles.Float, CultureInfo.InvariantCulture, out var lat)
            || !double.TryParse(lonText, NumberStyles.Float, CultureInfo.InvariantCulture, out var lon) || lat is < -90 or > 90 || lon is < -180 or > 180) return null;
        return JsonSerializer.Serialize(new { latitude = lat, longitude = lon });
    }

    public static string? ListaMultipla(string? valore, IReadOnlyList<string>? opzioni = null)
    {
        if (string.IsNullOrWhiteSpace(valore)) return null;
        var valori = valore.Trim().StartsWith("[")
            ? JsonSerializer.Deserialize<string[]>(valore)
            : valore.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (valori is null) return null;
        var distinti = valori.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => opzioni?.FirstOrDefault(o => string.Equals(o, x, StringComparison.OrdinalIgnoreCase)) ?? x)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (opzioni is not null && opzioni.Count > 0 && distinti.Any(x => !opzioni.Contains(x, StringComparer.OrdinalIgnoreCase))) return null;
        return JsonSerializer.Serialize(distinti);
    }

    /// <summary>
    /// Funzioni di data ammesse come valore di default di un campo Data. Non sono date: il form dei nuovi record le
    /// valuta quando si apre, quindi «TODAY» è sempre la data di oggi. Oltre a queste vale <c>TODAY+N</c> / <c>TODAY-N</c>
    /// (N giorni, 1-3650). La valutazione sta nel frontend (<c>default-data.ts</c>): tenere allineati l'elenco e il significato.
    /// </summary>
    public static readonly string[] FunzioniData =
    [
        "TODAY", "YESTERDAY", "TOMORROW",
        "NEXT_WEEK", "LAST_WEEK", "NEXT_MONTH", "LAST_MONTH", "NEXT_YEAR", "LAST_YEAR",
        "START_OF_WEEK", "END_OF_WEEK", "START_OF_MONTH", "END_OF_MONTH", "START_OF_YEAR", "END_OF_YEAR",
    ];

    public const int ScartoMassimoGiorni = 3650;
    private static readonly Regex ScartoGiorni = new(@"^TODAY([+-])(\d{1,4})$", RegexOptions.CultureInvariant);

    /// <summary>
    /// Funzione di data in forma canonica (maiuscola, senza spazi: <c>TOMORROW</c>, <c>TODAY+30</c>), o null se il testo
    /// non è una funzione ammessa. Una data (<c>2026-10-07</c>) non è una funzione: si tratta con <see cref="Data"/>.
    /// </summary>
    public static string? FunzioneData(string? valore)
    {
        var v = valore?.Replace(" ", "").ToUpperInvariant();
        if (string.IsNullOrEmpty(v)) return null;
        if (FunzioniData.Contains(v)) return v;
        if (ScartoGiorni.Match(v) is { Success: true } m && int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) is > 0 and <= ScartoMassimoGiorni and var n)
            return $"TODAY{m.Groups[1].Value}{n}";
        return null;
    }

    /// <summary>Sì/No come si scrive in un foglio: true/false, sì/no, vero/falso, 1/0, x.</summary>
    public static bool? Booleano(string? valore) => valore?.Trim().ToLowerInvariant() switch
    {
        "true" or "1" or "sì" or "si" or "s" or "vero" or "x" or "yes" or "y" => true,
        "false" or "0" or "no" or "n" or "falso" => false,
        _ => null,
    };

    /// <summary>Email normalizzata, o null se non è un indirizzo (stessa regola del campo Email del Contatto).</summary>
    public static string? Email(string? valore) =>
        KeyNormalizer.Email(valore) is { } e && EmailValida(e) ? e : null;

    /// <summary>Verifica il formato di un indirizzo email ASCII senza accettare display name o parti vuote.</summary>
    public static bool EmailValida(string e)
    {
        if (string.IsNullOrEmpty(e) || e.Length > 254) return false;
        var chiocciola = e.IndexOf('@');
        if (chiocciola is < 1 or > 64 || chiocciola != e.LastIndexOf('@') || chiocciola == e.Length - 1) return false;

        var locale = e[..chiocciola];
        var dominio = e[(chiocciola + 1)..];
        if (dominio.Length > 253 || locale[0] == '.' || locale[^1] == '.' || locale.Contains("..", StringComparison.Ordinal)) return false;

        foreach (var carattere in locale)
        {
            if (char.IsAsciiLetterOrDigit(carattere) || carattere is '.' or '!' or '#' or '$' or '%' or '&' or '\''
                or '*' or '+' or '-' or '/' or '=' or '?' or '^' or '_' or '`' or '{' or '|' or '}' or '~') continue;
            return false;
        }

        var etichette = dominio.Split('.');
        if (etichette.Length < 2 || etichette[^1].Length < 2) return false;
        foreach (var etichetta in etichette)
        {
            if (etichetta.Length is < 1 or > 63 || !char.IsAsciiLetterOrDigit(etichetta[0])
                || !char.IsAsciiLetterOrDigit(etichetta[^1])) return false;
            if (etichetta.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-')) return false;
        }

        return true;
    }

    /// <summary>
    /// Normalizza un default nel formato memorizzabile. Le funzioni di data restano tokenizzate, così la stessa
    /// definizione può essere valutata nuovamente a ogni creazione.
    /// </summary>
    public static string? Default(TipoCampo tipo, string? valore, IReadOnlyList<string>? opzioni = null)
    {
        if (string.IsNullOrWhiteSpace(valore)) return null;
        var v = valore.Trim();
        return tipo switch
        {
            TipoCampo.Numero when NumeriItaliani.Parse(v) is { } n => n.ToString(CultureInfo.InvariantCulture),
            TipoCampo.Valuta or TipoCampo.Percentuale when NumeriItaliani.Parse(v) is { } n => n.ToString(CultureInfo.InvariantCulture),
            TipoCampo.Lista when opzioni is not null && opzioni.FirstOrDefault(x => string.Equals(x, v, StringComparison.OrdinalIgnoreCase)) is { } match => match,
            TipoCampo.Lista => null,
            TipoCampo.Data => FunzioneData(v) ?? Data(v),
            TipoCampo.Booleano when Booleano(v) is { } b => b ? "true" : "false",
            TipoCampo.Booleano => null,
            TipoCampo.Email => Email(v),
            TipoCampo.DataOra => DataOra(v),
            TipoCampo.Ora => Ora(v),
            TipoCampo.ListaMultipla => ListaMultipla(v, opzioni),
            TipoCampo.Geolocalizzazione => Geolocalizzazione(v),
            _ => v,
        };
    }

    /// <summary>Valuta un default già normalizzato nel valore effettivo da assegnare a un nuovo record.</summary>
    public static string? ValutaDefault(TipoCampo tipo, string? valore)
    {
        if (tipo != TipoCampo.Data || string.IsNullOrWhiteSpace(valore)) return valore;
        return FunzioneData(valore) is { } ? ValutaFunzioneData(valore) : valore;
    }

    /// <summary>Data ISO corrispondente a un token di default relativo a oggi UTC.</summary>
    public static string? ValutaFunzioneData(string token)
    {
        var f = FunzioneData(token);
        if (f is null) return null;
        var oggi = DateTime.UtcNow.Date;
        var d = f switch
        {
            "TODAY" => oggi,
            "YESTERDAY" => oggi.AddDays(-1),
            "TOMORROW" => oggi.AddDays(1),
            "LAST_WEEK" => oggi.AddDays(-7),
            "NEXT_WEEK" => oggi.AddDays(7),
            "LAST_MONTH" => oggi.AddMonths(-1),
            "NEXT_MONTH" => oggi.AddMonths(1),
            "LAST_YEAR" => oggi.AddYears(-1),
            "NEXT_YEAR" => oggi.AddYears(1),
            "START_OF_WEEK" => oggi.AddDays(-(((int)oggi.DayOfWeek + 6) % 7)),
            "END_OF_WEEK" => oggi.AddDays(-(((int)oggi.DayOfWeek + 6) % 7) + 6),
            "START_OF_MONTH" => new DateTime(oggi.Year, oggi.Month, 1),
            "END_OF_MONTH" => new DateTime(oggi.Year, oggi.Month, 1).AddMonths(1).AddDays(-1),
            "START_OF_YEAR" => new DateTime(oggi.Year, 1, 1),
            "END_OF_YEAR" => new DateTime(oggi.Year, 12, 31),
            _ => ScartoGiorni.Match(f) is { Success: true } m
                ? oggi.AddDays((m.Groups[1].Value == "-" ? -1 : 1) * int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture))
                : oggi,
        };
        return d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }
}
