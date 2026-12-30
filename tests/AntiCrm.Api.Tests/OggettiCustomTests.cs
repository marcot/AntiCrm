using System.Net;
using System.Text;
using System.Text.Json;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using AntiCrm.Api.Domain;
using Xunit;

namespace AntiCrm.Api.Tests;

public class OggettiCustomTests(TestApp app) : ApiTest(app)
{
    [Fact]
    public async Task Admin_definisce_oggetto_campo_e_utente_crea_record_con_storico()
    {
        var c = await App.ClientAsync();
        var oggetto = await c.PostJsonAsync("/api/admin/oggetti", new { name = "progetto", nome = "Progetto", plurale = "Progetti", attivo = true });
        var tipo = oggetto.GetProperty("id").GetInt32();
        await c.PostJsonAsync($"/api/admin/oggetti/{tipo}/campi", new
        {
            name = "budget", etichetta = "Budget", tipo = "Numero", opzioni = (string[]?)null, obbligatorio = false, ordine = 10, attivo = true,
        });
        var rec = await c.PostJsonAsync($"/api/oggetti/{tipo}/records", new { campi = new { nome = "Sito Alfa", budget = 120.5 } });
        Assert.Equal("Sito Alfa", rec.GetProperty("titolo").GetString());
        Assert.Equal(120.5, rec.GetProperty("campi").GetProperty("budget").GetDouble());
        Assert.True(App.WithDb(db => db.Storico.Any(x => x.Entita == "RecordOggetto" && x.EntitaId == rec.GetProperty("id").GetInt32() && x.Campo == "custom.budget")));
        var storiaCompleta = await c.GetJsonAsync($"/api/oggetti/{tipo}/records/{rec.GetProperty("id").GetInt32()}/storico?page=1");
        Assert.Contains(storiaCompleta.GetProperty("rows").EnumerateArray(), r => r.GetProperty("campo").GetString() == "custom.budget");
        var invalid = await c.PostAsync($"/api/oggetti/{tipo}/records", new { campi = new { nome = "Errore", campoInesistente = 42 } });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        var change = await c.PutJsonAsync($"/api/oggetti/{tipo}/records/{rec.GetProperty("id").GetInt32()}", new { campi = new { nome = "Sito Beta", budget = 123 }, version = rec.GetProperty("version").GetInt32() });
        Assert.Equal("Sito Beta", change.GetProperty("titolo").GetString());
    }

