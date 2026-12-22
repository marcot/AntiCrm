using System.Net;
using AntiCrm.Api.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

/// <summary>
/// L'anteprima di una formula (fase 7, sicurezza di campo) si compila sul catalogo del ruolo di chi scrive:
/// un campo nascosto non deve comparire né come valore né come errore che ne rivela l'esistenza.
/// </summary>
public class CompilaSicurezzaTests(TestApp app) : ApiTest(app)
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
    public async Task Compila_CampoNascostoNonCompilaPerIlRuolo_MaPerAdminSi()
    {
        var admin = await App.ClientAsync();
        await admin.PutAsync("/api/admin/object-manager/oggetti/azienda/permessi-campo",
            new[] { new { chiave = "fatturato", ruolo = Ruoli.User, livello = LivelloCampo.Nascosto } });
        try
        {
            var u = await UtenteAsync();
            var r = await u.PostAsync("/api/campi-calcolati/compila", new { entita = "Azienda", tipo = "Numero", espressione = "[fatturato] * 2" });
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);

            var ok = await admin.PostAsync("/api/campi-calcolati/compila", new { entita = "Azienda", tipo = "Numero", espressione = "[fatturato] * 2" });
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        }
        finally
        {
            await admin.PutAsync("/api/admin/object-manager/oggetti/azienda/permessi-campo",
                new[] { new { chiave = "fatturato", ruolo = Ruoli.User, livello = LivelloCampo.Modifica } });
        }
    }

    [Fact]
    public async Task ContattoPrincipaleEGdpr_RichiedonoIlPermessoSulCampo()
    {
        var admin = await App.ClientAsync();
        var u = await UtenteAsync();
        var aziendaId = await u.CreaAziendaAsync("Principale " + Guid.NewGuid().ToString("N")[..8], new());
        var contattoId = await u.CreaContattoAsync(aziendaId, "Anna Verdi", new() { ["email"] = "anna@example.test" });
        try
        {
            await admin.PutAsync("/api/admin/object-manager/oggetti/contatto/permessi-campo",
                new[] { new { chiave = "principale", ruolo = Ruoli.User, livello = LivelloCampo.SolaLettura } });
            var principale = await u.PostAsync($"/api/contatti/{contattoId}/principale", new { });
            Assert.Equal(HttpStatusCode.Forbidden, principale.StatusCode);

            await admin.PutAsync("/api/admin/object-manager/oggetti/contatto/permessi-campo",
                new[] { new { chiave = "principale", ruolo = Ruoli.User, livello = LivelloCampo.Modifica }, new { chiave = "email", ruolo = Ruoli.User, livello = LivelloCampo.SolaLettura } });
            var gdpr = await u.PostAsync($"/api/contatti/{contattoId}/cancella-gdpr", new { });
            Assert.Equal(HttpStatusCode.Forbidden, gdpr.StatusCode);
        }
        finally
        {
            await admin.PutAsync("/api/admin/object-manager/oggetti/contatto/permessi-campo",
                new[] { new { chiave = "email", ruolo = Ruoli.User, livello = LivelloCampo.Modifica } });
        }
    }
}
