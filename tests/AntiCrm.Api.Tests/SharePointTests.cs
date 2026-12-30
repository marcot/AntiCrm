using System.Net;
using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.SharePoint;
using AntiCrm.Api.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

/// <summary>
/// Pubblicazione su SharePoint con Microsoft simulato: wizard di collegamento, pubblicazione, ciclo di vita
/// delle anomalie, Log di sistema, email agli Admin, avviso agli utenti, anti-rumore e assenza di segreti nei log.
/// </summary>
public class SharePointTests(SharePointApp app) : IClassFixture<SharePointApp>
{
    private const string ClientId = "11111111-2222-3333-4444-555555555555";
    private DateTime _ora = DateTime.UtcNow;

    private MicrosoftFinto Ms => app.Services.GetRequiredService<MicrosoftFinto>();
    private PubblicazioneSharePoint Pub => app.Services.GetRequiredService<PubblicazioneSharePoint>();
    private void Avanza(TimeSpan t) => _ora += t;

    /// <summary>Riparte da zero: Microsoft vuoto, nessuna impostazione, nessun log, orologio nostro.</summary>
    private async Task<ApiClient> PreparaAsync()
    {
        Ms.Azzera();
        _ora = DateTime.UtcNow;
        Pub.Adesso = () => _ora;
        app.WithDb(db =>
        {
            db.Impostazioni.Where(i => i.Chiave.StartsWith("sharepoint.")).ExecuteDelete();
            db.Set<LogSistema>().Where(l => l.Categoria == "SharePoint").ExecuteDelete();
            return 0;
        });
        while (app.Mail.Sent.TryDequeue(out _)) { }
        var c = await app.ClientAsync();
        if (!app.WithDb(db => db.Aziende.Any(a => a.PartitaIva == "07207120010")))
        {
            await c.CreaAziendaAsync("Insoft Osra S.r.l.", new() { ["partitaIva"] = "07207120010", ["citta"] = "Venaria Reale" });
            await c.CreaAziendaAsync("01 Informatica S.r.l.", new() { ["partitaIva"] = "01156360479", ["citta"] = "Pescia" });
        }
        return c;
    }

    private static async Task CollegaAsync(ApiClient c, string? segreto = "SECRET-VALUE")
    {
        var r = await c.PutAsync("/api/admin/sharepoint/app", new { tenantId = "tenant-test", clientId = ClientId, segreto, segretoScade = (DateTime?)null });
        await ApiClient.Ok(r);
        var url = new Uri((await c.PostJsonAsync("/api/admin/sharepoint/accedi", new { })).GetProperty("url").GetString()!);
        var query = System.Web.HttpUtility.ParseQueryString(url.Query);
        var ritorno = await c.Http.GetAsync($"/api/integrazioni/microsoft/callback?code=CODE-OK&state={Uri.EscapeDataString(query["state"]!)}");
        Assert.Contains("collegato=1", ritorno.RequestMessage!.RequestUri!.Query);
    }

    private static async Task<JsonElement> ScegliCreaAsync(ApiClient c, string? nome = null)
    {
        var cartella = await c.PostJsonAsync("/api/admin/sharepoint/cartella", new { driveId = MicrosoftFinto.DriveId, parentId = (string?)null, nome = $"Condivisi-{Guid.NewGuid():N}"[..14] });
        return await c.PostJsonAsync("/api/admin/sharepoint/file/crea", new
        {
            siteId = MicrosoftFinto.SiteId, siteNome = "Vendite", driveId = MicrosoftFinto.DriveId, driveNome = "Documenti",
            cartellaId = cartella.GetProperty("id").GetString(), cartellaPercorso = "/Condivisi", nome,
        });
    }

    /// <summary>Wizard completo: app, accesso, cartella, nuovo file, pubblicazione attiva ogni 15 minuti.</summary>
    private async Task<(ApiClient Admin, string FileId)> ConfiguraAsync()
    {
        var c = await PreparaAsync();
        await CollegaAsync(c);
        var file = await ScegliCreaAsync(c);
        await ApiClient.Ok(await c.PutAsync("/api/admin/sharepoint/impostazioni", new { frequenzaMinuti = 15, attiva = true, colonneEscluse = Array.Empty<string>() }));
        return (c, file.GetProperty("fileId").GetString()!);
    }

    private List<LogSistema> Log(string? evento = null) => app.WithDb(db =>
        db.Set<LogSistema>().Where(l => l.Categoria == "SharePoint" && (evento == null || l.Evento == evento)).OrderBy(l => l.Id).ToList());

    private async Task<JsonElement> StatoAsync(ApiClient c) => (await c.GetJsonAsync("/api/admin/sharepoint")).GetProperty("stato");

    private async Task<ApiClient> UtenteAsync()
    {
        var email = $"utente-{Guid.NewGuid():N}@test.local";
        using (var scope = app.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var user = new AppUser { UserName = email, Email = email, EmailConfirmed = true, NomeVisualizzato = "Utente" };
            Assert.True((await users.CreateAsync(user, "password-utente-123")).Succeeded);
            Assert.True((await users.AddToRoleAsync(user, Ruoli.User)).Succeeded);
        }
        return await app.ClientAsync(email, "password-utente-123");
    }

