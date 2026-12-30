using System.Net;
using System.Net.Http.Headers;
using System.Text;
using AntiCrm.Api.Features.Mcp;

namespace AntiCrm.Api.Tests;

public sealed class ChiaviMcpTests(TestApp app) : IClassFixture<TestApp>
{
    private readonly TestApp _app = app;

    [Theory]
    [InlineData("giorno", 1, 0)]
    [InlineData("settimana", 7, 0)]
    [InlineData("mese", 0, 1)]
    [InlineData("tre-mesi", 0, 3)]
    [InlineData("sei-mesi", 0, 6)]
    [InlineData("anno", 0, 12)]
    public void ScadenzaTokenMcp_CalcolaLaDurata(string durata, int giorni, int mesi)
    {
        var ora = new DateTime(2026, 1, 31, 12, 0, 0, DateTimeKind.Utc);

        Assert.True(McpTokenService.TryCalcolaScadenza(durata, ora, out var scadeIl));
        Assert.Equal(giorni > 0 ? ora.AddDays(giorni) : ora.AddMonths(mesi), scadeIl);
    }

    [Fact]
    public void ScadenzaTokenMcp_NessunaScadenzaERiconosciuta()
    {
        var ora = new DateTime(2026, 1, 31, 12, 0, 0, DateTimeKind.Utc);

        Assert.True(McpTokenService.TryCalcolaScadenza("nessuna", ora, out var scadeIl));
        Assert.Null(scadeIl);
    }

    [Fact]
    public async Task CreazioneTokenMcp_DefaultUnaSettimana()
    {
        var admin = await _app.ClientAsync();
        var userId = (await admin.GetJsonAsync("/api/auth/me")).GetProperty("id").GetString()!;

        var created = await admin.PostJsonAsync("/api/admin/chiavi-mcp", new
        {
            nome = "MCP default durata", utenteId = userId, soloLettura = true,
        });

        var key = created.GetProperty("chiave");
        var createdAt = key.GetProperty("createdAt").GetDateTime();
        Assert.Equal(createdAt.AddDays(7), key.GetProperty("scadeIl").GetDateTime());
    }

    [Fact]
    public async Task CreazioneTokenMcp_DurataNonValida_Restituisce400()
    {
        var admin = await _app.ClientAsync();
        var userId = (await admin.GetJsonAsync("/api/auth/me")).GetProperty("id").GetString()!;

        var response = await admin.PostAsync("/api/admin/chiavi-mcp", new
        {
            nome = "MCP durata invalida", utenteId = userId, soloLettura = true, durata = "due-anni",
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task TokenMcpScaduto_Respinge401()
    {
        var admin = await _app.ClientAsync();
        var userId = (await admin.GetJsonAsync("/api/auth/me")).GetProperty("id").GetString()!;
        var created = await admin.PostJsonAsync("/api/admin/chiavi-mcp", new
        {
            nome = "MCP scaduto", utenteId = userId, soloLettura = true, durata = "nessuna",
        });
        var id = created.GetProperty("chiave").GetProperty("id").GetInt32();
        _app.WithDb(db =>
        {
            var key = db.ChiaviMcp.Single(x => x.Id == id);
            key.ScadeIl = DateTime.UtcNow.AddMinutes(-1);
            db.SaveChanges();
            return 0;
        });

        using var http = _app.CreateClient();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", created.GetProperty("token").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync("/mcp")).StatusCode);
    }

    [Fact]
    public async Task TokenMcp_ESeparatoDaApi_EUnSoloUsoDelSegreto()
    {
        var admin = await _app.ClientAsync();
        var userId = (await admin.GetJsonAsync("/api/auth/me")).GetProperty("id").GetString()!;
        var created = await admin.PostJsonAsync("/api/admin/chiavi-mcp", new { nome = "MCP test", utenteId = userId, soloLettura = true });
        var token = created.GetProperty("token").GetString()!;
        Assert.StartsWith("mcp_", token);
        var prefix = created.GetProperty("chiave").GetProperty("prefisso").GetString()!;
        Assert.DoesNotContain(token, _app.WithDb(db => db.ChiaviMcp.Single(x => x.Prefisso == prefix).HashSegreto));

        var http = _app.CreateClient();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var response = await http.GetAsync("/mcp");
        Assert.NotEqual(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync("/api/health")).StatusCode);
    }

    [Fact]
    public async Task Mcp_SenzaToken_OConTokenRest_Respinge401()
    {
        var http = _app.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync("/mcp")).StatusCode);

        var admin = await _app.ClientAsync();
        var userId = (await admin.GetJsonAsync("/api/auth/me")).GetProperty("id").GetString()!;
        var api = await admin.PostJsonAsync("/api/admin/chiavi-api", new { nome = "REST test", utenteId = userId, soloLettura = true });
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", api.GetProperty("token").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync("/mcp")).StatusCode);
    }

