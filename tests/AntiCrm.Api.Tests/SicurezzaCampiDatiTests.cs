using System.Net;
using System.Text.Json;
using AntiCrm.Api.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

/// <summary>
/// Sicurezza di campo (fase 7, punto 3) sui dati che escono dalle ricerche, dallo storico e dalla sintesi dei contatti:
/// un valore o un flag nascosto al ruolo non deve essere né trovato né riportato.
/// </summary>
public class SicurezzaCampiDatiTests(TestApp app) : ApiTest(app)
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

    private static async Task Permesso(ApiClient admin, string oggetto, string chiave, string livello) =>
        await admin.PutAsync($"/api/admin/object-manager/oggetti/{oggetto}/permessi-campo",
            new[] { new { chiave, ruolo = Ruoli.User, livello } });

    private static async Task<long> Trovate(ApiClient c, string q) =>
        (await c.PostJsonAsync("/api/aziende/query", new { q, columns = new[] { "ragioneSociale" }, page = 1, pageSize = 50 }))
            .GetProperty("total").GetInt64();

    [Fact]
    public async Task Ricerca_UnValoreNascostoNonSiTrova_MaIlNomeSi()
    {
        var admin = await App.ClientAsync();
        var u = await UtenteAsync();
        var token = "zeta" + Guid.NewGuid().ToString("N")[..10];
        var segreto = "segreto" + Guid.NewGuid().ToString("N")[..10];
        await u.CreaAziendaAsync("Ditta " + token, new() { ["note"] = segreto });
        try
        {
            Assert.Equal(1, await Trovate(u, token));
            Assert.Equal(1, await Trovate(u, segreto));

            await Permesso(admin, "azienda", "note", LivelloCampo.Nascosto);
            Assert.Equal(1, await Trovate(u, token));
            Assert.Equal(0, await Trovate(u, segreto));
            Assert.Equal(1, await Trovate(admin, segreto));
        }
        finally
        {
            await Permesso(admin, "azienda", "note", LivelloCampo.Modifica);
        }
    }

    [Fact]
    public async Task Storico_LeModificheAiCampiNascostiNonEscono()
    {
        var admin = await App.ClientAsync();
        var u = await UtenteAsync();
        var id = await u.CreaAziendaAsync("Storico " + Guid.NewGuid().ToString("N")[..8], new() { ["telefono"] = "0110000001" });
        try
        {
            var versione = (await u.GetJsonAsync($"/api/aziende/{id}")).GetProperty("version").GetInt32();
            var put = await u.PutAsync($"/api/aziende/{id}", new { version = versione, campi = new Dictionary<string, string?> { ["telefono"] = "0110000002" } });
            Assert.True(put.IsSuccessStatusCode, await put.Content.ReadAsStringAsync());
            var prima = await u.GetJsonAsync($"/api/aziende/{id}/storico");
            Assert.Contains(prima.GetProperty("rows").EnumerateArray(), r => r.GetProperty("campo").GetString() == "Telefono");

            await Permesso(admin, "azienda", "telefono", LivelloCampo.Nascosto);
            var dopo = await u.GetJsonAsync($"/api/aziende/{id}/storico");
            Assert.DoesNotContain(dopo.GetProperty("rows").EnumerateArray(), r => r.GetProperty("campo").GetString() == "Telefono");
            Assert.DoesNotContain(dopo.GetProperty("campi").EnumerateArray(), c => c.GetString() == "Telefono");

            var perAdmin = await admin.GetJsonAsync($"/api/aziende/{id}/storico");
            Assert.Contains(perAdmin.GetProperty("rows").EnumerateArray(), r => r.GetProperty("campo").GetString() == "Telefono");
        }
        finally
        {
            await Permesso(admin, "azienda", "telefono", LivelloCampo.Modifica);
        }
    }

    [Fact]
    public async Task SintesiContatti_IlFlagNascostoEsceNull()
    {
        var admin = await App.ClientAsync();
        var u = await UtenteAsync();
        var aziendaId = await u.CreaAziendaAsync("Sintesi " + Guid.NewGuid().ToString("N")[..8], new());
        await u.CreaContattoAsync(aziendaId, "Mario Rossi", new() { ["email"] = "mario@example.test" });
        try
        {
            await Permesso(admin, "contatto", "attivo", LivelloCampo.Nascosto);
            var dettaglio = await u.GetJsonAsync($"/api/aziende/{aziendaId}");
            var contatto = dettaglio.GetProperty("contatti").EnumerateArray().Single();
            Assert.Equal(JsonValueKind.Null, contatto.GetProperty("attivo").ValueKind);
            Assert.Equal("mario@example.test", contatto.GetProperty("email").GetString());

            var perAdmin = await admin.GetJsonAsync($"/api/aziende/{aziendaId}");
            Assert.NotEqual(JsonValueKind.Null, perAdmin.GetProperty("contatti").EnumerateArray().Single().GetProperty("attivo").ValueKind);
        }
        finally
        {
            await Permesso(admin, "contatto", "attivo", LivelloCampo.Modifica);
        }
    }
}
