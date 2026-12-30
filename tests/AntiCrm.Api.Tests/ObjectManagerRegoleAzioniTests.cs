using System.Net;
using System.Text.Json;

namespace AntiCrm.Api.Tests;

/// <summary>Regole di validazione e azioni dalla scheda oggetto: anche sugli oggetti standard.</summary>
public class ObjectManagerRegoleAzioniTests(TestApp app) : ApiTest(app)
{
    private static async Task<int> OggettoAsync(ApiClient c)
    {
        var codice = "ra_" + Guid.NewGuid().ToString("N")[..10];
        await c.PostJsonAsync("/api/admin/oggetti", new { name = codice, nome = "Pratica", plurale = "Pratiche", attivo = true });
        var lista = await c.GetJsonAsync("/api/admin/oggetti");
        return lista.EnumerateArray().Single(x => x.GetProperty("name").GetString() == codice).GetProperty("id").GetInt32();
    }

    private static async Task<JsonElement> RegolaAsync(ApiClient c, string entita, int? oggettoId, string nome)
    {
        var r = await c.PostAsync("/api/admin/regole-validazione", new
        {
            entita, oggettoCustomId = oggettoId, nome, messaggio = "Non ammesso",
            espressione = (oggettoId is null ? (entita == "Azienda" ? "[ragioneSociale]" : "[nomeCompleto]") : "[name]") + " = \"vietato\"",
            posizioneMessaggio = "Pagina", campoMessaggio = (string?)null, ordine = 1, attiva = true,
        });
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        var lista = await c.GetJsonAsync("/api/admin/regole-validazione");
        return lista.EnumerateArray().Single(x => x.GetProperty("nome").GetString() == nome);
    }

    [Fact]
    public async Task RegolaSuContatto_SenzaOggetto_ComparNellElenco()
    {
        var c = await App.ClientAsync();
        var nome = "Regola contatto " + Guid.NewGuid().ToString("N")[..8];
        var regola = await RegolaAsync(c, "Contatto", null, nome);
        Assert.Equal("Contatto", regola.GetProperty("entita").GetString());
        Assert.Equal(JsonValueKind.Null, regola.GetProperty("oggettoCustomId").ValueKind);
    }

    [Fact]
    public async Task AzioneContattoAzienda_RiportaNomiLeggibili()
    {
        var c = await App.ClientAsync();
        var etichetta = "Azione contatto " + Guid.NewGuid().ToString("N")[..8];
        var r = await c.PostAsync("/api/admin/azioni", new
        {
            tipo = "CreateRecord", etichetta, sorgenteTipo = "contatto", sorgenteOggettoId = (int?)null,
            destinazioneTipo = "azienda", destinazioneOggettoId = (int?)null, ordine = 1, attiva = true,
            mappature = Array.Empty<object>(),
        });
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        var azione = (await c.GetJsonAsync("/api/admin/azioni")).EnumerateArray().Single(x => x.GetProperty("etichetta").GetString() == etichetta);
        Assert.Equal("Contatto", azione.GetProperty("sorgenteNome").GetString());
        Assert.Equal("Azienda", azione.GetProperty("destinazioneNome").GetString());
    }

    [Fact]
    public async Task ImpattoOggettoCustom_ContaRegolaEAzione()
    {
        var c = await App.ClientAsync();
        var id = await OggettoAsync(c);
        await RegolaAsync(c, "Azienda", id, "Regola oggetto " + Guid.NewGuid().ToString("N")[..8]);
        var etichetta = "Azione oggetto " + Guid.NewGuid().ToString("N")[..8];
        var r = await c.PostAsync("/api/admin/azioni", new
        {
            tipo = "CreateRecord", etichetta, sorgenteTipo = "oggetto", sorgenteOggettoId = (int?)id,
            destinazioneTipo = "contatto", destinazioneOggettoId = (int?)null, ordine = 1, attiva = true,
            mappature = Array.Empty<object>(),
        });
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());

        var codice = (await c.GetJsonAsync("/api/admin/oggetti")).EnumerateArray().Single(x => x.GetProperty("id").GetInt32() == id).GetProperty("name").GetString()!;
        var impatto = await c.GetJsonAsync($"/api/admin/object-manager/oggetti/{codice}/impatto");
        Assert.Equal(1, impatto.GetProperty("regole").GetInt32());
        Assert.Equal(1, impatto.GetProperty("azioni").GetInt32());
    }

    [Fact]
    public async Task EliminaOggettoCustom_CancellaLeDipendenzeMaNonLeRegoleStandard()
    {
        var c = await App.ClientAsync();
        var id = await OggettoAsync(c);
        var nomeOggetto = "Regola oggetto " + Guid.NewGuid().ToString("N")[..8];
        await RegolaAsync(c, "Azienda", id, nomeOggetto);
        var nomeStandard = "Regola contatto " + Guid.NewGuid().ToString("N")[..8];
        await RegolaAsync(c, "Contatto", null, nomeStandard);
        var codice = (await c.GetJsonAsync("/api/admin/oggetti")).EnumerateArray().Single(x => x.GetProperty("id").GetInt32() == id).GetProperty("name").GetString()!;

        var r = await c.Http.DeleteAsync($"/api/admin/object-manager/oggetti/{codice}?conferma={codice}");
        Assert.Equal(HttpStatusCode.NoContent, r.StatusCode);

        var regole = await c.GetJsonAsync("/api/admin/regole-validazione");
        Assert.DoesNotContain(regole.EnumerateArray(), x => x.GetProperty("nome").GetString() == nomeOggetto);
        Assert.Contains(regole.EnumerateArray(), x => x.GetProperty("nome").GetString() == nomeStandard);
    }
}
