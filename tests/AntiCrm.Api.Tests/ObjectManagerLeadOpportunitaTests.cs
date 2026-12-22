using System.Net;

namespace AntiCrm.Api.Tests;

/// <summary>
/// Lead e Opportunità come oggetti custom di sistema: compaiono nell'Object Manager come custom, hanno i campi core,
/// accettano record, ma non si rinominano né si eliminano, né si eliminano i loro campi. I nomi sono riservati.
/// </summary>
public class ObjectManagerLeadOpportunitaTests(TestApp app) : ApiTest(app)
{
    [Fact]
    public async Task Elenco_ContieneLeadEOpportunitaComeCustom()
    {
        var admin = await App.ClientAsync();
        var oggetti = (await admin.GetJsonAsync("/api/admin/object-manager/oggetti")).EnumerateArray().ToList();
        foreach (var nome in new[] { "lead", "opportunita" })
        {
            var riga = oggetti.Single(o => o.GetProperty("name").GetString() == nome);
            Assert.Equal("custom", riga.GetProperty("tipo").GetString());
            Assert.True(riga.GetProperty("modificabile").GetBoolean());
        }
    }

    [Fact]
    public async Task Campi_CoreDelModello()
    {
        var admin = await App.ClientAsync();
        var campi = (await admin.GetJsonAsync("/api/admin/object-manager/oggetti/opportunita/campi")).EnumerateArray().ToList();
        foreach (var chiave in new[] { "name", "valore", "probabilita", "chiusuraPrevista", "note" })
            Assert.Contains(campi, c => c.GetProperty("name").GetString() == chiave);
        Assert.False(campi.Single(c => c.GetProperty("name").GetString() == "name").GetProperty("eliminabile").GetBoolean());
    }

    [Fact]
    public async Task NonSiRinominanoNeSiEliminano()
    {
        var admin = await App.ClientAsync();
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsync("/api/admin/object-manager/oggetti/lead", new { nome = "Contatto", plurale = "Contatti" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.DeleteAsync("/api/admin/object-manager/oggetti/lead?conferma=lead")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.DeleteAsync("/api/admin/object-manager/oggetti/opportunita/campi/valore?conferma=valore")).StatusCode);
    }

    [Fact]
    public async Task RecordSiCreanoNelNuovoOggetto()
    {
        var admin = await App.ClientAsync();
        var oggetto = (await admin.GetJsonAsync("/api/oggetti")).EnumerateArray().Single(o => o.GetProperty("name").GetString() == "opportunita");
        var id = oggetto.GetProperty("id").GetInt32();
        var r = await admin.PostJsonAsync($"/api/oggetti/{id}/records", new { campi = new { name = "Vendita test", valore = "1500", probabilita = "40" } });
        Assert.Equal("Vendita test", r.GetProperty("titolo").GetString());
    }

    [Fact]
    public async Task OggettoCustomNonPuoRiusarNomiDiSistema()
    {
        var admin = await App.ClientAsync();
        foreach (var nome in new[] { "lead", "opportunita" })
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync("/api/admin/oggetti", new { name = nome, nome = "X", plurale = "X", attivo = true })).StatusCode);
    }

    [Fact]
    public async Task CampiDeiFlussiBloccatiNellaStruttura_ContenutoModificabile()
    {
        var admin = await App.ClientAsync();
        var oggetto = (await admin.GetJsonAsync("/api/oggetti")).EnumerateArray().Single(o => o.GetProperty("name").GetString() == "opportunita");
        var id = oggetto.GetProperty("id").GetInt32();
        var campi = (await admin.GetJsonAsync("/api/admin/object-manager/oggetti/opportunita/campi")).EnumerateArray().ToList();
        Assert.All(campi.Where(c => c.GetProperty("name").GetString() is "valore" or "probabilita"),
            c => Assert.Equal("sistema", c.GetProperty("origine").GetString()));

        // Struttura: tipo e rimozione del campo valore non si cambiano.
        var defValore = (await admin.GetJsonAsync($"/api/admin/oggetti/{id}/campi")).EnumerateArray().Single(c => c.GetProperty("name").GetString() == "valore");
        var campoId = defValore.GetProperty("id").GetInt32();
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsync($"/api/admin/oggetti/{id}/campi/{campoId}", new
        {
            name = "valore", etichetta = "Valore", tipo = "Testo", opzioni = (string[]?)null, obbligatorio = false, ordine = 10,
            attivo = true, visibileInLista = true, unico = false, @default = (string?)null,
        })).StatusCode);

        // Contenuto: un record si aggiorna normalmente, anche sul campo di sistema.
        var creato = await admin.PostJsonAsync($"/api/oggetti/{id}/records", new { campi = new { name = "Vendita contenuto", valore = "100" } });
        var rid = creato.GetProperty("id").GetInt32();
        var versione = creato.GetProperty("version").GetInt32();
        var aggiornato = await admin.PutAsync($"/api/oggetti/{id}/records/{rid}", new { version = versione, campi = new { valore = "250" } });
        Assert.Equal(HttpStatusCode.OK, aggiornato.StatusCode);
    }

    [Fact]
    public async Task CampoAggiuntoDalCliente_SiPuoEliminare()
    {
        var admin = await App.ClientAsync();
        var codice = "lead_extra_" + Guid.NewGuid().ToString("N")[..6];
        var id = (await admin.PostJsonAsync("/api/admin/oggetti", new { name = codice, nome = "Extra", plurale = "Extra", attivo = true })).GetProperty("id").GetInt32();
        await admin.PostJsonAsync($"/api/admin/oggetti/{id}/campi", new
        {
            name = "nota_extra", etichetta = "Nota extra", tipo = "Testo", opzioni = (string[]?)null, obbligatorio = false, ordine = 10,
            attivo = true, visibileInLista = true, unico = false, @default = (string?)null,
        });
        var r = await admin.DeleteAsync($"/api/admin/object-manager/oggetti/{codice}/campi/nota_extra?conferma=nota_extra");
        Assert.Equal(HttpStatusCode.NoContent, r.StatusCode);
    }
}
