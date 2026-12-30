using System.Net;
using System.Text.Json;

namespace AntiCrm.Api.Tests;

/// <summary>Uso dei campi: formule, viste, report, dashboard, regole e azioni in un'unica lista.</summary>
public class ObjectManagerUsoTests(TestApp app) : ApiTest(app)
{
    private static async Task<(string Codice, int Id)> OggettoConCampoAsync(ApiClient c)
    {
        var codice = "uso_" + Guid.NewGuid().ToString("N")[..10];
        await c.PostJsonAsync("/api/admin/oggetti", new { name = codice, nome = "Pratica", plurale = "Pratiche", attivo = true });
        var id = (await c.GetJsonAsync("/api/admin/oggetti")).EnumerateArray().Single(x => x.GetProperty("name").GetString() == codice).GetProperty("id").GetInt32();
        await c.PostJsonAsync($"/api/admin/oggetti/{id}/campi", new
        {
            name = "nota", etichetta = "Nota", tipo = "Testo", opzioni = (string[]?)null, obbligatorio = false, ordine = 10,
            attivo = true, visibileInLista = true, unico = false, @default = (string?)null,
        });
        return (codice, id);
    }

    private static IEnumerable<string> Tipi(JsonElement risposta) =>
        risposta.GetProperty("usi").EnumerateArray().Select(x => x.GetProperty("tipo").GetString()!);

    [Fact]
    public async Task CampoOggetto_UsatoDaRegolaAzioneEDashboard_CompareInOgniTipo()
    {
        var c = await App.ClientAsync();
        var (codice, id) = await OggettoConCampoAsync(c);

        var regola = await c.PostAsync("/api/admin/regole-validazione", new
        {
            entita = "Azienda", oggettoCustomId = (int?)id, nome = "Nota vietata " + codice, messaggio = "Non ammesso",
            espressione = "[custom.nota] = \"vietato\"", posizioneMessaggio = "Pagina", campoMessaggio = (string?)null, ordine = 1, attiva = true,
        });
        Assert.True(regola.IsSuccessStatusCode, await regola.Content.ReadAsStringAsync());

        var azione = await c.PostAsync("/api/admin/azioni", new
        {
            tipo = "CreateRecord", etichetta = "Nota su contatto " + codice, sorgenteTipo = "oggetto", sorgenteOggettoId = (int?)id,
            destinazioneTipo = "contatto", destinazioneOggettoId = (int?)null, ordine = 1, attiva = true,
            mappature = new[] { new { sorgente = "custom.nota", destinazione = "nomeCompleto" } },
        });
        Assert.True(azione.IsSuccessStatusCode, await azione.Content.ReadAsStringAsync());

        var dashboard = await c.PostAsync("/api/dashboard", new
        {
            nome = "Note " + codice, condivisa = false,
            definizione = new { righe = new[] { new[] { new { entita = "Oggetto", oggettoId = id, viz = "griglia", titolo = "Note", dimensioni = new[] { "custom.nota" }, misure = new[] { new { funzione = "Count" } } } } } },
        });
        Assert.True(dashboard.IsSuccessStatusCode, await dashboard.Content.ReadAsStringAsync());

        var uso = await c.GetJsonAsync($"/api/admin/object-manager/oggetti/{codice}/campi/nota/uso");
        var tipi = Tipi(uso).ToList();
        Assert.Contains("Regola", tipi);
        Assert.Contains("Azione", tipi);
        Assert.Contains("Dashboard", tipi);
    }

    [Fact]
    public async Task CampoStandard_UsatoDaRegola_ComparaComeRegola()
    {
        var c = await App.ClientAsync();
        var nome = "Ragione vietata " + Guid.NewGuid().ToString("N")[..8];
        var r = await c.PostAsync("/api/admin/regole-validazione", new
        {
            entita = "Azienda", oggettoCustomId = (int?)null, nome, messaggio = "Non ammesso",
            espressione = "[ragioneSociale] = \"vietato\"", posizioneMessaggio = "Pagina", campoMessaggio = (string?)null, ordine = 1, attiva = true,
        });
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());

        var uso = await c.GetJsonAsync("/api/admin/object-manager/oggetti/azienda/campi/ragioneSociale/uso");
        Assert.Contains(uso.GetProperty("usi").EnumerateArray(), x => x.GetProperty("nome").GetString() == nome && x.GetProperty("tipo").GetString() == "Regola");
    }

    [Fact]
    public async Task Uso_CampoSenzaUtilizzi_RispondeListaVuota()
    {
        var c = await App.ClientAsync();
        var (codice, _) = await OggettoConCampoAsync(c);
        var uso = await c.GetJsonAsync($"/api/admin/object-manager/oggetti/{codice}/campi/nota/uso");
        Assert.Empty(Tipi(uso));
    }

    [Fact]
    public async Task Uso_OggettoSconosciuto_RispondeNotFound()
    {
        var c = await App.ClientAsync();
        var r = await c.Http.GetAsync("/api/admin/object-manager/oggetti/non_esiste/campi/x/uso");
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }
}
