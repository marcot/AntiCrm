using System.Net;
using System.Text;
using System.Text.Json;

namespace AntiCrm.Api.Tests;

/// <summary>Dati propri su un'app dedicata, così i conteggi sono deterministici.</summary>
public sealed class QueryFixture : IAsyncLifetime
{
    public TestApp App { get; } = new();
    public ApiClient C { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        C = await App.ClientAsync();
        var torino = await C.CreaAziendaAsync("Insoft Osra S.r.l.", new()
        {
            ["partitaIva"] = "07207120010", ["citta"] = "Venaria Reale", ["provincia"] = "TO", ["fatturato"] = "4.044.958",
            ["qualifica"] = "Contattato via email", ["custom.dipendenti"] = "30", ["custom.descrizione_servizi"] = "Gestionali e Business Intelligence",
        });
        await C.CreaContattoAsync(torino, "Ugo Gallini", new() { ["ruolo"] = "Responsabile Commerciale", ["email"] = "ugo.gallini@insoftosra.it" });
        var palermo = await C.CreaAziendaAsync("18Months S.r.l.", new()
        {
            ["partitaIva"] = "07610120961", ["citta"] = "Palermo", ["provincia"] = "PA", ["fatturato"] = "2960454",
            ["qualifica"] = "Creata la bozza email", ["custom.dipendenti"] = "12",
        });
        await C.CreaContattoAsync(palermo, "Alberto De Gaspari", new() { ["ruolo"] = "Co-Founder & CTO", ["email"] = "a.degaspari@18months.it" });
        await C.CreaAziendaAsync("Società Perugina d'Informatica", new()
        {
            ["citta"] = "Perugia", ["provincia"] = "PG", ["fatturato"] = "3.749.536", ["note"] = "100% \"remoto\", nessun_sito",
        });
    }

    public Task DisposeAsync()
    {
        App.Dispose();
        return Task.CompletedTask;
    }
}

public class QueryTests(QueryFixture f) : IClassFixture<QueryFixture>
{
    private async Task<JsonElement> Q(string entita, object query) => await f.C.PostJsonAsync($"/api/{entita}/query", query);

    private static List<string?> Col(JsonElement r, string key) =>
        r.GetProperty("rows").EnumerateArray().Select(x => x.GetProperty(key).ValueKind == JsonValueKind.Null ? null : x.GetProperty(key).ToString()).ToList();

    [Fact]
    public async Task RicercaLibera_SenzaAccentiEAPrefisso()
    {
        var r = await Q("aziende", new { q = "societa perug", columns = new[] { "ragioneSociale" } });
        Assert.Equal(1, r.GetProperty("total").GetInt64());
        // Le Aziende si trovano anche per nome del Contatto
        r = await Q("aziende", new { q = "gallin", columns = new[] { "ragioneSociale" } });
        Assert.Equal(["Insoft Osra S.r.l."], Col(r, "ragioneSociale"));
        // I Contatti si trovano anche per ragione sociale
        r = await Q("contatti", new { q = "18months", columns = new[] { "nomeCompleto" } });
        Assert.Equal(["Alberto De Gaspari"], Col(r, "nomeCompleto"));
        // Campi custom testuali indicizzati
        r = await Q("aziende", new { q = "intelligence", columns = new[] { "ragioneSociale" } });
        Assert.Equal(1, r.GetProperty("total").GetInt64());
    }

    [Fact]
    public async Task FiltriCombinati()
    {
        var r = await Q("aziende", new
        {
            filters = new object[]
            {
                new { field = "qualifica", op = "in", value = new[] { "Contattato via email", "Creata la bozza email" } },
                new { field = "fatturato", op = "gt", value = 3000000 },
                new { field = "contattoEmail", op = "isNotEmpty" },
            },
            columns = new[] { "ragioneSociale", "fatturato" },
        });
        Assert.Equal(["Insoft Osra S.r.l."], Col(r, "ragioneSociale"));
    }

