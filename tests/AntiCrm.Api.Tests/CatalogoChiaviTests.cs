using AntiCrm.Api.Features.Query;

namespace AntiCrm.Api.Tests;

public class CatalogoChiaviTests
{
    [Theory]
    [InlineData("inviataIl", true)]
    [InlineData("consegnaControllata", true)]
    [InlineData("templateVersione", true)]
    [InlineData("campo_1", true)]
    [InlineData("campo\n", false)]
    [InlineData("campo\"", false)]
    [InlineData("campo;DROP TABLE", false)]
    public void ChiaveCampoCatalogoSicura_AmmetteCamelCaseSenzaCaratteriSql(string chiave, bool valida) =>
        Assert.Equal(valida, CatalogoBuilder.ChiaveCampoCatalogoSicura().IsMatch(chiave));

    [Fact]
    public void ChiaveSicura_DelDeveloperNameRestaMinuscola()
    {
        Assert.DoesNotMatch(CatalogoBuilder.ChiaveSicura(), "inviataIl");
        Assert.Matches(CatalogoBuilder.ChiaveSicura(), "inviata_il");
        Assert.DoesNotMatch(CatalogoBuilder.ChiaveSicura(), "inviata_il\n");
    }
}

public class CampiCamelCaseCatalogoTests(TestApp app) : ApiTest(app)
{
    [Theory]
    [InlineData("lead", "custom.aziendaDichiarata", "custom.convertitoIl")]
    [InlineData("opportunita", "custom.chiusuraPrevista", "custom.probabilita")]
    [InlineData("attivita", "custom.inviataIl", "custom.consegnaControllata")]
    public async Task CampiDiSistemaCamelCase_SonoFiltrabili(string nome, string campo1, string campo2)
    {
        var c = await App.ClientAsync();
        var id = (await c.GetJsonAsync("/api/oggetti")).EnumerateArray()
            .Single(o => o.GetProperty("name").GetString() == nome).GetProperty("id").GetInt32();
        var catalogo = (await c.GetJsonAsync($"/api/oggetti/{id}/catalogo")).EnumerateArray()
            .Select(x => x.GetProperty("key").GetString()).ToHashSet();
        Assert.Contains(campo1, catalogo);
        Assert.Contains(campo2, catalogo);
    }
}
