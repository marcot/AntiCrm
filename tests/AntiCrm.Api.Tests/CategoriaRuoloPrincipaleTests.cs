using System.Text.Json;

namespace AntiCrm.Api.Tests;

public class CategoriaRuoloPrincipaleTests(TestApp app) : ApiTest(app)
{
    [Fact]
    public async Task ColonnaAzienda_RiportaLaCategoriaDiRuoloDelPrincipale_ESiFiltraComeLista()
    {
        var c = await App.ClientAsync();
        var sigla = Guid.NewGuid().ToString("N")[..8];
        var amministratore = await c.CreaAziendaAsync($"Amministratore {sigla}", new() { ["citta"] = sigla });
        var ceo = await c.CreaAziendaAsync($"Ceo {sigla}", new() { ["citta"] = sigla });
        var vendite = await c.CreaAziendaAsync($"Vendite {sigla}", new() { ["citta"] = sigla });
        var senzaContatti = await c.CreaAziendaAsync($"SenzaContatti {sigla}", new() { ["citta"] = sigla });
        // «Amministratore Unico» non contiene la sigla CEO: è il caso che il filtro sul testo del Ruolo perde.
        await c.CreaContattoAsync(amministratore, "Anna Verdi", new() { ["ruolo"] = "Amministratore Unico" });
        await c.CreaContattoAsync(ceo, "Bruno Neri", new() { ["ruolo"] = "Founder & CEO" });
        await c.CreaContattoAsync(vendite, "Carla Blu", new() { ["ruolo"] = "Sales Manager" });

        async Task<Dictionary<string, string?>> Valori(object[]? filtri = null)
        {
            var r = await c.PostJsonAsync("/api/aziende/query", new
            {
                columns = new[] { "ragioneSociale", "contattoCategoriaRuolo" },
                filters = new object[] { new { field = "citta", op = "eq", value = sigla } }.Concat(filtri ?? []).ToArray(),
                pageSize = 50,
            });
            return r.GetProperty("rows").EnumerateArray().ToDictionary(
                x => x.GetProperty("ragioneSociale").GetString()![..^(sigla.Length + 1)],
                x => x.GetProperty("contattoCategoriaRuolo").ValueKind == JsonValueKind.String
                    ? x.GetProperty("contattoCategoriaRuolo").GetString() : null);
        }

        var tutte = await Valori();
        Assert.Equal("CEO", tutte["Amministratore"]);
        Assert.Equal("CEO", tutte["Ceo"]);
        Assert.Equal("Vendite", tutte["Vendite"]);
        Assert.Null(tutte["SenzaContatti"]);

        var soloCeo = await Valori([new { field = "contattoCategoriaRuolo", op = "in", value = new[] { "CEO" } }]);
        Assert.Equal(["Amministratore", "Ceo"], soloCeo.Keys.Order().ToArray());

        // Le opzioni della lista sono le categorie di ruolo, come sul Contatto.
        var campi = await c.GetJsonAsync("/api/catalogo/Azienda");
        var colonna = campi.EnumerateArray().Single(x => x.GetProperty("key").GetString() == "contattoCategoriaRuolo");
        Assert.Equal("Lista", colonna.GetProperty("tipo").GetString());
        Assert.Contains("CEO", colonna.GetProperty("opzioni").EnumerateArray().Select(x => x.GetString()));
    }
}
