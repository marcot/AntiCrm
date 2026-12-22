using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.SharePoint;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

/// <summary>Verifica la creazione delle bozze Outlook e la conservazione corretta dei token ruotati.</summary>
public sealed class OutlookDraftTest(EmailApp app) : IClassFixture<EmailApp>
{
    private readonly EmailApp _app = app;

    [Fact]
    public async Task utente_bozza_crea_draft_graph_e_conserva_il_refresh_token_ruotato()
    {
        await ConfiguraAccountAsync();
        var c = await _app.ClientAsync();

        var r = await c.PostAsync("/api/email/bozza", new { a = "cliente@example.com", oggetto = "Ciao", body = "Corpo" });

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var bozza = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("draft-message-1", bozza.GetProperty("messageId").GetString());
        Assert.Equal("https://outlook.office.com/mail/draft-1", bozza.GetProperty("webUrl").GetString());
        Assert.Contains("GRAPH POST /v1.0/me/mailFolders/drafts/messages", _app.Services.GetRequiredService<MicrosoftFinto>().Richieste);
        var refreshToken = await _app.Services.GetRequiredService<Office365Store>().TokenAsync(UserId(), default);
        Assert.Equal("RT-1", refreshToken);
        var attività = _app.WithDb(db => db.RecordOggetto
            .Join(db.OggettiCustom, record => record.OggettoCustomId, oggetto => oggetto.Id, (record, oggetto) => new { record, oggetto })
            .Where(x => x.oggetto.Codice == "attivita")
            .OrderByDescending(x => x.record.Id).First().record);
        var campi = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(attività.CustomFields)!;
        Assert.Equal("Bozza in Outlook", campi["stato"].GetString());
        Assert.Equal("Corpo", campi["corpoHtml"].GetString());
        Assert.Equal("draft-message-1", campi["outlookMessageId"].GetString());
    }

    [Fact]
    public async Task utente_bozza_con_refresh_token_non_valido_risponde_401_senza_usarlo_come_access_token()
    {
        await ConfiguraAccountAsync();
        _app.Services.GetRequiredService<MicrosoftFinto>().RifiutaRinnovo = true;
        var c = await _app.ClientAsync();

        var r = await c.PostAsync("/api/email/bozza", new { a = "cliente@example.com", oggetto = "Ciao", body = "Corpo" });

        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
        Assert.DoesNotContain("GRAPH POST /v1.0/me/mailFolders/drafts/messages", _app.Services.GetRequiredService<MicrosoftFinto>().Richieste);
        var attività = _app.WithDb(db => db.RecordOggetto
            .Join(db.OggettiCustom, record => record.OggettoCustomId, oggetto => oggetto.Id, (record, oggetto) => new { record, oggetto })
            .Where(x => x.oggetto.Codice == "attivita")
            .OrderByDescending(x => x.record.Id).First().record);
        var campi = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(attività.CustomFields)!;
        Assert.Equal("Errore", campi["stato"].GetString());
    }

