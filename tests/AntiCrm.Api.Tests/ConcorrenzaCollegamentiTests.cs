using System.Net;

namespace AntiCrm.Api.Tests;

/// <summary>Due utenti che cambiano lo stesso collegamento N:1: il secondo riceve 409 (issue oggetti-custom/04).</summary>
public class ConcorrenzaCollegamentiTests(TestApp app) : ApiTest(app)
{
    [Fact]
    public async Task Collegamento_con_versione_vecchia_da_conflitto_e_la_scheda_resta_salvabile()
    {
        var c = await App.ClientAsync();
        var a1 = await c.CreaAziendaAsync($"Conc A {Guid.NewGuid():N}");
        var a2 = await c.CreaAziendaAsync($"Conc B {Guid.NewGuid():N}");
        var tipo = (await c.PostJsonAsync("/api/admin/oggetti", new { name = $"k_{Guid.NewGuid():N}"[..20], nome = "Offerta", plurale = "Offerte", attivo = true }))
            .GetProperty("id").GetInt32();
        var def = (await c.PostJsonAsync("/api/admin/relazioni", new
        {
            sorgenteTipo = "oggetto", sorgenteOggettoId = tipo, destinazioneTipo = "azienda", destinazioneOggettoId = (int?)null,
            name = "cliente", etichetta = "Cliente", etichettaInversa = "Offerte", obbligatoria = false, attiva = true,
        })).GetProperty("id").GetInt32();
        var rec = await c.PostJsonAsync($"/api/oggetti/{tipo}/records", new { campi = new { nome = "Offerta 1" } });
        var id = rec.GetProperty("id").GetInt32();
        var letta = rec.GetProperty("version").GetInt32();

        // Due schede aperte con la stessa versione: la prima vince, la seconda riceve 409.
        var primo = await c.PutJsonAsync($"/api/relazioni/{def}/record/{id}", new { destinazioneId = a1, version = letta });
        Assert.Equal(letta + 1, primo.GetProperty("version").GetInt32());
        var secondo = await c.PutAsync($"/api/relazioni/{def}/record/{id}", new { destinazioneId = a2, version = letta });
        Assert.Equal(HttpStatusCode.Conflict, secondo.StatusCode);
        var links = await c.GetJsonAsync($"/api/relazioni/oggetto/{id}/links");
        Assert.Equal(a1, links.EnumerateArray().Single(l => l.GetProperty("direzione").GetString() == "uscita").GetProperty("recordId").GetInt32());

        // Ricaricata la scheda, il salvataggio dei campi non va in conflitto con il collegamento appena fatto.
        var ricaricata = await c.GetJsonAsync($"/api/oggetti/{tipo}/records/{id}");
        Assert.Equal(letta + 1, ricaricata.GetProperty("version").GetInt32());
        await c.PutJsonAsync($"/api/oggetti/{tipo}/records/{id}", new { campi = new { nome = "Offerta 1 bis" }, version = letta + 1 });

        // Anche con sorgente Azienda.
        var commesse = (await c.PostJsonAsync("/api/admin/oggetti", new { name = $"m_{Guid.NewGuid():N}"[..20], nome = "Commessa", plurale = "Commesse", attivo = true }))
            .GetProperty("id").GetInt32();
        var defAz = (await c.PostJsonAsync("/api/admin/relazioni", new
        {
            sorgenteTipo = "azienda", sorgenteOggettoId = (int?)null, destinazioneTipo = "oggetto", destinazioneOggettoId = commesse,
            name = $"c_{Guid.NewGuid():N}"[..12], etichetta = "Commessa", etichettaInversa = "Aziende", obbligatoria = false, attiva = true,
        })).GetProperty("id").GetInt32();
        var commessa = (await c.PostJsonAsync($"/api/oggetti/{commesse}/records", new { campi = new { nome = "C1" } })).GetProperty("id").GetInt32();
        var vAz = (await c.GetJsonAsync($"/api/aziende/{a2}")).GetProperty("version").GetInt32();
        await ApiClient.Ok(await c.PutAsync($"/api/relazioni/{defAz}/record/{a2}", new { destinazioneId = commessa, version = vAz }));
        Assert.Equal(HttpStatusCode.Conflict, (await c.PutAsync($"/api/relazioni/{defAz}/record/{a2}", new { destinazioneId = (int?)null, version = vAz })).StatusCode);
    }
}
