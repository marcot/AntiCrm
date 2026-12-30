using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AntiCrm.Api.Domain;

namespace AntiCrm.Api.Tests;

public class ValidazioneAzioniTests(TestApp app) : ApiTest(app)
{
    [Fact]
    public async Task Default_core_e_regola_bloccano_la_creazione_con_errore_di_campo()
    {
        var c = await app.ClientAsync();
        await c.PutJsonAsync("/api/admin/default-campi/Azienda/qualifica", new { valore = "Da valutare" });
        var nome = $"Blocca {Guid.NewGuid():N}";
        await c.PostJsonAsync("/api/admin/regole-validazione", new
        {
            entita = "Azienda", oggettoCustomId = (int?)null, nome = "Nome vietato", messaggio = "Nome non ammesso",
            espressione = $"[ragioneSociale] = \"{nome}\"", posizioneMessaggio = "Campo", campoMessaggio = "ragioneSociale", ordine = 1, attiva = true,
        });
        await c.PostJsonAsync("/api/admin/regole-validazione", new
        {
            entita = "Azienda", oggettoCustomId = (int?)null, nome = "Provincia opzionale", messaggio = "Provincia non ammessa",
            espressione = "[provincia] = \"Mai\"", posizioneMessaggio = "Pagina", campoMessaggio = (string?)null, ordine = 2, attiva = true,
        });
        var response = await c.PostAsync("/api/aziende", new { campi = new { ragioneSociale = nome } });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestApp.Json);
        Assert.Contains("ragioneSociale", body.GetProperty("errors").EnumerateObject().Select(x => x.Name));
        var created = await c.PostJsonAsync("/api/aziende", new { campi = new { ragioneSociale = $"Ok {Guid.NewGuid():N}" } });
        Assert.Equal("Da valutare", created.GetProperty("campi").GetProperty("qualifica").GetString());
    }

    [Fact]
    public async Task Default_e_regola_funzionano_anche_su_un_oggetto_custom_con_Name_di_sistema()
    {
        var c = await app.ClientAsync();
        var oggetto = await c.PostJsonAsync("/api/admin/oggetti", new { name = $"ordine_{Guid.NewGuid():N}", nome = "Ordine", plurale = "Ordini", attivo = true });
        var tipo = oggetto.GetProperty("id").GetInt32();
        await c.PostJsonAsync($"/api/admin/oggetti/{tipo}/campi", new
        {
            name = "stato", etichetta = "Stato", tipo = "Lista", opzioni = new[] { "Nuovo", "Chiuso" }, obbligatorio = false,
            ordine = 10, attivo = true, @default = "Nuovo",
        });
        await c.PostJsonAsync("/api/admin/regole-validazione", new
        {
            entita = "Azienda", oggettoCustomId = tipo, nome = "Stato chiuso", messaggio = "L'ordine è chiuso",
            espressione = "[custom.stato] = \"Chiuso\"", posizioneMessaggio = "Campo", campoMessaggio = "custom.stato", ordine = 1, attiva = true,
        });
        var created = await c.PostJsonAsync($"/api/oggetti/{tipo}/records", new { campi = new { name = "Ordine A" } });
        Assert.Equal("Nuovo", created.GetProperty("campi").GetProperty("stato").GetString());
        var blocked = await c.PutAsync($"/api/oggetti/{tipo}/records/{created.GetProperty("id").GetInt32()}", new
        {
            campi = new { name = "Ordine A", stato = "Chiuso" }, version = created.GetProperty("version").GetInt32(),
        });
        Assert.Equal(HttpStatusCode.BadRequest, blocked.StatusCode);
        var blockedBody = await blocked.Content.ReadFromJsonAsync<JsonElement>(TestApp.Json);
        Assert.Contains("custom.stato", blockedBody.GetProperty("errors").EnumerateObject().Select(x => x.Name));
        var fields = await c.GetJsonAsync($"/api/admin/oggetti/{tipo}/campi");
        Assert.Contains(fields.EnumerateArray(), x => x.GetProperty("name").GetString() == "name" && x.GetProperty("sistema").GetBoolean());
    }

    [Fact]
    public async Task Action_create_record_precompila_il_contatto_e_scrive_lorigine_nello_storico()
    {
        var c = await app.ClientAsync();
        var company = await c.CreaAziendaAsync($"Action {Guid.NewGuid():N}");
        var action = await c.PostJsonAsync("/api/admin/azioni", new
        {
            tipo = "CreateRecord", etichetta = "Crea contatto", sorgenteTipo = "azienda", sorgenteOggettoId = (int?)null,
            destinazioneTipo = "contatto", destinazioneOggettoId = (int?)null, ordine = 1, attiva = true,
            mappature = new[] { new { sorgente = "ragioneSociale", destinazione = "nomeCompleto" } },
        });
        var actionId = action.GetProperty("id").GetInt32();
        var prepared = await c.PostJsonAsync($"/api/azioni/{actionId}/prepara/{company}", new { });
        Assert.Equal(company, prepared.GetProperty("aziendaId").GetInt32());
        Assert.Equal($"Action", prepared.GetProperty("campi").GetProperty("nomeCompleto").GetString()!.Split(' ')[0]);
        var contact = await c.PostJsonAsync("/api/contatti", new
        {
            aziendaId = company, campi = new { nomeCompleto = prepared.GetProperty("campi").GetProperty("nomeCompleto").GetString() },
            azioneContesto = prepared.GetProperty("contesto").GetString(),
        });
        var id = contact.GetProperty("id").GetInt32();
        Assert.Contains(app.WithDb(db => db.Storico.Where(x => x.Entita == nameof(Contatto) && x.EntitaId == id).ToList()), x => x.Origine == Origine.Azione && x.OrigineId == actionId);
    }
}