    [Fact]
    public async Task Viste_custom_isolate_per_tipo_e_utente_con_condivisione_in_sola_lettura()
    {
        var owner = await App.ClientAsync();
        var primo = await owner.PostJsonAsync("/api/admin/oggetti", new { name = $"vista_{Guid.NewGuid():N}", nome = "Progetto", plurale = "Progetti", attivo = true });
        var secondo = await owner.PostJsonAsync("/api/admin/oggetti", new { name = $"vista_{Guid.NewGuid():N}", nome = "Incarico", plurale = "Incarichi", attivo = true });
        var tipo = primo.GetProperty("id").GetInt32();
        var altro = secondo.GetProperty("id").GetInt32();
        var alfa = await owner.PostJsonAsync($"/api/oggetti/{tipo}/records", new { campi = new { nome = "Alfa" } });
        await owner.PostJsonAsync($"/api/oggetti/{tipo}/records", new { campi = new { nome = "Beta" } });
        var definizione = new
        {
            q = "Alfa", page = 9, pageSize = 10, ids = new[] { 1 },
            filters = new[] { new { field = "custom.nome", op = "contains", value = "Alfa" } },
            sort = new[] { new { field = "custom.nome", desc = true } },
            columns = new[] { "custom.nome" },
        };
        var vista = await owner.PostJsonAsync($"/api/oggetti/{tipo}/viste", new { nome = "Solo Alfa", condivisa = false, definizione });
        var id = vista.GetProperty("id").GetInt32();
        Assert.Equal(1, vista.GetProperty("definizione").GetProperty("page").GetInt32());
        Assert.Equal(50, vista.GetProperty("definizione").GetProperty("pageSize").GetInt32());
        Assert.Equal(JsonValueKind.Null, vista.GetProperty("definizione").GetProperty("ids").ValueKind);
        Assert.Equal("custom.nome", vista.GetProperty("definizione").GetProperty("columns")[0].GetString());
        var salvata = vista.GetProperty("definizione");
        var risultati = await owner.PostJsonAsync($"/api/oggetti/{tipo}/query", salvata);
        Assert.Equal(1, risultati.GetProperty("total").GetInt32());
        Assert.Equal(alfa.GetProperty("id").GetInt32(), risultati.GetProperty("rows")[0].GetProperty("id").GetInt32());
        var export = await owner.PostAsync($"/api/oggetti/{tipo}/export?format=csv", new { query = salvata });
        await ApiClient.Ok(export);
        Assert.Contains("Alfa", await export.Content.ReadAsStringAsync());
        Assert.DoesNotContain("Beta", await export.Content.ReadAsStringAsync());
        var perVista = await owner.PostAsync($"/api/oggetti/{tipo}/export?format=csv", new { vistaId = id });
        await ApiClient.Ok(perVista);
        Assert.Contains("Alfa", await perVista.Content.ReadAsStringAsync());
        Assert.DoesNotContain("Beta", await perVista.Content.ReadAsStringAsync());
        Assert.Contains((await owner.GetJsonAsync($"/api/oggetti/{tipo}/viste")).EnumerateArray(), v => v.GetProperty("id").GetInt32() == id);
        Assert.DoesNotContain((await owner.GetJsonAsync($"/api/oggetti/{altro}/viste")).EnumerateArray(), v => !v.GetProperty("sistema").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync($"/api/oggetti/{altro}/viste/{id}")).StatusCode);
        Assert.DoesNotContain((await owner.GetJsonAsync("/api/viste?entita=Azienda")).EnumerateArray(), v => v.GetProperty("id").GetInt32() == id && v.GetProperty("nome").GetString() == "Solo Alfa");

