using System.Net;

namespace AntiCrm.Api.Tests;

/// <summary>Un'opzione di Lista usata da qualche record non si toglie; aggiungere e riordinare resta libero.</summary>
public class OpzioniListaTests(TestApp app) : ApiTest(app)
{
    [Fact]
    public async Task Opzione_in_uso_su_Azienda_non_si_toglie()
    {
        var c = await App.ClientAsync();
        var campo = new { entita = "Azienda", name = "fascia", etichetta = "Fascia", tipo = "Lista", opzioni = new[] { "A", "B", "C" }, ordine = 60, visibileInLista = false, attivo = true };
        var id = (await c.PostJsonAsync("/api/admin/campi-custom", campo)).GetProperty("id").GetInt32();
        await c.CreaAziendaAsync($"Fascia {Guid.NewGuid():N}", new() { ["custom.fascia"] = "B" });
        await c.CreaAziendaAsync($"Fascia {Guid.NewGuid():N}", new() { ["custom.fascia"] = "b" }); // salvata come «B»

        var r = await c.PutAsync($"/api/admin/campi-custom/{id}", campo with { opzioni = new[] { "A", "C" } });
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Contains("«B» usata da 2 record", await r.Content.ReadAsStringAsync());

        // Togliere un'opzione libera, aggiungerne e riordinare è permesso.
        await ApiClient.Ok(await c.PutAsync($"/api/admin/campi-custom/{id}", campo with { opzioni = new[] { "D", "B", "A" } }));
    }

    [Fact]
    public async Task Opzione_in_uso_su_oggetto_custom_non_si_toglie()
    {
        var c = await App.ClientAsync();
        var tipo = (await c.PostJsonAsync("/api/admin/oggetti", new { name = $"l_{Guid.NewGuid():N}"[..20], nome = "Lead", plurale = "Lead", attivo = true }))
            .GetProperty("id").GetInt32();
        var campo = new { name = "stato", etichetta = "Stato", tipo = "Lista", opzioni = new[] { "Aperto", "Chiuso" }, obbligatorio = false, ordine = 20, attivo = true };
        var id = (await c.PostJsonAsync($"/api/admin/oggetti/{tipo}/campi", campo)).GetProperty("id").GetInt32();
        await c.PostJsonAsync($"/api/oggetti/{tipo}/records", new { campi = new { nome = "L1", stato = "Chiuso" } });

        var r = await c.PutAsync($"/api/admin/oggetti/{tipo}/campi/{id}", campo with { opzioni = new[] { "Aperto" } });
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Contains("«Chiuso» usata da 1 record", await r.Content.ReadAsStringAsync());
        await ApiClient.Ok(await c.PutAsync($"/api/admin/oggetti/{tipo}/campi/{id}", campo with { opzioni = new[] { "Chiuso", "Perso" } }));
    }
}
