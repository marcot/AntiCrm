using System.Text.Json;

namespace AntiCrm.Api.Tests;

/// <summary>Colonna dell'Azienda «Email contatto principale corrisponde al nome»: riporta il campo calcolato del Contatto principale.</summary>
public class EmailCorrispondePrincipaleTests(TestApp app) : ApiTest(app)
{
    private const string Colonna = "contattoEmailCorrispondeNome";

    [Fact]
    public async Task ColonnaAzienda_RiportaIlCampoDelContattoPrincipale()
    {
        var c = await App.ClientAsync();
        var sigla = Guid.NewGuid().ToString("N")[..8];
        var buona = await c.CreaAziendaAsync($"Buona {sigla}", new() { ["citta"] = sigla });
        var errata = await c.CreaAziendaAsync($"Errata {sigla}", new() { ["citta"] = sigla });
        var senzaContatti = await c.CreaAziendaAsync($"Senza {sigla}", new() { ["citta"] = sigla });
        await c.CreaContattoAsync(buona, "Anna Verdi", new() { ["email"] = $"anna.verdi@buona{sigla}.it" });
        await c.CreaContattoAsync(errata, "Bruno Neri", new() { ["email"] = $"info@errata{sigla}.it" });

        async Task<Dictionary<string, string?>> Valori(object[]? filtri = null)
        {
            var r = await c.PostJsonAsync("/api/aziende/query", new
            {
                columns = new[] { "ragioneSociale", Colonna },
                filters = new object[] { new { field = "citta", op = "eq", value = sigla } }.Concat(filtri ?? []).ToArray(),
                pageSize = 50,
            });
            return r.GetProperty("rows").EnumerateArray().ToDictionary(
                x => x.GetProperty("ragioneSociale").GetString()![..^(sigla.Length + 1)],
                x => x.GetProperty(Colonna).ValueKind == JsonValueKind.Null ? null : x.GetProperty(Colonna).GetString());
        }

        var tutte = await Valori();
        Assert.Equal("Sembra corrispondere", tutte["Buona"]);
        Assert.Equal("Email non corrispondente", tutte["Errata"]);
        Assert.True(string.IsNullOrEmpty(tutte["Senza"]));

        var soloErrate = await Valori([new { field = Colonna, op = "eq", value = "Email non corrispondente" }]);
        Assert.Equal(["Errata"], soloErrate.Keys.ToArray());

        // Compare nel catalogo con il colore rosso solo sul valore di allarme.
        var col = (await c.GetJsonAsync("/api/catalogo/Azienda")).EnumerateArray().First(x => x.GetProperty("key").GetString() == Colonna);
        Assert.Equal("red", col.GetProperty("evidenza").GetString());
        Assert.Equal("Email non corrispondente", col.GetProperty("evidenzaSeValore").GetString());
    }
}