    [Theory]
    [InlineData("citta", "contains", "\"ERM\"", 1)]
    [InlineData("citta", "startsWith", "\"pal\"", 1)]
    [InlineData("citta", "eq", "\"palermo\"", 1)]
    [InlineData("citta", "neq", "\"palermo\"", 2)]
    [InlineData("partitaIva", "isEmpty", "null", 1)]
    [InlineData("partitaIva", "isNotEmpty", "null", 2)]
    [InlineData("provincia", "notIn", "[\"TO\",\"PA\"]", 1)]
    [InlineData("fatturato", "between", "[3000000, 5000000]", 2)]
    [InlineData("fatturato", "lte", "\"2.960.454\"", 1)]
    [InlineData("custom.dipendenti", "gte", "12", 2)]
    [InlineData("note", "contains", "\"100%\"", 1)]
    [InlineData("note", "contains", "\"_sito\"", 1)]
    [InlineData("note", "notContains", "\"remoto\"", 2)]
    [InlineData("numeroContatti", "eq", "1", 2)]
    [InlineData("haEmail", "eq", "false", 1)]
    [InlineData("createdAt", "gte", "\"2020-01-01\"", 3)]
    public async Task Operatori(string field, string op, string valueJson, int attesi)
    {
        var value = JsonDocument.Parse(valueJson).RootElement;
        var r = await Q("aziende", new { filters = new[] { new { field, op, value } }, columns = new[] { "ragioneSociale" } });
        Assert.Equal(attesi, r.GetProperty("total").GetInt64());
    }

    [Fact]
    public async Task FiltroData_RelativeDateLiteral()
    {
        var r = await Q("aziende", new
        {
            filters = new[] { new { field = "createdAt", op = "eq", value = "TODAY" } },
            columns = new[] { "ragioneSociale" },
        });
        Assert.Equal(3, r.GetProperty("total").GetInt64());

        var invalid = await f.C.PostAsync("/api/aziende/query", new
        {
            filters = new[] { new { field = "createdAt", op = "eq", value = "NOT_A_DATE_LITERAL" } },
        });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
    }

    [Fact]
    public async Task ListaContatti_IncludeAziendaDiDefault()
    {
        var catalogo = await f.C.GetJsonAsync("/api/catalogo/Contatto");
        var colonnaAzienda = catalogo.EnumerateArray().Single(x => x.GetProperty("key").GetString() == "azienda.ragioneSociale");
        Assert.Equal("Azienda", colonnaAzienda.GetProperty("label").GetString());
        Assert.True(colonnaAzienda.GetProperty("defaultVisibile").GetBoolean());

        var r = await Q("contatti", new { });
        var row = r.GetProperty("rows").EnumerateArray().Single(x => x.GetProperty("nomeCompleto").GetString() == "Ugo Gallini");
        Assert.Equal("Insoft Osra S.r.l.", row.GetProperty("azienda.ragioneSociale").GetString());
    }

    [Fact]
    public async Task ListaContatti_FiltraPerCampiAzienda()
    {
        var r = await Q("contatti", new
        {
            filters = new[] { new { field = "azienda.provincia", op = "eq", value = JsonDocument.Parse("\"TO\"").RootElement } },
            columns = new[] { "nomeCompleto", "azienda.ragioneSociale", "azienda.qualifica" },
        });
        var row = r.GetProperty("rows").EnumerateArray().Single();
        Assert.Equal("Ugo Gallini", row.GetProperty("nomeCompleto").GetString());
        Assert.Equal("Contattato via email", row.GetProperty("azienda.qualifica").GetString());
    }

    [Fact]
    public async Task OrdinamentoEPaginazione()
    {
        var r = await Q("aziende", new { sort = new[] { new { field = "fatturato", desc = true } }, pageSize = 2, page = 1, columns = new[] { "ragioneSociale" } });
        Assert.Equal(["Insoft Osra S.r.l.", "Società Perugina d'Informatica"], Col(r, "ragioneSociale"));
        Assert.Equal(3, r.GetProperty("total").GetInt64());
        r = await Q("aziende", new { sort = new[] { new { field = "fatturato", desc = true } }, pageSize = 2, page = 2, columns = new[] { "ragioneSociale" } });
        Assert.Equal(["18Months S.r.l."], Col(r, "ragioneSociale"));
    }