    [Fact]
    public async Task callback_outlook_salva_il_refresh_token_e_non_l_access_token()
    {
        await ConfiguraAccountAsync();
        var c = await _app.ClientAsync();

        var accesso = await c.PostAsync("/api/email/accedi", new { });
        var url = (await accesso.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("url").GetString()!;
        var state = QueryHelpers.ParseQuery(new Uri(url).Query)["state"].ToString();
        await c.GetAsync($"/api/integrazioni/email/callback?code=CODE-OK&state={Uri.EscapeDataString(state)}");

        var refreshToken = await _app.Services.GetRequiredService<Office365Store>().TokenAsync(UserId(), default);
        Assert.Equal("RT-1", refreshToken);
    }

    private string QualificaAzienda() => _app.WithDb(db =>
    {
        var contatto = db.Contatti.OrderBy(x => x.Id).First();
        return db.Aziende.Where(x => x.Id == contatto.AziendaId).Select(x => x.Qualifica!.Nome).Single();
    });

    private void ImpostaQualificaAzienda(string nome) => _app.WithDb(db =>
    {
        var contatto = db.Contatti.OrderBy(x => x.Id).First();
        var azienda = db.Aziende.Single(x => x.Id == contatto.AziendaId);
        azienda.QualificaId = db.Qualifiche.Single(q => q.Nome == nome).Id;
        db.SaveChanges();
        return 0;
    });

    [Fact]
    public async Task bozza_creata_porta_l_azienda_da_valutare_a_creata_la_bozza_email()
    {
        await ConfiguraAccountAsync();
        ImpostaQualificaAzienda(Qualifica.DaValutare);
        var c = await _app.ClientAsync();

        var r = await c.PostAsync("/api/email/bozza", new { a = "cliente@example.com", oggetto = "Ciao", body = "Corpo" });

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.True((await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("qualificaAggiornata").GetBoolean());
        Assert.Equal(Qualifica.BozzaEmailCreata, QualificaAzienda());
    }

    [Fact]
    public async Task bozza_creata_non_cambia_la_qualifica_se_non_e_da_valutare()
    {
        await ConfiguraAccountAsync();
        ImpostaQualificaAzienda("Già in contatto");
        var c = await _app.ClientAsync();

        var r = await c.PostAsync("/api/email/bozza", new { a = "cliente@example.com", oggetto = "Ciao", body = "Corpo" });

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.False((await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("qualificaAggiornata").GetBoolean());
        Assert.Equal("Già in contatto", QualificaAzienda());
    }

    [Fact]
    public async Task bozza_fallita_non_cambia_la_qualifica()
    {
        await ConfiguraAccountAsync();
        ImpostaQualificaAzienda(Qualifica.DaValutare);
        _app.Services.GetRequiredService<MicrosoftFinto>().RifiutaRinnovo = true;
        var c = await _app.ClientAsync();

        var r = await c.PostAsync("/api/email/bozza", new { a = "cliente@example.com", oggetto = "Ciao", body = "Corpo" });

        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
        Assert.Equal(Qualifica.DaValutare, QualificaAzienda());
    }

    [Fact]
    public async Task bozza_verso_un_contatto_di_un_azienda_esclusa_viene_rifiutata_anche_se_l_email_non_e_elencata()
    {
        await ConfiguraAccountAsync();
        var c = await _app.ClientAsync();
        var piva = Random.Shared.NextInt64(10_000_000_000, 99_999_999_999).ToString();
        var az = await c.CreaAziendaAsync($"Bozza esclusa {Guid.NewGuid():N}", new() { ["partitaIva"] = piva });
        var email = $"esclusa-{Guid.NewGuid():N}@example.com";
        await c.CreaContattoAsync(az, "Rita Neri", new() { ["email"] = email });
        _app.WithDb(db =>
        {
            new AntiCrm.Api.Features.BlackList.BlackListService(db, _app.BlackListKey)
                .AggiungiAsync(AntiCrm.Api.Domain.LivelloBlackList.Azienda, piva,
                    AntiCrm.Api.Domain.MotivoBlackList.Concorrente, AntiCrm.Api.Domain.OrigineBlackList.Manuale)
                .GetAwaiter().GetResult();
            return 0;
        });
        var finto = _app.Services.GetRequiredService<MicrosoftFinto>();
        var prima = finto.Richieste.Count(x => x.Contains("drafts/messages"));

        var r = await c.PostAsync("/api/email/bozza", new { a = email, oggetto = "Ciao", body = "Corpo" });

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.Contains("Azienda nella lista di esclusione", await r.Content.ReadAsStringAsync());
        Assert.Equal(prima, finto.Richieste.Count(x => x.Contains("drafts/messages")));
    }

    [Fact]
    public async Task la_bozza_e_registrata_come_attivita_collegata_al_contatto_e_all_azienda_anche_con_la_sola_email()
    {
        await ConfiguraAccountAsync();
        var c = await _app.ClientAsync();
        var az = await c.CreaAziendaAsync($"Attivita bozza {Guid.NewGuid():N}");
        var email = $"attivita-{Guid.NewGuid():N}@example.com";
        var ct = await c.CreaContattoAsync(az, "Sara Attivita", new() { ["email"] = email });

        // Solo l'indirizzo: contatto e azienda si ricavano da quello.
        var r = await c.PostAsync("/api/email/bozza", new { a = email, oggetto = "Ciao", body = "Corpo" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);

        var (stato, azienda, contatto) = _app.WithDb(db =>
        {
            var rec = db.RecordOggetto.Join(db.OggettiCustom, x => x.OggettoCustomId, o => o.Id, (x, o) => new { x, o })
                .Where(y => y.o.Codice == "attivita" && y.x.CustomFields.Contains(email)).Select(y => y.x).Single();
            var campi = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(rec.CustomFields)!;
            return (campi["stato"].GetString(),
                db.RelazioniOggetto.Any(x => x.SorgenteRecordId == rec.Id && x.DestinazioneAziendaId == az),
                db.RelazioniOggetto.Any(x => x.SorgenteRecordId == rec.Id && x.DestinazioneContattoId == ct));
        });
        Assert.Equal("Bozza in Outlook", stato);
        Assert.True(azienda, "l'attività deve essere collegata all'azienda");
        Assert.True(contatto, "l'attività deve essere collegata al contatto");
    }

    [Fact]
    public async Task bozza_e_invio_finiscono_nel_feed_collegati_a_contatto_e_azienda()
    {
        await ConfiguraAccountAsync(invioDiretto: true);
        var c = await _app.ClientAsync();
        var az = await c.CreaAziendaAsync($"Feed email {Guid.NewGuid():N}");
        var email = $"feed-{Guid.NewGuid():N}@example.com";
        var ct = await c.CreaContattoAsync(az, "Sara Feed", new() { ["email"] = email });

        Assert.Equal(HttpStatusCode.OK, (await c.PostAsync("/api/email/bozza", new { a = email, oggetto = "Proposta", body = "Corpo" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.PostAsync("/api/email/invia", new { a = email, oggetto = "Proposta", body = "Corpo" })).StatusCode);
        // Stesso oggetto allo stesso contatto: è un secondo invio, non un doppione da scartare.
        Assert.Equal(HttpStatusCode.OK, (await c.PostAsync("/api/email/invia", new { a = email, oggetto = "Proposta", body = "Corpo" })).StatusCode);

        var feed = await c.GetJsonAsync($"/api/feed?aziendaId={az}");
        var righe = feed.GetProperty("rows").EnumerateArray().ToList();
        Assert.Equal(1, righe.Count(r => r.GetProperty("tipo").GetString() == "bozza-email"));
        Assert.Equal(2, righe.Count(r => r.GetProperty("tipo").GetString() == "email-inviata"));
        foreach (var r in righe)
        {
            Assert.Equal("Contatto", r.GetProperty("entita").GetString());
            Assert.Equal(ct, r.GetProperty("entitaId").GetInt32());
            Assert.Equal("Sara Feed", r.GetProperty("contatto").GetString());
            Assert.Equal(az, r.GetProperty("azienda").GetProperty("id").GetInt32());
            Assert.Equal("Proposta", r.GetProperty("valoreNuovo").GetString());
            Assert.Equal($"A: {email}", r.GetProperty("evidenze").GetString());
        }
    }

    [Fact]
    public async Task gli_eventi_email_del_feed_seguono_la_visibilita_dell_attivita()
    {
        await ConfiguraAccountAsync();
        var admin = await _app.ClientAsync();
        var az = await admin.CreaAziendaAsync($"Feed privato {Guid.NewGuid():N}");
        var email = $"privato-{Guid.NewGuid():N}@example.com";
        await admin.CreaContattoAsync(az, "Paolo Privato", new() { ["email"] = email });
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync("/api/email/bozza", new { a = email, oggetto = "Oggetto riservato", body = "Corpo" })).StatusCode);
        var attivitaId = _app.WithDb(db => db.EventiFeed.Where(e => e.AziendaId == az && e.Tipo == TipiEventoFeed.BozzaEmail).Select(e => e.AttivitaId).Single());
        Assert.NotNull(attivitaId);

        // Un utente che vede l'azienda (condivisa in lettura) ma non l'attività dell'Admin non ne vede l'evento.
        var utente = $"feed{Guid.NewGuid():N}@test.local";
        using (var scope = _app.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var u = new AppUser { UserName = utente, Email = utente, EmailConfirmed = true, NomeVisualizzato = "Utente" };
            Assert.True((await users.CreateAsync(u, "password-utente-123")).Succeeded);
            Assert.True((await users.AddToRoleAsync(u, Ruoli.User)).Succeeded);
        }
        await ApiClient.Ok(await admin.PutAsync($"/api/aziende/{az}/condivisioni",
            new { condivisioni = new[] { new { utenteId = (string?)null, tutti = true, diritto = "Lettura" } } }));
        var b = await _app.ClientAsync(utente, "password-utente-123");
        Assert.Equal(HttpStatusCode.OK, (await b.GetAsync($"/api/aziende/{az}")).StatusCode);
        var tipoAttivita = _app.WithDb(db => db.RecordOggetto.Where(r => r.Id == attivitaId).Select(r => r.OggettoCustomId).Single());
        Assert.NotEqual(HttpStatusCode.OK, (await b.GetAsync($"/api/oggetti/{tipoAttivita}/records/{attivitaId}")).StatusCode);

        var righe = (await b.GetJsonAsync($"/api/feed?aziendaId={az}")).GetProperty("rows").EnumerateArray().ToList();
        Assert.DoesNotContain(righe, r => r.GetProperty("tipo").GetString() == "bozza-email");
        var perAdmin = (await admin.GetJsonAsync($"/api/feed?aziendaId={az}")).GetProperty("rows").EnumerateArray().ToList();
        Assert.Contains(perAdmin, r => r.GetProperty("tipo").GetString() == "bozza-email" && r.GetProperty("attivitaId").GetInt32() == attivitaId);
    }

    // ---- Invio diretto

    private const string SendMail = "GRAPH POST /v1.0/me/sendMail";

    private Dictionary<string, JsonElement> UltimaAttivita() => _app.WithDb(db =>
    {
        var rec = db.RecordOggetto
            .Join(db.OggettiCustom, record => record.OggettoCustomId, oggetto => oggetto.Id, (record, oggetto) => new { record, oggetto })
            .Where(x => x.oggetto.Codice == "attivita")
            .OrderByDescending(x => x.record.Id).First().record;
        return JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(rec.CustomFields)!;
    });

    [Fact]
    public async Task invio_diretto_usa_sendmail_registra_l_attivita_inviata_e_porta_l_azienda_a_contattato()
    {
        await ConfiguraAccountAsync(invioDiretto: true);
        ImpostaQualificaAzienda(Qualifica.BozzaEmailCreata);
        var c = await _app.ClientAsync();

        var r = await c.PostAsync("/api/email/invia", new { a = "cliente@example.com", oggetto = "Ciao", body = "Corpo" });

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.True((await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("qualificaAggiornata").GetBoolean());
        var finto = _app.Services.GetRequiredService<MicrosoftFinto>();
        Assert.Contains(SendMail, finto.Richieste);
        Assert.DoesNotContain("GRAPH POST /v1.0/me/mailFolders/drafts/messages", finto.Richieste);
        var inviata = Assert.Single(finto.Inviate);
        Assert.True(inviata.GetProperty("saveToSentItems").GetBoolean());
        Assert.Equal("cliente@example.com", inviata.GetProperty("message").GetProperty("toRecipients")[0].GetProperty("emailAddress").GetProperty("address").GetString());
        Assert.Equal("Inviata", UltimaAttivita()["stato"].GetString());
        Assert.Equal(Qualifica.ContattatoViaEmail, QualificaAzienda());
        // Il refresh token ruotato si conserva anche nell'invio.
        Assert.Equal("RT-1", await _app.Services.GetRequiredService<Office365Store>().TokenAsync(UserId(), default));
    }

    [Fact]
    public async Task invio_diretto_imposta_la_qualifica_anche_se_l_azienda_e_gia_oltre()
    {
        await ConfiguraAccountAsync(invioDiretto: true);
        ImpostaQualificaAzienda("Già in contatto");
        var c = await _app.ClientAsync();

        var r = await c.PostAsync("/api/email/invia", new { a = "cliente@example.com", oggetto = "Ciao", body = "Corpo" });

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.True((await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("qualificaAggiornata").GetBoolean());
        Assert.Equal(Qualifica.ContattatoViaEmail, QualificaAzienda());
    }

    [Fact]
    public async Task invio_diretto_e_rifiutato_se_l_amministratore_non_lo_ha_abilitato()
    {
        await ConfiguraAccountAsync(invioDiretto: false);
        var c = await _app.ClientAsync();

        var r = await c.PostAsync("/api/email/invia", new { a = "cliente@example.com", oggetto = "Ciao", body = "Corpo" });

        Assert.Equal(HttpStatusCode.NotImplemented, r.StatusCode);
        Assert.DoesNotContain(SendMail, _app.Services.GetRequiredService<MicrosoftFinto>().Richieste);
    }

    [Fact]
    public async Task invio_senza_consenso_mail_send_chiede_di_ricollegare_ma_non_scollega_l_account()
    {
        await ConfiguraAccountAsync(invioDiretto: true);
        var finto = _app.Services.GetRequiredService<MicrosoftFinto>();
        finto.NegaMailSend = true;
        var c = await _app.ClientAsync();

        var r = await c.PostAsync("/api/email/invia", new { a = "cliente@example.com", oggetto = "Ciao", body = "Corpo" });

        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
        Assert.Contains("non autorizza l'invio", await r.Content.ReadAsStringAsync());
        Assert.DoesNotContain(SendMail, finto.Richieste);
        Assert.Equal("Errore", UltimaAttivita()["stato"].GetString());
        // Le bozze continuano a funzionare con lo stesso account.
        Assert.Equal("RT-0", await _app.Services.GetRequiredService<Office365Store>().TokenAsync(UserId(), default));
        var bozza = await c.PostAsync("/api/email/bozza", new { a = "cliente@example.com", oggetto = "Ciao", body = "Corpo" });
        Assert.Equal(HttpStatusCode.OK, bozza.StatusCode);
    }

    [Fact]
    public async Task invio_senza_oggetto_e_rifiutato_prima_di_chiamare_graph()
    {
        await ConfiguraAccountAsync(invioDiretto: true);
        var c = await _app.ClientAsync();

        var r = await c.PostAsync("/api/email/invia", new { a = "cliente@example.com", oggetto = "", body = "Corpo" });

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.DoesNotContain(SendMail, _app.Services.GetRequiredService<MicrosoftFinto>().Richieste);
    }

    [Fact]
    public async Task invio_verso_un_azienda_esclusa_viene_rifiutato_senza_inviare()
    {
        await ConfiguraAccountAsync(invioDiretto: true);
        var c = await _app.ClientAsync();
        var piva = Random.Shared.NextInt64(10_000_000_000, 99_999_999_999).ToString();
        var az = await c.CreaAziendaAsync($"Invio escluso {Guid.NewGuid():N}", new() { ["partitaIva"] = piva });
        var email = $"esclusa-invio-{Guid.NewGuid():N}@example.com";
        await c.CreaContattoAsync(az, "Rita Neri", new() { ["email"] = email });
        _app.WithDb(db =>
        {
            new AntiCrm.Api.Features.BlackList.BlackListService(db, _app.BlackListKey)
                .AggiungiAsync(LivelloBlackList.Azienda, piva, MotivoBlackList.Concorrente, OrigineBlackList.Manuale)
                .GetAwaiter().GetResult();
            return 0;
        });

        var r = await c.PostAsync("/api/email/invia", new { a = email, oggetto = "Ciao", body = "Corpo" });

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.DoesNotContain(SendMail, _app.Services.GetRequiredService<MicrosoftFinto>().Richieste);
    }

    [Fact]
    public async Task con_invio_abilitato_il_collegamento_chiede_anche_mail_send()
    {
        await ConfiguraAccountAsync(invioDiretto: true);
        var c = await _app.ClientAsync();

        var accesso = await c.PostAsync("/api/email/accedi", new { });
        var url = (await accesso.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("url").GetString()!;
        Assert.Contains("Mail.Send", QueryHelpers.ParseQuery(new Uri(url).Query)["scope"].ToString());

        await ConfiguraAccountAsync(invioDiretto: false);
        accesso = await c.PostAsync("/api/email/accedi", new { });
        url = (await accesso.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("url").GetString()!;
        Assert.DoesNotContain("Mail.Send", QueryHelpers.ParseQuery(new Uri(url).Query)["scope"].ToString());
    }

    private string UserId() => _app.WithDb(db => db.Users.Single(x => x.Email == TestApp.AdminEmail).Id);

    private async Task ConfiguraAccountAsync(bool invioDiretto = false)
    {
        _app.Services.GetRequiredService<MicrosoftFinto>().Azzera();
        var userId = UserId();
        using var scope = _app.Services.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<Office365Store>();
        await store.SalvaConfigAsync(new ConfigOffice365(true, "T-1", "11111111-2222-3333-4444-555555555555", invioDiretto), default);
        await store.SalvaSegretoAsync("SECRET-VALUE", default);
        await store.SalvaCredenzialiAsync(userId, "admin@test.local", "RT-0", default);
        _app.WithDb(db =>
        {
            var user = db.Users.Single(x => x.Id == userId);
            user.Office365AccountEmail = "admin@test.local";
            var azienda = db.Aziende.OrderBy(x => x.Id).FirstOrDefault();
            if (azienda is null)
            {
                azienda = new Azienda { RagioneSociale = "Azienda test Outlook", CrmKey = "OUTLOOK-TEST", QualificaId = db.Qualifiche.OrderBy(x => x.Id).Select(x => x.Id).First() };
                db.Aziende.Add(azienda);
                db.SaveChanges();
            }
            var contact = db.Contatti.OrderBy(x => x.Id).FirstOrDefault() ?? new Contatto { AziendaId = azienda.Id, Nome = "Cliente test" };
            if (contact.Id == 0) db.Contatti.Add(contact);
            contact.Email = "cliente@example.com";
            db.SaveChanges();
            return 0;
        });
    }
}
