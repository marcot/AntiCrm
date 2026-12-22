using System.Text.Json;
using AntiCrm.Api.Features.Query;
using AntiCrm.Api.Features.Report;

namespace AntiCrm.Api.Tests;

/// <summary>Raggruppare un campo Data/ora «solo per data»: i record dello stesso giorno finiscono in un solo gruppo.</summary>
public class ReportRaggruppaPerGiornoTests(TestApp app) : ApiTest(app)
{
    private static DefinizioneReport Definizione(string prefisso, bool soloData) => new()
    {
        Radice = new("azienda", null),
        Filtri = [new("radice", "ragioneSociale", "contains", JsonSerializer.SerializeToElement(prefisso))],
        Raggruppamento = [new("radice", "createdAt", soloData)],
        Misure = [new("count")],
    };

    [Fact]
    public async Task SoloData_UnisceIRecordDelloStessoGiorno()
    {
        var c = await App.ClientAsync();
        var prefisso = $"Giorno {Guid.NewGuid():N}";
        for (var i = 0; i < 3; i++)
        {
            await c.CreaAziendaAsync($"{prefisso} {i}", new() { ["partitaIva"] = Random.Shared.NextInt64(10_000_000_000, 99_999_999_999).ToString() });
            await Task.Delay(30);
        }

        // Senza «solo data» ogni istante di creazione è un gruppo a sé.
        var conOrario = await c.PostJsonAsync("/api/report/anteprima", new { definizione = Definizione(prefisso, false) });
        Assert.Equal(3, conOrario.GetProperty("righe").GetArrayLength());

        // Con «solo data» c'è un solo gruppo: il giorno locale, con tutti e tre i record.
        var soloData = await c.PostJsonAsync("/api/report/anteprima", new { definizione = Definizione(prefisso, true) });
        var riga = Assert.Single(soloData.GetProperty("righe").EnumerateArray());
        Assert.Equal(DateLiteral.OggiLocale().ToString("yyyy-MM-dd"), riga[0].GetString());
        Assert.Equal(3, riga[1].GetInt32());
        Assert.Equal("Data", soloData.GetProperty("colonne")[0].GetProperty("tipo").GetString());
    }

    [Fact]
    public async Task SoloData_SuCampoNonData_EUnErrore()
    {
        var c = await App.ClientAsync();
        var definizione = new DefinizioneReport
        {
            Radice = new("azienda", null),
            Raggruppamento = [new("radice", "ragioneSociale", true)],
            Misure = [new("count")],
        };
        var r = await c.PostAsync("/api/report/anteprima", new { definizione });
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, r.StatusCode);
    }
}
