using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.BlackList;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

public sealed class BlackListSicurezzaTests(TestApp app) : ApiTest(app)
{
    private const string PasswordUtente = "password-utente-123";

    private async Task<ApiClient> UtenteAsync()
    {
        var email = $"bl-user{Guid.NewGuid():N}@test.local";
        using var scope = App.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var u = new AppUser { UserName = email, Email = email, EmailConfirmed = true, NomeVisualizzato = "Utente" };
        Assert.True((await users.CreateAsync(u, PasswordUtente)).Succeeded);
        Assert.True((await users.AddToRoleAsync(u, Ruoli.User)).Succeeded);
        return await App.ClientAsync(email, PasswordUtente);
    }

    [Fact]
    public async Task Record_NonVisibile_DaNotFound()
    {
        var admin = await App.ClientAsync();
        var az = await admin.CreaAziendaAsync($"Invis {Guid.NewGuid():N}");
        var contatto = await admin.CreaContattoAsync(az, "Nina Verde", new() { ["email"] = $"inv-{Guid.NewGuid():N}@example.com" });
        var utente = await UtenteAsync();
        var risposta = await utente.PostAsync($"/api/contatti/{contatto}/black-list", new { motivo = "Cliente" });
        Assert.Equal(System.Net.HttpStatusCode.NotFound, risposta.StatusCode);
    }

    [Fact]
    public async Task Utente_NonSovrascriveUnOptOut_NeLeggeIlValore()
    {
        var utente = await UtenteAsync();
        var email = $"optout-{Guid.NewGuid():N}@example.com";
        var az = await utente.CreaAziendaAsync($"Sec {Guid.NewGuid():N}");
        var contatto = await utente.CreaContattoAsync(az, "Nina Oro", new() { ["email"] = email });
        App.WithDb(db =>
        {
            new BlackListService(db, App.BlackListKey).AggiungiOptOutAsync(email, OrigineBlackList.Manuale).GetAwaiter().GetResult();
            return 0;
        });

        var risposta = await utente.PostJsonAsync($"/api/contatti/{contatto}/black-list", new { motivo = "Cliente", note = "x" });
        Assert.False(risposta.TryGetProperty("valore", out _));
        Assert.False(risposta.TryGetProperty("motivo", out _));

        var voce = App.WithDb(db => db.BlackList.Single(x => x.ContattoId == contatto && x.RimossaIl == null));
        Assert.Equal(MotivoBlackList.Cliente, voce.Motivo);
        Assert.True(App.WithDb(db => db.EsclusioniGdpr.Any(x => x.RimossaIl == null && x.Livello == LivelloBlackList.Contatto)));
    }
}
