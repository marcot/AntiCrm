using System.Text.Json;
using System.Net;
using AntiCrm.Api.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

/// <summary>
/// Opportunità come record di sistema (fase 7): un'opportunità è visibile e modificabile solo a chi la possiede o a chi
/// è stato condiviso, e i campi che il ruolo non può leggere non escono.
/// </summary>
public class OpportunitaSicurezzaTests(TestApp app) : ApiTest(app)
{
    private const string PasswordUtente = "password-utente-123";

    private async Task<ApiClient> UtenteAsync()
    {
        var email = $"user{Guid.NewGuid():N}@test.local";
        using var scope = App.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var u = new AppUser { UserName = email, Email = email, EmailConfirmed = true, NomeVisualizzato = "Utente" };
        Assert.True((await users.CreateAsync(u, PasswordUtente)).Succeeded);
        Assert.True((await users.AddToRoleAsync(u, Ruoli.User)).Succeeded);
        return await App.ClientAsync(email, PasswordUtente);
    }

    [Fact]
    public async Task AltroUtente_NonVedeNeModificaLOpportunitaAltrui()
    {
        var proprietario = await UtenteAsync();
        var altro = await UtenteAsync();
        var az = await proprietario.CreaAziendaAsync("Opp sicurezza " + Guid.NewGuid().ToString("N")[..8], new());
        var id = (await proprietario.PostJsonAsync("/api/opportunita", new { nome = "Privata", aziendaId = az, valore = 500 })).GetProperty("id").GetInt32();

        Assert.Equal(HttpStatusCode.NotFound, (await altro.GetAsync($"/api/opportunita/{id}")).StatusCode);
        var modifica = await altro.PutAsync($"/api/opportunita/{id}?version=1", new { nome = "Rubata", valore = 1 });
        Assert.Contains(modifica.StatusCode, new[] { HttpStatusCode.NotFound, HttpStatusCode.Forbidden });
        Assert.Equal("Privata", (await proprietario.GetJsonAsync($"/api/opportunita/{id}")).GetProperty("nome").GetString());
    }

    [Fact]
    public async Task CampoNascosto_NonEsceNelDettaglio()
    {
        var admin = await App.ClientAsync();
        var u = await UtenteAsync();
        var az = await u.CreaAziendaAsync("Opp nascosta " + Guid.NewGuid().ToString("N")[..8], new());
        var id = (await u.PostJsonAsync("/api/opportunita", new { nome = "Con probabilità", aziendaId = az, valore = 900, probabilita = 35 })).GetProperty("id").GetInt32();
        await admin.PutAsync("/api/admin/object-manager/oggetti/opportunita/permessi-campo",
            new[] { new { chiave = "custom.probabilita", ruolo = Ruoli.User, livello = LivelloCampo.Nascosto } });
        try
        {
            var perUtente = await u.GetJsonAsync($"/api/opportunita/{id}");
            Assert.Equal(JsonValueKind.Null, perUtente.GetProperty("probabilita").ValueKind);
            Assert.Equal(900, perUtente.GetProperty("valore").GetDecimal());
            var perAdmin = await admin.GetJsonAsync($"/api/opportunita/{id}");
            Assert.Equal(35, perAdmin.GetProperty("probabilita").GetInt32());
        }
        finally
        {
            await admin.PutAsync("/api/admin/object-manager/oggetti/opportunita/permessi-campo",
                new[] { new { chiave = "custom.probabilita", ruolo = Ruoli.User, livello = LivelloCampo.Modifica } });
        }
    }
}
