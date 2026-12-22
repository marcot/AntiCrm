namespace AntiCrm.Api.Tests;

/// <summary>Le colonne privacy dei Contatti (stato marketing, dai consensi) si vedono nell'Object Manager come calcolate, di sola lettura.</summary>
public class ObjectManagerPrivacyCalcolatiTests(TestApp app) : ApiTest(app)
{
    [Fact]
    public async Task StatoMarketingDeiContatti_ECalcolatoESolaLettura()
    {
        var admin = await App.ClientAsync();
        var campi = (await admin.GetJsonAsync("/api/admin/object-manager/oggetti/contatto/campi")).EnumerateArray().ToList();
        var stato = campi.Single(c => c.GetProperty("name").GetString() == "marketingStato");
        Assert.Equal("calcolato_sistema", stato.GetProperty("origine").GetString());
        Assert.False(stato.GetProperty("modificabile").GetProperty("etichetta").GetBoolean());
        Assert.False(stato.GetProperty("eliminabile").GetBoolean());

        var completo = campi.Single(c => c.GetProperty("name").GetString() == "marketingStatoCompleto");
        Assert.Equal("Stato Marketing Completo", completo.GetProperty("etichetta").GetString());
        Assert.Equal("calcolato_sistema", completo.GetProperty("origine").GetString());
        Assert.False(completo.GetProperty("modificabile").GetProperty("etichetta").GetBoolean());
        Assert.False(completo.GetProperty("eliminabile").GetBoolean());
    }

    [Fact]
    public async Task UsoDelloStatoMarketingDellAzienda_ElencaIlReportChelLoUsa()
    {
        var admin = await App.ClientAsync();
        var uso = await admin.GetJsonAsync("/api/admin/object-manager/oggetti/azienda/campi/marketingStato/uso");
        var nomi = uso.GetProperty("usi").EnumerateArray().Select(u => u.GetProperty("nome").GetString()).ToList();
        Assert.Contains("Privacy · Marketing · Aziende da non contattare", nomi);
    }
}
