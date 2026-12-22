using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Web;

namespace AntiCrm.Api.Tests;

public partial class PortabilitaTests(TestApp app) : ApiTest(app)
{
    [Fact]
    public async Task Report_EsportaSenzaId_EReimportaComeCopia()
    {
        var c = await App.ClientAsync();
        var nome = $"Report portabile {Guid.NewGuid():N}";
        var creato = await c.PostJsonAsync("/api/report", new
        {
            nome, condiviso = false,
            definizione = new { radice = new { tipo = "azienda" }, colonne = new[] { new { istanza = "radice", campo = "ragioneSociale" } } },
        });
        var id = creato.GetProperty("id").GetInt32();

        var file = await ScaricaAsync(c, $"/api/report/{id}/esporta");
        Assert.Equal("anticrm.report", file.GetProperty("formato").GetString());
        Assert.Equal(1, file.GetProperty("versione").GetInt32());
        Assert.Equal(nome, file.GetProperty("nome").GetString());
        Assert.DoesNotContain("oggettoId", file.GetRawText());
        Assert.DoesNotContain("relazioneId", file.GetRawText());

        var importato = await c.PostJsonAsync("/api/report/importa", file);
        // Il nome esiste già: l'import crea una copia, non sovrascrive.
        Assert.Equal(nome + " (importato)", importato.GetProperty("nome").GetString());
        Assert.NotEqual(id, importato.GetProperty("id").GetInt32());
    }

    [Fact]
    public async Task Dashboard_EsportaSenzaIdDeiRecord()
    {
        var c = await App.ClientAsync();
        var nome = $"Dashboard portabile {Guid.NewGuid():N}";
        var creata = await c.PostJsonAsync("/api/dashboard", new
        {
            nome, condivisa = false,
            definizione = new { righe = new[] { new object[] { new { entita = "Azienda", filtro = new { ids = new[] { 1, 2 } }, misure = new[] { new { funzione = "count" } } } } } },
        });
        var id = creata.GetProperty("id").GetInt32();

        var file = await ScaricaAsync(c, $"/api/dashboard/{id}/esporta");
        Assert.Equal("anticrm.dashboard", file.GetProperty("formato").GetString());
        // Gli id di record nei filtri non hanno senso in un altro ambiente.
        Assert.DoesNotContain("\"ids\"", file.GetRawText());

        var importata = await c.PostJsonAsync("/api/dashboard/importa", file);
        Assert.Equal(nome + " (importato)", importata.GetProperty("nome").GetString());
    }

    [Fact]
    public async Task Import_RiferimentoMancante_ElencaTuttiICasiMancanti()
    {
        var c = await App.ClientAsync();
        var busta = new
        {
            formato = "anticrm.report", versione = 1, nome = $"Mancante {Guid.NewGuid():N}",
            definizione = new { radice = new { tipo = "oggetto", oggetto = "oggetto_inesistente_xyz" } },
        };
        var r = await c.PostAsync("/api/report/importa", busta);
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("oggetto_inesistente_xyz", await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Import_FormatoOVersioneSbagliati_RispondeBadRequest()
    {
        var c = await App.ClientAsync();
        var definizione = new { radice = new { tipo = "azienda" }, colonne = Array.Empty<object>() };

        var altroFormato = await c.PostAsync("/api/report/importa", new { formato = "anticrm.dashboard", versione = 1, nome = "x", definizione });
        Assert.Equal(HttpStatusCode.BadRequest, altroFormato.StatusCode);

        var versioneFutura = await c.PostAsync("/api/report/importa", new { formato = "anticrm.report", versione = 99, nome = "x", definizione });
        Assert.Equal(HttpStatusCode.BadRequest, versioneFutura.StatusCode);
    }

    [Fact]
    public async Task Portabilita_RiservataAgliAdmin()
    {
        var admin = await App.ClientAsync();
        var creato = await admin.PostJsonAsync("/api/report", new
        {
            nome = $"Riservato {Guid.NewGuid():N}", condiviso = true,
            definizione = new { radice = new { tipo = "azienda" }, colonne = new[] { new { istanza = "radice", campo = "ragioneSociale" } } },
        });
        var id = creato.GetProperty("id").GetInt32();

        var (utente, _) = await CreaUtenteAsync(admin);
        Assert.Equal(HttpStatusCode.Forbidden, (await utente.GetAsync($"/api/report/{id}/esporta")).StatusCode);
        var busta = new { formato = "anticrm.report", versione = 1, nome = "x", definizione = new { radice = new { tipo = "azienda" } } };
        Assert.Equal(HttpStatusCode.Forbidden, (await utente.PostAsync("/api/report/importa", busta)).StatusCode);
    }

    private static async Task<JsonElement> ScaricaAsync(ApiClient c, string url)
    {
        var r = await c.Http.GetAsync(url);
        r.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();
    }

    private async Task<(ApiClient Client, string Email)> CreaUtenteAsync(ApiClient admin)
    {
        var email = $"port-{Guid.NewGuid():N}@test.local";
        await ApiClient.Ok(await admin.PostAsync("/api/users", new { email, nome = "Utente di prova", ruolo = "User" }));
        var (_, token) = EstraiLink(App.Mail.Sent.Last(m => m.To == email).Text);
        var anon = await App.ClientAsync(email: null);
        await ApiClient.Ok(await anon.PostAsync("/api/auth/reset-password", new { email, token, password = "password-port-123" }));
        return (await App.ClientAsync(email, "password-port-123"), email);
    }

    private static (string Email, string Token) EstraiLink(string text)
    {
        var url = LinkRegex().Match(text).Value;
        var q = HttpUtility.ParseQueryString(new Uri(url).Query);
        return (q["email"]!, q["token"]!);
    }

    [GeneratedRegex(@"http://test\.local/app/reset-password\S+")] private static partial Regex LinkRegex();
}
