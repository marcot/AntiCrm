using System.Text.Json;

namespace AntiCrm.Api.Tests;

public sealed class MarketingStatoCompletoTests(TestApp app) : ApiTest(app)
{
    [Fact]
    public async Task Azienda_MostraIlContattoCheDeterminaIlBlocco()
    {
        var c = await app.ClientAsync();
        var azienda = await c.CreaAziendaAsync($"Dettaglio marketing {Guid.NewGuid():N}");
        await c.CreaContattoAsync(azienda, "Ugo Gallini");

        var catalogo = await c.GetJsonAsync("/api/catalogo/Azienda");
        var campo = catalogo.EnumerateArray().Single(x => x.GetProperty("key").GetString() == "marketingStatoCompleto");
        Assert.Equal("Stato Marketing Completo", campo.GetProperty("label").GetString());
        Assert.Equal("TestoLungo", campo.GetProperty("tipo").GetString());
        Assert.True(campo.GetProperty("calcolata").GetBoolean());

        var valore = Valore(await c.GetJsonAsync($"/api/aziende/{azienda}/campi-calcolati"), "marketingStatoCompleto");
        Assert.Equal(string.Join("\n", [
            "- Qualifica commerciale: Da valutare — non Non contattabile.",
            "- Contatto principale: Ugo Gallini.",
            "- Email del contatto: vuota (NULL).",
            "- Blacklist, esclusioni GDPR e consensi: nessun record.",
        ]), valore);
    }

    [Fact]
    public async Task Contatto_DistingueConsensoMancanteDaConsensoValido()
    {
        var c = await app.ClientAsync();
        var email = $"marketing-completo-{Guid.NewGuid():N}@example.test";
        var azienda = await c.CreaAziendaAsync($"Dettaglio consenso {Guid.NewGuid():N}");
        var contatto = await c.CreaContattoAsync(azienda, "Anna Verde", new() { ["email"] = email });

        var senzaConsenso = Valore(await c.GetJsonAsync($"/api/contatti/{contatto}/campi-calcolati"), "marketingStatoCompleto");
        Assert.Contains("Consenso marketing non valido", senzaConsenso);
        Assert.Contains("nessuna scelta registrata", senzaConsenso);

        await c.PostJsonAsync("/api/admin/consensi", new
        {
            soggetto = email,
            finalita = "marketing",
            versioneInformativa = "1.0",
            concesso = true,
            prova = "test stato marketing completo",
        });

        var valido = Valore(await c.GetJsonAsync($"/api/contatti/{contatto}/campi-calcolati"), "marketingStatoCompleto");
        Assert.Equal("consenso valido — Consenso marketing valido", valido);
    }

    private static string Valore(JsonElement risposta, string chiave) =>
        risposta.GetProperty("righe").EnumerateArray()
            .Single(x => x.GetProperty("chiave").GetString() == chiave)
            .GetProperty("valore").GetString()!;
}
