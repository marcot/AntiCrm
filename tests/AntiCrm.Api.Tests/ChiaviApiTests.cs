using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using AntiCrm.Api.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

/// <summary>Chiavi API (piano, Fase 3) e superficie /api/v1 (Fase 4): autenticazione, permessi e audit.</summary>
public partial class ChiaviApiTests(TestApp app) : ApiTest(app)
{
    private const string PasswordUtente = "password-utente-123";

    private static string Nome(string prefisso) => $"{prefisso}{Guid.NewGuid():N}".Substring(0, 24);

    private async Task<(string Id, string Email)> CreaUtenteAsync()
    {
        var email = $"api{Guid.NewGuid():N}@test.local";
        using var scope = App.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var u = new AppUser { UserName = email, Email = email, EmailConfirmed = true, NomeVisualizzato = "Servizio" };
        Assert.True((await users.CreateAsync(u, PasswordUtente)).Succeeded);
        Assert.True((await users.AddToRoleAsync(u, Ruoli.User)).Succeeded);
        return (u.Id, email);
    }

    /// <summary>Crea una chiave come Admin e restituisce id e token (il token esce solo qui).</summary>
    private async Task<(int Id, string Token)> CreaChiaveAsync(string utenteId, bool soloLettura = false, string nome = "Servizio test")
    {
        var admin = await App.ClientAsync();
        var r = await admin.PostJsonAsync("/api/admin/chiavi-api", new { nome, utenteId, soloLettura });
        return (r.GetProperty("chiave").GetProperty("id").GetInt32(), r.GetProperty("token").GetString()!);
    }

    private ApiClient ClienteConChiave(string token)
    {
        var http = App.CreateClient();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return new ApiClient(http);
    }

    [Fact]
    public async Task ChiaveValida_NonVedeRecordAltrui()
    {
        var (utenteId, _) = await CreaUtenteAsync();
        var (_, token) = await CreaChiaveAsync(utenteId);
        var admin = await App.ClientAsync();
        var id = await admin.CreaAziendaAsync(Nome("ChiaveAltrui"));

        var servizio = ClienteConChiave(token);
        Assert.Equal(HttpStatusCode.NotFound, (await servizio.GetAsync($"/api/v1/aziende/{id}")).StatusCode);
    }

    [Fact]
    public async Task ChiaveValida_CreaRecordDiCuiEPropriataria()
    {
        var (utenteId, _) = await CreaUtenteAsync();
        var (_, token) = await CreaChiaveAsync(utenteId);
        var servizio = ClienteConChiave(token);
        var nome = Nome("ChiaveCrea");

        var r = await servizio.PostAsync("/api/v1/aziende", new { campi = new { ragioneSociale = nome } });
        await ApiClient.Ok(r);
        var id = (await r.Content.ReadFromJsonAsync<JsonElement>(TestApp.Json)).GetProperty("id").GetInt32();

        var proprietario = App.WithDb(db => db.Aziende.IgnoreQueryFilters().Where(a => a.Id == id).Select(a => a.ProprietarioId).Single());
        Assert.Equal(utenteId, proprietario);
    }

    [Fact]
    public async Task ChiaveNonValida_401()
    {
        var servizio = ClienteConChiave("ak_00000000_segretoinventato");
        Assert.Equal(HttpStatusCode.Unauthorized, (await servizio.GetAsync("/api/v1/aziende/1")).StatusCode);
    }

    [Fact]
    public async Task ChiaveConSegretoSbagliato_401()
    {
        var (utenteId, token) = await CreaChiaveAsync((await CreaUtenteAsync()).Id);
        var parti = token.Split('_', 3);
        var manomessa = $"{parti[0]}_{parti[1]}_{parti[2][..^2]}xx";
        Assert.Equal(HttpStatusCode.Unauthorized, (await ClienteConChiave(manomessa).GetAsync("/api/v1/aziende/1")).StatusCode);
    }

