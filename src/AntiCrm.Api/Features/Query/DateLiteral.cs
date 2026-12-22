using System.Globalization;

namespace AntiCrm.Api.Features.Query;

/// <summary>Intervallo di date con estremo finale esclusivo.</summary>
public readonly record struct DateLiteralRange(DateOnly Start, DateOnly EndExclusive);

/// <summary>Interpreta i date literal relativi rispetto al calendario locale dell'applicazione.</summary>
public static class DateLiteral
{
    private const int MaxParameter = 3650;
    private static readonly TimeZoneInfo FusoLocale = CreaFusoLocale();

    /// <summary>Restituisce la data corrente nel fuso orario usato dall'interfaccia AntiCRM.</summary>
    public static DateOnly OggiLocale() => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, FusoLocale));

    /// <summary>Converte la mezzanotte locale di una data nell'istante UTC corrispondente.</summary>
    public static DateTime InizioGiornoUtc(DateOnly giorno)
    {
        var mezzanotteLocale = DateTime.SpecifyKind(giorno.ToDateTime(TimeOnly.MinValue), DateTimeKind.Unspecified);
        return TimeZoneInfo.ConvertTimeToUtc(mezzanotteLocale, FusoLocale);
    }

    private static readonly Lazy<(DateTime DaUtc, int Minuti)[]> TransizioniFuso = new(CalcolaTransizioni);

    /// <summary>
    /// Espressione SQLite che porta un istante UTC al giorno (yyyy-MM-dd) del fuso locale, ora legale compresa.
    /// L'offset si sceglie fra le transizioni calcolate in C# (2015–2045), così non dipende dal fuso del processo.
    /// </summary>
    public static string SqlGiornoLocale(string espressione)
    {
        var transizioni = TransizioniFuso.Value;
        if (transizioni.Length == 1 && transizioni[0].Minuti == 0) return $"date({espressione})";
        var casi = new System.Text.StringBuilder("CASE");
        for (var i = 1; i < transizioni.Length; i++)
            casi.Append(CultureInfo.InvariantCulture,
                $" WHEN datetime({espressione}) < '{transizioni[i].DaUtc:yyyy-MM-dd HH:mm:ss}' THEN '{transizioni[i - 1].Minuti:+0;-0} minutes'");
        casi.Append(CultureInfo.InvariantCulture, $" ELSE '{transizioni[^1].Minuti:+0;-0} minutes' END");
        return $"date({espressione}, {casi})";
    }

    private static (DateTime DaUtc, int Minuti)[] CalcolaTransizioni()
    {
        var risultato = new List<(DateTime, int)>();
        var istante = new DateTime(2015, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var fine = new DateTime(2045, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var corrente = (int)FusoLocale.GetUtcOffset(istante).TotalMinutes;
        risultato.Add((istante, corrente));
        for (; istante < fine; istante = istante.AddHours(1))
        {
            var minuti = (int)FusoLocale.GetUtcOffset(istante).TotalMinutes;
            if (minuti == corrente) continue;
            risultato.Add((istante, minuti));
            corrente = minuti;
        }
        return [.. risultato];
    }

    /// <summary>Formatta una mezzanotte UTC nel formato SQLite usato per i timestamp persistiti.</summary>
    public static string TimestampSqlUtc(DateOnly giorno) =>
        InizioGiornoUtc(giorno).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    /// <summary>Interpreta un date literal relativo o una data ISO come intervallo di giorni locali.</summary>
    public static bool TryParseIntervallo(string? valore, DateOnly oggi, out DateLiteralRange range)
    {
        if (TryParse(valore, oggi, out range)) return true;
        if (DateOnly.TryParseExact(valore, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var giorno))
        {
            try
            {
                range = Days(giorno, 0, 1);
                return true;
            }
            catch (ArgumentOutOfRangeException)
            {
                range = default;
                return false;
            }
        }
        range = default;
        return false;
    }

    /// <summary>Prova a trasformare un literal Salesforce-like in un intervallo di date.</summary>
    public static bool TryParse(string? token, DateOnly today, out DateLiteralRange range)
    {
        range = default;
        if (string.IsNullOrEmpty(token)) return false;

        try
        {
            var weekStart = StartOfWeek(today);
            var monthStart = new DateOnly(today.Year, today.Month, 1);
            var quarterStart = StartOfQuarter(today);
            var yearStart = new DateOnly(today.Year, 1, 1);

            range = token switch
            {
                "YESTERDAY" => Days(today, -1, 1),
                "TODAY" => Days(today, 0, 1),
                "TOMORROW" => Days(today, 1, 1),
                "LAST_WEEK" => Between(weekStart.AddDays(-7), weekStart),
                "THIS_WEEK" => Between(weekStart, weekStart.AddDays(7)),
                "NEXT_WEEK" => Between(weekStart.AddDays(7), weekStart.AddDays(14)),
                "LAST_MONTH" => Between(monthStart.AddMonths(-1), monthStart),
                "THIS_MONTH" => Between(monthStart, monthStart.AddMonths(1)),
                "NEXT_MONTH" => Between(monthStart.AddMonths(1), monthStart.AddMonths(2)),
                "LAST_QUARTER" => Between(quarterStart.AddMonths(-3), quarterStart),
                "THIS_QUARTER" => Between(quarterStart, quarterStart.AddMonths(3)),
                "NEXT_QUARTER" => Between(quarterStart.AddMonths(3), quarterStart.AddMonths(6)),
                "LAST_YEAR" => Between(yearStart.AddYears(-1), yearStart),
                "THIS_YEAR" => Between(yearStart, yearStart.AddYears(1)),
                "NEXT_YEAR" => Between(yearStart.AddYears(1), yearStart.AddYears(2)),
                "LAST_90_DAYS" => Days(today, -90, 91),
                "NEXT_90_DAYS" => Days(today, 1, 90),
                _ => TryParseParameterized(token, today, weekStart, monthStart, quarterStart, yearStart, out var parsed)
                    ? parsed
                    : default,
            };

            return range != default;
        }
        catch (ArgumentOutOfRangeException)
        {
            range = default;
            return false;
        }
    }

    private static TimeZoneInfo CreaFusoLocale()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById("Europe/Rome"); }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return TimeZoneInfo.Utc;
        }
    }

    private static bool TryParseParameterized(
        string token,
        DateOnly today,
        DateOnly weekStart,
        DateOnly monthStart,
        DateOnly quarterStart,
        DateOnly yearStart,
        out DateLiteralRange range)
    {
        range = default;
        var separator = token.IndexOf(':');
        if (separator <= 0 || separator == token.Length - 1 || token.IndexOf(':', separator + 1) >= 0)
            return false;

        var name = token[..separator];
        if (!int.TryParse(token[(separator + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var amount)
            || amount is < 1 or > MaxParameter)
            return false;

        var parts = name.Split('_');
        var isAgo = parts.Length == 3 && parts[0] == "N" && parts[2] == "AGO";
        var isLastOrNext = parts.Length == 3 && (parts[0] is "LAST" or "NEXT") && parts[1] == "N";
        if (!isAgo && !isLastOrNext) return false;

        var unit = isAgo ? parts[1] : parts[2];
        var anchor = unit switch
        {
            "DAYS" => today,
            "WEEKS" => weekStart,
            "MONTHS" => monthStart,
            "QUARTERS" => quarterStart,
            "YEARS" => yearStart,
            _ => default,
        };
        if (anchor == default) return false;

        if (isAgo)
        {
            range = unit switch
            {
                "DAYS" => Days(today, -amount, 1),
                "WEEKS" => Between(weekStart.AddDays(-7 * amount), weekStart.AddDays(-7 * (amount - 1))),
                "MONTHS" => Between(monthStart.AddMonths(-amount), monthStart.AddMonths(-amount + 1)),
                "QUARTERS" => Between(quarterStart.AddMonths(-3 * amount), quarterStart.AddMonths(-3 * (amount - 1))),
                "YEARS" => Between(yearStart.AddYears(-amount), yearStart.AddYears(-amount + 1)),
                _ => default,
            };
            return range != default;
        }

        range = parts[0] switch
        {
            "LAST" => unit switch
            {
                "DAYS" => Days(today, -amount, amount + 1),
                "WEEKS" => Between(weekStart.AddDays(-7 * amount), weekStart),
                "MONTHS" => Between(monthStart.AddMonths(-amount), monthStart),
                "QUARTERS" => Between(quarterStart.AddMonths(-3 * amount), quarterStart),
                "YEARS" => Between(yearStart.AddYears(-amount), yearStart),
                _ => default,
            },
            "NEXT" => unit switch
            {
                "DAYS" => Days(today, 1, amount),
                "WEEKS" => Between(weekStart.AddDays(7), weekStart.AddDays(7 * (amount + 1))),
                "MONTHS" => Between(monthStart.AddMonths(1), monthStart.AddMonths(amount + 1)),
                "QUARTERS" => Between(quarterStart.AddMonths(3), quarterStart.AddMonths(3 * (amount + 1))),
                "YEARS" => Between(yearStart.AddYears(1), yearStart.AddYears(amount + 1)),
                _ => default,
            },
            _ => default,
        };
        return range != default;
    }

    private static DateLiteralRange Days(DateOnly today, int startOffset, int length) =>
        Between(today.AddDays(startOffset), today.AddDays(startOffset + length));

    private static DateLiteralRange Between(DateOnly start, DateOnly end) => new(start, end);

    private static DateOnly StartOfWeek(DateOnly date) => date.AddDays(-((int)date.DayOfWeek + 6) % 7);

    private static DateOnly StartOfQuarter(DateOnly date) =>
        new(date.Year, ((date.Month - 1) / 3) * 3 + 1, 1);
}
