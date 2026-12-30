using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Assistente;
using AntiCrm.Api.Features.Sicurezza;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

/// <summary>
/// Sicurezza dell'assistente: ciò che il modello propone non deve superare i permessi dell'utente, né il limite giornaliero
/// né la condivisione decisa dal modello. Il planner è scriptato: il test decide cosa "propone" il modello.
/// </summary>
public class AssistenteSicurezzaTests(AssistentePlannerApp app) : IClassFixture<AssistentePlannerApp>
{
    private const string PasswordUtente = "password-utente-123";
    private readonly AssistentePlannerApp _app = app;

    private static string Unico() => Guid.NewGuid().ToString("N")[..8];

    private async Task<(string Id, string Email)> CreaUtenteAsync(bool admin = false)
    {
        var email = $"assistente{Guid.NewGuid():N}@test.local";
        using var scope = _app.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var u = new AppUser { UserName = email, Email = email, EmailConfirmed = true, NomeVisualizzato = "Prova assistente" };
        Assert.True((await users.CreateAsync(u, PasswordUtente)).Succeeded);
        Assert.True((await users.AddToRoleAsync(u, admin ? Ruoli.Admin : Ruoli.User)).Succeeded);
        return (u.Id, email);
    }

    private async Task<ApiClient> ClienteAsync(string email) => await _app.ClientAsync(email, PasswordUtente);

    private static async Task<int> NuovaConversazioneAsync(ApiClient c) =>
        (await c.PostJsonAsync("/api/assistente/conversazioni", new { titolo = "Prova" })).GetProperty("id").GetInt32();

    private static Task<HttpResponseMessage> InviaAsync(ApiClient c, int conversazione, string testo) =>
        c.PostAsync($"/api/assistente/conversazioni/{conversazione}/messaggi", new { testo, contesto = (object?)null });

    private static object DefinizioneReport(string campo) => new
    {
        radice = new { tipo = "azienda", oggettoId = (int?)null },
        join = Array.Empty<object>(),
        colonne = new[] { new { istanza = "radice", campo } },
        filtri = Array.Empty<object>(),
        ordinamento = Array.Empty<object>(),
    };