    [Fact]
    public async Task ChiaveSuRotteInterne_401()
    {
        var (utenteId, _) = await CreaUtenteAsync();
        var (_, token) = await CreaChiaveAsync(utenteId);
        var servizio = ClienteConChiave(token);

        Assert.Equal(HttpStatusCode.Unauthorized, (await servizio.GetAsync("/api/aziende/1")).StatusCode);
    }

    [Fact]
    public async Task ChiaveDisattivata_401()
    {
        var (utenteId, _) = await CreaUtenteAsync();
        var (id, token) = await CreaChiaveAsync(utenteId);
        var servizio = ClienteConChiave(token);
        Assert.Equal(HttpStatusCode.NotFound, (await servizio.GetAsync("/api/v1/aziende/1")).StatusCode);

        var admin = await App.ClientAsync();
        await ApiClient.Ok(await admin.PutAsync($"/api/admin/chiavi-api/{id}", new { attiva = false }));
        Assert.Equal(HttpStatusCode.Unauthorized, (await servizio.GetAsync("/api/v1/aziende/1")).StatusCode);
    }

    [Fact]
    public async Task UtenteDisattivato_RendeInutilizzabileLaChiave()
    {
        var (utenteId, email) = await CreaUtenteAsync();
        var (_, token) = await CreaChiaveAsync(utenteId);
        App.WithDb<int>(db =>
        {
            db.Users.Single(x => x.Id == utenteId).Attivo = false;
            return db.SaveChanges();
        });

        Assert.Equal(HttpStatusCode.Unauthorized, (await ClienteConChiave(token).GetAsync("/api/v1/aziende/1")).StatusCode);
    }

