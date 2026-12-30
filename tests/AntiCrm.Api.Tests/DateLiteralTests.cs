using AntiCrm.Api.Features.Query;

namespace AntiCrm.Api.Tests;

public sealed class DateLiteralTests
{
    private static readonly DateOnly Today = new(2026, 11, 4);

    [Theory]
    [InlineData("YESTERDAY", "2026-11-03", "2026-11-04")]
    [InlineData("TODAY", "2026-11-04", "2026-11-05")]
    [InlineData("TOMORROW", "2026-11-05", "2026-11-06")]
    [InlineData("LAST_WEEK", "2026-10-26", "2026-11-02")]
    [InlineData("THIS_WEEK", "2026-11-02", "2026-11-09")]
    [InlineData("NEXT_WEEK", "2026-11-09", "2026-11-16")]
    [InlineData("LAST_MONTH", "2026-10-01", "2026-11-01")]
    [InlineData("THIS_MONTH", "2026-11-01", "2026-12-01")]
    [InlineData("NEXT_MONTH", "2026-12-01", "2027-01-01")]
    [InlineData("LAST_QUARTER", "2026-07-01", "2026-10-01")]
    [InlineData("THIS_QUARTER", "2026-10-01", "2027-01-01")]
    [InlineData("NEXT_QUARTER", "2027-01-01", "2027-04-01")]
    [InlineData("LAST_YEAR", "2025-01-01", "2026-01-01")]
    [InlineData("THIS_YEAR", "2026-01-01", "2027-01-01")]
    [InlineData("NEXT_YEAR", "2027-01-01", "2028-01-01")]
    [InlineData("LAST_90_DAYS", "2026-08-06", "2026-11-05")]
    [InlineData("NEXT_90_DAYS", "2026-11-05", "2027-02-03")]
    [InlineData("LAST_N_DAYS:7", "2026-10-28", "2026-11-05")]
    [InlineData("NEXT_N_DAYS:7", "2026-11-05", "2026-11-12")]
    [InlineData("N_DAYS_AGO:7", "2026-10-28", "2026-10-29")]
    public void TryParse_RestituisceIntervalloEsclusivo(string token, string start, string end)
    {
        Assert.True(DateLiteral.TryParse(token, Today, out var range));
        Assert.Equal(DateOnly.Parse(start), range.Start);
        Assert.Equal(DateOnly.Parse(end), range.EndExclusive);
    }

    [Theory]
    [InlineData(2026, 11, 27, "2026-11-26 23:00:00")]
    [InlineData(2026, 6, 15, "2026-06-14 22:00:00")]
    public void InizioGiornoUtc_RispettaOraSolareELegale(int anno, int mese, int giorno, string atteso)
    {
        Assert.Equal(atteso, DateLiteral.TimestampSqlUtc(new DateOnly(anno, mese, giorno)));
    }

    [Theory]
    [InlineData("LAST_N_WEEKS:2", "2026-10-19", "2026-11-02")]
    [InlineData("NEXT_N_WEEKS:2", "2026-11-09", "2026-11-23")]
    [InlineData("N_WEEKS_AGO:2", "2026-10-19", "2026-10-26")]
    [InlineData("LAST_N_MONTHS:2", "2026-09-01", "2026-11-01")]
    [InlineData("NEXT_N_MONTHS:2", "2026-12-01", "2027-02-01")]
    [InlineData("N_MONTHS_AGO:2", "2026-09-01", "2026-10-01")]
    [InlineData("LAST_N_QUARTERS:2", "2026-04-01", "2026-10-01")]
    [InlineData("NEXT_N_QUARTERS:2", "2027-01-01", "2027-07-01")]
    [InlineData("N_QUARTERS_AGO:2", "2026-04-01", "2026-07-01")]
    [InlineData("LAST_N_YEARS:2", "2024-01-01", "2026-01-01")]
    [InlineData("NEXT_N_YEARS:2", "2027-01-01", "2029-01-01")]
    [InlineData("N_YEARS_AGO:2", "2024-01-01", "2025-01-01")]
    public void TryParse_SupportaIntervalliParametrici(string token, string start, string end)
    {
        Assert.True(DateLiteral.TryParse(token, Today, out var range));
        Assert.Equal(DateOnly.Parse(start), range.Start);
        Assert.Equal(DateOnly.Parse(end), range.EndExclusive);
    }

    [Theory]
    [InlineData("today")]
    [InlineData("LAST_N_DAYS:0")]
    [InlineData("LAST_N_DAYS:3651")]
    [InlineData("UNKNOWN")]
    [InlineData("2026-11-04")]
    public void TryParse_RifiutaLiteralNonValidi(string token)
    {
        Assert.False(DateLiteral.TryParse(token, Today, out _));
    }
}
