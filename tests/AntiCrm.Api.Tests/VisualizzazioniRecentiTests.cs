using System.Net;

namespace AntiCrm.Api.Tests;

[CollectionDefinition("VisualizzazioniRecenti", DisableParallelization = true)]
public sealed class VisualizzazioniRecentiCollection { }

[Collection("VisualizzazioniRecenti")]
public class VisualizzazioniRecentiTests(TestApp app) : ApiTest(app)
{
    [Fact]
    public async Task La_vista_di_sistema_mostra_i_record_aperti_nel_loro_ordine()
    {
        var c = await App.ClientAsync();
        var marker = Guid.NewGuid().ToString("N");
        var primo = await c.CreaAziendaAsync($"Recente A {marker}");
        await Task.Delay(10);
        var secondo = await c.CreaAziendaAsync($"Recente B {marker}");

        var modificatiQuery = await c.PostJsonAsync("/api/aziende/query", new
        {
            q = marker,
            sort = new[] { new { field = "updatedAt", desc = true } },
            columns = new[] { "ragioneSociale" },
        });
        Assert.Equal(secondo, modificatiQuery.GetProperty("rows")[0].GetProperty("id").GetInt32());
        Assert.Equal(primo, modificatiQuery.GetProperty("rows")[1].GetProperty("id").GetInt32());

        await c.GetJsonAsync($"/api/aziende/{primo}");
        await Task.Delay(10);
        await c.GetJsonAsync($"/api/aziende/{secondo}");

        var recenti = await c.GetJsonAsync("/api/visualizzazioni-recenti?tipo=Azienda");
        Assert.Equal(secondo, recenti[0].GetProperty("recordId").GetInt32());
        Assert.Equal(primo, recenti[1].GetProperty("recordId").GetInt32());

        var query = await c.PostJsonAsync("/api/aziende/query", new
        {
            q = marker,
            recenti = true,
            columns = new[] { "ragioneSociale" },
        });
        Assert.Equal(2, query.GetProperty("total").GetInt32());
        Assert.Equal(secondo, query.GetProperty("rows")[0].GetProperty("id").GetInt32());
        Assert.Equal(primo, query.GetProperty("rows")[1].GetProperty("id").GetInt32());

        var viste = await c.GetJsonAsync("/api/viste?entita=Azienda");
        var modificati = viste.EnumerateArray().Single(v => v.GetProperty("id").GetInt32() == -1);
        Assert.True(modificati.GetProperty("sistema").GetBoolean());
        Assert.Equal("Modificati di recente", modificati.GetProperty("nome").GetString());
        Assert.Equal("updatedAt", modificati.GetProperty("definizione").GetProperty("sort")[0].GetProperty("field").GetString());
        Assert.True(modificati.GetProperty("definizione").GetProperty("sort")[0].GetProperty("desc").GetBoolean());
        var sistema = viste.EnumerateArray().Single(v => v.GetProperty("id").GetInt32() == 0);
        Assert.True(sistema.GetProperty("sistema").GetBoolean());
        Assert.True(sistema.GetProperty("definizione").GetProperty("recenti").GetBoolean());
        Assert.Equal("Visti di recente", sistema.GetProperty("nome").GetString());
    }

    [Fact]
    public async Task La_vista_di_sistema_esiste_anche_per_gli_oggetti_custom()
    {
        var c = await App.ClientAsync();
        var oggetto = await c.PostJsonAsync("/api/admin/oggetti", new
        {
            name = $"recenti_{Guid.NewGuid():N}", nome = "Caso", plurale = "Casi", attivo = true,
        });
        var tipo = oggetto.GetProperty("id").GetInt32();
        var record = await c.PostJsonAsync($"/api/oggetti/{tipo}/records", new { campi = new { nome = "Caso recente" } });
        var id = record.GetProperty("id").GetInt32();
        await c.GetJsonAsync($"/api/oggetti/{tipo}/records/{id}");

        var viste = await c.GetJsonAsync($"/api/oggetti/{tipo}/viste");
        var modificati = viste.EnumerateArray().Single(v => v.GetProperty("id").GetInt32() == -1);
        Assert.True(modificati.GetProperty("sistema").GetBoolean());
        Assert.Equal("updatedAt", modificati.GetProperty("definizione").GetProperty("sort")[0].GetProperty("field").GetString());
        Assert.True(modificati.GetProperty("definizione").GetProperty("sort")[0].GetProperty("desc").GetBoolean());
        var sistema = viste.EnumerateArray().Single(v => v.GetProperty("id").GetInt32() == 0);
        Assert.True(sistema.GetProperty("definizione").GetProperty("recenti").GetBoolean());

        var query = await c.PostJsonAsync($"/api/oggetti/{tipo}/query", new
        {
            recenti = true,
            columns = new[] { "titolo" },
        });
        Assert.Equal(id, query.GetProperty("rows")[0].GetProperty("id").GetInt32());
    }

    [Fact]
    public async Task L_amministratore_puo_configurare_il_limite_e_il_servizio_tronca_le_voci_vecchie()
    {
        var c = await App.ClientAsync();
        var limitePrima = await c.GetJsonAsync("/api/admin/visualizzazioni-recenti");
        try
        {
            var salvato = await c.PutAsync("/api/admin/visualizzazioni-recenti", new { limite = 1 });
            Assert.Equal(HttpStatusCode.NoContent, salvato.StatusCode);
            Assert.Equal(1, (await c.GetJsonAsync("/api/admin/visualizzazioni-recenti")).GetProperty("limite").GetInt32());

            var primo = await c.CreaAziendaAsync($"Limite A {Guid.NewGuid():N}");
            await Task.Delay(10);
            var secondo = await c.CreaAziendaAsync($"Limite B {Guid.NewGuid():N}");
            await c.GetJsonAsync($"/api/aziende/{primo}");
            await Task.Delay(10);
            await c.GetJsonAsync($"/api/aziende/{secondo}");
            var recenti = await c.GetJsonAsync("/api/visualizzazioni-recenti?tipo=Azienda");
            Assert.Single(recenti.EnumerateArray());
            Assert.Equal(secondo, recenti[0].GetProperty("recordId").GetInt32());
        }
        finally
        {
            var ripristino = await c.PutAsync("/api/admin/visualizzazioni-recenti", new
            {
                limite = limitePrima.GetProperty("limite").GetInt32(),
            });
            Assert.Equal(HttpStatusCode.NoContent, ripristino.StatusCode);
        }
    }
}
