using System.Net;
using System.Text.Json;

namespace AntiCrm.Api.Tests;

/// <summary>Prima di disattivare un campo usato si elencano formule, viste e report (issue oggetti-custom/01).</summary>
public class DipendenzeCampiTests(TestApp app) : ApiTest(app)
{
    private static async Task<List<string>> DipendenzeAsync(HttpResponseMessage r)
    {
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        var json = JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;
        return json.GetProperty("dipendenze").EnumerateArray().Select(x => x.GetString()!).ToList();
    }

    [Fact]
    public async Task Campo_custom_usato_da_formula_vista_e_report_chiede_conferma()
    {
        var c = await App.ClientAsync();
        var chiave = $"seg_{Guid.NewGuid():N}"[..12];
        var campo = new { entita = "Azienda", name = chiave, etichetta = "Segmento", tipo = "Testo", opzioni = (string[]?)null, ordine = 70, visibileInLista = false, attivo = true };
        var id = (await c.PostJsonAsync("/api/admin/campi-custom", campo)).GetProperty("id").GetInt32();
        await c.PostJsonAsync("/api/admin/campi-calcolati", new
        {
            entita = "Contatto", name = $"f_{chiave}", etichetta = "Segmento azienda", tipo = "Testo",
            espressione = $"UPPER([azienda.custom.{chiave}])", ordine = 10, visibileInLista = false, attivo = true,
        });
        await c.PostJsonAsync("/api/viste", new
        {
            entita = "Azienda", nome = "Per segmento", condivisa = false,
            definizione = new { columns = new[] { "ragioneSociale", $"custom.{chiave}" } },
        });
        await c.PostJsonAsync("/api/report", new
        {
            nome = "Segmenti", condiviso = false,
            definizione = new
            {
                radice = new { tipo = "azienda", oggettoId = (int?)null }, join = Array.Empty<object>(),
                colonne = new[] { new { istanza = "radice", campo = $"custom.{chiave}" } },
                filtri = Array.Empty<object>(), ordinamento = Array.Empty<object>(),
            },
        });

        var usi = await DipendenzeAsync(await c.PutAsync($"/api/admin/campi-custom/{id}", campo with { attivo = false }));
        Assert.Contains("Formula «Segmento azienda» (Contatto)", usi);
        Assert.Contains(usi, x => x.StartsWith("Vista «Per segmento»"));
        Assert.Contains("Report «Segmenti»", usi);

        // Con la conferma si disattiva; riattivarlo non chiede nulla.
        await ApiClient.Ok(await c.PutAsync($"/api/admin/campi-custom/{id}?conferma=true", campo with { attivo = false }));
        await ApiClient.Ok(await c.PutAsync($"/api/admin/campi-custom/{id}", campo));
    }

    [Fact]
    public async Task Relazione_usata_da_un_report_e_campo_libero_di_oggetto()
    {
        var c = await App.ClientAsync();
        var tipo = (await c.PostJsonAsync("/api/admin/oggetti", new { name = $"d_{Guid.NewGuid():N}"[..20], nome = "Ticket", plurale = "Ticket", attivo = true }))
            .GetProperty("id").GetInt32();
        var campo = new { name = "priorita", etichetta = "Priorità", tipo = "Testo", opzioni = (string[]?)null, obbligatorio = false, ordine = 20, attivo = true };
        var campoId = (await c.PostJsonAsync($"/api/admin/oggetti/{tipo}/campi", campo)).GetProperty("id").GetInt32();
        var rel = new
        {
            sorgenteTipo = "oggetto", sorgenteOggettoId = tipo, destinazioneTipo = "azienda", destinazioneOggettoId = (int?)null,
            name = "cliente", etichetta = "Cliente", etichettaInversa = "Ticket", obbligatoria = false, attiva = true,
        };
        var def = (await c.PostJsonAsync("/api/admin/relazioni", rel)).GetProperty("id").GetInt32();
        await c.PostJsonAsync("/api/report", new
        {
            nome = "Ticket per cliente", condiviso = false,
            definizione = new
            {
                radice = new { tipo = "oggetto", oggettoId = tipo },
                join = new[] { new { id = "cliente", da = "radice", relazioneId = (int?)def, core = (string?)null, inversa = false, opzionale = true } },
                colonne = new[] { new { istanza = "radice", campo = "titolo" }, new { istanza = "cliente", campo = "ragioneSociale" } },
                filtri = Array.Empty<object>(), ordinamento = Array.Empty<object>(),
            },
        });

        Assert.Equal(["Report «Ticket per cliente»"], await DipendenzeAsync(await c.PutAsync($"/api/admin/relazioni/{def}", rel with { attiva = false })));
        // Un campo che nessuno usa si disattiva subito; il campo titolo mai.
        await ApiClient.Ok(await c.PutAsync($"/api/admin/oggetti/{tipo}/campi/{campoId}", campo with { attivo = false }));
        var campi = await c.GetJsonAsync($"/api/admin/oggetti/{tipo}/campi");
        var nome = campi.EnumerateArray().Single(x => x.GetProperty("name").GetString() == "nome");
        var titolo = await c.PutAsync($"/api/admin/oggetti/{tipo}/campi/{nome.GetProperty("id").GetInt32()}", new
        {
            name = "nome", etichetta = "Nome", tipo = "Testo", opzioni = (string[]?)null, obbligatorio = true, ordine = 0, attivo = false,
        });
        Assert.Equal(HttpStatusCode.Conflict, titolo.StatusCode);
        Assert.Contains("di sistema", await titolo.Content.ReadAsStringAsync());
    }
}