    [Fact]
    public async Task CampoOOperatoreNonValido_400()
    {
        var r = await f.C.PostAsync("/api/aziende/query", new { filters = new[] { new { field = "CustomFields; DROP TABLE Aziende", op = "eq", value = 1 } } });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        r = await f.C.PostAsync("/api/aziende/query", new { filters = new[] { new { field = "fatturato", op = "contains", value = "1" } } });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task VisteSalvateECondivise()
    {
        var def = new { q = "", filters = new[] { new { field = "provincia", op = "eq", value = "PA" } }, columns = new[] { "ragioneSociale" } };
        var v = await f.C.PostJsonAsync("/api/viste", new { entita = "Azienda", nome = "Solo Palermo", condivisa = true, definizione = def });
        var id = v.GetProperty("id").GetInt32();
        var lista = await f.C.GetJsonAsync("/api/viste?entita=Azienda");
        Assert.Contains(lista.EnumerateArray(), x => x.GetProperty("id").GetInt32() == id && x.GetProperty("mia").GetBoolean());
        var d = await f.C.GetJsonAsync($"/api/viste/{id}");
        var r = await Q("aziende", d.GetProperty("definizione"));
        Assert.Equal(["18Months S.r.l."], Col(r, "ragioneSociale"));
    }

    [Fact]
    public async Task ExportCsv_QuotingEBom()
    {
        var r = await f.C.PostAsync("/api/aziende/export?format=csv", new
        {
            query = new { sort = new[] { new { field = "ragioneSociale", desc = false } }, columns = new[] { "ragioneSociale", "partitaIva", "fatturato", "note", "haEmail" } },
        });
        await ApiClient.Ok(r);
        var bytes = await r.Content.ReadAsByteArrayAsync();
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
        var text = Encoding.UTF8.GetString(bytes[3..]);
        var lines = text.Split("\r\n");
        Assert.Equal("\"Ragione sociale\",\"Partita IVA\",\"Fatturato\",\"Note\",\"Ha un contatto con email\"", lines[0]);
        Assert.Equal("\"18Months S.r.l.\",\"07610120961\",2960454,\"\",\"Sì\"", lines[1]);
        Assert.Equal("\"Società Perugina d'Informatica\",\"\",3749536,\"100% \"\"remoto\"\", nessun_sito\",\"No\"", lines[3]);
        Assert.Contains("attachment", r.Content.Headers.ContentDisposition!.ToString());
    }

    [Fact]
    public async Task ExportXlsx_PartitaIvaComeTesto()
    {
        var r = await f.C.PostAsync("/api/aziende/export?format=xlsx", new
        {
            query = new { sort = new[] { new { field = "ragioneSociale", desc = false } }, columns = new[] { "partitaIva", "fatturato" } },
        });
        await ApiClient.Ok(r);
        using var wb = new ClosedXML.Excel.XLWorkbook(await r.Content.ReadAsStreamAsync());
        var ws = wb.Worksheet(1);
        Assert.Equal("Partita IVA", ws.Cell(1, 1).GetString());
        Assert.Equal("07610120961", ws.Cell(2, 1).GetString());
        Assert.Equal(ClosedXML.Excel.XLDataType.Text, ws.Cell(2, 1).DataType);
        Assert.Equal(2960454d, ws.Cell(2, 2).GetDouble());
        Assert.True(ws.AutoFilter.IsEnabled);
    }

    [Fact]
    public void CsvAntiFormula() =>
        Assert.Equal("'=SUM(A1)", AntiCrm.Api.Features.Export.ExportEndpoints.AntiFormula("=SUM(A1)"));
}
