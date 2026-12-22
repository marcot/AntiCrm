using System.Net;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Sicurezza;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

/// <summary>Cancellazione dalla selezione delle viste: stesse regole della singola, applicate a tutta la selezione.</summary>
public class CancellazioneMassivaTests(TestApp app) : ApiTest(app)
{
    private const string PasswordUtente = "password-utente-123";

    private async Task<(ApiClient Client, string Id)> UtenteAsync()
    {
        var email = $"massa{Guid.NewGuid():N}@test.local";
        using var scope = App.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var u = new AppUser { UserName = email, Email = email, EmailConfirmed = true, NomeVisualizzato = "Utente" };
        Assert.True((await users.CreateAsync(u, PasswordUtente)).Succeeded);
        Assert.True((await users.AddToRoleAsync(u, Ruoli.User)).Succeeded);
        return (await App.ClientAsync(email, PasswordUtente), u.Id);
    }

    private static string Nome(string prefisso) => $"{prefisso} {Guid.NewGuid():N}"[..24];

    private async Task<int> NuovoOggettoAsync(ApiClient admin) =>
        (await admin.PostJsonAsync("/api/admin/oggetti", new { name = $"massa_{Guid.NewGuid():N}"[..20], nome = "Pratica", plurale = "Pratiche", attivo = true }))
            .GetProperty("id").GetInt32();

    private static async Task<int> NuovoRecordAsync(ApiClient c, int tipo, string nome) =>
        (await c.PostJsonAsync($"/api/oggetti/{tipo}/records", new { campi = new { nome } })).GetProperty("id").GetInt32();

    [Fact]
    public async Task Aziende_LAdminEliminaLaSelezioneConIContatti()
    {
        var c = await App.ClientAsync();
        var uno = await c.CreaAziendaAsync(Nome("Massa uno"));
        var due = await c.CreaAziendaAsync(Nome("Massa due"));
        var tre = await c.CreaAziendaAsync(Nome("Massa tre"));
        var contatto = await c.CreaContattoAsync(uno, "Mario Rossi");

        var esito = await c.PostJsonAsync("/api/aziende/cancella-massa", new { selezione = new { ids = new[] { uno, due } } });

        Assert.Equal(2, esito.GetProperty("eliminati").GetInt32());
        Assert.Equal(1, esito.GetProperty("contattiEliminati").GetInt32());
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/api/aziende/{uno}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/api/aziende/{due}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/api/contatti/{contatto}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync($"/api/aziende/{tre}")).StatusCode);
        Assert.True(App.WithDb(db => db.Storico.Count(x => x.Entita == "Azienda" && x.EntitaId == uno)) > 0);
    }

    [Fact]
    public async Task Aziende_UnUtenteNonAdminNonPuoEliminare()
    {
        var (utente, _) = await UtenteAsync();
        var propria = await utente.CreaAziendaAsync(Nome("Massa propria"));

        var r = await utente.PostAsync("/api/aziende/cancella-massa", new { selezione = new { ids = new[] { propria } } });

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await utente.GetAsync($"/api/aziende/{propria}")).StatusCode);
    }

    [Fact]
    public async Task Oggetti_EliminaSoloLaSelezione_AncheDaQuery()
    {
        var admin = await App.ClientAsync();
        var tipo = await NuovoOggettoAsync(admin);
        var marcatore = Guid.NewGuid().ToString("N")[..10];
        var uno = await NuovoRecordAsync(admin, tipo, $"Uno {marcatore}");
        var due = await NuovoRecordAsync(admin, tipo, $"Due {marcatore}");
        var resta = await NuovoRecordAsync(admin, tipo, "Resta");

        var perId = await admin.PostJsonAsync($"/api/oggetti/{tipo}/records/cancella-massa", new { selezione = new { ids = new[] { uno } } });
        Assert.Equal(1, perId.GetProperty("eliminati").GetInt32());

        var perQuery = await admin.PostJsonAsync($"/api/oggetti/{tipo}/records/cancella-massa", new
        {
            selezione = new
            {
                query = new
                {
                    filters = new[] { new { field = "titolo", op = "contains", value = marcatore } },
                    columns = Array.Empty<string>(),
                },
            },
        });
        Assert.Equal(1, perQuery.GetProperty("eliminati").GetInt32());

        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/oggetti/{tipo}/records/{uno}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/oggetti/{tipo}/records/{due}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"/api/oggetti/{tipo}/records/{resta}")).StatusCode);
    }

    [Fact]
    public async Task Oggetti_UnRecordSoloInLettura_BloccaTuttaLaSelezione()
    {
        var admin = await App.ClientAsync();
        var tipo = await NuovoOggettoAsync(admin);
        var (utente, uid) = await UtenteAsync();
        var proprio = await NuovoRecordAsync(utente, tipo, "Proprio");
        var condiviso = await NuovoRecordAsync(admin, tipo, "Condiviso in lettura");
        App.WithDb(db => db.Database.ExecuteSqlInterpolated(
            $"INSERT INTO CondivisioneRecord (Entita, RecordId, UtenteId, Diritto, CreatedAt, CreatedBy, UpdatedAt) VALUES ('oggetto', {condiviso}, {uid}, 'Lettura', datetime('now'), 'test', datetime('now'))"));

        var r = await utente.PostAsync($"/api/oggetti/{tipo}/records/cancella-massa", new { selezione = new { ids = new[] { proprio, condiviso } } });

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await utente.GetAsync($"/api/oggetti/{tipo}/records/{proprio}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"/api/oggetti/{tipo}/records/{condiviso}")).StatusCode);
    }
}
