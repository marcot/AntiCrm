using System.Text.Json;

namespace AntiCrm.Api.Tests;

/// <summary>
/// Il nome interno di oggetti e campi (Developer Name) è la proprietà JSON «name» in tutte le definizioni, sia nelle
/// richieste sia nelle risposte. Le proprietà storiche «chiave» e «codice» non compaiono più. Resta invariato ciò che
/// non è il nome interno di un oggetto o di un campo: chiavi esterne, impostazioni, chiave di abbinamento dell'import.
/// </summary>
public class DeveloperNameTests(TestApp app) : ApiTest(app)
{
    private static void HaName(JsonElement e, string atteso, string dove)
    {
        Assert.True(e.TryGetProperty("name", out var n), $"{dove}: manca «name»");
        Assert.Equal(atteso, n.GetString());
        Assert.False(e.TryGetProperty("chiave", out _), $"{dove}: compare ancora «chiave»");
        Assert.False(e.TryGetProperty("codice", out _), $"{dove}: compare ancora «codice»");
    }

    private static JsonElement Trova(JsonElement array, string name) =>
        array.EnumerateArray().Single(x => x.TryGetProperty("name", out var n) && n.GetString() == name);

    [Fact]
    public async Task Le_definizioni_espongono_name_e_non_chiave_o_codice()
    {
        var c = await App.ClientAsync();
        var sfx = Guid.NewGuid().ToString("N")[..8];
        var oggettoName = $"dn_{sfx}";

        // Oggetto custom: il Developer Name è «name», l'etichetta singolare resta «nome».
        var oggetto = await c.PostJsonAsync("/api/admin/oggetti", new { name = oggettoName, nome = "Prova", plurale = "Prove", attivo = true });
        HaName(oggetto, oggettoName, "POST /api/admin/oggetti");
        Assert.Equal("Prova", oggetto.GetProperty("nome").GetString());
        var tipo = oggetto.GetProperty("id").GetInt32();
        HaName(Trova(await c.GetJsonAsync("/api/admin/oggetti"), oggettoName), oggettoName, "GET /api/admin/oggetti");
        HaName(Trova(await c.GetJsonAsync("/api/oggetti"), oggettoName), oggettoName, "GET /api/oggetti");
        HaName((await c.GetJsonAsync($"/api/oggetti/{tipo}")).GetProperty("oggetto"), oggettoName, "GET /api/oggetti/{id} (oggetto)");
        HaName((await c.GetJsonAsync($"/api/oggetti/by-name/{oggettoName}")).GetProperty("oggetto"), oggettoName, "GET /api/oggetti/by-name/{name} (oggetto)");

        // Campo di un oggetto custom.
        var campo = await c.PostJsonAsync($"/api/admin/oggetti/{tipo}/campi",
            new { name = "budget", etichetta = "Budget", tipo = "Numero", opzioni = (string[]?)null, obbligatorio = false, ordine = 10, attivo = true });
        HaName(campo, "budget", "POST campo di oggetto");
        HaName(Trova(await c.GetJsonAsync($"/api/admin/oggetti/{tipo}/campi"), "budget"), "budget", "GET campi di oggetto (admin)");
        HaName(Trova((await c.GetJsonAsync($"/api/oggetti/{tipo}")).GetProperty("campi"), "budget"), "budget", "GET /api/oggetti/{id} (campi)");

        // Campo custom di Azienda.
        var custom = await c.PostJsonAsync("/api/admin/campi-custom",
            new { entita = "Azienda", name = $"cc_{sfx}", etichetta = "Prova", tipo = "Testo", opzioni = (string[]?)null, ordine = 90, visibileInLista = false, attivo = true });
        HaName(custom, $"cc_{sfx}", "POST campo custom");
        HaName(Trova(await c.GetJsonAsync("/api/campi-custom"), $"cc_{sfx}"), $"cc_{sfx}", "GET campi custom");

        // Campo calcolato.
        var calcolato = await c.PostJsonAsync("/api/admin/campi-calcolati",
            new { entita = "Azienda", name = $"calc_{sfx}", etichetta = "Calcolato", tipo = "Testo", espressione = "UPPER([citta])", ordine = 0, visibileInLista = false, attivo = true });
        HaName(calcolato, $"calc_{sfx}", "POST campo calcolato");
        HaName(Trova(await c.GetJsonAsync("/api/admin/campi-calcolati"), $"calc_{sfx}"), $"calc_{sfx}", "GET campi calcolati");

        // Relazione.
        var relazione = await c.PostJsonAsync("/api/admin/relazioni", new
        {
            sorgenteTipo = "oggetto", sorgenteOggettoId = tipo, destinazioneTipo = "azienda", destinazioneOggettoId = (int?)null,
            name = $"rel_{sfx}", etichetta = "Cliente", etichettaInversa = "Prove", obbligatoria = false, attiva = true,
        });
        HaName(relazione, $"rel_{sfx}", "POST relazione");
        HaName(Trova(await c.GetJsonAsync("/api/admin/relazioni"), $"rel_{sfx}"), $"rel_{sfx}", "GET relazioni");
    }

    [Fact]
    public async Task Le_vecchie_proprieta_chiave_e_codice_non_sono_piu_accettate_come_nome_interno()
    {
        var c = await App.ClientAsync();
        // Senza «name» il corpo non ha un Developer Name: l'API lo rifiuta invece di ignorare «codice» in silenzio.
        var r = await c.PostAsync("/api/admin/oggetti", new { codice = $"vecchio_{Guid.NewGuid():N}"[..20], nome = "Vecchio", plurale = "Vecchi", attivo = true });
        Assert.False(r.IsSuccessStatusCode, "«codice» non dovrebbe più essere accettato come nome interno");
        r = await c.PostAsync("/api/admin/campi-custom",
            new { entita = "Azienda", chiave = $"vecchio_{Guid.NewGuid():N}"[..12], etichetta = "X", tipo = "Testo", opzioni = (string[]?)null, ordine = 1, visibileInLista = false, attivo = true });
        Assert.False(r.IsSuccessStatusCode, "«chiave» non dovrebbe più essere accettata come nome interno");
    }

    [Fact]
    public async Task Resta_invariato_cio_che_non_e_il_nome_interno_di_un_oggetto_o_di_un_campo()
    {
        var c = await App.ClientAsync();
        // Le chiavi esterne di un'Azienda hanno ancora «codice» (è il codice del tipo di chiave, un altro concetto).
        var tipi = await c.GetJsonAsync("/api/tipi-chiave");
        Assert.All(tipi.EnumerateArray(), t => Assert.True(t.TryGetProperty("codice", out _)));
    }
}
