using System.Text.Json;

namespace AntiCrm.Api.Tests;

/// <summary>Dashboard «Qualità dati»: aziende con e senza Sito / LinkedIn, via filtri e via campo calcolato raggruppato.</summary>
public class DashboardQualitaDatiTests : IDisposable
{
    private readonly TestApp _app = new();

    public void Dispose() => _app.Dispose();

    private static object Misura => new[] { new { funzione = "count" } };

    [Fact]
    public async Task ConEsenzaSitoELinkedIn_FiltriECampoCalcolatoRaggruppato()
    {
        var c = await _app.ClientAsync();
        await c.CreaAziendaAsync("Entrambi", new() { ["sito"] = "https://a.example", ["linkedInAzienda"] = "https://linkedin.com/company/a" });
        await c.CreaAziendaAsync("Solo sito", new() { ["sito"] = "https://b.example" });
        await c.CreaAziendaAsync("Solo linkedin", new() { ["linkedInAzienda"] = "https://linkedin.com/company/c" });
        await c.CreaAziendaAsync("Nessuno", new());

        var campo = await c.PostJsonAsync("/api/admin/campi-calcolati", new
        {
            entita = "Azienda", name = "presenza_web", etichetta = "Presenza web", tipo = "Testo", ordine = 0, visibileInLista = false, attivo = true,
            espressione = "IFS(AND(NOT(ISBLANK([sito])); NOT(ISBLANK([linkedInAzienda]))); \"Sito + LinkedIn\"; NOT(ISBLANK([sito])); \"Solo sito\"; NOT(ISBLANK([linkedInAzienda])); \"Solo LinkedIn\"; \"Nessuno\")",
        });
        Assert.Null(campo.GetProperty("errore").GetString());

        var r = await c.PostJsonAsync("/api/dashboard/anteprima", new { entita = "Azienda", dimensioni = new[] { "custom.presenza_web" }, misure = Misura });
        var gruppi = r.GetProperty("righe").EnumerateArray().ToDictionary(x => x.GetProperty("d0").GetString()!, x => x.GetProperty("m0").GetDouble());
        Assert.Equal(1, gruppi["Sito + LinkedIn"]);
        Assert.Equal(1, gruppi["Solo sito"]);
        Assert.Equal(1, gruppi["Solo LinkedIn"]);
        Assert.True(gruppi["Nessuno"] >= 1);

        // Strada senza campo calcolato: conteggio con filtro «è vuoto».
        var senzaSito = await c.PostJsonAsync("/api/dashboard/anteprima", new
        {
            entita = "Azienda", misure = Misura,
            filtro = new { filters = new[] { new { field = "sito", op = "isEmpty" } } },
        });
        Assert.Equal(gruppi["Solo LinkedIn"] + gruppi["Nessuno"], senzaSito.GetProperty("righe")[0].GetProperty("m0").GetDouble());
    }
}
