using System.Net;
using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Tests;

/// <summary>Object Manager, fase 4: impatto e eliminazione di oggetti e campi custom con dati.</summary>
public class ObjectManagerEliminazioneTests(TestApp app) : ApiTest(app)
{
    /// <summary>Oggetto con un campo «nota» e un record che la valorizza.</summary>
    private static async Task<(string Codice, int Id)> OggettoConRecordAsync(ApiClient c)
    {
        var codice = "el_" + Guid.NewGuid().ToString("N")[..10];
        var o = await c.PostJsonAsync("/api/admin/oggetti", new { name = codice, nome = "Pratica", plurale = "Pratiche", attivo = true });
        var id = o.GetProperty("id").GetInt32();
        await c.PostJsonAsync($"/api/admin/oggetti/{id}/campi", new
        {
            name = "nota", etichetta = "Nota", tipo = "Testo", opzioni = (string[]?)null, obbligatorio = false, ordine = 10,
            attivo = true, visibileInLista = true, unico = false, @default = (string?)null,
        });
        await c.PostJsonAsync($"/api/oggetti/{id}/records", new { campi = new { nome = "Alfa", nota = "importante" } });
        return (codice, id);
    }

    private static JsonElement Trova(JsonElement lista, string name) =>
        lista.EnumerateArray().Single(x => x.GetProperty("name").GetString() == name);

    [Fact]
    public async Task Impatto_Oggetto_ContaRecordECampi()
    {
        var c = await App.ClientAsync();
        var (codice, _) = await OggettoConRecordAsync(c);
        var impatto = await c.GetJsonAsync($"/api/admin/object-manager/oggetti/{codice}/impatto");
        Assert.Equal(1, impatto.GetProperty("record").GetInt32());
        Assert.Equal(2, impatto.GetProperty("campi").GetInt32()); // name di sistema + nota
    }

    [Fact]
    public async Task EliminaOggetto_SenzaConfermaOConConfermaSbagliata_RifiutaESiMantiene()
    {
        var c = await App.ClientAsync();
        var (codice, _) = await OggettoConRecordAsync(c);
        var senza = await c.Http.DeleteAsync($"/api/admin/object-manager/oggetti/{codice}");
        Assert.Equal(HttpStatusCode.BadRequest, senza.StatusCode);
        var sbagliata = await c.Http.DeleteAsync($"/api/admin/object-manager/oggetti/{codice}?conferma=altro");
        Assert.Equal(HttpStatusCode.BadRequest, sbagliata.StatusCode);
        var lista = await c.GetJsonAsync("/api/admin/object-manager/oggetti");
        Assert.Equal(codice, Trova(lista, codice).GetProperty("name").GetString());
    }

    [Fact]
    public async Task EliminaOggetto_ConConfermaCancellaOggettoECampiERecord()
    {
        var c = await App.ClientAsync();
        var (codice, id) = await OggettoConRecordAsync(c);
        var r = await c.Http.DeleteAsync($"/api/admin/object-manager/oggetti/{codice}?conferma={codice}");
        Assert.Equal(HttpStatusCode.NoContent, r.StatusCode);
        var lista = await c.GetJsonAsync("/api/admin/object-manager/oggetti");
        Assert.DoesNotContain(lista.EnumerateArray(), x => x.GetProperty("name").GetString() == codice);
        // Il cestino conserva i record: si ripristinano insieme all'oggetto.
        var record = App.WithDb(db => db.RecordOggetto.IgnoreQueryFilters().Count(x => x.OggettoCustomId == id));
        Assert.Equal(1, record);
    }

    [Fact]
    public async Task EliminaCampo_ConConfermaTogliEValoriDaiRecord()
    {
        var c = await App.ClientAsync();
        var (codice, id) = await OggettoConRecordAsync(c);
        var impatto = await c.GetJsonAsync($"/api/admin/object-manager/oggetti/{codice}/campi/nota/impatto");
        Assert.Equal(1, impatto.GetProperty("valori").GetInt32());

        var r = await c.Http.DeleteAsync($"/api/admin/object-manager/oggetti/{codice}/campi/nota?conferma=nota");
        Assert.Equal(HttpStatusCode.NoContent, r.StatusCode);
        var campi = await c.GetJsonAsync($"/api/admin/object-manager/oggetti/{codice}/campi");
        Assert.DoesNotContain(campi.EnumerateArray(), x => x.GetProperty("name").GetString() == "nota");
        // Il valore esce dal record ed è conservato nel cestino: torna sul record se il campo viene ripristinato.
        var json = App.WithDb(db => db.RecordOggetto.Where(x => x.OggettoCustomId == id).Select(x => x.CustomFields).First());
        Assert.DoesNotContain("\"nota\"", json);
    }

