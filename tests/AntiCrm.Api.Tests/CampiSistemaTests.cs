using System.Net;
using System.Text.Json;

namespace AntiCrm.Api.Tests;

/// <summary>I campi custom usati dagli arricchimenti sono di sistema: non si modificano né si eliminano.</summary>
public class CampiSistemaTests(TestApp app) : ApiTest(app)
{
    private const string Chiave = "stato_verifica_sito";

    private static JsonElement Trova(JsonElement lista, string name) =>
        lista.EnumerateArray().Single(x => x.GetProperty("name").GetString() == name);

    [Fact]
    public async Task CampoDiSistema_SegnatoComeProtettoNelCatalogoCampiCustom()
    {
        var c = await App.ClientAsync();
        var campi = await c.GetJsonAsync("/api/campi-custom");
        Assert.True(Trova(campi, Chiave).GetProperty("protetto").GetBoolean());
    }

    [Fact]
    public async Task CampoDiSistema_CambioTipoBloccato()
    {
        var c = await App.ClientAsync();
        var campo = Trova(await c.GetJsonAsync("/api/campi-custom"), Chiave);
        var r = await c.PutAsync($"/api/admin/campi-custom/{campo.GetProperty("id").GetInt32()}", new
        {
            etichetta = campo.GetProperty("etichetta").GetString(), tipo = "Numero", opzioni = (string[]?)null, @default = (string?)null,
            ordine = 0, visibileInLista = false, attivo = true,
        });
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }

    [Fact]
    public async Task CampoDiSistema_EtichettaSiCambia()
    {
        var c = await App.ClientAsync();
        var campo = Trova(await c.GetJsonAsync("/api/campi-custom"), Chiave);
        var r = await c.PutAsync($"/api/admin/campi-custom/{campo.GetProperty("id").GetInt32()}", new
        {
            etichetta = "Stato del sito", tipo = "Testo", opzioni = (string[]?)null, @default = (string?)null,
            ordine = 0, visibileInLista = false, attivo = true,
        });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var letto = Trova(await c.GetJsonAsync("/api/campi-custom"), Chiave);
        Assert.Equal("Stato del sito", letto.GetProperty("etichetta").GetString());
        Assert.True(letto.GetProperty("protetto").GetBoolean());
    }

    [Fact]
    public async Task CampoDiSistema_NonSiElimina()
    {
        var c = await App.ClientAsync();
        var campo = Trova(await c.GetJsonAsync("/api/campi-custom"), Chiave);
        var r = await c.Http.DeleteAsync($"/api/admin/campi-custom/{campo.GetProperty("id").GetInt32()}");
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }

    [Fact]
    public async Task ObjectManager_MostraCampoDiSistemaConTipoBloccato()
    {
        var c = await App.ClientAsync();
        var campi = await c.GetJsonAsync("/api/admin/object-manager/oggetti/azienda/campi");
        var campo = Trova(campi, Chiave);
        Assert.Equal("sistema", campo.GetProperty("origine").GetString());
        Assert.True(campo.GetProperty("protettoDalCodice").GetBoolean());
        Assert.False(campo.GetProperty("eliminabile").GetBoolean());
        Assert.True(campo.GetProperty("modificabile").GetProperty("etichetta").GetBoolean());
        Assert.False(campo.GetProperty("modificabile").GetProperty("tipo").GetBoolean());
    }
}