    private static HttpResponseMessage? SoloScritture(HttpRequestMessage r, HttpResponseMessage risposta) =>
        r.Method == HttpMethod.Put && r.RequestUri!.AbsolutePath.EndsWith("/content") ? risposta : null;

    // ---- Wizard

    [Fact]
    public async Task Il_wizard_porta_dall_app_al_foglio_creato_e_la_pubblicazione_di_prova_riesce()
    {
        var c = await PreparaAsync();

        // 1. Dati dell'app
        Assert.Equal(1, (await c.GetJsonAsync("/api/admin/sharepoint")).GetProperty("passo").GetInt32());
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsync("/api/admin/sharepoint/app", new { tenantId = "t", clientId = "non-un-guid", segreto = "x" })).StatusCode);
        await ApiClient.Ok(await c.PutAsync("/api/admin/sharepoint/app", new { tenantId = "tenant-test", clientId = ClientId, segreto = "SECRET-VALUE", segretoScade = (DateTime?)null }));
        var dopoApp = await c.GetJsonAsync("/api/admin/sharepoint");
        Assert.Equal(2, dopoApp.GetProperty("passo").GetInt32());
        Assert.Equal("http://test.local/api/integrazioni/microsoft/callback", dopoApp.GetProperty("redirectUri").GetString());
        // Il segreto non si restituisce mai
        Assert.DoesNotContain("SECRET-VALUE", dopoApp.ToString());

        // 2. Accedi con Microsoft: l'indirizzo ha PKCE, i permessi giusti e lo stato
        var url = new Uri((await c.PostJsonAsync("/api/admin/sharepoint/accedi", new { })).GetProperty("url").GetString()!);
        Assert.Equal("login.microsoftonline.com", url.Host);
        Assert.StartsWith("/tenant-test/oauth2/v2.0/authorize", url.AbsolutePath);
        var q = System.Web.HttpUtility.ParseQueryString(url.Query);
        Assert.Equal(ClientId, q["client_id"]);
        Assert.Equal("S256", q["code_challenge_method"]);
        Assert.False(string.IsNullOrEmpty(q["code_challenge"]));
        Assert.Equal("http://test.local/api/integrazioni/microsoft/callback", q["redirect_uri"]);
        foreach (var permesso in new[] { "Files.ReadWrite.All", "Sites.Read.All", "offline_access", "User.Read" }) Assert.Contains(permesso, q["scope"]);

        // Un ritorno con uno stato sconosciuto o riusato non collega nulla
        var finto = await c.Http.GetAsync("/api/integrazioni/microsoft/callback?code=CODE-OK&state=inventato");
        Assert.Contains("errore=", finto.RequestMessage!.RequestUri!.Query);
        var ritorno = await c.Http.GetAsync($"/api/integrazioni/microsoft/callback?code=CODE-OK&state={Uri.EscapeDataString(q["state"]!)}");
        Assert.Contains("collegato=1", ritorno.RequestMessage!.RequestUri!.Query);
        var riuso = await c.Http.GetAsync($"/api/integrazioni/microsoft/callback?code=CODE-OK&state={Uri.EscapeDataString(q["state"]!)}");
        Assert.Contains("errore=", riuso.RequestMessage!.RequestUri!.Query);
        var collegato = await c.GetJsonAsync("/api/admin/sharepoint");
        Assert.Equal(3, collegato.GetProperty("passo").GetInt32());
        Assert.Equal("anticrm@azienda.test", collegato.GetProperty("account").GetProperty("email").GetString());
        Assert.DoesNotContain("AT-", collegato.ToString());
        Assert.DoesNotContain("RT-", collegato.ToString());

        // 3. Sito, libreria, cartella
        var siti = await c.GetJsonAsync("/api/admin/sharepoint/siti?q=vendite");
        var siteId = siti[0].GetProperty("id").GetString()!;
        Assert.Equal(MicrosoftFinto.SiteId, siteId);
        var librerie = await c.GetJsonAsync($"/api/admin/sharepoint/librerie?siteId={Uri.EscapeDataString(siteId)}");
        Assert.Equal(MicrosoftFinto.DriveId, librerie[0].GetProperty("id").GetString());
        var cartella = await c.PostJsonAsync("/api/admin/sharepoint/cartella", new { driveId = MicrosoftFinto.DriveId, parentId = (string?)null, nome = "Condivisi" });
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsync("/api/admin/sharepoint/cartella", new { driveId = MicrosoftFinto.DriveId, parentId = (string?)null, nome = "a/b" })).StatusCode);
        var radice = await c.GetJsonAsync($"/api/admin/sharepoint/cartella?driveId={MicrosoftFinto.DriveId}");
        Assert.Contains(radice.EnumerateArray(), x => x.GetProperty("nome").GetString() == "Condivisi" && x.GetProperty("cartella").GetBoolean());

        // 4. Nuovo foglio nel formato previsto, nella cartella scelta
        var file = await c.PostJsonAsync("/api/admin/sharepoint/file/crea", new
        {
            siteId, siteNome = "Vendite", driveId = MicrosoftFinto.DriveId, driveNome = "Documenti",
            cartellaId = cartella.GetProperty("id").GetString(), cartellaPercorso = "/Condivisi", nome = (string?)null,
        });
        Assert.Equal(FoglioAziende.NomeFilePredefinito, file.GetProperty("nome").GetString());
        var creato = Ms.PerId(file.GetProperty("fileId").GetString()!)!;
        Assert.Equal(cartella.GetProperty("id").GetString(), creato.Parent);
        Assert.True(FoglioAziende.Valida(creato.Dati).Valido);
        // Un file con lo stesso nome non si sostituisce mai
        var doppio = await c.PostAsync("/api/admin/sharepoint/file/crea", new
        {
            siteId, siteNome = "Vendite", driveId = MicrosoftFinto.DriveId, driveNome = "Documenti",
            cartellaId = cartella.GetProperty("id").GetString(), cartellaPercorso = "/Condivisi", nome = (string?)null,
        });
        Assert.Equal(HttpStatusCode.Conflict, doppio.StatusCode);
        Assert.Equal(5, (await c.GetJsonAsync("/api/admin/sharepoint")).GetProperty("passo").GetInt32());

        // 5. Attivazione e pubblicazione di prova
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsync("/api/admin/sharepoint/impostazioni", new { frequenzaMinuti = 1, attiva = true, colonneEscluse = Array.Empty<string>() })).StatusCode);
        await ApiClient.Ok(await c.PutAsync("/api/admin/sharepoint/impostazioni", new { frequenzaMinuti = 30, attiva = true, colonneEscluse = new[] { "email", "crmKey", "inesistente" } }));
        var scritture = Ms.Scritture;
        var prova = await c.PostJsonAsync("/api/admin/sharepoint/pubblica", new { });
        Assert.True(prova.GetProperty("riuscita").GetBoolean());
        Assert.Equal(scritture + 1, Ms.Scritture);
        var stato = prova.GetProperty("stato").GetProperty("stato");
        Assert.Equal("Ok", stato.GetProperty("stato").GetString());
        Assert.True(stato.GetProperty("righe").GetInt32() >= 2);
        // La colonna «Email» esclusa non c'è; la chiave CRM resta sempre
        var colonne = (await c.GetJsonAsync("/api/admin/sharepoint")).GetProperty("colonne");
        Assert.False(colonne.EnumerateArray().Single(x => x.GetProperty("id").GetString() == "email").GetProperty("inclusa").GetBoolean());
        Assert.True(colonne.EnumerateArray().Single(x => x.GetProperty("id").GetString() == "crmKey").GetProperty("inclusa").GetBoolean());
        Assert.Contains("Pubblicazione manuale", Log("sharepoint.pubblicazione_manuale").Single().Messaggio);
        Assert.Empty(app.Mail.Sent);
    }

    [Fact]
    public async Task Un_foglio_esistente_si_usa_solo_se_ha_il_formato_previsto()
    {
        var c = await PreparaAsync();
        await CollegaAsync(c);
        var scelta = (string id) => c.PostAsync("/api/admin/sharepoint/file/scegli", new
        {
            siteId = MicrosoftFinto.SiteId, siteNome = "Vendite", driveId = MicrosoftFinto.DriveId, driveNome = "Documenti",
            cartellaId = (string?)null, cartellaPercorso = "/", fileId = id,
        });

        var estraneo = Ms.Aggiungi("Budget.xlsx", "non è un excel"u8.ToArray());
        var r = await scelta(estraneo.Id);
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("non ha il formato previsto", await r.Content.ReadAsStringAsync());
        Assert.Equal("non è un excel"u8.ToArray(), Ms.PerId(estraneo.Id)!.Dati);
        Assert.Equal(3, (await c.GetJsonAsync("/api/admin/sharepoint")).GetProperty("passo").GetInt32());

        var testo = Ms.Aggiungi("note.txt", "x"u8.ToArray());
        Assert.Equal(HttpStatusCode.BadRequest, (await scelta(testo.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await scelta("non-esiste")).StatusCode);

        using var scope = app.Services.CreateScope();
        var valido = await FoglioAziende.GeneraAsync(scope.ServiceProvider.GetRequiredService<AppDbContext>(),
            scope.ServiceProvider.GetRequiredService<AntiCrm.Api.Domain.ChiaveBlackList>(),
            scope.ServiceProvider.GetRequiredService<AntiCrm.Api.Features.Query.QueryService>(), null, DateTime.UtcNow, null, CancellationToken.None);
        var buono = Ms.Aggiungi("Aziende-vecchio.xlsx", valido.Contenuto);
        await ApiClient.Ok(await scelta(buono.Id));
        Assert.Equal(5, (await c.GetJsonAsync("/api/admin/sharepoint")).GetProperty("passo").GetInt32());
    }

    [Fact]
    public async Task Le_pagine_di_amministrazione_sono_riservate_ai_soli_Admin_ma_lo_stato_e_per_tutti()
    {
        await PreparaAsync();
        var utente = await UtenteAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await utente.GetAsync("/api/admin/sharepoint")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await utente.PostAsync("/api/admin/sharepoint/pubblica", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await utente.PostAsync("/api/admin/sharepoint/accedi", new { })).StatusCode);
        var anonimo = await app.ClientAsync(email: null);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonimo.GetAsync("/api/sharepoint/stato")).StatusCode);
        var stato = await utente.GetJsonAsync("/api/sharepoint/stato");
        Assert.False(stato.GetProperty("anomalia").GetBoolean());
        // Lo stato pubblico non rivela altro che «c'è un'anomalia» e da quando
        Assert.Equal(2, stato.EnumerateObject().Count());
    }

    // ---- Anomalie

    [Fact]
    public async Task Un_guasto_transitorio_e_un_avviso_nel_log_senza_email_ne_avviso_agli_utenti_poi_si_risolve_da_solo()
    {
        var (admin, fileId) = await ConfiguraAsync();
        var utente = await UtenteAsync();
        Ms.Intercetta = r => SoloScritture(r, MicrosoftFinto.ErroreGraph(HttpStatusCode.ServiceUnavailable, "serviceNotAvailable", "Servizio non disponibile"));

        var esito = await Pub.PubblicaAsync(manuale: false, CancellationToken.None);
        Assert.False(esito.Riuscita);
        var stato = await StatoAsync(admin);
        Assert.Equal("Avviso", stato.GetProperty("stato").GetString());
        Assert.Equal(1, stato.GetProperty("tentativi").GetInt32());
        var ritentata = Log("sharepoint.pubblicazione_ritentata").Single();
        Assert.Equal("Avviso", ritentata.Livello);
        Assert.Contains("request-id=", ritentata.Dettagli);
        Assert.Contains("client-request-id=", ritentata.Dettagli);
        Assert.Empty(app.Mail.Sent);
        Assert.False((await utente.GetJsonAsync("/api/sharepoint/stato")).GetProperty("anomalia").GetBoolean());

        // Prima dell'attesa non si ritenta
        var richieste = Ms.RichiesteGraph;
        await Pub.ControllaAsync(CancellationToken.None);
        Assert.Equal(richieste, Ms.RichiesteGraph);

        // Passata l'attesa, il guasto è finito: si ripubblica da sé e il foglio torna ad Ok
        Ms.Intercetta = null;
        Avanza(TimeSpan.FromMinutes(2));
        await Pub.ControllaAsync(CancellationToken.None);
        Assert.Equal("Ok", (await StatoAsync(admin)).GetProperty("stato").GetString());
        Assert.Empty(app.Mail.Sent);
        // Ripristino dopo un solo avviso: se ne dà notizia nel log, non per email (non c'era stata nessuna email)
        Assert.Single(Log("sharepoint.pubblicazione_ripristinata"));
        Assert.True(FoglioAziende.Valida(Ms.PerId(fileId)!.Dati).Valido);
    }

    [Fact]
    public async Task Tentativi_esauriti_errore_nel_log_email_agli_Admin_avviso_agli_utenti_promemoria_e_ripristino()
    {
        var (admin, _) = await ConfiguraAsync();
        var utente = await UtenteAsync();
        Ms.Intercetta = r => SoloScritture(r, MicrosoftFinto.ErroreGraph(HttpStatusCode.TooManyRequests, "activityLimitReached", "Troppe richieste"));

        await Pub.PubblicaAsync(manuale: false, CancellationToken.None);
        for (var i = 0; i < PubblicazioneSharePoint.Attese.Length - 1; i++)
        {
            Avanza(TimeSpan.FromMinutes(20));
            await Pub.ControllaAsync(CancellationToken.None);
        }
        var stato = await StatoAsync(admin);
        Assert.Equal("Errore", stato.GetProperty("stato").GetString());
        Assert.Equal(PubblicazioneSharePoint.Attese.Length, stato.GetProperty("tentativi").GetInt32());

        // Anti-rumore: i tentativi ritentati sono una sola riga di log, e un solo errore finale
        Assert.Single(Log("sharepoint.pubblicazione_ritentata"));
        var fallita = Log("sharepoint.pubblicazione_fallita").Single();
        Assert.Equal("Errore", fallita.Livello);
        Assert.Contains("5 tentativi", fallita.Messaggio);

        // Una sola email agli Admin, senza dettagli tecnici dei token
        var mail = Assert.Single(app.Mail.Sent);
        Assert.Equal(TestApp.AdminEmail, mail.To);
        Assert.Contains("si è fermata", mail.Subject);
        Assert.Contains("I dati in AntiCRM sono corretti", mail.Text);
        // Gli utenti vedono l'anomalia, senza dettagli
        var pubblico = await utente.GetJsonAsync("/api/sharepoint/stato");
        Assert.True(pubblico.GetProperty("anomalia").GetBoolean());
        Assert.NotEqual(JsonValueKind.Null, pubblico.GetProperty("dal").ValueKind);
        Assert.Equal(
            new[] { "anomalia", "dal" },
            pubblico.EnumerateObject().Select(proprieta => proprieta.Name).OrderBy(nome => nome, StringComparer.Ordinal));

        // Dopo un'ora si ritenta ancora, ma niente email nuova e niente nuova riga di log entro 6 ore
        Avanza(PubblicazioneSharePoint.AttesaDopoErrore + TimeSpan.FromMinutes(1));
        await Pub.ControllaAsync(CancellationToken.None);
        Assert.Single(app.Mail.Sent);
        Assert.Single(Log("sharepoint.pubblicazione_fallita"));

        // Dopo più di 24 ore dalla prima email arriva il promemoria, e il log si riscrive con il conteggio
        Avanza(TimeSpan.FromHours(25));
        await Pub.ControllaAsync(CancellationToken.None);
        Assert.Equal(2, app.Mail.Sent.Count);
        Assert.Contains("promemoria", app.Mail.Sent.Last().Subject);
        Assert.Equal(2, Log("sharepoint.pubblicazione_fallita").Count);
        Assert.Contains("altri", Log("sharepoint.pubblicazione_fallita").Last().Messaggio);

        // Ripristino: log informativo, email di chiusura e l'avviso degli utenti sparisce
        Ms.Intercetta = null;
        Avanza(TimeSpan.FromMinutes(61));
        await Pub.ControllaAsync(CancellationToken.None);
        Assert.Equal("Ok", (await StatoAsync(admin)).GetProperty("stato").GetString());
        Assert.Equal("Informazione", Log("sharepoint.pubblicazione_ripristinata").Single().Livello);
        Assert.Equal(3, app.Mail.Sent.Count);
        Assert.Contains("ripristinata", app.Mail.Sent.Last().Subject);
        Assert.False((await utente.GetJsonAsync("/api/sharepoint/stato")).GetProperty("anomalia").GetBoolean());
    }

    [Fact]
    public async Task Con_l_accesso_non_piu_valido_serve_ricollegare_e_non_si_ritenta_da_soli()
    {
        var (admin, _) = await ConfiguraAsync();
        var utente = await UtenteAsync();
        Ms.RevocaTokenAccesso();
        Ms.RifiutaRinnovo = true;

        await Pub.PubblicaAsync(manuale: false, CancellationToken.None);
        var stato = await StatoAsync(admin);
        Assert.Equal("DaRicollegare", stato.GetProperty("stato").GetString());
        Assert.Equal("Ricollega l'account", stato.GetProperty("azione").GetString());
        var log = Log("sharepoint.da_ricollegare").Single();
        Assert.Equal("Errore", log.Livello);
        Assert.Contains("invalid_grant", log.Messaggio);
        Assert.DoesNotContain("Trace", log.Messaggio);
        Assert.Single(app.Mail.Sent);
        Assert.True((await utente.GetJsonAsync("/api/sharepoint/stato")).GetProperty("anomalia").GetBoolean());

        // Nessun ritentativo automatico, nemmeno dopo ore
        var richieste = Ms.Richieste.Count;
        Avanza(TimeSpan.FromHours(3));
        await Pub.ControllaAsync(CancellationToken.None);
        Assert.Equal(richieste, Ms.Richieste.Count);

        // L'Admin ricollega: la pubblicazione riparte e si chiude l'anomalia
        Ms.RifiutaRinnovo = false;
        await CollegaAsync(admin, segreto: null);
        Assert.Equal("Avviso", (await StatoAsync(admin)).GetProperty("stato").GetString());
        await Pub.ControllaAsync(CancellationToken.None);
        Assert.Equal("Ok", (await StatoAsync(admin)).GetProperty("stato").GetString());
        Assert.Single(Log("sharepoint.pubblicazione_ripristinata"));
        Assert.Contains("ripristinata", app.Mail.Sent.Last().Subject);
    }

    [Fact]
    public async Task Il_token_scaduto_si_rinnova_da_solo_senza_disturbare_nessuno()
    {
        var (admin, _) = await ConfiguraAsync();
        Ms.RevocaTokenAccesso();   // il token d'accesso non vale più, ma il rinnovo funziona
        var esito = await Pub.PubblicaAsync(manuale: false, CancellationToken.None);
        Assert.True(esito.Riuscita);
        Assert.Equal("Ok", (await StatoAsync(admin)).GetProperty("stato").GetString());
        Assert.Empty(app.Mail.Sent);
        Assert.Empty(Log());
    }

    [Fact]
    public async Task Un_segreto_non_piu_valido_dice_di_inserirne_uno_nuovo()
    {
        var (admin, _) = await ConfiguraAsync();
        await ApiClient.Ok(await admin.PutAsync("/api/admin/sharepoint/app", new { tenantId = "tenant-test", clientId = ClientId, segreto = "SEGRETO-SCADUTO", segretoScade = (DateTime?)null }));
        Ms.RevocaTokenAccesso();
        await Pub.PubblicaAsync(manuale: false, CancellationToken.None);
        var stato = await StatoAsync(admin);
        Assert.Equal("DaRicollegare", stato.GetProperty("stato").GetString());
        Assert.Equal("Inserisci un nuovo segreto", stato.GetProperty("azione").GetString());
        Assert.Contains("invalid_client", Log("sharepoint.da_ricollegare").Single().Messaggio);
    }

    [Fact]
    public async Task Una_modifica_esterna_e_segnalata_e_sovrascritta_ma_un_file_cambiato_di_formato_non_si_tocca()
    {
        var (admin, fileId) = await ConfiguraAsync();

        // Un utente corregge una cella nel foglio: avviso nel log, poi il foglio torna quello di AntiCRM
        using (var scope = app.Services.CreateScope())
        {
            var valido = (await FoglioAziende.GeneraAsync(scope.ServiceProvider.GetRequiredService<AppDbContext>(),
                scope.ServiceProvider.GetRequiredService<AntiCrm.Api.Domain.ChiaveBlackList>(),
                scope.ServiceProvider.GetRequiredService<AntiCrm.Api.Features.Query.QueryService>(), null, DateTime.UtcNow, null, CancellationToken.None)).Contenuto;
            Ms.ModificaEsterna(fileId, valido.Concat(new byte[] { 0 }).ToArray());
        }
        await Pub.PubblicaAsync(manuale: false, CancellationToken.None);
        var esterna = Log("sharepoint.modifica_esterna").Single();
        Assert.Equal("Avviso", esterna.Livello);
        Assert.Contains("Mario Rossi", esterna.Messaggio);
        Assert.Equal("Ok", (await StatoAsync(admin)).GetProperty("stato").GetString());
        Assert.True(FoglioAziende.Valida(Ms.PerId(fileId)!.Dati).Valido);

        // Un utente sostituisce il file con un altro documento: non lo si sovrascrive, serve un intervento
        var altroDocumento = "documento qualsiasi"u8.ToArray();
        Ms.ModificaEsterna(fileId, altroDocumento);
        await Pub.PubblicaAsync(manuale: false, CancellationToken.None);
        Assert.Equal(altroDocumento, Ms.PerId(fileId)!.Dati);
        var stato = await StatoAsync(admin);
        Assert.Equal("Errore", stato.GetProperty("stato").GetString());
        Assert.Equal("Scegli un altro file", stato.GetProperty("azione").GetString());
        Assert.Equal(JsonValueKind.Null, stato.GetProperty("prossimoTentativo").ValueKind);
        Assert.Equal("Errore", Log("sharepoint.file_non_valido").Single().Livello);
        Assert.Single(app.Mail.Sent);

        // Senza ritentativi automatici
        var scritture = Ms.Scritture;
        Avanza(TimeSpan.FromHours(5));
        await Pub.ControllaAsync(CancellationToken.None);
        Assert.Equal(scritture, Ms.Scritture);
    }

    [Fact]
    public async Task Se_il_file_sparisce_o_manca_il_permesso_e_un_errore_con_l_azione_da_fare()
    {
        var (admin, fileId) = await ConfiguraAsync();
        Ms.Intercetta = r => r.RequestUri!.AbsolutePath.Contains("/items/") && r.Method == HttpMethod.Get && !r.RequestUri.AbsolutePath.EndsWith("/children")
            ? MicrosoftFinto.ErroreGraph(HttpStatusCode.Forbidden, "accessDenied", "Accesso negato") : null;
        await Pub.PubblicaAsync(manuale: false, CancellationToken.None);
        var stato = await StatoAsync(admin);
        Assert.Equal("Errore", stato.GetProperty("stato").GetString());
        Assert.Contains("permesso", stato.GetProperty("motivo").GetString());
        Assert.Contains("accessDenied", Log("sharepoint.pubblicazione_fallita").Single().Messaggio + Log("sharepoint.pubblicazione_fallita").Single().Dettagli);
        Assert.Single(app.Mail.Sent);

        Ms.Intercetta = null;
        Ms.PerId(fileId)!.Nome = "x"; // il file esiste ancora
        Avanza(TimeSpan.FromMinutes(61));
        await Pub.ControllaAsync(CancellationToken.None);
        Assert.Equal("Ok", (await StatoAsync(admin)).GetProperty("stato").GetString());
    }

    [Fact]
    public async Task Un_controllo_fermo_da_troppo_tempo_e_in_ritardo_per_gli_utenti_e_si_registra_una_volta()
    {
        var (admin, _) = await ConfiguraAsync();
        var utente = await UtenteAsync();
        Assert.False((await utente.GetJsonAsync("/api/sharepoint/stato")).GetProperty("anomalia").GetBoolean());

        // Il lavoro di pubblicazione non gira per ore: lo si vede anche senza che giri (calcolato in lettura)
        Avanza(TimeSpan.FromHours(3));
        Assert.True((await utente.GetJsonAsync("/api/sharepoint/stato")).GetProperty("anomalia").GetBoolean());
        Assert.True((await StatoAsync(admin)).GetProperty("inRitardo").GetBoolean());

        // Alla ripartenza si registra l'evento una volta sola e il controllo torna aggiornato
        await Pub.ControllaAsync(CancellationToken.None);
        var ritardo = Log("sharepoint.in_ritardo").Single();
        Assert.Equal("Avviso", ritardo.Livello);
        Assert.False((await utente.GetJsonAsync("/api/sharepoint/stato")).GetProperty("anomalia").GetBoolean());
        await Pub.ControllaAsync(CancellationToken.None);
        Assert.Single(Log("sharepoint.in_ritardo"));
    }

    [Fact]
    public async Task Il_segreto_in_scadenza_avvisa_una_volta_nel_log_e_per_email()
    {
        var (admin, _) = await ConfiguraAsync();
        await ApiClient.Ok(await admin.PutAsync("/api/admin/sharepoint/app",
            new { tenantId = "tenant-test", clientId = ClientId, segreto = (string?)null, segretoScade = (DateTime?)_ora.AddDays(10) }));
        await Pub.ControllaAsync(CancellationToken.None);
        var avviso = Log("sharepoint.segreto_in_scadenza").Single();
        Assert.Equal("Avviso", avviso.Livello);
        Assert.Contains("scade il", avviso.Messaggio);
        var mail = Assert.Single(app.Mail.Sent);
        Assert.Contains("segreto", mail.Subject);
        await Pub.ControllaAsync(CancellationToken.None);
        Assert.Single(Log("sharepoint.segreto_in_scadenza"));
        Assert.Single(app.Mail.Sent);
        // Dopo una settimana ricorda di nuovo
        Avanza(TimeSpan.FromDays(8));
        await Pub.ControllaAsync(CancellationToken.None);
        Assert.Equal(2, Log("sharepoint.segreto_in_scadenza").Count);
    }

    [Fact]
    public async Task Le_modifiche_ai_dati_si_pubblicano_dopo_una_pausa_e_senza_modifiche_non_si_riscrive_il_file()
    {
        var (admin, fileId) = await ConfiguraAsync();
        var scritture = Ms.Scritture;
        await Pub.ControllaAsync(CancellationToken.None);
        Avanza(TimeSpan.FromMinutes(30));
        await Pub.ControllaAsync(CancellationToken.None);
        Assert.Equal(scritture, Ms.Scritture);          // nulla è cambiato: nessuna scrittura

        var id = await admin.CreaAziendaAsync($"Nuova {Guid.NewGuid():N}", new() { ["citta"] = "Alba" });
        Assert.True(id > 0);
        _ora = DateTime.UtcNow;                            // la modifica è appena avvenuta, in tempo reale
        await Pub.ControllaAsync(CancellationToken.None);
        Assert.Equal(scritture, Ms.Scritture);          // appena modificato: si aspetta che le modifiche si fermino

        Avanza(TimeSpan.FromMinutes(20));
        await Pub.ControllaAsync(CancellationToken.None);
        Assert.Equal(scritture + 1, Ms.Scritture);
        Assert.True(Ms.PerId(fileId)!.Dati.Length > 0);
        Assert.Equal("Ok", (await StatoAsync(admin)).GetProperty("stato").GetString());
        Assert.Empty(Log());                             // la pubblicazione riuscita non lascia tracce nel log
        Assert.Empty(app.Mail.Sent);
    }

    [Fact]
    public async Task Nei_log_non_finiscono_ne_segreti_ne_token_e_un_guasto_delle_email_non_ferma_la_pubblicazione()
    {
        var (admin, _) = await ConfiguraAsync();
        Ms.Intercetta = r => SoloScritture(r, MicrosoftFinto.ErroreGraph(HttpStatusCode.Forbidden, "accessDenied", "Accesso negato"));
        await Pub.PubblicaAsync(manuale: false, CancellationToken.None);
        Ms.Intercetta = null;
        Ms.RevocaTokenAccesso(); Ms.RifiutaRinnovo = true;
        Avanza(TimeSpan.FromMinutes(61));
        await Pub.ControllaAsync(CancellationToken.None);
        var righe = Log();
        Assert.NotEmpty(righe);
        foreach (var l in righe)
        {
            var testo = $"{l.Messaggio} {l.Dettagli}";
            Assert.DoesNotContain("SECRET-VALUE", testo);
            Assert.DoesNotContain("AT-", testo);
            Assert.DoesNotContain("RT-", testo);
            Assert.DoesNotContain("Bearer", testo);
        }
        Assert.DoesNotContain("SECRET-VALUE", (await admin.GetJsonAsync("/api/admin/sharepoint")).ToString());
        Assert.DoesNotContain("SECRET-VALUE", (await admin.GetJsonAsync("/api/admin/log-sistema?q=sharepoint")).ToString());
    }

    [Fact]
    public async Task Scollegare_l_account_ferma_la_pubblicazione_e_cancella_l_accesso()
    {
        var (admin, _) = await ConfiguraAsync();
        await ApiClient.Ok(await admin.DeleteAsync("/api/admin/sharepoint/account"));
        var dopo = await admin.GetJsonAsync("/api/admin/sharepoint");
        Assert.Equal(JsonValueKind.Null, dopo.GetProperty("account").ValueKind);
        Assert.False(dopo.GetProperty("config").GetProperty("attiva").GetBoolean());
        var richieste = Ms.Richieste.Count;
        Avanza(TimeSpan.FromHours(2));
        await Pub.ControllaAsync(CancellationToken.None);
        Assert.Equal(richieste, Ms.Richieste.Count);
    }

    // ---- Limiti alle risorse

    [Fact]
    public async Task Un_file_di_destinazione_enorme_non_si_scarica_e_non_si_sovrascrive()
    {
        var (admin, fileId) = await ConfiguraAsync();
        Ms.ModificaEsterna(fileId, new byte[(int)GraphClient.LimiteDownload + 1024]);
        await Pub.PubblicaAsync(manuale: false, CancellationToken.None);
        Assert.Equal("Errore", (await StatoAsync(admin)).GetProperty("stato").GetString());
        Assert.Contains("pesa", Log("sharepoint.file_non_valido").Single().Messaggio);
        Assert.DoesNotContain(Ms.Richieste, r => r.EndsWith("/content") && r.StartsWith("GRAPH GET"));
        Assert.Equal((int)GraphClient.LimiteDownload + 1024, Ms.PerId(fileId)!.Dati.Length);
    }

    [Fact]
    public async Task Se_Graph_manda_piu_dati_del_dichiarato_il_download_si_ferma_al_limite()
    {
        var (admin, fileId) = await ConfiguraAsync();
        Ms.ModificaEsterna(fileId, "piccolo"u8.ToArray());   // dichiarato piccolo: si prova a scaricarlo per controllarlo
        Ms.Intercetta = r => r.Method == HttpMethod.Get && r.RequestUri!.AbsolutePath.EndsWith("/content")
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new FlussoInfinito()) }
            : null;
        await Pub.PubblicaAsync(manuale: false, CancellationToken.None);
        Assert.Equal("Errore", (await StatoAsync(admin)).GetProperty("stato").GetString());
        Assert.Contains("pesa", Log("sharepoint.file_non_valido").Single().Messaggio);
    }

    private sealed class FlussoInfinito : Stream
    {
        public override int Read(byte[] buffer, int offset, int count) { Array.Clear(buffer, offset, count); return count; }
        public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Fact]
    public void Uno_zip_che_si_espande_a_dismisura_non_si_apre()
    {
        using var ms = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        {
            using var voce = zip.CreateEntry("xl/worksheets/sheet1.xml", System.IO.Compression.CompressionLevel.SmallestSize).Open();
            var blocco = new byte[1024 * 1024];
            for (var i = 0; i < 210; i++) voce.Write(blocco);
        }
        Assert.True(ms.Length < 5 * 1024 * 1024, "lo zip di prova deve essere piccolo");
        var esito = FoglioAziende.Valida(ms.ToArray());
        Assert.False(esito.Valido);
        Assert.Contains("decompresso", esito.Problemi.Single());
    }

    [Fact]
    public async Task Premere_Pubblica_ora_mentre_una_pubblicazione_e_in_corso_non_accoda_altro_lavoro()
    {
        var (admin, _) = await ConfiguraAsync();
        using var dentro = new ManualResetEventSlim();
        using var rilascia = new ManualResetEventSlim();
        Ms.Intercetta = r =>
        {
            if (r.Method != HttpMethod.Put || !r.RequestUri!.AbsolutePath.EndsWith("/content")) return null;
            dentro.Set();
            rilascia.Wait(TimeSpan.FromSeconds(20));
            return null;
        };
        var prima = Task.Run(() => Pub.PubblicaAsync(manuale: true, CancellationToken.None));
        Assert.True(dentro.Wait(TimeSpan.FromSeconds(20)));
        var scritture = Ms.Scritture;
        var seconda = await Pub.PubblicaAsync(manuale: true, CancellationToken.None);
        Assert.False(seconda.Eseguita);
        Assert.Contains("già in corso", seconda.Messaggio);
        var viaApi = await admin.PostJsonAsync("/api/admin/sharepoint/pubblica", new { });
        Assert.False(viaApi.GetProperty("eseguita").GetBoolean());
        Assert.Equal(scritture, Ms.Scritture);
        rilascia.Set();
        Assert.True((await prima).Riuscita);
    }

    [Fact]
    public async Task Gli_accessi_in_sospeso_hanno_un_tetto_e_i_piu_vecchi_si_scartano()
    {
        var c = await PreparaAsync();
        await ApiClient.Ok(await c.PutAsync("/api/admin/sharepoint/app", new { tenantId = "tenant-test", clientId = ClientId, segreto = "SECRET-VALUE", segretoScade = (DateTime?)null }));
        string State(JsonElement r) => System.Web.HttpUtility.ParseQueryString(new Uri(r.GetProperty("url").GetString()!).Query)["state"]!;
        var primo = State(await c.PostJsonAsync("/api/admin/sharepoint/accedi", new { }));
        string ultimo = primo;
        for (var i = 0; i < 60; i++) ultimo = State(await c.PostJsonAsync("/api/admin/sharepoint/accedi", new { }));
        var scartato = await c.Http.GetAsync($"/api/integrazioni/microsoft/callback?code=CODE-OK&state={Uri.EscapeDataString(primo)}");
        Assert.Contains("errore=", scartato.RequestMessage!.RequestUri!.Query);
        var recente = await c.Http.GetAsync($"/api/integrazioni/microsoft/callback?code=CODE-OK&state={Uri.EscapeDataString(ultimo)}");
        Assert.Contains("collegato=1", recente.RequestMessage!.RequestUri!.Query);
    }
}
