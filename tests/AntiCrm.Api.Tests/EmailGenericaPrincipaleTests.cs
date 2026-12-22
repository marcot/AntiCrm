using System.Text.Json;

namespace AntiCrm.Api.Tests;

public class EmailGenericaPrincipaleTests(TestApp app) : ApiTest(app)
{
    [Fact]
    public async Task ColonnaAzienda_IndicaSeLEmailDelPrincipaleEGenerica()
    {
        var c = await App.ClientAsync();
        var sigla = Guid.NewGuid().ToString("N")[..8];
        var generica = await c.CreaAziendaAsync($"Generica {sigla}", new() { ["citta"] = sigla });
        var nominativa = await c.CreaAziendaAsync($"Nominativa {sigla}", new() { ["citta"] = sigla });
        var senzaEmail = await c.CreaAziendaAsync($"SenzaEmail {sigla}", new() { ["citta"] = sigla });
        var senzaContatti = await c.CreaAziendaAsync($"SenzaContatti {sigla}", new() { ["citta"] = sigla });
        await c.CreaContattoAsync(generica, "Anna Verdi", new() { ["email"] = $"INFO@generica{sigla}.it" });
        await c.CreaContattoAsync(nominativa, "Bruno Neri", new() { ["email"] = $"bruno.neri@nominativa{sigla}.it" });
        await c.CreaContattoAsync(senzaEmail, "Carla Blu");

        async Task<Dictionary<string, bool>> Valori(object[]? filtri = null)
        {
            var r = await c.PostJsonAsync("/api/aziende/query", new
            {
                columns = new[] { "ragioneSociale", "contattoEmailGenerica" },
                filters = new object[] { new { field = "citta", op = "eq", value = sigla } }.Concat(filtri ?? []).ToArray(),
                pageSize = 50,
            });
            return r.GetProperty("rows").EnumerateArray().ToDictionary(
                x => x.GetProperty("ragioneSociale").GetString()![..^(sigla.Length + 1)],
                x => x.GetProperty("contattoEmailGenerica").ValueKind == JsonValueKind.True);
        }

        var tutte = await Valori();
        Assert.True(tutte["Generica"]);
        Assert.False(tutte["Nominativa"]);
        Assert.False(tutte["SenzaEmail"]);
        Assert.False(tutte["SenzaContatti"]);

        // Si filtra come qualunque booleano: per esempio per ripulire le aziende con solo un'email generica.
        var soloGeneriche = await Valori([new { field = "contattoEmailGenerica", op = "eq", value = true }]);
        Assert.Equal(["Generica"], soloGeneriche.Keys.ToArray());
    }
}
