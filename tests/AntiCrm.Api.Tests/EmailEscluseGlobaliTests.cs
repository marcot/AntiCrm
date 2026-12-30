using System.Net;
using System.Text.Json;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Arricchimento;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

public sealed class EmailEscluseGlobaliTests(TestApp app) : ApiTest(app)
{
    private const string PasswordUtente = "password-utente-123";

    private async Task<ApiClient> UtenteAsync()
    {
        var email = $"global-email-user-{Guid.NewGuid():N}@test.local";
        using var scope = App.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var user = new AppUser { UserName = email, Email = email, EmailConfirmed = true, NomeVisualizzato = "Utente" };
        Assert.True((await users.CreateAsync(user, PasswordUtente)).Succeeded);
        Assert.True((await users.AddToRoleAsync(user, Ruoli.User)).Succeeded);
        return await App.ClientAsync(email, PasswordUtente);
    }

    [Fact]
    public async Task Admin_ElencaLeEmailEscluseConContattoDataEUtenteERicerca()
    {
        var admin = await App.ClientAsync();
        var email = $"global-{Guid.NewGuid():N}@example.com";
        var aziendaNome = $"Azienda globale {Guid.NewGuid():N}";
        var azienda = await admin.CreaAziendaAsync(aziendaNome);
        var contatto = await admin.CreaContattoAsync(azienda, "Mario Globale", new() { ["email"] = email });
        var dettaglio = await admin.GetJsonAsync($"/api/contatti/{contatto}");

        await ApiClient.Ok(await admin.PostAsync($"/api/contatti/{contatto}/email-escludi", new
        {
            version = dettaglio.GetProperty("version").GetInt32(),
        }));

        var risposta = await admin.GetJsonAsync($"/api/admin/esclusioni-email?q={Uri.EscapeDataString(email)}&page=1&pageSize=10");
        Assert.Equal(1, risposta.GetProperty("totale").GetInt32());
        var riga = risposta.GetProperty("righe").EnumerateArray().Single();
        Assert.Equal(email, riga.GetProperty("email").GetString());
        Assert.Equal(contatto, riga.GetProperty("contattoId").GetInt32());
        Assert.Equal("Mario", riga.GetProperty("contattoNome").GetString());
        Assert.Equal("Globale", riga.GetProperty("contattoCognome").GetString());
        Assert.Equal(aziendaNome, riga.GetProperty("azienda").GetString());
        Assert.False(string.IsNullOrWhiteSpace(riga.GetProperty("decisaIl").GetString()));
        Assert.Equal("Amministratore", riga.GetProperty("decisaDa").GetString());
    }

    [Fact]
    public async Task Utente_NonAdmin_NonLeggeLElencoGlobale()
    {
        var utente = await UtenteAsync();

        var risposta = await utente.GetAsync("/api/admin/esclusioni-email");

        Assert.Equal(HttpStatusCode.Forbidden, risposta.StatusCode);
    }

    [Fact]
    public async Task ElencoGlobale_RispettaPaginazioneESegnalailTotale()
    {
        var admin = await App.ClientAsync();
        var prefisso = $"pagina-{Guid.NewGuid():N}";
        var azienda = await admin.CreaAziendaAsync($"Paginazione globale {Guid.NewGuid():N}");

        foreach (var nome in new[] { "Uno", "Due" })
        {
            var email = $"{prefisso}-{nome.ToLowerInvariant()}@example.com";
            var contatto = await admin.CreaContattoAsync(azienda, nome, new() { ["email"] = email });
            var dettaglio = await admin.GetJsonAsync($"/api/contatti/{contatto}");
            await ApiClient.Ok(await admin.PostAsync($"/api/contatti/{contatto}/email-escludi", new
            {
                version = dettaglio.GetProperty("version").GetInt32(),
            }));
        }

        var risposta = await admin.GetJsonAsync($"/api/admin/esclusioni-email?q={Uri.EscapeDataString(prefisso)}&page=2&pageSize=1");
        Assert.Equal(2, risposta.GetProperty("totale").GetInt32());
        Assert.Single(risposta.GetProperty("righe").EnumerateArray());
    }

    [Fact]
    public async Task Admin_PuoCancellareLEsclusioneSenzaRipristinareLEmailAttiva()
    {
        var admin = await App.ClientAsync();
        var email = $"cancella-esclusione-{Guid.NewGuid():N}@example.com";
        var azienda = await admin.CreaAziendaAsync($"Cancellazione esclusione {Guid.NewGuid():N}");
        var contatto = await admin.CreaContattoAsync(azienda, "Mario Da Cancellare", new() { ["email"] = email });
        var dettaglio = await admin.GetJsonAsync($"/api/contatti/{contatto}");

        await ApiClient.Ok(await admin.PostAsync($"/api/contatti/{contatto}/email-escludi", new
        {
            version = dettaglio.GetProperty("version").GetInt32(),
        }));

        var elenco = await admin.GetJsonAsync($"/api/admin/esclusioni-email?q={Uri.EscapeDataString(email)}");
        var id = elenco.GetProperty("righe").EnumerateArray().Single().GetProperty("id").GetInt64();
        var cancellazione = await admin.DeleteAsync($"/api/admin/esclusioni-email/{id}");

        Assert.Equal(HttpStatusCode.NoContent, cancellazione.StatusCode);
        var dopo = await admin.GetJsonAsync($"/api/contatti/{contatto}");
        Assert.Empty(dopo.GetProperty("emailEscluse").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, dopo.GetProperty("campi").GetProperty("email").ValueKind);
    }
}
