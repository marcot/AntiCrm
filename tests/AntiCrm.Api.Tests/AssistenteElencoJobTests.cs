using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using AntiCrm.Api.Auth;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Assistente;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

/// <summary>Assistente e MCP elencano i job visibili all'utente, con i filtri di stato e tipo.</summary>
public class AssistenteElencoJobTests(AssistentePlannerApp app) : IClassFixture<AssistentePlannerApp>
{
    private const string PasswordUtente = "password-utente-123";
    private readonly AssistentePlannerApp _app = app;

    private async Task<(string Id, string Email)> CreaUtenteAsync()
    {
        var email = $"jobs{Guid.NewGuid():N}@test.local";
        using var scope = _app.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var u = new AppUser { UserName = email, Email = email, EmailConfirmed = true, NomeVisualizzato = "Prova job" };
        Assert.True((await users.CreateAsync(u, PasswordUtente)).Succeeded);
        Assert.True((await users.AddToRoleAsync(u, Ruoli.User)).Succeeded);
        return (u.Id, email);
    }

    private int CreaJob(string utenteId, StatoJob stato, string tipo = "linkedin.trova-referenti", string? descrizione = null) =>
        _app.WithDb(db =>
        {
            var job = new Job
            {
                Tipo = tipo, Entita = EntitaTipo.Azienda, Stato = stato, Totale = 3, Completati = 1,
                Descrizione = descrizione, UtenteId = utenteId, CreatoIl = DateTime.UtcNow,
            };
            db.Jobs.Add(job);
            db.SaveChanges();
            return job.Id;
        });

    private async Task<JsonElement> ChiediAsync(ApiClient c, object payload)
    {
        _app.Planner.Sequenza.Clear();
        _app.Planner.RisultatiRicevuti.Clear();
        _app.Planner.Sequenza.Enqueue(new PianoAssistente("jobs", "", JsonSerializer.Serialize(payload)));
        _app.Planner.Sequenza.Enqueue(new PianoAssistente("consulenza", "Ecco i job.", null));
        var conversazione = (await c.PostJsonAsync("/api/assistente/conversazioni", new { titolo = "Job" })).GetProperty("id").GetInt32();
        var r = await c.PostAsync($"/api/assistente/conversazioni/{conversazione}/messaggi", new { testo = "quali job ci sono?", contesto = (object?)null });
        await ApiClient.Ok(r);
        var risposta = await r.Content.ReadFromJsonAsync<JsonElement>(TestApp.Json);
        var storico = await c.GetJsonAsync($"/api/assistente/conversazioni/{conversazione}");
        var messaggio = storico.GetProperty("messaggi").EnumerateArray().Last();
        Assert.Equal(risposta.GetProperty("dati").GetRawText(), messaggio.GetProperty("dati").GetRawText());
        return risposta;
    }

    private static List<int> Ids(JsonElement risposta) =>
        risposta.GetProperty("dati").GetProperty("rows").EnumerateArray().Select(x => x.GetProperty("id").GetInt32()).ToList();

    [Fact]
    public async Task ElencoAttivi_MostraSoloIJobInCorso_ELaDescrizioneNonArrivaAlModello()
    {
        var (utenteId, email) = await CreaUtenteAsync();
        var attivo = CreaJob(utenteId, StatoJob.InCorso, descrizione: "Trova referenti — ACME SEGRETA");
        var concluso = CreaJob(utenteId, StatoJob.Completato);
        var c = await _app.ClientAsync(email, PasswordUtente);

        var r = await ChiediAsync(c, new { stato = "attivi" });

        var ids = Ids(r);
        Assert.Contains(attivo, ids);
        Assert.DoesNotContain(concluso, ids);
        Assert.Equal("jobs", r.GetProperty("dati").GetProperty("entita").GetString());
        // Il modello riceve ID, tipo e stato, ma non la descrizione che può nominare aziende.
        var perIlModello = _app.Planner.RisultatiRicevuti.Last()!;
        Assert.Contains($"#{attivo}", perIlModello);
        Assert.Contains("InCorso", perIlModello);
        Assert.DoesNotContain("ACME", perIlModello);
        Assert.Equal("Ecco i job.", r.GetProperty("messaggio").GetProperty("contenuto").GetString());
    }

    [Fact]
    public async Task Elenco_UnUtenteNonVedeIJobDegliAltri_LAdminSi()
    {
        var (utenteId, email) = await CreaUtenteAsync();
        var (altroId, _) = await CreaUtenteAsync();
        var mio = CreaJob(utenteId, StatoJob.InCoda, tipo: "prova.elenco");
        var altrui = CreaJob(altroId, StatoJob.InCoda, tipo: "prova.elenco");

        var mieiIds = Ids(await ChiediAsync(await _app.ClientAsync(email, PasswordUtente), new { tipo = "prova.elenco" }));
        Assert.Contains(mio, mieiIds);
        Assert.DoesNotContain(altrui, mieiIds);

        var adminIds = Ids(await ChiediAsync(await _app.ClientAsync(), new { tipo = "prova.elenco", limite = 50 }));
        Assert.Contains(mio, adminIds);
        Assert.Contains(altrui, adminIds);
    }

    [Fact]
    public async Task StatoNonValido_TornaAlModelloComeErrore()
    {
        var r = await ChiediAsync(await _app.ClientAsync(), new { stato = "boh" });

        Assert.Contains("non valido", _app.Planner.RisultatiRicevuti.Last()!);
        Assert.Equal("Ecco i job.", r.GetProperty("messaggio").GetProperty("contenuto").GetString());
    }

    [Fact]
    public async Task Mcp_ListJobs_ElencaIJobDelToken()
    {
        var admin = await _app.ClientAsync();
        var userId = (await admin.GetJsonAsync("/api/auth/me")).GetProperty("id").GetString()!;
        var id = CreaJob(userId, StatoJob.InPausa, tipo: "prova.mcp");
        var created = await admin.PostJsonAsync("/api/admin/chiavi-mcp", new { nome = "MCP jobs", utenteId = userId, soloLettura = true });
        using var http = _app.CreateClient();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", created.GetProperty("token").GetString());

        await McpAsync(http, "{\"jsonrpc\":\"2.0\",\"id\":0,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2025-06-18\",\"capabilities\":{},\"clientInfo\":{\"name\":\"test\",\"version\":\"1\"}}}");
        Assert.Contains("list_jobs", await McpAsync(http, "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/list\"}"));
        var body = await McpAsync(http, "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/call\",\"params\":{\"name\":\"list_jobs\",\"arguments\":{\"tipo\":\"prova.mcp\"}}}");

        // Risposta SSE: la riga data contiene il risultato JSON-RPC, il cui testo è l'elenco serializzato.
        var data = body.Split('\n').First(l => l.StartsWith("data: ", StringComparison.Ordinal))["data: ".Length..];
        var testo = JsonDocument.Parse(data).RootElement.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!;
        Assert.True(testo.StartsWith('{'), testo);
        var riga = Assert.Single(JsonDocument.Parse(testo).RootElement.GetProperty("rows").EnumerateArray());
        Assert.Equal(id, riga.GetProperty("id").GetInt32());
        Assert.Equal("InPausa", riga.GetProperty("stato").GetString());
    }

    private static async Task<string> McpAsync(HttpClient http, string json)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp") { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        var response = await http.SendAsync(request);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync();
    }
}
