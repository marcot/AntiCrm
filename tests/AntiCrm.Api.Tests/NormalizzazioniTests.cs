using AntiCrm.Api.Domain;

namespace AntiCrm.Api.Tests;

public class NormalizzazioniTests
{
    [Theory]
    [InlineData("IT07207120010", "07207120010")]
    [InlineData("it 07207120010", "07207120010")]
    [InlineData("7207120010", "07207120010")]
    [InlineData("7207120010.0", "07207120010")]
    [InlineData(" 072.071.200.10 ", "07207120010")]
    [InlineData("02311400440", "02311400440")]
    [InlineData("DE123456789", "DE123456789")]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void PartitaIva(string? input, string? atteso) => Assert.Equal(atteso, KeyNormalizer.PartitaIva(input));

    [Theory]
    [InlineData("07207120010", true)]
    [InlineData("07610120961", true)]
    [InlineData("07207120011", false)]
    [InlineData("1234", false)]
    public void PartitaIvaValida(string piva, bool valida) => Assert.Equal(valida, KeyNormalizer.IsPartitaIvaValida(piva));

    [Theory]
    [InlineData("https://www.linkedin.com/company/insoft-osra-s.r.l./", "linkedin.com/company/insoft-osra-s.r.l.")]
    [InlineData("http://LinkedIn.com/company/insoft-osra-s.r.l.", "linkedin.com/company/insoft-osra-s.r.l.")]
    [InlineData("https://www.reportaziende.it/technoprogress_srl_rm_12152341009?x=1#a", "reportaziende.it/technoprogress_srl_rm_12152341009")]
    [InlineData("  ", null)]
    public void Url(string input, string? atteso) => Assert.Equal(atteso, KeyNormalizer.Url(input));

    [Theory]
    [InlineData("https://www.insoftosra.it/contatti/", "insoftosra.it")]
    [InlineData("www.18months.it", "18months.it")]
    [InlineData("info@atcult.it", "atcult.it")]
    [InlineData("http://example.com:8080/x", "example.com")]
    public void Dominio(string input, string atteso) => Assert.Equal(atteso, KeyNormalizer.Dominio(input));

    [Theory]
    [InlineData("  Niccolò   Bertè ", "niccolo berte")]
    [InlineData("ÀNGELO", "angelo")]
    public void Nome(string input, string atteso) => Assert.Equal(atteso, KeyNormalizer.Nome(input));

    [Fact]
    public void SeparaNome()
    {
        Assert.Equal(("Alberto", "De Gaspari"), KeyNormalizer.SeparaNome("Alberto  De Gaspari"));
        Assert.Equal(("Ugo", (string?)null), KeyNormalizer.SeparaNome("Ugo"));
    }

    [Theory]
    [InlineData("4.044.958", 4044958)]
    [InlineData("2960454", 2960454)]
    [InlineData("1.234,56", 1234.56)]
    [InlineData("1234.5", 1234.5)]
    [InlineData("€ 3.749.536", 3749536)]
    [InlineData("2960454.0", 2960454)]
    [InlineData("0.5", 0.5)]
    [InlineData("1.234", 1234)]
    public void NumeriItaliani(string input, double atteso) =>
        Assert.Equal((decimal)atteso, Domain.NumeriItaliani.Parse(input));

    [Fact]
    public void NumeroNonValido() => Assert.Null(Domain.NumeriItaliani.Parse("abc"));
}
