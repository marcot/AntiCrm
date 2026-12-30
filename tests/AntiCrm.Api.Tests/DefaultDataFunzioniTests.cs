using System.Net;
using AntiCrm.Api.Domain;

namespace AntiCrm.Api.Tests;

/// <summary>
/// Il valore di default di un campo Data di un oggetto custom può essere una data oppure una funzione (TODAY,
/// TOMORROW, NEXT_WEEK, TODAY+30…): il backend la valida e la salva in forma canonica, il form dei nuovi record la
/// valuta quando si apre. Qui si verifica solo ciò che spetta al backend.
/// </summary>
public class DefaultDataFunzioniTests(TestApp app) : ApiTest(app)
{
    [Theory]
    [InlineData("TODAY", "TODAY")]
    [InlineData("tomorrow", "TOMORROW")]
    [InlineData("  Next_Week ", "NEXT_WEEK")]
    [InlineData("today+30", "TODAY+30")]
    [InlineData("TODAY - 7", "TODAY-7")]
    [InlineData("TODAY+007", "TODAY+7")]
    [InlineData("TODAY+3650", "TODAY+3650")]
    public void FunzioneData_normalizza_le_funzioni_ammesse(string input, string atteso) =>
        Assert.Equal(atteso, ValoriCampo.FunzioneData(input));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("TODAYS")]
    [InlineData("OGGI")]
    [InlineData("TODAY+0")]
    [InlineData("TODAY+3651")]
    [InlineData("TODAY+99999")]
    [InlineData("TODAY+")]
    [InlineData("TODAY+1.5")]
    [InlineData("TOMORROW+1")]
    [InlineData("2026-10-07")]
    [InlineData("07/10/2026")]
    public void FunzioneData_rifiuta_ciò_che_non_è_una_funzione(string? input) =>
        Assert.Null(ValoriCampo.FunzioneData(input));

    private async Task<(int Tipo, ApiClient Client)> OggettoAsync()
    {
        var c = await App.ClientAsync();
        var tipo = (await c.PostJsonAsync("/api/admin/oggetti", new { name = $"dd_{Guid.NewGuid():N}"[..20], nome = "Scadenza", plurale = "Scadenze", attivo = true }))
            .GetProperty("id").GetInt32();
        return (tipo, c);
    }

    private static object Campo(string name, string tipo, string? predefinito, bool unico = false) =>
        new { name, etichetta = name, tipo, opzioni = (string[]?)null, obbligatorio = false, ordine = 20, attivo = true, @default = predefinito, unico };

    [Fact]
    public async Task Ogni_funzione_dell_elenco_è_accettata_e_salvata_in_forma_canonica()
    {
        var (tipo, c) = await OggettoAsync();
        foreach (var funzione in ValoriCampo.FunzioniData)
        {
            var campo = await c.PostJsonAsync($"/api/admin/oggetti/{tipo}/campi", Campo($"f_{funzione.ToLowerInvariant()}"[..Math.Min(24, funzione.Length + 2)], "Data", funzione.ToLowerInvariant()));
            Assert.Equal(funzione, campo.GetProperty("default").GetString());
        }
        var offset = await c.PostJsonAsync($"/api/admin/oggetti/{tipo}/campi", Campo("scadenza_30", "Data", "today + 30"));
        Assert.Equal("TODAY+30", offset.GetProperty("default").GetString());
    }

    [Fact]
    public async Task Una_data_fissa_resta_valida_e_si_normalizza_come_prima()
    {
        var (tipo, c) = await OggettoAsync();
        var iso = await c.PostJsonAsync($"/api/admin/oggetti/{tipo}/campi", Campo("fissa_iso", "Data", "2026-10-07"));
        var it = await c.PostJsonAsync($"/api/admin/oggetti/{tipo}/campi", Campo("fissa_it", "Data", "07/10/2026"));
        Assert.Equal("2026-10-07", iso.GetProperty("default").GetString());
        Assert.Equal("2026-10-07", it.GetProperty("default").GetString());
    }

    [Theory]
    [InlineData("TODAYS")]
    [InlineData("TODAY+0")]
    [InlineData("TODAY+3651")]
    [InlineData("domani")]
    [InlineData("32/13/2026")]
    public async Task Un_default_che_non_è_una_data_né_una_funzione_è_rifiutato_con_un_messaggio_utile(string predefinito)
    {
        var (tipo, c) = await OggettoAsync();
        var r = await c.PostAsync($"/api/admin/oggetti/{tipo}/campi", Campo("scadenza", "Data", predefinito));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("funzione", await r.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("Numero")]
    [InlineData("Email")]
    public async Task Le_funzioni_di_data_non_sono_valide_per_i_campi_non_testuali(string tipoCampo)
    {
        var (tipo, c) = await OggettoAsync();
        var r = await c.PostAsync($"/api/admin/oggetti/{tipo}/campi", Campo("altro", tipoCampo, "TODAY"));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task In_un_campo_Testo_TODAY_resta_un_testo_qualunque()
    {
        var (tipo, c) = await OggettoAsync();
        var campo = await c.PostJsonAsync($"/api/admin/oggetti/{tipo}/campi", Campo("nota", "Testo", "today"));
        Assert.Equal("today", campo.GetProperty("default").GetString());
    }

    [Fact]
    public async Task Un_campo_unico_non_può_avere_un_default_nemmeno_una_funzione()
    {
        var (tipo, c) = await OggettoAsync();
        var r = await c.PostAsync($"/api/admin/oggetti/{tipo}/campi", Campo("unica", "Data", "TODAY", unico: true));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("unico", await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Cambiando_tipo_da_Data_a_Numero_la_funzione_non_è_più_valida()
    {
        var (tipo, c) = await OggettoAsync();
        var id = (await c.PostJsonAsync($"/api/admin/oggetti/{tipo}/campi", Campo("mutevole", "Data", "TOMORROW"))).GetProperty("id").GetInt32();
        var r = await c.PutAsync($"/api/admin/oggetti/{tipo}/campi/{id}", Campo("mutevole", "Numero", "TOMORROW"));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }
}
