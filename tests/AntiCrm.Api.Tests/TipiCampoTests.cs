using System.Net;
using System.Text;
using System.Text.Json;
using AntiCrm.Api.Domain;

namespace AntiCrm.Api.Tests;

/// <summary>Tipi Data, Booleano ed Email per i campi memorizzati: custom di Aziende e campi degli oggetti custom.</summary>
public class TipiCampoTests(TestApp app) : ApiTest(app)
{
    private static JsonElement V(string json) => JsonDocument.Parse(json).RootElement;

    private static async Task CampoCustomAsync(ApiClient c, string chiave, string tipo) =>
        await c.PostJsonAsync("/api/admin/campi-custom", new
        {
            entita = "Azienda", name = chiave, etichetta = chiave, tipo, opzioni = (string[]?)null, ordine = 50, visibileInLista = false, attivo = true,
        });

    [Fact]
    public void Nuovi_valori_hanno_una_rappresentazione_canonica()
    {
        Assert.Equal("2026-12-31T14:30:00.0000000+00:00", ValoriCampo.DataOra("2026-12-31T14:30:00+00:00"));
        Assert.Equal("14:30:00", ValoriCampo.Ora("14:30"));
        Assert.Equal("[\"A\",\"B\"]", ValoriCampo.ListaMultipla("a;B", ["A", "B"]));
        Assert.Equal("1234.5", ValoriCampo.Default(TipoCampo.Valuta, "1.234,5"));
        Assert.Equal("10", ValoriCampo.Default(TipoCampo.Percentuale, "10"));
        Assert.Equal("{\"latitude\":45.4642,\"longitude\":9.19}", ValoriCampo.Geolocalizzazione("45.4642,9.19"));
        Assert.Null(ValoriCampo.ListaMultipla("a;C", ["A", "B"]));
    }

    [Fact]
    public async Task Campi_custom_di_Azienda_normalizzano_validano_e_si_filtrano()
    {
        var c = await App.ClientAsync();
        await CampoCustomAsync(c, "scadenza", "Data");
        await CampoCustomAsync(c, "cliente_attivo", "Booleano");
        await CampoCustomAsync(c, "pec", "Email");
        var nome = $"Tipi {Guid.NewGuid():N}";
        await c.CreaAziendaAsync(nome, new()
        {
            ["custom.scadenza"] = "31/12/2026", ["custom.cliente_attivo"] = "Sì", ["custom.pec"] = " Ufficio@PEC.Example.IT ",
        });
        await c.CreaAziendaAsync(nome + " bis", new() { ["custom.scadenza"] = "2026-01-15", ["custom.cliente_attivo"] = "no" });

        var r = await c.PostJsonAsync("/api/aziende/query", new
        {
            q = nome, columns = new[] { "ragioneSociale", "custom.scadenza", "custom.cliente_attivo", "custom.pec" },
            sort = new[] { new { field = "custom.scadenza", desc = false } },
        });
        var rows = r.GetProperty("rows").EnumerateArray().ToList();
        Assert.Equal(2, rows.Count);
        Assert.Equal("2026-01-15", rows[0].GetProperty("custom.scadenza").GetString());
        Assert.Equal("2026-12-31", rows[1].GetProperty("custom.scadenza").GetString());
        Assert.True(rows[1].GetProperty("custom.cliente_attivo").GetBoolean());
        Assert.Equal("ufficio@pec.example.it", rows[1].GetProperty("custom.pec").GetString());

        async Task<long> Conta(string field, string op, string valore) =>
            (await c.PostJsonAsync("/api/aziende/query", new { q = nome, filters = new[] { new { field, op, value = V(valore) } } }))
                .GetProperty("total").GetInt64();
        Assert.Equal(1, await Conta("custom.scadenza", "gte", "\"2026-06-01\""));
        Assert.Equal(1, await Conta("custom.cliente_attivo", "eq", "true"));
        Assert.Equal(1, await Conta("custom.cliente_attivo", "eq", "false"));

        // Valori non validi: errore sul campo, nessun salvataggio.
        var errato = await c.PostAsync("/api/aziende", new
        {
            campi = new Dictionary<string, string?>
            {
                ["ragioneSociale"] = nome + " errata", ["custom.scadenza"] = "domani", ["custom.cliente_attivo"] = "forse", ["custom.pec"] = "non-una-email",
            },
        });
        Assert.Equal(HttpStatusCode.BadRequest, errato.StatusCode);
        var errori = JsonDocument.Parse(await errato.Content.ReadAsStringAsync()).RootElement.GetProperty("errors");
        Assert.Contains("data non valida", errori.GetProperty("custom.scadenza")[0].GetString());
        Assert.Contains("Sì o No", errori.GetProperty("custom.cliente_attivo")[0].GetString());
        Assert.Contains("email non valida", errori.GetProperty("custom.pec")[0].GetString());
    }

