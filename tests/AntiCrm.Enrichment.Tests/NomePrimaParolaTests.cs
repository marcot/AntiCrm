using AntiCrm.Enrichment.LinkedIn;

namespace AntiCrm.Enrichment.Tests;

/// <summary>Nome da cercare per «Trova e verifica sito aziendale»: prima parola, senza forma giuridica né «società».</summary>
public class NomePrimaParolaTests
{
    [Theory]
    [InlineData("ROSSI MARIO COSTRUZIONI S.R.L.", "rossi")]
    [InlineData("Bianchi Impianti SRL", "bianchi")]
    [InlineData("Verdi S.p.A.", "verdi")]
    [InlineData("THINK ACADEMY S.R.L.S.", "think")]
    [InlineData("Neri Società Cooperativa", "neri")]
    [InlineData("SOCIETÀ AGRICOLA ROSSI SRL", "agricola rossi")]
    [InlineData("Studio Rossi S.r.l.", "studio rossi")]
    [InlineData("Azienda Agricola Verdi", "azienda agricola verdi")]
    [InlineData("Kebula S.r.l.", "kebula")]
    [InlineData("A.T.R. Servizi srl", "atr")]
    public void PrendeLaPrimaParolaSignificativa(string ragione, string atteso) =>
        Assert.Equal(atteso, CompanyResolver.NomePrimaParola(ragione));

    [Theory]
    [InlineData("Rossi Società a responsabilità limitata", "rossi a responsabilita limitata")]
    [InlineData("Rossi S.R.L.S.", "rossi")]
    [InlineData("Rossi s.p.a.", "rossi")]
    [InlineData("Società Rossi", "rossi")]
    public void NomeCercabile_ToglieFormaGiuridicaESocieta(string ragione, string atteso) =>
        Assert.Equal(atteso, CompanyResolver.NomeCercabile(ragione));

    [Fact]
    public void RagioneVuota_NomeVuoto() => Assert.Equal("", CompanyResolver.NomePrimaParola(null));
}
