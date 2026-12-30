using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AntiCrm.Api.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

/// <summary>
/// Cancellando un contatto spariscono anche i record che puntano a lui (Attività, Opportunità, Lead, oggetti custom),
/// anche indirettamente; i record estranei restano. Se l'utente non può modificarne uno, non si cancella nulla.
/// </summary>
public class CancellazioneContattoCascataTests(TestApp app) : ApiTest(app)
{
    private const string PasswordUtente = "password-utente-123";

    private static async Task<int> OggettoAsync(ApiClient c, string nome) =>
        (await c.GetJsonAsync("/api/oggetti")).EnumerateArray()
            .Single(o => o.GetProperty("name").GetString() == nome).GetProperty("id").GetInt32();

    private static async Task<int> RelazioneAsync(ApiClient c, int oggettoId, string nome) =>
        (await c.GetJsonAsync("/api/relazioni/schema?tipo=oggetto&oggettoId=" + oggettoId)).EnumerateArray()
            .Single(d => d.GetProperty("name").GetString() == nome).GetProperty("id").GetInt32();

    private static async Task<int> CreaRecordAsync(ApiClient c, int oggettoId, object campi, Dictionary<int, int?> relazioni) =>
        (await c.PostJsonAsync($"/api/oggetti/{oggettoId}/records", new { campi, relazioni })).GetProperty("id").GetInt32();

    private bool Esiste(int recordId) => App.WithDb(db => db.RecordOggetto.IgnoreQueryFilters().Any(r => r.Id == recordId));

    private sealed record Scenario(int Azienda, int Contatto, int Attivita, int Opportunita, int Lead, int AttivitaAzienda);

    /// <summary>Contatto con un'Attività e un'Opportunità; un Lead collegato all'Opportunità; un'Attività solo sull'Azienda.</summary>
    private async Task<Scenario> ScenarioAsync(ApiClient c)
    {
        var azienda = await c.CreaAziendaAsync($"Cascata {Guid.NewGuid():N}");
        var contatto = await c.CreaContattoAsync(azienda, "How you are connected");
        var attivita = await OggettoAsync(c, "attivita");
        var opportunita = await OggettoAsync(c, "opportunita");
        var lead = await OggettoAsync(c, "lead");

        var att = await CreaRecordAsync(c, attivita, new { name = "Email inviata", tipo = "Email", stato = "Inviata" },
            new() { [await RelazioneAsync(c, attivita, "contatto")] = contatto, [await RelazioneAsync(c, attivita, "azienda")] = azienda });
        var opp = await CreaRecordAsync(c, opportunita, new { nome = "Rinnovo" },
            new() { [await RelazioneAsync(c, opportunita, "contatto")] = contatto });
        var ld = await CreaRecordAsync(c, lead, new { nome = "Lead" },
            new() { [await RelazioneAsync(c, lead, "opportunita")] = opp });
        var altra = await CreaRecordAsync(c, attivita, new { name = "Chiamata all'azienda", tipo = "Chiamata", stato = "Da fare" },
            new() { [await RelazioneAsync(c, attivita, "azienda")] = azienda });
        return new Scenario(azienda, contatto, att, opp, ld, altra);
    }

    [Fact]
    public async Task CancellaContatto_CancellaPrimaIRecordCollegatiAncheIndiretti()
    {
        var c = await App.ClientAsync();
        var s = await ScenarioAsync(c);

        Assert.Equal(HttpStatusCode.NoContent, (await c.DeleteAsync($"/api/contatti/{s.Contatto}")).StatusCode);

        Assert.False(App.WithDb(db => db.Contatti.IgnoreQueryFilters().Any(x => x.Id == s.Contatto)));
        Assert.False(Esiste(s.Attivita), "l'attività del contatto va cancellata");
        Assert.False(Esiste(s.Opportunita), "l'opportunità del contatto va cancellata");
        Assert.False(Esiste(s.Lead), "il lead collegato all'opportunità va cancellato");
        Assert.True(Esiste(s.AttivitaAzienda), "l'attività della sola azienda resta");
        Assert.True(App.WithDb(db => db.Aziende.IgnoreQueryFilters().Any(x => x.Id == s.Azienda)));
        Assert.False(App.WithDb(db => db.RelazioniOggetto.Any(x => x.DestinazioneContattoId == s.Contatto
            || x.SorgenteRecordId == s.Attivita || x.SorgenteRecordId == s.Opportunita || x.SorgenteRecordId == s.Lead)));
    }

    [Fact]
    public async Task CancellazioneMassiva_CancellaIRecordCollegati()
    {
        var c = await App.ClientAsync();
        var s = await ScenarioAsync(c);

        // L'attività del contatto condivisa con tutti: la condivisione deve sparire con lei.
        await ApiClient.Ok(await c.PutAsync($"/api/oggetti/{await OggettoAsync(c, "attivita")}/records/{s.Attivita}/condivisioni",
            new { condivisioni = new[] { new { utenteId = (string?)null, tutti = true, diritto = "Lettura" } } }));
        Assert.True(App.WithDb(db => db.CondivisioniRecord.Any(x => x.Entita == "oggetto" && x.RecordId == s.Attivita)));

        var r = await c.PostJsonAsync("/api/contatti/cancella-massa", new { selezione = new { ids = new[] { s.Contatto } } });

        Assert.Equal(1, r.GetProperty("eliminati").GetInt32());
        Assert.Equal(3, r.GetProperty("recordCorrelatiEliminati").GetInt32());
        Assert.False(App.WithDb(db => db.CondivisioniRecord.Any(x => x.Entita == "oggetto" && x.RecordId == s.Attivita)));
        Assert.False(Esiste(s.Attivita));
        Assert.False(Esiste(s.Lead));
        Assert.True(Esiste(s.AttivitaAzienda));
    }

    [Fact]
    public async Task RecordCollegatoNonModificabile_NonCancellaNulla()
    {
        var email = $"casc{Guid.NewGuid():N}@test.local";
        using (var scope = App.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var u = new AppUser { UserName = email, Email = email, EmailConfirmed = true, NomeVisualizzato = "Utente" };
            Assert.True((await users.CreateAsync(u, PasswordUtente)).Succeeded);
            Assert.True((await users.AddToRoleAsync(u, Ruoli.User)).Succeeded);
        }
        var utente = await App.ClientAsync(email, PasswordUtente);
        var admin = await App.ClientAsync();
        // L'azienda e il contatto sono dell'utente; l'attività sul contatto è dell'Admin e non è condivisa con lui.
        var azienda = await utente.CreaAziendaAsync($"Altrui {Guid.NewGuid():N}");
        var contatto = await utente.CreaContattoAsync(azienda, "Mario Rossi");
        var attivita = await OggettoAsync(admin, "attivita");
        var att = await CreaRecordAsync(admin, attivita, new { name = "Chiamata dell'Admin", tipo = "Chiamata", stato = "Da fare" },
            new() { [await RelazioneAsync(admin, attivita, "contatto")] = contatto });

        var r = await utente.DeleteAsync($"/api/contatti/{contatto}");

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        var messaggio = (await r.Content.ReadFromJsonAsync<JsonElement>(TestApp.Json)).GetProperty("message").GetString()!;
        Assert.Contains("non puoi modificare", messaggio);
        Assert.DoesNotMatch(@"\d", messaggio);
        Assert.True(App.WithDb(db => db.Contatti.IgnoreQueryFilters().Any(x => x.Id == contatto)));
        Assert.True(Esiste(att));
    }
}