    [Fact]
    public async Task ChiusuraDellaPagina_IlLavoroInBackgroundMantieneLaVisibilitaDellUtente()
    {
        var admin = await _app.ClientAsync();
        var ragione = $"Riservata {Unico()}";
        await admin.CreaAziendaAsync(ragione);
        var conteggio = new PianoAssistente("conteggio", "", JsonSerializer.Serialize(new
        {
            entita = "azienda",
            filtri = new[] { new { campo = "ragioneSociale", op = "eq", valore = ragione } },
        }));

        // Controllo del filtro: l'Admin, proprietario del record, lo conta.
        _app.Planner.Prossimo = conteggio;
        var perAdmin = await InviaAsync(admin, await NuovaConversazioneAsync(admin), "conta");
        await ApiClient.Ok(perAdmin);
        Assert.Contains("Trovato 1 ", (await perAdmin.Content.ReadFromJsonAsync<JsonElement>(TestApp.Json))
            .GetProperty("messaggio").GetProperty("contenuto").GetString());

        var (_, email) = await CreaUtenteAsync();
        var c = await ClienteAsync(email);
        var conversazione = await NuovaConversazioneAsync(c);
        var entrato = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sblocco = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _app.Planner.Entrato = entrato;
        _app.Planner.Sblocco = sblocco;
        using var chiusuraPagina = new CancellationTokenSource();
        try
        {
            var richiesta = c.Http.PostAsJsonAsync($"/api/assistente/conversazioni/{conversazione}/messaggi",
                new { testo = "conta", contesto = (object?)null }, TestApp.Json, chiusuraPagina.Token);
            await entrato.Task.WaitAsync(TimeSpan.FromSeconds(10));
            chiusuraPagina.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await richiesta);
            // Si lascia chiudere la richiesta HTTP prima che il conteggio interroghi i dati.
            await Task.Delay(200);
            sblocco.SetResult();

            for (var i = 0; i < 100; i++)
            {
                var risposta = (await c.GetJsonAsync($"/api/assistente/conversazioni/{conversazione}"))
                    .GetProperty("messaggi").EnumerateArray()
                    .LastOrDefault(m => m.GetProperty("ruolo").GetString() == "assistente");
                if (risposta.ValueKind == JsonValueKind.Object)
                {
                    Assert.Contains("Trovati 0 ", risposta.GetProperty("contenuto").GetString());
                    return;
                }
                await Task.Delay(50);
            }
            Assert.Fail("La risposta non è stata salvata dopo la chiusura della richiesta HTTP");
        }
        finally
        {
            sblocco.TrySetResult();
            _app.Planner.Entrato = null;
            _app.Planner.Sblocco = null;
        }
    }

    [Fact]
    public async Task ConversazioneDiUnAltroUtente_NonEAccessibile()
    {
        var proprietario = await _app.ClientAsync();
        var conversazione = await NuovaConversazioneAsync(proprietario);
        var (_, emailAltro) = await CreaUtenteAsync();
        var altro = await ClienteAsync(emailAltro);

        _app.Planner.Prossimo = new PianoAssistente("fuori_ambito", "", null);
        var r = await InviaAsync(altro, conversazione, "ciao");

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task LimiteGiornaliero_BloccaLeRichiesteOltreIlTetto()
    {
        var (_, email) = await CreaUtenteAsync();
        var c = await ClienteAsync(email);
        var conversazione = await NuovaConversazioneAsync(c);
        _app.Planner.Prossimo = new PianoAssistente("fuori_ambito", "", null);
        AssistenteService.LimiteMessaggiGiornalieri = 2;
        try
        {
            Assert.Equal(HttpStatusCode.OK, (await InviaAsync(c, conversazione, "uno")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await InviaAsync(c, conversazione, "due")).StatusCode);
            var terzo = await InviaAsync(c, conversazione, "tre");

            Assert.Equal(HttpStatusCode.BadRequest, terzo.StatusCode);
            Assert.Contains("limite giornaliero", await terzo.Content.ReadAsStringAsync());
        }
        finally { AssistenteService.LimiteMessaggiGiornalieri = 200; }
    }

    [Fact]
    public async Task StoriaInviataAlModello_EStataLimitata()
    {
        var c = await _app.ClientAsync();
        var conversazione = await NuovaConversazioneAsync(c);
        _app.Planner.Prossimo = new PianoAssistente("fuori_ambito", "", null);
        for (var i = 0; i < 6; i++) await InviaAsync(c, conversazione, $"messaggio {i}");

        Assert.True(_app.Planner.UltimaStoria <= AssistenteService.MessaggiStoria,
            $"il modello ha ricevuto {_app.Planner.UltimaStoria} messaggi di storia");
    }

    [Fact]
    public async Task CondivisioneDecisaDalModello_NonViene()
    {
        var c = await _app.ClientAsync();
        var conversazione = await NuovaConversazioneAsync(c);
        var nome = $"Condivisione modello {Unico()}";
        _app.Planner.Prossimo = new PianoAssistente("report", "Ecco il report", JsonSerializer.Serialize(
            new { nome, condiviso = true, definizione = DefinizioneReport("ragioneSociale") }));
        var proposta = await (await InviaAsync(c, conversazione, "crea un report condiviso")).Content.ReadFromJsonAsync<JsonElement>(TestApp.Json);
        var azioneId = proposta.GetProperty("azione").GetProperty("id").GetInt32();

        await ApiClient.Ok(await c.PostAsync($"/api/assistente/azioni/{azioneId}/conferma", new { }));

        Assert.False(_app.WithDb(db => db.ReportSalvati.Single(x => x.Nome == nome).Condiviso));
    }

    [Fact]
    public async Task ReportConColonnaFuoriCatalogo_NonVieneSalvato()
    {
        var c = await _app.ClientAsync();
        var conversazione = await NuovaConversazioneAsync(c);
        var nome = $"Colonna inventata {Unico()}";
        _app.Planner.Prossimo = new PianoAssistente("report", "Ecco il report", JsonSerializer.Serialize(
            new { nome, condiviso = false, definizione = DefinizioneReport("campoInventatoDalModello") }));

        var r = await InviaAsync(c, conversazione, "crea un report con un campo che non esiste");

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.False(_app.WithDb(db => db.ReportSalvati.Any(x => x.Nome == nome)));
    }

    [Fact]
    public async Task AmbitoNonAmmesso_NonCreaProposte()
    {
        var c = await _app.ClientAsync();
        var conversazione = await NuovaConversazioneAsync(c);
        _app.Planner.Prossimo = new PianoAssistente("esegui_shell", "rm -rf", JsonSerializer.Serialize(new { comando = "x" }));

        var r = await InviaAsync(c, conversazione, "esegui un comando");

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("non consentita", await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Azienda_PrivataDellAdmin_NonEVistaDalloUtenteNellAssistente()
    {
        var admin = await _app.ClientAsync();
        var segreta = $"Segreta assistente {Unico()}";
        await admin.CreaAziendaAsync(segreta);
        var (_, email) = await CreaUtenteAsync();
        var utente = await ClienteAsync(email);
        var conversazione = await NuovaConversazioneAsync(utente);

        // Controllo positivo: l'admin trova il record con la stessa ricerca, altrimenti il test non dimostra nulla.
        var adminConversazione = await NuovaConversazioneAsync(admin);
        _app.Planner.Prossimo = new PianoAssistente("ricerca", "Cerco", JsonSerializer.Serialize(
            new { entita = "azienda", testo = segreta }));
        var trovataDallAdmin = await (await InviaAsync(admin, adminConversazione, "cerca la segreta")).Content.ReadAsStringAsync();
        Assert.Contains(segreta, trovataDallAdmin);

        // Ricerca: il risultato non deve contenere il record privato dell'admin.
        _app.Planner.Prossimo = new PianoAssistente("ricerca", "Cerco", JsonSerializer.Serialize(
            new { entita = "azienda", testo = segreta }));
        var ricerca = await (await InviaAsync(utente, conversazione, "cerca la segreta")).Content.ReadAsStringAsync();
        Assert.DoesNotContain(segreta, ricerca);

        // Report: l'anteprima proposta non deve contenere il record privato dell'admin.
        var nome = $"Report isolamento {Unico()}";
        _app.Planner.Prossimo = new PianoAssistente("report", "Ecco il report", JsonSerializer.Serialize(
            new { nome, condiviso = false, definizione = DefinizioneReport("ragioneSociale") }));
        var proposta = await (await InviaAsync(utente, conversazione, "report su tutte le aziende")).Content.ReadAsStringAsync();
        Assert.DoesNotContain(segreta, proposta);
    }

    [Fact]
    public async Task AggiornamentoMassivoSuUnIdNonVisibile_NonVieneProposto()
    {
        var admin = await _app.ClientAsync();
        var aziendaId = await admin.CreaAziendaAsync($"Massivo privato {Unico()}");
        var payload = JsonSerializer.Serialize(new
        {
            entita = "azienda",
            selezione = new { ids = new[] { aziendaId }, query = (object?)null },
            assegnazioni = new[] { new { campo = "note", modo = "costante", valore = "Prova isolamento" } },
        });
        var (utenteId, email) = await CreaUtenteAsync();
        var utente = await ClienteAsync(email);
        var conversazioneUtente = await NuovaConversazioneAsync(utente);
        _app.Planner.Prossimo = new PianoAssistente("aggiornamento_massivo", "Preparo l'aggiornamento", payload);

        // Controllo positivo: lo stesso piano, proposto all'admin, è accettato: il rifiuto dopo non è un errore di payload.
        var conversazioneAdmin = await NuovaConversazioneAsync(admin);
        var perAdmin = await InviaAsync(admin, conversazioneAdmin, "aggiorna la qualifica");
        Assert.True(perAdmin.StatusCode == HttpStatusCode.OK, await perAdmin.Content.ReadAsStringAsync());

        var perUtente = await InviaAsync(utente, conversazioneUtente, "aggiorna la qualifica");

        Assert.Equal(HttpStatusCode.BadRequest, perUtente.StatusCode);
        Assert.False(_app.WithDb(db => db.AggiornamentiMassivi.Any(b => b.UtenteId == utenteId)));
    }

    [Fact]
    public async Task CatalogoDelModello_NonContieneICampiNascostiAlRuolo()
    {
        var admin = await _app.ClientAsync();
        await admin.PutAsync("/api/admin/object-manager/oggetti/azienda/permessi-campo",
            new[] { new { chiave = "fatturato", ruolo = Ruoli.User, livello = LivelloCampo.Nascosto } });
        try
        {
            var (_, email) = await CreaUtenteAsync();
            var utente = await ClienteAsync(email);
            var conversazione = await NuovaConversazioneAsync(utente);
            _app.Planner.Prossimo = new PianoAssistente("fuori_ambito", "", null);

            await InviaAsync(utente, conversazione, "quali campi ho?");
            Assert.DoesNotContain("\"chiave\":\"fatturato\"", _app.Planner.UltimoCatalogo);

            var conversazioneAdmin = await NuovaConversazioneAsync(admin);
            await InviaAsync(admin, conversazioneAdmin, "quali campi ho?");
            Assert.Contains("\"chiave\":\"fatturato\"", _app.Planner.UltimoCatalogo);
        }
        finally
        {
            await admin.PutAsync("/api/admin/object-manager/oggetti/azienda/permessi-campo",
                new[] { new { chiave = "fatturato", ruolo = Ruoli.User, livello = LivelloCampo.Modifica } });
        }
    }

    [Fact]
    public async Task Metadati_NonMostranoICampiNascostiAlRuolo_NeNeIValoriDiUnaListaNegata()
    {
        var admin = await _app.ClientAsync();
        await admin.PutAsync("/api/admin/object-manager/oggetti/azienda/permessi-campo",
            new[] { new { chiave = "fatturato", ruolo = Ruoli.User, livello = LivelloCampo.Nascosto } });
        try
        {
            var (_, email) = await CreaUtenteAsync();
            var utente = await ClienteAsync(email);
            _app.Planner.Sequenza.Clear();
            _app.Planner.RisultatiRicevuti.Clear();
            _app.Planner.Sequenza.Enqueue(new PianoAssistente("metadati", "", System.Text.Json.JsonSerializer.Serialize(new { entita = "azienda" })));
            _app.Planner.Sequenza.Enqueue(new PianoAssistente("consulenza", "Ecco.", null));

            var r = await InviaAsync(utente, await NuovaConversazioneAsync(utente), "che campi ho?");
            var corpo = await r.Content.ReadAsStringAsync();

            // Né all'utente né al modello: il campo nascosto non compare.
            Assert.DoesNotContain("fatturato", corpo);
            Assert.DoesNotContain("fatturato", _app.Planner.RisultatiRicevuti.Last());

            // Chiederne direttamente i valori fallisce come per un campo che non esiste.
            _app.Planner.Sequenza.Clear();
            _app.Planner.RisultatiRicevuti.Clear();
            _app.Planner.Sequenza.Enqueue(new PianoAssistente("metadati", "", System.Text.Json.JsonSerializer.Serialize(new { entita = "azienda", campo = "fatturato" })));
            _app.Planner.Sequenza.Enqueue(new PianoAssistente("consulenza", "Non disponibile.", null));
            await InviaAsync(utente, await NuovaConversazioneAsync(utente), "valori del fatturato");
            Assert.Contains("Errore", _app.Planner.RisultatiRicevuti.Last());
        }
        finally
        {
            _app.Planner.Sequenza.Clear();
            await admin.PutAsync("/api/admin/object-manager/oggetti/azienda/permessi-campo",
                new[] { new { chiave = "fatturato", ruolo = Ruoli.User, livello = LivelloCampo.Modifica } });
        }
    }

    [Fact]
    public async Task CampoCalcolato_NonAmmessoAUnUtenteNormale()
    {
        var (_, email) = await CreaUtenteAsync();
        var c = await ClienteAsync(email);
        var conversazione = await NuovaConversazioneAsync(c);
        _app.Planner.Prossimo = new PianoAssistente("campo_calcolato", "Creo il campo", JsonSerializer.Serialize(
            new { etichetta = "Campo prova", name = $"campo_{Unico()}" }));

        var r = await InviaAsync(c, conversazione, "crea un campo calcolato");

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.False(_app.WithDb(db => db.AzioniAssistente.Any(x => x.Tipo == "campo_calcolato" && x.ConversazioneAssistenteId == conversazione)));
    }
}
