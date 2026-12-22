using System.Net;
using System.Text.Json;
using Xunit;

namespace AntiCrm.Api.Tests;

public class QuerypadTests(TestApp app) : ApiTest(app)
{
    [Fact]
    public async Task Admin_puo_interrogare_tabelle_e_cte_senza_limite_di_tre_oggetti()
    {
        var client = await App.ClientAsync();
        await client.CreaAziendaAsync("Alfa");
        var schema = await client.GetJsonAsync("/api/admin/querypad/schema");
        Assert.Contains(schema.EnumerateArray(), t => t.GetProperty("nome").GetString() == "Aziende");

        var result = await client.PostJsonAsync("/api/admin/querypad/esegui", new
        {
            sql = "WITH nomi AS (SELECT RagioneSociale FROM Aziende) SELECT RagioneSociale, ';' AS separatore FROM nomi WHERE RagioneSociale = 'Alfa';",
        });
        Assert.Equal("Alfa", result.GetProperty("righe")[0][0].GetString());
        Assert.Equal(";", result.GetProperty("righe")[0][1].GetString());
        Assert.False(result.GetProperty("troncato").GetBoolean());
    }

    [Fact]
    public async Task Non_admin_non_puo_accedere_e_sql_non_puo_scrivere()
    {
        var admin = await App.ClientAsync();
        var azienda = await admin.CreaAziendaAsync("Invariata");
        var user = await App.ClientAsync(null);
        Assert.Equal(HttpStatusCode.Unauthorized, (await user.GetAsync("/api/admin/querypad/schema")).StatusCode);
        var update = await admin.PostAsync("/api/admin/querypad/esegui", new { sql = $"UPDATE Aziende SET RagioneSociale = 'Mutata' WHERE Id = {azienda};" });
        Assert.Equal(HttpStatusCode.BadRequest, update.StatusCode);
        var multiple = await admin.PostAsync("/api/admin/querypad/esegui", new { sql = "SELECT 1; SELECT 2" });
        Assert.Equal(HttpStatusCode.BadRequest, multiple.StatusCode);
        var result = await admin.PostJsonAsync("/api/admin/querypad/esegui", new { sql = $"SELECT RagioneSociale FROM Aziende WHERE Id = {azienda}" });
        Assert.Equal("Invariata", result.GetProperty("righe")[0][0].GetString());
    }

    [Fact]
    public async Task Risultati_rispettano_ordine_e_alias_duplicati()
    {
        var client = await App.ClientAsync();
        var result = await client.PostJsonAsync("/api/admin/querypad/esegui", new { sql = "SELECT 1 AS x, 2 AS x, NULL AS vuoto" });
        Assert.Equal(new[] { "x", "x", "vuoto" }, result.GetProperty("colonne").EnumerateArray().Select(x => x.GetString()));
        Assert.Equal(1, result.GetProperty("righe")[0][0].GetInt32());
        Assert.Equal(2, result.GetProperty("righe")[0][1].GetInt32());
        Assert.Equal(JsonValueKind.Null, result.GetProperty("righe")[0][2].ValueKind);
    }
}