        using var scope = App.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var email = $"reader-{Guid.NewGuid():N}@test.local";
        var created = await manager.CreateAsync(new AppUser { UserName = email, Email = email, EmailConfirmed = true }, "password-reader-123");
        Assert.True(created.Succeeded, string.Join("; ", created.Errors.Select(e => e.Description)));
        var reader = await App.ClientAsync(email, "password-reader-123");
        Assert.DoesNotContain((await reader.GetJsonAsync($"/api/oggetti/{tipo}/viste")).EnumerateArray(), v => !v.GetProperty("sistema").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, (await reader.GetAsync($"/api/oggetti/{tipo}/viste/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await reader.PostAsync($"/api/oggetti/{tipo}/export?format=csv", new { vistaId = id })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.PostAsync($"/api/oggetti/{altro}/export?format=csv", new { vistaId = id })).StatusCode);

        var condivisa = await owner.PutJsonAsync($"/api/oggetti/{tipo}/viste/{id}", new { nome = "Solo Alfa", condivisa = true, definizione });
        Assert.True(condivisa.GetProperty("condivisa").GetBoolean());
        Assert.False((await reader.GetJsonAsync($"/api/oggetti/{tipo}/viste/{id}")).GetProperty("mia").GetBoolean());
        Assert.Single((await reader.GetJsonAsync($"/api/oggetti/{tipo}/viste")).EnumerateArray(), v => !v.GetProperty("sistema").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, (await reader.PostAsync($"/api/oggetti/{tipo}/export?format=csv", new { vistaId = id })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.PutAsync($"/api/oggetti/{tipo}/viste/{id}", new { nome = "Mia", condivisa = false, definizione })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.DeleteAsync($"/api/oggetti/{tipo}/viste/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostAsync($"/api/oggetti/{tipo}/viste", new { nome = "Non valida", condivisa = false, definizione = new { columns = new[] { "campo_inesistente" } } })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.DeleteAsync($"/api/oggetti/{tipo}/viste/{id}")).StatusCode);
        Assert.DoesNotContain((await reader.GetJsonAsync($"/api/oggetti/{tipo}/viste")).EnumerateArray(), v => !v.GetProperty("sistema").GetBoolean());
    }

    [Fact]
    public async Task Export_custom_usa_filtri_colonne_e_tutte_le_pagine_e_storico_isola_il_tipo()
    {
        var c = await App.ClientAsync();
        var obj = await c.PostJsonAsync("/api/admin/oggetti", new { name = "commessa", nome = "Commessa", plurale = "Commesse", attivo = true });
        var tipo = obj.GetProperty("id").GetInt32();
        foreach (var (key, kind) in new[] { ("budget", "Numero"), ("note", "Testo") })
            await c.PostJsonAsync($"/api/admin/oggetti/{tipo}/campi", new
            {
                name = key, etichetta = key, tipo = kind, opzioni = (string[]?)null, obbligatorio = false, ordine = 10, attivo = true,
            });
        var nome = $"Lotto-{Guid.NewGuid():N}";
        var first = await c.PostJsonAsync($"/api/oggetti/{tipo}/records", new { campi = new { nome = nome + "-A", budget = 12, note = "=2+2" } });
        await c.PostJsonAsync($"/api/oggetti/{tipo}/records", new { campi = new { nome = nome + "-B", budget = 20, note = "testo" } });
        await c.PostJsonAsync($"/api/oggetti/{tipo}/records", new { campi = new { nome = nome + "-C", budget = 3, note = "escluso" } });
        var query = new
        {
            q = nome, page = 2, pageSize = 1,
            columns = new[] { "custom.nome", "custom.note", "custom.budget" },
            filters = new[] { new { field = "custom.budget", op = "gt", value = 10 } },
            sort = new[] { new { field = "custom.budget", desc = false } },
        };
        var csv = await c.PostAsync($"/api/oggetti/{tipo}/export?format=csv", new { query });
        await ApiClient.Ok(csv);
        var bytes = await csv.Content.ReadAsByteArrayAsync();
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
        var text = Encoding.UTF8.GetString(bytes[3..]);
        Assert.Contains($"\"{nome}-A\",\"'=2+2\",12", text);
        Assert.Contains($"\"{nome}-B\",\"testo\",20", text);
        Assert.DoesNotContain($"{nome}-C", text);
        Assert.Equal(3, text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Length);
        var xlsx = await c.PostAsync($"/api/oggetti/{tipo}/export?format=xlsx", new { query });
        await ApiClient.Ok(xlsx);
        using (var book = new XLWorkbook(await xlsx.Content.ReadAsStreamAsync()))
        {
            var sheet = book.Worksheet(1);
            Assert.Equal("Nome", sheet.Cell(1, 1).GetString());
            Assert.Equal("=2+2", sheet.Cell(2, 2).GetString());
            Assert.Equal(XLDataType.Text, sheet.Cell(2, 2).DataType);
            Assert.Equal(20d, sheet.Cell(3, 3).GetDouble());
        }
        var id = first.GetProperty("id").GetInt32();
        await c.PutJsonAsync($"/api/oggetti/{tipo}/records/{id}", new { campi = new { nome = nome + "-A", budget = 24, note = "=2+2" }, version = first.GetProperty("version").GetInt32() });
        var storico = await c.GetJsonAsync($"/api/oggetti/{tipo}/records/{id}/storico?campo=custom.budget");
        Assert.Equal(2, storico.GetProperty("total").GetInt32());
        Assert.Equal("12", storico.GetProperty("rows")[0].GetProperty("valoreVecchio").GetString());
        Assert.Equal("24", storico.GetProperty("rows")[0].GetProperty("valoreNuovo").GetString());
        var wrong = await c.GetAsync($"/api/oggetti/{tipo + 900}/records/{id}/storico");
        Assert.Equal(HttpStatusCode.NotFound, wrong.StatusCode);
    }
}
