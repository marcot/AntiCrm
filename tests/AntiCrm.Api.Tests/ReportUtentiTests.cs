namespace AntiCrm.Api.Tests;

public class ReportUtentiTests(TestApp app) : ApiTest(app)
{
    [Fact]
    public async Task ColonnaAggiornatoDa_MostraIlNomeNonLaChiave()
    {
        var c = await App.ClientAsync();
        var nome = $"Aggiornato da {Guid.NewGuid():N}";
        await c.CreaAziendaAsync(nome, new());

        var risultato = await Anteprima(c, new
        {
            radice = new { tipo = "azienda" },
            colonne = new[]
            {
                new { istanza = "radice", campo = "ragioneSociale" },
                new { istanza = "radice", campo = "updatedBy" },
            },
            filtri = new[] { new { istanza = "radice", campo = "ragioneSociale", op = "eq", valore = nome } },
        });

        var riga = Assert.Single(risultato.GetProperty("righe").EnumerateArray());
        var valore = riga[1].GetString();
        Assert.False(string.IsNullOrWhiteSpace(valore));
        Assert.False(Guid.TryParse(valore, out _), $"«Aggiornato da» mostra la chiave utente invece del nome: {valore}");
    }

    private static async Task<System.Text.Json.JsonElement> Anteprima(ApiClient c, object definizione) =>
        await c.PostJsonAsync("/api/report/anteprima", new { definizione });
}
