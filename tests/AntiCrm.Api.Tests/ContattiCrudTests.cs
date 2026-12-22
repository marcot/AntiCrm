using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace AntiCrm.Api.Tests;

public sealed class ContattiCrudTests(TestApp app) : ApiTest(app)
{
    [Fact]
    public async Task Contatto_creato_associato_allAzienda_puo_essere_modificato()
    {
        var client = await App.ClientAsync();
        var aziendaId = await client.CreaAziendaAsync($"Azienda contatto {Guid.NewGuid():N}");
        var creato = await client.PostJsonAsync("/api/contatti", new
        {
            aziendaId,
            campi = new Dictionary<string, string?> { ["nome"] = "Ada", ["cognome"] = "Lovelace" },
        });
        var id = creato.GetProperty("id").GetInt32();

        Assert.Equal(aziendaId, creato.GetProperty("azienda").GetProperty("id").GetInt32());
        Assert.Equal("Ada", creato.GetProperty("campi").GetProperty("nome").GetString());

        var aggiornato = await client.PutJsonAsync($"/api/contatti/{id}", new
        {
            version = creato.GetProperty("version").GetInt32(),
            campi = new Dictionary<string, string?> { ["ruolo"] = "Analytical Engine Programmer" },
        });

        Assert.Equal("Analytical Engine Programmer", aggiornato.GetProperty("campi").GetProperty("ruolo").GetString());
        Assert.True(aggiornato.GetProperty("version").GetInt32() > creato.GetProperty("version").GetInt32());
    }

    [Fact]
    public async Task Email_gia_usata_riporta_il_contatto_esistente()
    {
        var client = await App.ClientAsync();
        var aziendaId = await client.CreaAziendaAsync($"Azienda email {Guid.NewGuid():N}");
        var primo = await client.PostJsonAsync("/api/contatti", new
        {
            aziendaId,
            campi = new Dictionary<string, string?> { ["nome"] = "Ada", ["email"] = "ada@example.com" },
        });

        var dup = await client.PostAsync("/api/contatti", new
        {
            aziendaId,
            campi = new Dictionary<string, string?> { ["nome"] = "Altra", ["email"] = "ADA@example.com" },
        });

        Assert.Equal(HttpStatusCode.BadRequest, dup.StatusCode);
        var errore = await dup.Content.ReadFromJsonAsync<JsonElement>(TestApp.Json);
        Assert.Contains("già usata", errore.GetProperty("message").GetString());
        // Il conflitto porta con sé il Contatto esistente, così l'interfaccia può offrire il link di verifica.
        var conflitto = errore.GetProperty("conflitti").GetProperty("email");
        Assert.Equal("Contatto", conflitto.GetProperty("entita").GetString());
        Assert.Equal(primo.GetProperty("id").GetInt32(), conflitto.GetProperty("id").GetInt32());
        Assert.Equal(primo.GetProperty("crmKey").GetString(), conflitto.GetProperty("etichetta").GetString());
    }
}
