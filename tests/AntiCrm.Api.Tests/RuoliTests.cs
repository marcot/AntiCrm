using System.Net;
using System.Text.Json;
using AntiCrm.Enrichment.LinkedIn;

namespace AntiCrm.Api.Tests;

/// <summary>La pagina «Ruoli cercati» legge le categorie dalla libreria e chi amministra può riordinarle.</summary>
public class RuoliTests(TestApp app) : ApiTest(app)
{
    private static List<string> Nomi(JsonElement corpo) =>
        corpo.GetProperty("ruoli").EnumerateArray().Select(x => x.GetProperty("nome").GetString()!).ToList();

    [Fact]
    public async Task Categorie_CoerentiConIlRanking()
    {
        Assert.Equal(People.RoleCategories.Length, People.CategorieRuoliDescrizioni.Length);
        for (var i = 0; i < People.CategorieRuoliDescrizioni.Length; i++)
        {
            Assert.NotEmpty(People.CategorieRuoliDescrizioni[i].Nome);
            Assert.NotEmpty(People.CategorieRuoliDescrizioni[i].Esempi);
        }

        var c = await App.ClientAsync();
        var corpo = await c.GetJsonAsync("/api/arricchimenti/ruoli");
        var ruoli = corpo.GetProperty("ruoli");
        Assert.True(corpo.GetProperty("modificabile").GetBoolean());
        Assert.Equal(People.CategorieRuoliDescrizioni.Length, ruoli.GetArrayLength());
        Assert.Equal(People.CategorieRuoliDescrizioni[0].Nome, ruoli[0].GetProperty("nome").GetString());
        Assert.Equal(1, ruoli[0].GetProperty("priorita").GetInt32());
        Assert.True(ruoli[0].GetProperty("esempi").GetArrayLength() > 0);
    }

    [Fact]
    public async Task Ordine_SalvatoERiletto()
    {
        var c = await App.ClientAsync();
        var predefinito = (await c.GetJsonAsync("/api/arricchimenti/ruoli")).GetProperty("ordinePredefinito")
            .EnumerateArray().Select(x => x.GetString()!).ToList();
        var inverso = Enumerable.Reverse(predefinito).ToList();

        await ApiClient.Ok(await c.PutAsync("/api/admin/ruoli", new { ordine = inverso }));
        var dopo = await c.GetJsonAsync("/api/arricchimenti/ruoli");
        Assert.Equal(inverso, Nomi(dopo));
        Assert.Equal(1, dopo.GetProperty("ruoli")[0].GetProperty("priorita").GetInt32());
        Assert.Equal(inverso[0], dopo.GetProperty("ruoli")[0].GetProperty("nome").GetString());

        // Ordine incompleto o con doppioni: rifiutato.
        var incompleto = await c.PutAsync("/api/admin/ruoli", new { ordine = inverso.Take(3).ToList() });
        Assert.Equal(HttpStatusCode.BadRequest, incompleto.StatusCode);
        var doppioni = await c.PutAsync("/api/admin/ruoli", new { ordine = predefinito.Select(x => predefinito[0]).ToList() });
        Assert.Equal(HttpStatusCode.BadRequest, doppioni.StatusCode);

        await ApiClient.Ok(await c.PutAsync("/api/admin/ruoli", new { ordine = predefinito }));
        Assert.Equal(predefinito, Nomi(await c.GetJsonAsync("/api/arricchimenti/ruoli")));
    }
}