    [Fact]
    public async Task Import_converte_date_di_Excel_e_Si_No()
    {
        var c = await App.ClientAsync();
        await CampoCustomAsync(c, "rinnovo", "Data");
        await CampoCustomAsync(c, "in_gara", "Booleano");
        var csv = "Partita IVA;Ragione sociale;Rinnovo;In gara\n04111111111;Import Tipi Uno;05/03/2026;Sì\n04222222222;Import Tipi Due;2026-04-01 00:00:00;NO\n";
        var up = await ImportTests.UploadAsync(c, Encoding.UTF8.GetBytes(csv), "tipi.csv");
        var mapping = new[]
        {
            new { colonna = 0, target = "azienda.partitaIva" }, new { colonna = 1, target = "azienda.ragioneSociale" },
            new { colonna = 2, target = "azienda.custom.rinnovo" }, new { colonna = 3, target = "azienda.custom.in_gara" },
        };
        var lotto = await ImportTests.AnalizzaEApplicaAsync(c, new
        {
            fileId = up.GetProperty("fileId").GetString(), nomeFile = "tipi.csv", foglio = (string?)null, mapping,
            chiave = "partitaIva", modalita = "Upsert", svuotaCelleVuote = false, creaQualifiche = false,
        });
        Assert.Equal("Applicato", lotto.GetProperty("stato").GetString());
        var rows = (await c.PostJsonAsync("/api/aziende/query", new
        {
            q = "Import Tipi", columns = new[] { "ragioneSociale", "custom.rinnovo", "custom.in_gara" },
            sort = new[] { new { field = "ragioneSociale", desc = true } },
        })).GetProperty("rows").EnumerateArray().ToList();
        Assert.Equal("2026-03-05", rows[0].GetProperty("custom.rinnovo").GetString());
        Assert.True(rows[0].GetProperty("custom.in_gara").GetBoolean());
        Assert.Equal("2026-04-01", rows[1].GetProperty("custom.rinnovo").GetString());
        Assert.False(rows[1].GetProperty("custom.in_gara").GetBoolean());
    }

    [Fact]
    public async Task Campi_di_oggetto_custom_accettano_i_nuovi_tipi()
    {
        var c = await App.ClientAsync();
        var tipo = (await c.PostJsonAsync("/api/admin/oggetti", new { name = $"t_{Guid.NewGuid():N}"[..20], nome = "Gara", plurale = "Gare", attivo = true }))
            .GetProperty("id").GetInt32();
        foreach (var (chiave, t) in new[] { ("scadenza", "Data"), ("vinta", "Booleano"), ("referente", "Email") })
            await c.PostJsonAsync($"/api/admin/oggetti/{tipo}/campi", new
            {
                name = chiave, etichetta = chiave, tipo = t, opzioni = (string[]?)null, obbligatorio = false, ordine = 20, attivo = true,
            });
        var rec = await c.PostJsonAsync($"/api/oggetti/{tipo}/records", new
        {
            campi = new Dictionary<string, object> { ["nome"] = "Gara A", ["scadenza"] = "01/02/2027", ["vinta"] = true, ["referente"] = "Mario@Ditta.IT" },
        });
        var id = rec.GetProperty("id").GetInt32();
        await c.PostJsonAsync($"/api/oggetti/{tipo}/records", new { campi = new Dictionary<string, object> { ["nome"] = "Gara B", ["vinta"] = "No" } });

        var letto = await c.GetJsonAsync($"/api/oggetti/{tipo}/records/{id}");
        Assert.Equal("2027-02-01", letto.GetProperty("campi").GetProperty("scadenza").GetString());
        Assert.True(letto.GetProperty("campi").GetProperty("vinta").GetBoolean());
        Assert.Equal("mario@ditta.it", letto.GetProperty("campi").GetProperty("referente").GetString());

        var vinte = await c.PostJsonAsync($"/api/oggetti/{tipo}/query", new
        {
            columns = new[] { "titolo", "custom.scadenza" }, filters = new[] { new { field = "custom.vinta", op = "eq", value = V("true") } },
        });
        Assert.Equal(1, vinte.GetProperty("total").GetInt64());
        Assert.Equal("Gara A", vinte.GetProperty("rows")[0].GetProperty("titolo").GetString());

        foreach (var (campo, valore) in new (string, object)[] { ("scadenza", "presto"), ("vinta", "forse"), ("referente", "nessuna") })
        {
            var r = await c.PostAsync($"/api/oggetti/{tipo}/records", new { campi = new Dictionary<string, object> { ["nome"] = "Errata", [campo] = valore } });
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        }
    }
}
