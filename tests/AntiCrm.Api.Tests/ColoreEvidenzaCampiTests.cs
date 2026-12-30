using System.Net;
using System.Text.Json;

namespace AntiCrm.Api.Tests;

/// <summary>Colore di evidenza di un campo: si salva solo fra i colori ammessi e arriva al catalogo delle liste.</summary>
public class ColoreEvidenzaCampiTests(TestApp app) : ApiTest(app)
{
    private static async Task<int> OggettoAsync(ApiClient c) =>
        (await c.PostJsonAsync("/api/admin/oggetti", new { name = $"a_{Guid.NewGuid():N}"[..20], nome = "Commessa", plurale = "Commesse", attivo = true }))
            .GetProperty("id").GetInt32();

    private static object Campo(string chiave, string tipo, string? colore) =>
        new { name = chiave, etichetta = chiave, tipo, opzioni = (string[]?)null, obbligatorio = false, ordine = 20, attivo = true, visibileInLista = true, colore };

    [Fact]
    public async Task Colore_evidenza_si_salva_e_arriva_al_catalogo()
    {
        var c = await App.ClientAsync();
        var tipo = await OggettoAsync(c);
        var creato = await c.PostJsonAsync($"/api/admin/oggetti/{tipo}/campi", Campo("scadenza", "Data", "red"));
        Assert.Equal("red", creato.GetProperty("colore").GetString());

        var catalogo = await c.GetJsonAsync($"/api/oggetti/{tipo}/catalogo");
        var colonna = catalogo.EnumerateArray().Single(x => x.GetProperty("key").GetString() == "custom.scadenza");
        Assert.Equal("red", colonna.GetProperty("evidenza").GetString());
    }

    [Fact]
    public async Task Predefinito_non_evidenzia_la_colonna()
    {
        var c = await App.ClientAsync();
        var tipo = await OggettoAsync(c);
        var creato = await c.PostJsonAsync($"/api/admin/oggetti/{tipo}/campi", Campo("note", "Testo", null));
        Assert.Equal(JsonValueKind.Null, creato.GetProperty("colore").ValueKind);

        var catalogo = await c.GetJsonAsync($"/api/oggetti/{tipo}/catalogo");
        var colonna = catalogo.EnumerateArray().Single(x => x.GetProperty("key").GetString() == "custom.note");
        Assert.Equal(JsonValueKind.Null, colonna.GetProperty("evidenza").ValueKind);
    }

    [Fact]
    public async Task Colore_non_ammesso_viene_rifiutato()
    {
        var c = await App.ClientAsync();
        var tipo = await OggettoAsync(c);
        var errato = await c.PostAsync($"/api/admin/oggetti/{tipo}/campi", Campo("priorita", "Testo", "fucsia"));
        Assert.Equal(HttpStatusCode.BadRequest, errato.StatusCode);
        Assert.Contains("Colore di evidenza non valido", await errato.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Campo_custom_e_modificabile_nell_object_manager_tranne_il_tipo()
    {
        var c = await App.ClientAsync();
        var name = $"a_{Guid.NewGuid():N}"[..20];
        await c.PostJsonAsync("/api/admin/oggetti", new { name, nome = "Commessa", plurale = "Commesse", attivo = true });
        var tipo = (await c.GetJsonAsync("/api/admin/oggetti")).EnumerateArray().Single(x => x.GetProperty("name").GetString() == name).GetProperty("id").GetInt32();
        await c.PostJsonAsync($"/api/admin/oggetti/{tipo}/campi", Campo("priorita", "Testo", "amber"));

        var campi = await c.GetJsonAsync($"/api/admin/object-manager/oggetti/{name}/campi");
        var campo = campi.EnumerateArray().Single(x => x.GetProperty("name").GetString() == "priorita");
        Assert.True(campo.GetProperty("modificabile").GetProperty("etichetta").GetBoolean());
        Assert.True(campo.GetProperty("modificabile").GetProperty("default").GetBoolean());
        Assert.False(campo.GetProperty("modificabile").GetProperty("tipo").GetBoolean());
    }
}
