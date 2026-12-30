using System.Net;
using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;


namespace AntiCrm.Api.Tests;

public sealed class BlackListAdminTests(TestApp app) : ApiTest(app)
{
    private const string PasswordUtente = "password-utente-123";

    private async Task<ApiClient> UtenteAsync()
    {
        var email = $"bl-gestore-{Guid.NewGuid():N}@test.local";
        using var scope = App.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var u = new AppUser { UserName = email, Email = email, EmailConfirmed = true, NomeVisualizzato = "Utente" };
        Assert.True((await users.CreateAsync(u, PasswordUtente)).Succeeded);
        Assert.True((await users.AddToRoleAsync(u, Ruoli.User)).Succeeded);
        return await App.ClientAsync(email, PasswordUtente);
    }

    [Fact]
    public async Task Admin_AggiungeElencaImportaERimuoveConMotivo()
    {
        var c = await App.ClientAsync();
        var email = $"admin-bl-{Guid.NewGuid():N}@example.com";

        var aggiunta = await c.PostJsonAsync("/api/black-list", new { livello = "Contatto", valore = email, motivo = "Cliente", note = "contratto" });
        var id = aggiunta.GetProperty("id").GetInt32();
        Assert.Equal("Cliente", aggiunta.GetProperty("motivo").GetString());

        var elenco = await c.GetJsonAsync("/api/black-list");
        Assert.Contains(elenco.EnumerateArray(), v => v.GetProperty("id").GetInt32() == id);

        var csv = $"tipo;valore;motivo;note\ncontatto;{Guid.NewGuid():N}@example.com;Partner;\nlivello-sbagliato;x;Cliente;\nazienda;;Cliente;";
        var import = await c.PostJsonAsync("/api/admin/black-list/import", new { csv });
        Assert.Equal(1, import.GetProperty("aggiunte").GetInt32());
        Assert.Equal(2, import.GetProperty("errori").GetArrayLength());

        var rimozione = await c.PostAsync($"/api/black-list/{id}/rimuovi", new { motivo = " " });
        Assert.Equal(HttpStatusCode.BadRequest, rimozione.StatusCode);
        await ApiClient.Ok(await c.PostAsync($"/api/black-list/{id}/rimuovi", new { motivo = "non è più cliente" }));
        var rimossa = App.WithDb(db => db.BlackList.Single(x => x.Id == id));
        Assert.NotNull(rimossa.RimossaIl);
        Assert.Equal("non è più cliente", rimossa.MotivoRimozione);
    }

    [Fact]
    public async Task Admin_ModificaMotivoNoteEChiaveDiUnaVoceBusiness()
    {
        var admin = await App.ClientAsync();
        var aziendaId = await admin.CreaAziendaAsync($"Esclusione {Guid.NewGuid():N}");
        var email = $"bl-mod-{Guid.NewGuid():N}@example.com";
        var contattoId = await admin.CreaContattoAsync(aziendaId, "Mario Rossi", new() { ["email"] = email });

        // Una voce con la chiave sbagliata: si corregge, invece di rimuoverla e ricrearla.
        var sbagliata = $"bl-sbagliata-{Guid.NewGuid():N}@example.com";
        var id = (await admin.PostJsonAsync("/api/admin/esclusioni-business",
            new { livello = "Contatto", valore = sbagliata, motivo = "Cliente", note = "contratto" })).GetProperty("id").GetInt32();

        // Solo l'Admin modifica.
        var utente = await UtenteAsync();
        Assert.Equal(HttpStatusCode.Forbidden,
            (await utente.PutAsync($"/api/admin/esclusioni-business/{id}", new { motivo = "Partner" })).StatusCode);

        var modificata = await admin.PutJsonAsync($"/api/admin/esclusioni-business/{id}", new { motivo = "Partner", note = "  visto al telefono  " });
        Assert.Equal("Partner", modificata.GetProperty("motivo").GetString());
        Assert.Equal("visto al telefono", modificata.GetProperty("note").GetString());
        Assert.Equal(sbagliata, modificata.GetProperty("valore").GetString());
        Assert.Equal(JsonValueKind.Null, (await admin.PutJsonAsync($"/api/admin/esclusioni-business/{id}", new { note = "" })).GetProperty("note").ValueKind);

        // La chiave si corregge: hash ricalcolato, collegamento risolto di nuovo, contattabilità spostata.
        var corretta = await admin.PutJsonAsync($"/api/admin/esclusioni-business/{id}", new { valore = email });
        Assert.Equal(email, corretta.GetProperty("valore").GetString());
        Assert.Equal(contattoId, corretta.GetProperty("contattoId").GetInt32());
        Assert.Equal(aziendaId, corretta.GetProperty("aziendaId").GetInt32());
        Assert.False((await admin.GetJsonAsync($"/api/admin/black-list/verifica?email={email}")).GetProperty("contattabile").GetBoolean());
        Assert.True((await admin.GetJsonAsync($"/api/admin/black-list/verifica?email={sbagliata}")).GetProperty("contattabile").GetBoolean());

        // Due esclusioni attive non possono coprire la stessa chiave.
        var altra = $"bl-altra-{Guid.NewGuid():N}@example.com";
        var altroId = (await admin.PostJsonAsync("/api/admin/esclusioni-business", new { livello = "Contatto", valore = altra, motivo = "Concorrente" }))
            .GetProperty("id").GetInt32();
        Assert.Equal(HttpStatusCode.Conflict,
            (await admin.PutAsync($"/api/admin/esclusioni-business/{altroId}", new { valore = email })).StatusCode);

        // Opposizione, livello senza la chiave nuova, voce inesistente e voce già rimossa: rifiutati.
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync($"/api/admin/esclusioni-business/{id}", new { motivo = "OptOut" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync($"/api/admin/esclusioni-business/{id}", new { livello = "Azienda" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PutAsync("/api/admin/esclusioni-business/999999", new { motivo = "Partner" })).StatusCode);
        await ApiClient.Ok(await admin.PostAsync($"/api/black-list/{id}/rimuovi", new { motivo = "errore corretto" }));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync($"/api/admin/esclusioni-business/{id}", new { motivo = "Partner" })).StatusCode);

        // La modifica resta nel log di sistema, con la chiave nuova e il campo cambiato.
        var log = App.WithDb(db => db.LogSistema.Where(x => x.Evento == "esclusione-business.modificata").ToList());
        Assert.Contains(log, x => x.Messaggio!.Contains(email) && x.Messaggio!.Contains("chiave"));
    }

