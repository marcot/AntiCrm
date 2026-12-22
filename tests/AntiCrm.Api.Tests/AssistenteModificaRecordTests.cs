using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Assistente;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

/// <summary>«Aggiungi Ciao alle note di Mario Rossi»: modifica di un solo record, con anteprima e conferma. Il planner è scriptato.</summary>
public class AssistenteModificaRecordTests(AssistentePlannerApp app) : IClassFixture<AssistentePlannerApp>
{
    private readonly AssistentePlannerApp _app = app;
    private static string Unico() => Guid.NewGuid().ToString("N")[..8];

    private static PianoAssistente Modifica(string testo, string campo, string operazione, string? valore, string entita = "contatto") =>
        new("modifica_record", "Preparo la modifica", JsonSerializer.Serialize(new
        {
            entita, testo, modifiche = new[] { new { campo, operazione, valore } },
        }));

    private static async Task<int> ConversazioneAsync(ApiClient c) =>
        (await c.PostJsonAsync("/api/assistente/conversazioni", new { titolo = "Prova" })).GetProperty("id").GetInt32();

    private static Task<HttpResponseMessage> InviaAsync(ApiClient c, int conversazione, string testo) =>
        c.PostAsync($"/api/assistente/conversazioni/{conversazione}/messaggi", new { testo, contesto = (object?)null });

    private string? Note(int contattoId) => _app.WithDb(db => db.Contatti.AsNoTracking().Single(x => x.Id == contattoId).Note);

    private async Task<(ApiClient Admin, int ContattoId, string Nome)> ContattoAsync(string? note)
    {
        var admin = await _app.ClientAsync();
        var azienda = await admin.CreaAziendaAsync($"Azienda modifica {Unico()}");
        var nome = $"Mario{Unico()} Rossi{Unico()}";
        var id = await admin.CreaContattoAsync(azienda, nome, note is null ? null : new() { ["note"] = note });
        return (admin, id, nome);
    }

    private async Task<JsonElement> ProponiEConfermaAsync(ApiClient c, string testo)
    {
        var risposta = await InviaAsync(c, await ConversazioneAsync(c), testo);
        Assert.True(risposta.StatusCode == HttpStatusCode.OK, await risposta.Content.ReadAsStringAsync());
        var proposta = await risposta.Content.ReadFromJsonAsync<JsonElement>(TestApp.Json);
        var azione = proposta.GetProperty("azione");
        Assert.Equal("aggiornamento_massivo", azione.GetProperty("tipo").GetString());
        await ApiClient.Ok(await c.PostAsync($"/api/assistente/azioni/{azione.GetProperty("id").GetInt32()}/conferma", new { }));
        return proposta;
    }

    [Fact]
    public async Task AggiungiAlleNote_AccodaIlTestoAQuelloEsistenteSoloDopoLaConferma()
    {
        var (admin, id, nome) = await ContattoAsync("Prima nota");
        _app.Planner.Prossimo = Modifica(nome, "note", "aggiungi", "Ciao!");

        var risposta = await InviaAsync(admin, await ConversazioneAsync(admin), $"aggiungi Ciao! alle note di {nome}");
        var proposta = await risposta.Content.ReadFromJsonAsync<JsonElement>(TestApp.Json);
        Assert.Equal("Prima nota", Note(id));
        Assert.Contains(nome, proposta.GetProperty("azione").GetProperty("riepilogo").GetString());

        await ApiClient.Ok(await admin.PostAsync(
            $"/api/assistente/azioni/{proposta.GetProperty("azione").GetProperty("id").GetInt32()}/conferma", new { }));

        var note = Note(id);
        Assert.StartsWith("Prima nota", note);
        Assert.EndsWith("Ciao!", note);
    }

    [Fact]
    public async Task AggiungiAlleNoteVuote_ScriveSoloIlTesto()
    {
        var (admin, id, nome) = await ContattoAsync(null);
        _app.Planner.Prossimo = Modifica(nome, "Note", "aggiungi", "Ciao!");

        await ProponiEConfermaAsync(admin, "aggiungi Ciao! alle note");

        Assert.Equal("Ciao!", Note(id));
    }

    [Fact]
    public async Task ImpostaESvuota_SostituisconoIlValore()
    {
        var (admin, id, nome) = await ContattoAsync("vecchio");
        _app.Planner.Prossimo = Modifica(nome, "note", "imposta", "nuovo");
        await ProponiEConfermaAsync(admin, "imposta le note");
        Assert.Equal("nuovo", Note(id));

        _app.Planner.Prossimo = Modifica(nome, "note", "svuota", null);
        await ProponiEConfermaAsync(admin, "svuota le note");
        Assert.True(string.IsNullOrEmpty(Note(id)));
    }

    [Fact]
    public async Task NomeInesistente_NonPreparaNulla()
    {
        var admin = await _app.ClientAsync();
        _app.Planner.Prossimo = Modifica($"Nessuno{Unico()}Qualunque", "note", "aggiungi", "Ciao!");

        var r = await InviaAsync(admin, await ConversazioneAsync(admin), "aggiungi Ciao alle note");

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("Non trovo", await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task NomeAmbiguo_ChiedeDiPrecisareSenzaIndovinare()
    {
        var admin = await _app.ClientAsync();
        var azienda = await admin.CreaAziendaAsync($"Azienda ambigua {Unico()}");
        var cognome = $"Ambiguo{Unico()}";
        var primo = await admin.CreaContattoAsync(azienda, $"Anna {cognome}");
        var secondo = await admin.CreaContattoAsync(azienda, $"Luca {cognome}");
        _app.Planner.Prossimo = Modifica(cognome, "note", "aggiungi", "Ciao!");

        var r = await InviaAsync(admin, await ConversazioneAsync(admin), "aggiungi Ciao alle note");

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("più record", await r.Content.ReadAsStringAsync());
        Assert.True(string.IsNullOrEmpty(Note(primo)) && string.IsNullOrEmpty(Note(secondo)));
    }

    [Fact]
    public async Task CampoInesistente_ENonTestuale_SonoRifiutati()
    {
        var (admin, id, nome) = await ContattoAsync("x");

        _app.Planner.Prossimo = Modifica(nome, "campoInventato", "imposta", "y");
        Assert.Equal(HttpStatusCode.BadRequest, (await InviaAsync(admin, await ConversazioneAsync(admin), "imposta")).StatusCode);

        _app.Planner.Prossimo = Modifica(nome, "note", "cancella", "y");
        Assert.Equal(HttpStatusCode.BadRequest, (await InviaAsync(admin, await ConversazioneAsync(admin), "cancella")).StatusCode);

        Assert.Equal("x", Note(id));
    }

    [Fact]
    public async Task RecordNonVisibileAlLUtente_NonSiTrovaENonSiModifica()
    {
        var (admin, id, nome) = await ContattoAsync("riservata");
        var email = $"modifica{Guid.NewGuid():N}@test.local";
        using (var scope = _app.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var u = new AppUser { UserName = email, Email = email, EmailConfirmed = true, NomeVisualizzato = "Utente modifica" };
            Assert.True((await users.CreateAsync(u, "password-utente-123")).Succeeded);
            Assert.True((await users.AddToRoleAsync(u, Ruoli.User)).Succeeded);
        }
        var utente = await _app.ClientAsync(email, "password-utente-123");
        _app.Planner.Prossimo = Modifica(nome, "note", "aggiungi", "Ciao!");

        var r = await InviaAsync(utente, await ConversazioneAsync(utente), "aggiungi Ciao alle note");

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal("riservata", Note(id));
    }
}
