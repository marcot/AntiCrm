using System.Text.Json;
using Xunit;

namespace AntiCrm.Api.Tests;

public class ReportMarketingTests(TestApp app) : ApiTest(app)
{
    [Fact]
    public async Task I_report_marketing_predefiniti_separano_consenso_esclusioni_e_aziende_coinvolte()
    {
        var c = await App.ClientAsync();
        var nomeAzienda = $"Report marketing {Guid.NewGuid():N}";
        var azienda = await c.CreaAziendaAsync(nomeAzienda);
        var senzaConsensoEmail = $"senza-{Guid.NewGuid():N}@example.test";
        var conConsensoEmail = $"con-{Guid.NewGuid():N}@example.test";
        var esclusoEmail = $"escluso-{Guid.NewGuid():N}@example.test";
        var senzaConsenso = await c.CreaContattoAsync(azienda, "Senza Consenso", new() { ["email"] = senzaConsensoEmail });
        await c.CreaContattoAsync(azienda, "Con Consenso", new() { ["email"] = conConsensoEmail });
        var escluso = await c.CreaContattoAsync(azienda, "Escluso Marketing", new() { ["email"] = esclusoEmail });

        await c.PostJsonAsync("/api/admin/consensi", new
        {
            soggetto = conConsensoEmail, finalita = "marketing", versioneInformativa = "1.0", concesso = true,
            prova = "test report marketing",
        });
        await c.PostJsonAsync($"/api/contatti/{escluso}/black-list", new { motivo = "Cliente", note = "test report marketing" });

        var catalogo = await c.GetJsonAsync("/api/catalogo/Contatto");
        var campiPrivacy = catalogo.EnumerateArray().Where(x => x.GetProperty("gruppo").GetString() == "Privacy")
            .Select(x => x.GetProperty("key").GetString()).ToHashSet();
        Assert.Contains("marketingStato", campiPrivacy);
        Assert.Contains("marketingEsclusioneMotivo", campiPrivacy);

        var reports = await c.GetJsonAsync("/api/report");
        var senzaConsensoReport = await DettaglioAsync(c, reports, "Privacy · Marketing · Contatti senza consenso");
        var esclusioniReport = await DettaglioAsync(c, reports, "Privacy · Marketing · Contatti esclusi");
        var aziendeReport = await DettaglioAsync(c, reports, "Privacy · Marketing · Aziende da non contattare");

        var noConsensoResult = await AnteprimaAsync(c, senzaConsensoReport.GetProperty("definizione"));
        Assert.Contains(noConsensoResult.GetProperty("righe").EnumerateArray(), r => ContieneStringa(r, senzaConsensoEmail));
        Assert.DoesNotContain(noConsensoResult.GetProperty("righe").EnumerateArray(), r => ContieneStringa(r, conConsensoEmail));

        var esclusioniResult = await AnteprimaAsync(c, esclusioniReport.GetProperty("definizione"));
        var rigaEsclusa = esclusioniResult.GetProperty("righe").EnumerateArray()
            .First(r => r.EnumerateArray().Any(v => v.GetString() == esclusoEmail));
        Assert.Contains(rigaEsclusa.EnumerateArray(), v => v.GetString() == "Cliente");
        Assert.Contains(rigaEsclusa.EnumerateArray(), v => v.GetString() == "Manuale");

        var aziendeResult = await AnteprimaAsync(c, aziendeReport.GetProperty("definizione"));
        Assert.Contains(aziendeResult.GetProperty("righe").EnumerateArray(), r => ContieneStringa(r, nomeAzienda));
    }

    private static bool ContieneStringa(JsonElement riga, string valore) =>
        riga.EnumerateArray().Any(v => v.ValueKind == JsonValueKind.String && v.GetString() == valore);

    private static async Task<JsonElement> DettaglioAsync(ApiClient c, JsonElement reports, string nome)
    {
        var id = reports.EnumerateArray().Single(x => x.GetProperty("nome").GetString() == nome).GetProperty("id").GetInt32();
        return await c.GetJsonAsync($"/api/report/{id}");
    }

    private static async Task<JsonElement> AnteprimaAsync(ApiClient c, JsonElement definizione) =>
        await c.PostJsonAsync("/api/report/anteprima", new { definizione });
}
