using AntiCrm.Api.Features.SharePoint;

namespace AntiCrm.Api.Tests;

public sealed class NormalizzaNomePersonaTests
{
    [Theory]
    [InlineData("MARIO", "Mario")]
    [InlineData("mario rossi", "Mario Rossi")]
    [InlineData("  anna   MARIA ", "Anna Maria")]
    [InlineData("anna-maria", "Anna-Maria")]
    [InlineData("DELL'ORTO", "Dell'Orto")]
    [InlineData("de luca", "De Luca")]
    public void Iniziale_maiuscola_per_ogni_parola(string input, string atteso) =>
        Assert.Equal(atteso, BozzaOutlookService.NormalizzaNomePersona(input));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Vuoto_resta_invariato(string? input) =>
        Assert.Equal(input, BozzaOutlookService.NormalizzaNomePersona(input));
}