    [Fact]
    public async Task BusinessEProiezioneGdpr_CoEsistonoEIlConsensoNonRimuoveIlBusiness()
    {
        var admin = await App.ClientAsync();
        var email = $"coexist-{Guid.NewGuid():N}@example.com";
        var business = await admin.PostJsonAsync("/api/admin/esclusioni-business", new
        {
            livello = "Contatto", valore = email, motivo = "Cliente", note = "contratto",
        });
        Assert.Equal("Business", business.GetProperty("tipoLista").GetString());

        // Nessun consenso precedente: la revoca registra comunque un evento manuale e una proiezione GDPR.
        var revoca = await admin.PostJsonAsync("/api/admin/consensi/revoca", new { soggetto = email, finalita = "marketing" });
        Assert.Equal(0, revoca.GetProperty("revocati").GetInt32());
        Assert.True(App.WithDb(db => db.Consensi.Any(x => x.EmailNormalizzata == email && x.Fonte == "manuale")));
        Assert.True(App.WithDb(db => db.EsclusioniGdpr.Any(x => x.RimossaIl == null)));

        // Un consenso manuale verificato può superare solo la proiezione, mai il Cliente.
        await admin.PostJsonAsync("/api/admin/consensi", new
        {
            soggetto = email, finalita = "marketing", versioneInformativa = "1.0", concesso = true, prova = "verifica amministrativa",
        });
        Assert.True(App.WithDb(db => db.BlackList.Any(x => x.Valore == email && x.RimossaIl == null && x.Motivo == MotivoBlackList.Cliente)));
        Assert.False(App.WithDb(db => db.EsclusioniGdpr.Any(x => x.RimossaIl == null)));
    }

    [Fact]
    public async Task Utente_GestisceLeVociDiBusiness_MaNonOptOutNéImport()
    {
        var utente = await UtenteAsync();
        var email = $"bl-utente-{Guid.NewGuid():N}@example.com";

        // Aggiunge e rimuove una voce di business, come l'Admin.
        var aggiunta = await utente.PostJsonAsync("/api/black-list", new { livello = "Contatto", valore = email, motivo = "Concorrente" });
        var id = aggiunta.GetProperty("id").GetInt32();
        var elenco = await utente.GetJsonAsync("/api/black-list");
        Assert.Contains(elenco.EnumerateArray(), v => v.GetProperty("id").GetInt32() == id);
        await ApiClient.Ok(await utente.PostAsync($"/api/black-list/{id}/rimuovi", new { motivo = "trattativa chiusa" }));

        // L'opt-out non si crea a mano.
        var optOut = await utente.PostAsync("/api/black-list", new { livello = "Contatto", valore = email, motivo = "OptOut" });
        Assert.Equal(HttpStatusCode.BadRequest, optOut.StatusCode);

        // L'import CSV resta dell'Admin.
        var import = await utente.PostAsync("/api/admin/black-list/import", new { csv = "contatto;x@example.com;Cliente;" });
        Assert.Equal(HttpStatusCode.Forbidden, import.StatusCode);

        // La chiave in chiaro e la verifica di opt-out/consenso restano dell'Admin.
        var chiave = await utente.GetJsonAsync("/api/black-list");
        Assert.All(chiave.EnumerateArray().Where(v => v.GetProperty("motivo").GetString() != "OptOut"), v => Assert.Equal(JsonValueKind.Null, v.GetProperty("valore").ValueKind));
        var verifica = await utente.GetAsync($"/api/admin/black-list/verifica?email={email}");
        Assert.Equal(HttpStatusCode.Forbidden, verifica.StatusCode);
    }

