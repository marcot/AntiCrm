using System.Text.Json;
using AntiCrm.Api.Features.Entita;

namespace AntiCrm.Api.Tests;

/// <summary>
/// Categoria di ruolo generale (CEO, Vendite, IT…): derivata dal Ruolo testuale, in sola lettura, senza Storico.
/// È separata dai Ruoli cercati, che guidano «Trova referenti».
/// </summary>
public class CategorieRuoloTests(TestApp app) : ApiTest(app)
{
    [Theory]
    [InlineData("CEO & Founder", "CEO")]
    [InlineData("Amministratore delegato", "CEO")]
    [InlineData("Amministratore Unico", "CEO")]
    [InlineData("Presidente consiglio di amministrazione", "CEO")]
    [InlineData("C.E.O.", "CEO")]
    [InlineData("Chief Financial Officer", "CFO")]
    [InlineData("Direttore Commerciale", "CSO/CRO")]
    [InlineData("Sales Manager", "Vendite")]
    [InlineData("Vice President Sales", "Vendite")]
    [InlineData("Marketing Manager", "Marketing")]
    [InlineData("IT Manager", "IT")]
    [InlineData("Responsabile amministrativo", "Finance")]
    [InlineData("Project Manager", "Operations")]
    [InlineData("Business Analyst", "Consulenza e analisi")]
    [InlineData("Impiegata", "Impiegati e staff")]
    [InlineData("Director", "Altro")]
    [InlineData("Full Stack developer presso Modefinance", "IT")]
    public void Il_ruolo_ha_la_categoria_generale(string ruolo, string categoria) =>
        Assert.Equal(categoria, CategorieRuolo.Di(ruolo));

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    [InlineData(".")]
    [InlineData("Connections")]
    public void Ruolo_vuoto_o_rumore_non_ha_categoria(string? ruolo) => Assert.Null(CategorieRuolo.Di(ruolo));

    [Fact]
    public void L_elenco_ha_16_categorie_piu_altro()
    {
        Assert.Equal(17, CategorieRuolo.Nomi.Count);
        Assert.Equal("Altro", CategorieRuolo.Nomi[^1]);
        Assert.Equal(CategorieRuolo.Nomi.Count, CategorieRuolo.Nomi.Distinct().Count());
    }

    [Fact]
    public async Task Cambiare_il_ruolo_aggiorna_la_categoria_generale_senza_storico()
    {
        var c = await app.ClientAsync();
        var az = await c.CreaAziendaAsync($"Acme Categorie {Guid.NewGuid():N}", new());
        var id = await c.CreaContattoAsync(az, "Gino Verdi", new() { ["ruolo"] = "Sviluppatore" });
        var sintesi = (await c.GetJsonAsync($"/api/aziende/{az}")).GetProperty("contatti").EnumerateArray().Single();
        Assert.Equal("IT", sintesi.GetProperty("categoriaRuolo").GetString());

        var v = (await c.GetJsonAsync($"/api/contatti/{id}")).GetProperty("version").GetInt32();
        await c.PutJsonAsync($"/api/contatti/{id}", new { version = v, campi = new Dictionary<string, string?> { ["ruolo"] = "CEO & Founder" } });
        sintesi = (await c.GetJsonAsync($"/api/aziende/{az}")).GetProperty("contatti").EnumerateArray().Single();
        Assert.Equal("CEO", sintesi.GetProperty("categoriaRuolo").GetString());

        var storico = await c.GetJsonAsync($"/api/contatti/{id}/storico");
        Assert.DoesNotContain(storico.GetProperty("rows").EnumerateArray(), r => r.GetProperty("campo").GetString() is "CategoriaRuolo" or "RuoloCercato");
    }

    [Fact]
    public async Task La_categoria_di_ruolo_si_puo_mettere_nel_layout_e_la_scheda_ne_mostra_il_valore()
    {
        var c = await app.ClientAsync();
        var az = await c.CreaAziendaAsync($"Acme Layout {Guid.NewGuid():N}", new());
        var id = await c.CreaContattoAsync(az, "Lia Neri", new() { ["ruolo"] = "Head of Sales" });

        // Il campo è fra quelli che il layout può usare, come gli altri campi calcolati.
        await ApiClient.Ok(await c.PutAsync("/api/admin/object-manager/oggetti/contatto/layout", new
        {
            sezioni = new[] { new { id = "s1", titolo = "Ruolo", colonne = 1, campi = new[] { "categoriaRuolo" } } },
        }));
        var layout = await c.GetJsonAsync("/api/admin/object-manager/oggetti/contatto/layout");
        Assert.Contains("categoriaRuolo", layout.GetProperty("sezioni")[0].GetProperty("campi").EnumerateArray().Select(x => x.GetString()));

        // La scheda legge il valore come campo calcolato.
        var valori = await c.GetJsonAsync($"/api/contatti/{id}/campi-calcolati");
        var riga = valori.GetProperty("righe").EnumerateArray().Single(r => r.GetProperty("chiave").GetString() == "categoriaRuolo");
        Assert.Equal("CSO/CRO", riga.GetProperty("valore").GetString());
    }
}