    [Fact]
    public async Task ChiaveCancellaContatto_SoloSeModificabile()
    {
        var (utenteId, _) = await CreaUtenteAsync();
        var (_, token) = await CreaChiaveAsync(utenteId);
        var (_, tokenLettura) = await CreaChiaveAsync(utenteId, soloLettura: true);
        var servizio = ClienteConChiave(token);
        var r = await servizio.PostAsync("/api/v1/aziende", new { campi = new { ragioneSociale = Nome("CancContatto") } });
        var aziendaId = (await r.Content.ReadFromJsonAsync<JsonElement>(TestApp.Json)).GetProperty("id").GetInt32();
        var admin = await App.ClientAsync();
        var contattoId = await admin.CreaContattoAsync(aziendaId, "How you are connected");
        var altrui = await admin.CreaContattoAsync(await admin.CreaAziendaAsync(Nome("CancAltrui")), "Mario Rossi");

        Assert.Equal(HttpStatusCode.Forbidden, (await ClienteConChiave(tokenLettura).DeleteAsync($"/api/v1/contatti/{contattoId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await servizio.DeleteAsync($"/api/v1/contatti/{altrui}")).StatusCode);
        var cancellato = await servizio.DeleteAsync($"/api/v1/contatti/{contattoId}");
        Assert.Equal(HttpStatusCode.OK, cancellato.StatusCode);
        Assert.True((await cancellato.Content.ReadFromJsonAsync<JsonElement>(TestApp.Json)).GetProperty("cancellato").GetBoolean());
        Assert.False(App.WithDb(db => db.Contatti.IgnoreQueryFilters().Any(c => c.Id == contattoId)));
        Assert.True(App.WithDb(db => db.Contatti.IgnoreQueryFilters().Any(c => c.Id == altrui)));
        Assert.Equal(HttpStatusCode.NotFound, (await servizio.DeleteAsync($"/api/v1/contatti/{contattoId}")).StatusCode);
    }

    [Fact]
    public async Task ChiaveSolaLettura_NonScrive_403()
    {
        var (utenteId, _) = await CreaUtenteAsync();
        var (_, token) = await CreaChiaveAsync(utenteId, soloLettura: true);
        var servizio = ClienteConChiave(token);

        var r = await servizio.PostAsync("/api/v1/aziende", new { campi = new { ragioneSociale = Nome("SolaLett") } });
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task ChiaveConScritturaSenzaTokenCsrf_Funziona()
    {
        var (utenteId, _) = await CreaUtenteAsync();
        var (_, token) = await CreaChiaveAsync(utenteId);
        var servizio = ClienteConChiave(token);

        var r = await servizio.PostAsync("/api/v1/aziende", new { campi = new { ragioneSociale = Nome("SenzaCsrf") } });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
    }

    [Fact]
    public async Task ModificheConChiave_RestanoNelloStoricoConLaChiave()
    {
        var (utenteId, _) = await CreaUtenteAsync();
        var (chiaveId, token) = await CreaChiaveAsync(utenteId);
        var servizio = ClienteConChiave(token);
        var nome = Nome("StoricoChiave");
        var created = await (await servizio.PostAsync("/api/v1/aziende", new { campi = new { ragioneSociale = nome } })).Content.ReadFromJsonAsync<JsonElement>(TestApp.Json);
        var id = created.GetProperty("id").GetInt32();

        var origine = App.WithDb(db => db.Storico.Where(s => s.AziendaId == id).Select(s => new { s.Origine, s.OrigineId }).First());
        Assert.Equal(Origine.Api, origine.Origine);
        Assert.Equal(chiaveId, origine.OrigineId);
    }

    [Fact]
    public async Task ElencoChiavi_NonRiveLaChiaveCompleta()
    {
        var (utenteId, _) = await CreaUtenteAsync();
        var (_, token) = await CreaChiaveAsync(utenteId, nome: "Elenco segreto");
        var admin = await App.ClientAsync();

        var lista = await admin.GetAsync("/api/admin/chiavi-api");
        var testo = await lista.Content.ReadAsStringAsync();
        Assert.DoesNotContain(token, testo);
        Assert.DoesNotContain("\"token\"", testo);
    }

    [Fact]
    public async Task ChiaviApi_ReseSoloAdmin()
    {
        var (utenteId, _) = await CreaUtenteAsync();
        var (_, token) = await CreaChiaveAsync(utenteId);
        var utente = await App.ClientAsync(email: null);

        Assert.Equal(HttpStatusCode.Unauthorized, (await utente.GetAsync("/api/admin/chiavi-api")).StatusCode);
    }

    [Fact]
    public async Task OpenApi_DocumentaSoloV1_ConSchemaChiave()
    {
        var r = await App.CreateClient().GetAsync("/api/v1/openapi.json");
        await ApiClient.Ok(r);
        var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;

        var percorsi = doc.GetProperty("paths").EnumerateObject().Select(p => p.Name).ToList();
        Assert.Contains("/api/v1/aziende/{id}", percorsi);
        Assert.Contains("/api/v1/contatti/{id}", percorsi);
        Assert.DoesNotContain(percorsi, p => !p.StartsWith("/api/v1/"));
        Assert.StartsWith("3.0.", doc.GetProperty("openapi").GetString());
        Assert.True(doc.GetProperty("components").GetProperty("securitySchemes").TryGetProperty("ChiaveApi", out _));
        Assert.True(doc.TryGetProperty("security", out _));

        foreach (var path in doc.GetProperty("paths").EnumerateObject())
        foreach (var operation in path.Value.EnumerateObject())
        {
            if (operation.Name is not ("get" or "post" or "put" or "patch" or "delete")) continue;
            var operationId = operation.Value.GetProperty("operationId").GetString();
            Assert.Matches("^[A-Za-z][A-Za-z0-9_]*$", operationId!);
            var response = operation.Value.GetProperty("responses").GetProperty("200");
            Assert.True(response.GetProperty("content").GetProperty("application/json")
                .GetProperty("schema").TryGetProperty("$ref", out _));
        }

        AssertOpenApi30(doc);
    }

    private static void AssertOpenApi30(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            Assert.False(value.TryGetProperty("$schema", out _));
            if (value.TryGetProperty("type", out var type)) Assert.NotEqual(JsonValueKind.Array, type.ValueKind);
            foreach (var property in value.EnumerateObject()) AssertOpenApi30(property.Value);
        }
        else if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in value.EnumerateArray()) AssertOpenApi30(item);
        }
    }
}
