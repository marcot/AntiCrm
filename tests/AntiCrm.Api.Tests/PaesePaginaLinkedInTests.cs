using AntiCrm.Api.Features.Arricchimento;
using Xunit;

namespace AntiCrm.Api.Tests;

/// <summary>«Trova sito da LinkedIn»: la pagina con sede in un altro Paese rispetto alla scheda si scarta.</summary>
public class PaesePaginaLinkedInTests
{
    [Theory]
    [InlineData("IT", "BE", true)]
    [InlineData("it", "IT", false)]
    [InlineData("IT", "", false)]
    [InlineData(null, "BE", false)]
    [InlineData(" fr ", "FR", false)]
    public void PaeseDiverso_SoloSeEntrambiNotiEDiversi(string? scheda, string? pagina, bool atteso) =>
        Assert.Equal(atteso, TrovaSitoDaLinkedIn.PaeseDiverso(scheda, pagina));

    [Theory]
    [InlineData("de", "Italia", "DE")]
    [InlineData(null, "Italia", "IT")]
    [InlineData("", " italia ", "IT")]
    [InlineData(null, "Francia", null)]
    public void PaeseScheda_CodiceSalvatoOItaliaPerDefault(string? paese, string? nazione, string? atteso) =>
        Assert.Equal(atteso, TrovaSitoDaLinkedIn.PaeseScheda(paese, nazione));

    [Theory]
    [InlineData("Modena", "MO", "Bologna", "BO", true)]
    [InlineData("Modena", "MO", "Modena", "", false)]
    [InlineData("Casalecchio di Reno", "BO", "Bologna", "BO", false)]
    [InlineData("Modena", null, "Bologna", "", true)]
    [InlineData("Modena", "MO", "", "", false)]
    [InlineData("", "", "Bologna", "BO", false)]
    [InlineData("Modena", "MO", "", "BO", true)]
    [InlineData("", "MO", "Bologna", "", false)]
    public void CittaDiversa_SoloSeDatiConfrontabiliEDiversi(string? cs, string? ps, string? cp, string? pp, bool atteso) =>
        Assert.Equal(atteso, TrovaSitoDaLinkedIn.CittaDiversa(cs, ps, cp, pp));
}
