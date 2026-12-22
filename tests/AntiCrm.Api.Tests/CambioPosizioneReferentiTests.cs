using AntiCrm.Api.Features.Arricchimento;

namespace AntiCrm.Api.Tests;

public sealed class CambioPosizioneReferentiTests
{
    private static readonly DateTime Oggi = new(2026, 11, 5, 10, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData("2026-10-20", true)]   // 16 giorni fa
    [InlineData("2026-10-06", true)]   // 30 giorni fa: al limite
    [InlineData("2026-10-04", false)]  // oltre il mese
    [InlineData("2026-11", true)]      // solo mese in corso
    [InlineData("2026-10", true)]      // solo mese precedente: fine mese dentro la finestra
    [InlineData("2026-09", false)]
    [InlineData("2026", false)]        // solo anno: non basta
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("boh", false)]
    public void Finestra_di_un_mese(string? inizio, bool atteso) =>
        Assert.Equal(atteso, TrovaReferenti.InizioNegliUltimiGiorni(inizio, Oggi, 30));
}
