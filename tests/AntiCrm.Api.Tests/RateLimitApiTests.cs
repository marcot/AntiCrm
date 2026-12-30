using System.Net;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AntiCrm.Api.Tests;

/// <summary>
/// Limite globale API: per utente autenticato, per IP se anonimo.
/// Con il limite a 20/min le partizioni non si esauriscono mai «di scatto» tra i test, e una raffica
/// dell'utente autenticato lo scatta comunque.
/// </summary>
public sealed class ApiLimitataApp : TestApp
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("ANTICRM_API_RATE_LIMIT", "20");
    }
}

public class RateLimitApiTests(ApiLimitataApp app) : IClassFixture<ApiLimitataApp>
{
    private const string PasswordUtente = "password-utente-123";

    private async Task<ApiClient> UtenteAsync()
    {
        var email = $"user{Guid.NewGuid():N}@test.local";
        using var scope = app.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var user = new AppUser { UserName = email, Email = email, EmailConfirmed = true, NomeVisualizzato = "Utente" };
        Assert.True((await users.CreateAsync(user, PasswordUtente)).Succeeded);
        Assert.True((await users.AddToRoleAsync(user, Ruoli.User)).Succeeded);
        return await app.ClientAsync(email, PasswordUtente);
    }

    [Fact]
    public async Task La_partizione_ripristina_i_permessi_alla_finestra_successiva()
    {
        using var limite = new FinestraPerPartizione(_ => "utente:1", 1, TimeSpan.FromMilliseconds(20));
        var contesto = new DefaultHttpContext();

        using var prima = limite.AttemptAcquire(contesto, 1);
        using var esaurita = limite.AttemptAcquire(contesto, 1);
        Assert.True(prima.IsAcquired);
        Assert.False(esaurita.IsAcquired);

        await Task.Delay(100);

        using var rinnovata = limite.AttemptAcquire(contesto, 1);
        Assert.True(rinnovata.IsAcquired);
    }

    [Fact]
    public async Task Un_utente_autenticato_oltre_il_limite_riceve_429()
    {
        var client = await UtenteAsync();
        var codici = new List<HttpStatusCode>();
        for (var i = 0; i < 28; i++)                       // 20 permessi al minuto: la raffica deve scattare il limite
            codici.Add((await client.GetAsync("/api/cruscotto")).StatusCode);
        Assert.Contains(HttpStatusCode.TooManyRequests, codici);
        Assert.DoesNotContain(HttpStatusCode.InternalServerError, codici);
    }

    [Fact]
    public async Task Un_amministratore_non_e_soggetto_al_limite_globale()
    {
        var client = await app.ClientAsync();
        var codici = new List<HttpStatusCode>();
        for (var i = 0; i < 28; i++)
            codici.Add((await client.GetAsync("/api/cruscotto")).StatusCode);
        Assert.DoesNotContain(HttpStatusCode.TooManyRequests, codici);
        Assert.DoesNotContain(HttpStatusCode.InternalServerError, codici);
    }

    [Fact]
    public async Task Senza_sessione_la_richiesta_riceve_401_prima_del_limite()
    {
        // Regressione sull'ordine della pipeline: con l'autenticazione prima del rate limiter,
        // una richiesta senza cookie non viene confusa con un 429 mentre il budget è disponibile.
        var anon = app.CreateClient();
        var r = await anon.GetAsync("/api/cruscotto");
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }
}
