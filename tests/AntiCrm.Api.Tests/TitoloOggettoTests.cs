using System.Net;

namespace AntiCrm.Api.Tests;

/// <summary>Cambiare il campo titolo di un oggetto con record riscrive i titoli (issue oggetti-custom/02).</summary>
public class TitoloOggettoTests(TestApp app) : ApiTest(app)
{
    [Fact]
    public async Task Cambio_del_campo_titolo_ricalcola_i_record_o_spiega_cosa_manca()
    {
        var c = await App.ClientAsync();
        var codice = $"t_{Guid.NewGuid():N}"[..20];
        var tipo = (await c.PostJsonAsync("/api/admin/oggetti", new { name = codice, nome = "Pratica", plurale = "Pratiche", attivo = true }))
            .GetProperty("id").GetInt32();
        await c.PostJsonAsync($"/api/admin/oggetti/{tipo}/campi", new
        {
            name = "protocollo", etichetta = "Protocollo", tipo = "Testo", opzioni = (string[]?)null, obbligatorio = false, ordine = 20, attivo = true,
        });
        var uno = (await c.PostJsonAsync($"/api/oggetti/{tipo}/records", new { campi = new { nome = "Prima", protocollo = "P-1" } })).GetProperty("id").GetInt32();
        var due = (await c.PostJsonAsync($"/api/oggetti/{tipo}/records", new { campi = new { nome = "Seconda" } })).GetProperty("id").GetInt32();
        object Richiesta() => new { name = codice, nome = "Pratica", plurale = "Pratiche", attivo = true, campoTitolo = "protocollo" };

        var bloccato = await c.PutAsync($"/api/admin/oggetti/{tipo}", Richiesta());
        Assert.Equal(HttpStatusCode.Conflict, bloccato.StatusCode);
        Assert.Contains("1 record non hanno un valore", await bloccato.Content.ReadAsStringAsync());

        var seconda = await c.GetJsonAsync($"/api/oggetti/{tipo}/records/{due}");
        await c.PutJsonAsync($"/api/oggetti/{tipo}/records/{due}", new
        {
            campi = new { nome = "Seconda", protocollo = "P-2" }, version = seconda.GetProperty("version").GetInt32(),
        });
        await ApiClient.Ok(await c.PutAsync($"/api/admin/oggetti/{tipo}", Richiesta()));

        Assert.Equal("P-1", (await c.GetJsonAsync($"/api/oggetti/{tipo}/records/{uno}")).GetProperty("titolo").GetString());
        var lookup = await c.GetJsonAsync($"/api/relazioni/lookup/oggetto?oggettoId={tipo}&q=P-2");
        Assert.Equal(due, lookup[0].GetProperty("id").GetInt32());
        // Il ricalcolo non è una modifica dell'utente: nessuna riga nello Storico.
        Assert.Equal(0, (await c.GetJsonAsync($"/api/oggetti/{tipo}/records/{uno}/storico?campo=titolo")).GetProperty("total").GetInt32());
    }
}
