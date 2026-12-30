using Xunit;

namespace AntiCrm.Api.Tests;

public class FormuleOggettiTests(TestApp app) : ApiTest(app)
{
    [Fact]
    public async Task Formula_di_un_oggetto_custom_usa_stesso_linguaggio_e_appare_nel_catalogo()
    {
        var c = await App.ClientAsync();
        var o = await c.PostJsonAsync("/api/admin/oggetti", new { name = "pratica", nome = "Pratica", plurale = "Pratiche", attivo = true });
        var id = o.GetProperty("id").GetInt32();
        await c.PostJsonAsync($"/api/admin/oggetti/{id}/campi", new
        {
            name = "budget", etichetta = "Budget", tipo = "Numero", opzioni = (string[]?)null, obbligatorio = false, ordine = 10, attivo = true,
        });
        var record = await c.PostJsonAsync($"/api/oggetti/{id}/records", new { campi = new { nome = "Prova", budget = 100 } });
        await c.PostJsonAsync("/api/admin/campi-calcolati", new
        {
            entita = "Azienda", oggettoCustomId = id, name = "doppio", etichetta = "Doppio budget", tipo = "Numero",
            espressione = "[custom.budget] * 2", ordine = 10, visibileInLista = true, attivo = true,
        });
        var result = await c.PostJsonAsync($"/api/oggetti/{id}/query", new { columns = new[] { "custom.doppio" } });
        Assert.Equal(200, result.GetProperty("rows")[0].GetProperty("custom.doppio").GetInt32());
        var detail = await c.GetJsonAsync($"/api/oggetti/{id}/records/{record.GetProperty("id").GetInt32()}/campi-calcolati");
        Assert.Equal(200, detail.GetProperty("righe")[0].GetProperty("valore").GetInt32());
    }

    [Fact]
    public async Task Formula_custom_puo_leggere_un_campo_del_record_collegato_N_a_1()
    {
        var c = await App.ClientAsync();
        var azienda = await c.PostJsonAsync("/api/aziende", new { campi = new { ragioneSociale = "Alfa", fatturato = "120" } });
        var aziendaId = azienda.GetProperty("id").GetInt32();
        var o = await c.PostJsonAsync("/api/admin/oggetti", new { name = "progetto", nome = "Progetto", plurale = "Progetti", attivo = true });
        var id = o.GetProperty("id").GetInt32();
        var d = await c.PostJsonAsync("/api/admin/relazioni", new
        {
            sorgenteTipo = "oggetto", sorgenteOggettoId = id, destinazioneTipo = "azienda", destinazioneOggettoId = (int?)null,
            name = "azienda", etichetta = "Azienda", etichettaInversa = "Progetti", obbligatoria = true, attiva = true,
        });
        var defId = d.GetProperty("id").GetInt32();
        await c.PostJsonAsync($"/api/oggetti/{id}/records", new { campi = new { nome = "P" }, relazioni = new Dictionary<int, int?> { [defId] = aziendaId } });
        await c.PostJsonAsync("/api/admin/campi-calcolati", new
        {
            entita = "Azienda", oggettoCustomId = id, name = "meta", etichetta = "Metà fatturato", tipo = "Numero",
            espressione = "[azienda.fatturato] / 2", ordine = 10, visibileInLista = true, attivo = true,
        });
        var result = await c.PostJsonAsync($"/api/oggetti/{id}/query", new { columns = new[] { "custom.meta" } });
        Assert.Equal(60, result.GetProperty("rows")[0].GetProperty("custom.meta").GetInt32());
    }
}