    [Fact]
    public async Task EliminaCampo_DiSistemaORStandard_RifiutaTutti()
    {
        var c = await App.ClientAsync();
        var (codice, _) = await OggettoConRecordAsync(c);
        var sistema = await c.Http.DeleteAsync($"/api/admin/object-manager/oggetti/{codice}/campi/name?conferma=name");
        Assert.Equal(HttpStatusCode.Conflict, sistema.StatusCode);
        var standard = await c.Http.DeleteAsync("/api/admin/object-manager/oggetti/azienda?conferma=azienda");
        Assert.Equal(HttpStatusCode.BadRequest, standard.StatusCode);
        var protetto = await c.Http.DeleteAsync("/api/admin/object-manager/oggetti/azienda/campi/stato_verifica_sito?conferma=stato_verifica_sito");
        Assert.Equal(HttpStatusCode.Conflict, protetto.StatusCode);
    }

    [Fact]
    public async Task EliminaCampoCustomDiAzienda_TogliValoreEDefinizione()
    {
        var c = await App.ClientAsync();
        var nome = "tmp_" + Guid.NewGuid().ToString("N")[..8];
        var r = await c.PostAsync("/api/admin/campi-custom", new
        {
            entita = "Azienda", name = nome, etichetta = "Temporaneo", tipo = "Testo", opzioni = (string[]?)null,
            ordine = 0, visibileInLista = false, attivo = true, @default = (string?)null,
        });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var eliminato = await c.Http.DeleteAsync($"/api/admin/object-manager/oggetti/azienda/campi/{nome}?conferma={nome}");
        Assert.Equal(HttpStatusCode.NoContent, eliminato.StatusCode);
        var campi = await c.GetJsonAsync("/api/admin/object-manager/oggetti/azienda/campi");
        Assert.DoesNotContain(campi.EnumerateArray(), x => x.GetProperty("name").GetString() == nome);
    }

    [Fact]
    public async Task EliminaOggetto_UsatoDaDashboard_BloccatoEElencato()
    {
        var c = await App.ClientAsync();
        var (codice, id) = await OggettoConRecordAsync(c);
        var dash = await c.PostAsync("/api/dashboard", new
        {
            nome = "Pratiche in corso", condivisa = false,
            definizione = new { righe = new[] { new[] { new { entita = "Oggetto", oggettoId = id, viz = "griglia", titolo = "Pratiche", misure = new[] { new { funzione = "Count" } } } } } },
        });
        Assert.True(dash.IsSuccessStatusCode, await dash.Content.ReadAsStringAsync());

        var impatto = await c.GetJsonAsync($"/api/admin/object-manager/oggetti/{codice}/impatto");
        Assert.Contains(impatto.GetProperty("dashboard").EnumerateArray(), x => x.GetString() == "Pratiche in corso");

        var r = await c.Http.DeleteAsync($"/api/admin/object-manager/oggetti/{codice}?conferma={codice}");
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        var corpo = JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;
        Assert.Contains(corpo.GetProperty("dashboard").EnumerateArray(), x => x.GetString() == "Pratiche in corso");
        // L'oggetto resta: nessuna cancellazione parziale.
        var lista = await c.GetJsonAsync("/api/admin/object-manager/oggetti");
        Assert.Equal(codice, Trova(lista, codice).GetProperty("name").GetString());
    }

    [Fact]
    public async Task EliminaOggetto_UsatoDaReport_BloccatoEElencato()
    {
        var c = await App.ClientAsync();
        var (codice, id) = await OggettoConRecordAsync(c);
        var rep = await c.PostAsync("/api/report", new
        {
            nome = "Elenco pratiche", condiviso = false,
            definizione = new { radice = new { tipo = "oggetto", oggettoId = id }, colonne = new[] { new { istanza = "radice", campo = "name", etichetta = "Nome", tipo = "Testo" } } },
        });
        Assert.True(rep.IsSuccessStatusCode, await rep.Content.ReadAsStringAsync());

        var r = await c.Http.DeleteAsync($"/api/admin/object-manager/oggetti/{codice}?conferma={codice}");
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        var corpo = JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;
        Assert.Contains(corpo.GetProperty("report").EnumerateArray(), x => x.GetString() == "Elenco pratiche");
    }
}