    [Fact]
    public async Task Mcp_TokenSolaLettura_NonPreparaAzioni()
    {
        var admin = await _app.ClientAsync();
        var userId = (await admin.GetJsonAsync("/api/auth/me")).GetProperty("id").GetString()!;
        var created = await admin.PostJsonAsync("/api/admin/chiavi-mcp", new { nome = "MCP readonly", utenteId = userId, soloLettura = true });
        var before = _app.WithDb(db => db.AzioniAssistente.Count());
        using var http = _app.CreateClient();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", created.GetProperty("token").GetString());
        var initialized = await McpAsync(http, "{\"jsonrpc\":\"2.0\",\"id\":0,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2025-06-18\",\"capabilities\":{},\"clientInfo\":{\"name\":\"test\",\"version\":\"1\"}}}");
        Assert.Contains("protocolVersion", initialized, StringComparison.Ordinal);
        var tools = await McpAsync(http, "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/list\"}");
        Assert.Contains("search_records", tools, StringComparison.Ordinal);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"prepare_action\",\"arguments\":{\"tipo\":\"vista\",\"payload\":\"{}\",\"riepilogo\":\"x\"}}}", Encoding.UTF8, "application/json"),
        };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        var response = await http.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("error", body, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(before, _app.WithDb(db => db.AzioniAssistente.Count()));
    }

    [Fact]
    public async Task Mcp_TokenRevocato_401()
    {
        var admin = await _app.ClientAsync();
        var userId = (await admin.GetJsonAsync("/api/auth/me")).GetProperty("id").GetString()!;
        var created = await admin.PostJsonAsync("/api/admin/chiavi-mcp", new { nome = "MCP revoke", utenteId = userId, soloLettura = true });
        var id = created.GetProperty("chiave").GetProperty("id").GetInt32();
        using var http = _app.CreateClient();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", created.GetProperty("token").GetString());
        Assert.NotEqual(HttpStatusCode.Unauthorized, (await http.GetAsync("/mcp")).StatusCode);
        await ApiClient.Ok(await admin.PutAsync($"/api/admin/chiavi-mcp/{id}", new { attiva = false }));
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync("/mcp")).StatusCode);
    }

    [Theory]
    [InlineData("/mcp")]
    [InlineData("/mcp/")]
    [InlineData("/mcp/sse")]
    [InlineData("/mcp/message")]
    [InlineData("/MCP/sse")]
    public async Task Mcp_ConLaSolaSessioneDelBrowser_Respinge401(string percorso)
    {
        // Il cookie di sessione non basta: ogni rotta sotto /mcp richiede un token MCP.
        var admin = await _app.ClientAsync();
        using var request = new HttpRequestMessage(HttpMethod.Post, percorso)
        {
            Content = new StringContent("{\"jsonrpc\":\"2.0\",\"id\":0,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2025-06-18\",\"capabilities\":{},\"clientInfo\":{\"name\":\"test\",\"version\":\"1\"}}}", Encoding.UTF8, "application/json"),
        };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        var response = await admin.Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        using var get = new HttpRequestMessage(HttpMethod.Get, percorso);
        get.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        var risposta = await admin.Http.SendAsync(get, HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal(HttpStatusCode.Unauthorized, risposta.StatusCode);
    }

    private static async Task<string> McpAsync(HttpClient http, string json)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        var response = await http.SendAsync(request);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync();
    }
}
