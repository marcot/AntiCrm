namespace AntiCrm.Api.Tests;

/// <summary>I record custom compaiono nella ricerca globale per titolo (issue oggetti-custom/06).</summary>
public class RicercaRecordTests(TestApp app) : ApiTest(app)
{
    [Fact]
    public async Task Ricerca_trova_record_per_titolo_ed_esclude_tipi_disattivati()
    {
        var c = await App.ClientAsync();
        var codice = $"r_{Guid.NewGuid():N}"[..20];
        var tipo = (await c.PostJsonAsync("/api/admin/oggetti", new { name = codice, nome = "Progetto", plurale = "Progetti", attivo = true })).GetProperty("id").GetInt32();
        await c.PostJsonAsync($"/api/oggetti/{tipo}/records", new { campi = new { nome = "Progetto Alfa" } });
        var r = await c.GetJsonAsync("/api/oggetti/ricerca?q=alfa");
        var riga = r.EnumerateArray().Single(x => x.GetProperty("tipo").GetInt32() == tipo);
        Assert.Equal("Progetto Alfa", riga.GetProperty("titolo").GetString());
        Assert.Equal(codice, riga.GetProperty("name").GetString());
        Assert.Equal("Progetti", riga.GetProperty("plurale").GetString());

        await c.PutJsonAsync($"/api/admin/oggetti/{tipo}", new { name = codice, nome = "Progetto", plurale = "Progetti", attivo = false });
        Assert.DoesNotContain((await c.GetJsonAsync("/api/oggetti/ricerca?q=alfa")).EnumerateArray(), x => x.GetProperty("tipo").GetInt32() == tipo);
    }
}
