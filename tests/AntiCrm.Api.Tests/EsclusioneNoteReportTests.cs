using System.Text.Json;
using AntiCrm.Api.Features.Report;

namespace AntiCrm.Api.Tests;

public class EsclusioneNoteReportTests(TestApp app) : ApiTest(app)
{
    [Fact]
    public async Task Report_Aziende_MostraMotivoENotaDellEsclusione_EStatoCompleto()
    {
        var c = await App.ClientAsync();
        var nome = $"Nota esclusione {Guid.NewGuid():N}";
        var piva = Random.Shared.NextInt64(10_000_000_000, 99_999_999_999).ToString();
        var azienda = await c.CreaAziendaAsync(nome, new() { ["partitaIva"] = piva });
        await c.PostJsonAsync($"/api/aziende/{azienda}/black-list", new { motivo = "Partner", note = "Nota di prova esclusione" });

        var definizione = new DefinizioneReport
        {
            Radice = new("azienda", null),
            Colonne =
            [
                new("radice", "ragioneSociale"), new("radice", "marketingEsclusioneMotivo"),
                new("radice", "marketingEsclusioneNote"), new("radice", "marketingStatoCompleto"),
            ],
            Filtri = [new("radice", "ragioneSociale", "eq", JsonSerializer.SerializeToElement(nome))],
        };
        var risultato = await c.PostJsonAsync("/api/report/anteprima", new { definizione });
        var valori = risultato.GetProperty("righe").EnumerateArray().Single().EnumerateArray()
            .Select(v => v.ValueKind == JsonValueKind.String ? v.GetString() : null).ToList();

        Assert.Contains("Partner", valori);
        Assert.Contains("Nota di prova esclusione", valori);
        Assert.Contains(valori, v => v is not null && v.Contains("esclusioni attive (Partner · \"Nota di prova esclusione\")"));
    }
}
