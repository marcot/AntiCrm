using System.Net;
using System.Net.Http.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Arricchimento;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

public sealed class ImportEmailEscluseTests(TestApp app) : ApiTest(app)
{
    private async Task<ApiClient> UtenteAsync()
    {
        var email = $"import-email-{Guid.NewGuid():N}@test.local";
        using var scope = App.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var user = new AppUser { UserName = email, Email = email, EmailConfirmed = true, NomeVisualizzato = "Utente" };
        Assert.True((await users.CreateAsync(user, "password-utente-123")).Succeeded);
        Assert.True((await users.AddToRoleAsync(user, Ruoli.User)).Succeeded);
        return await App.ClientAsync(email, "password-utente-123");
    }

    [Fact]
    public async Task ImportaCsv_SvuotaEMarcaLeEmailTrovateESegnalaLeAltre()
    {
        var admin = await App.ClientAsync();
        var email = $"import-{Guid.NewGuid():N}@example.com";
        var azienda = await admin.CreaAziendaAsync($"Import email {Guid.NewGuid():N}");
        var contatto = await admin.CreaContattoAsync(azienda, "Mario Rossi", new() { ["email"] = email });

        var csv = $"email\n  {email.ToUpperInvariant()}  \nmissing-{Guid.NewGuid():N}@example.com\nnon-una-email\n";
        var risultato = await admin.PostJsonAsync("/api/admin/esclusioni-email/import", new { csv });

        Assert.Equal(2, risultato.GetProperty("lette").GetInt32());
        Assert.Equal(1, risultato.GetProperty("corrispondenze").GetInt32());
        Assert.Equal(1, risultato.GetProperty("nonTrovate").GetInt32());
        Assert.Equal(1, risultato.GetProperty("errori").GetArrayLength());
        Assert.Contains("missing-", risultato.GetProperty("emailNonTrovate").EnumerateArray().Single().GetString());

        var dettaglio = await admin.GetJsonAsync($"/api/contatti/{contatto}");
        Assert.Equal(0, dettaglio.GetProperty("campi").GetProperty("email").GetString()?.Length ?? 0);
        Assert.Contains(email, dettaglio.GetProperty("emailEscluse").EnumerateArray().Select(x => x.GetString()), StringComparer.OrdinalIgnoreCase);
        Assert.True(App.WithDb(db => db.Proposte.Any(p => p.Entita == EntitaTipo.Contatto && p.EntitaId == contatto
            && p.Tipo == CampiSpeciali.TipoEsclusioneEmailManuale && p.Stato == StatoProposta.Rifiutata)));
    }

    [Fact]
    public async Task ImportaEmailEscluse_RestaRiservatoAgliAdmin()
    {
        var client = await UtenteAsync();
        var response = await client.PostAsync("/api/admin/esclusioni-email/import", new { csv = "email\na@example.com" });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