    [Fact]
    public async Task Utente_NonRimuoveUnOptOut_MaLAdminSi()
    {
        var admin = await App.ClientAsync();
        var id = App.WithDb(db =>
        {
            var voce = new VoceBlackList
            {
                Livello = LivelloBlackList.Contatto, ValoreHash = Guid.NewGuid().ToString("N"), Motivo = MotivoBlackList.OptOut,
                Origine = OrigineBlackList.Manuale,
            };
            db.BlackList.Add(voce);
            db.SaveChanges();
            return voce.Id;
        });

        var utente = await UtenteAsync();
        var rifiutata = await utente.PostAsync($"/api/black-list/{id}/rimuovi", new { motivo = "non voglio più" });
        Assert.Equal(HttpStatusCode.Forbidden, rifiutata.StatusCode);
        Assert.Null(App.WithDb(db => db.BlackList.Single(x => x.Id == id)).RimossaIl);

        await ApiClient.Ok(await admin.PostAsync($"/api/black-list/{id}/rimuovi", new { motivo = "prova di controllo della casella" }));
        Assert.NotNull(App.WithDb(db => db.BlackList.Single(x => x.Id == id)).RimossaIl);
    }

    [Fact]
    public async Task Nome_delRecordCollegato_VisibileSoloSeIlRecordLoEe()
    {
        var admin = await App.ClientAsync();
        var az = await admin.CreaAziendaAsync($"Collegata {Guid.NewGuid():N}");
        var contatto = await admin.CreaContattoAsync(az, "Nina Verde", new() { ["email"] = $"collegato-{Guid.NewGuid():N}@example.com" });
        await ApiClient.Ok(await admin.PostAsync($"/api/contatti/{contatto}/black-list", new { motivo = "Cliente" }));

        var perAdmin = await admin.GetJsonAsync("/api/black-list");
        var voceAdmin = perAdmin.EnumerateArray().Single(v => v.GetProperty("contattoId").ValueKind == JsonValueKind.Number && v.GetProperty("contattoId").GetInt32() == contatto);
        Assert.Equal("Nina Verde", voceAdmin.GetProperty("collegato").GetString());

        var utente = await UtenteAsync();
        var perUtente = await utente.GetJsonAsync("/api/black-list");
        var voceUtente = perUtente.EnumerateArray().Single(v => v.GetProperty("id").GetInt32() == voceAdmin.GetProperty("id").GetInt32());
        Assert.Equal(JsonValueKind.Null, voceUtente.GetProperty("collegato").ValueKind);
        Assert.Equal(JsonValueKind.Null, voceUtente.GetProperty("contattoId").ValueKind);
    }

    [Fact]
    public async Task Voce_SenzaCollegamento_MostraIlNomeDelRecordPerChiave()
    {
        var admin = await App.ClientAsync();
        var email = $"per-chiave-{Guid.NewGuid():N}@example.com";
        await admin.CreaContattoAsync(await admin.CreaAziendaAsync($"PerChiave {Guid.NewGuid():N}"), "Marco Rossi", new() { ["email"] = email });
        await ApiClient.Ok(await admin.PostAsync("/api/black-list", new { livello = "Contatto", valore = email, motivo = "Cliente" }));

        var elenco = await admin.GetJsonAsync("/api/black-list");
        var voce = elenco.EnumerateArray().Single(v => v.GetProperty("valore").ValueKind == JsonValueKind.String && v.GetProperty("valore").GetString() == email);
        Assert.Equal(JsonValueKind.Null, voce.GetProperty("contattoId").ValueKind);
        Assert.Equal("Marco Rossi", voce.GetProperty("collegato").GetString());
    }
}
