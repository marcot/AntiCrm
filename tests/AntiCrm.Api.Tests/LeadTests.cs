using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using AntiCrm.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Tests;

public sealed class LeadTests(TestApp app) : ApiTest(app)
{
    [Fact]
    public async Task Defaults_ExposeLeadStatusesAndPipelineStages()
    {
        var client = await App.ClientAsync();

        var stati = await client.GetJsonAsync("/api/admin/sales/stati-lead");
        var fasi = await client.GetJsonAsync("/api/admin/sales/fasi-opportunita");
        var finalita = await client.GetJsonAsync("/api/admin/sales/finalita");

        Assert.Contains(stati.EnumerateArray(), x => x.GetProperty("codice").GetString() == "nuovo");
        Assert.Contains(fasi.EnumerateArray(), x => x.GetProperty("codice").GetString() == "qualificazione");
        Assert.Contains(finalita.EnumerateArray(), x => x.GetProperty("codice").GetString() == "gestione-richiesta");
    }

    [Fact]
    public async Task CreateLead_AssignsCrmKeyAndDefaultStatus()
    {
        var client = await App.ClientAsync();

        var lead = await client.PostJsonAsync("/api/leads", new
        {
            nome = "Ada",
            cognome = "Lovelace",
            email = " Ada@Example.com ",
            azienda = "Analytical Engines",
            fonte = "web",
        });

        Assert.StartsWith("L-", lead.GetProperty("crmKey").GetString());
        Assert.Equal("ada@example.com", lead.GetProperty("email").GetString());
        Assert.Equal("nuovo", lead.GetProperty("stato").GetProperty("codice").GetString());
        // I campi del lead sono quelli dell'oggetto di sistema: non esistono campi liberi fuori dalla definizione.
    }

    [Fact]
    public async Task PublicConsent_StoresProofAndRejectsMissingRequiredConsent()
    {
        using var publicClient = App.CreateClient();
        var accepted = await publicClient.PostAsJsonAsync("/api/public/consensi", new
        {
            email = "person@example.com",
            finalita = "gestione-richiesta",
            versioneInformativa = "1.0",
            concesso = true,
            modulo = "demo",
            submissionId = "submission-1",
        });
        Assert.Equal(HttpStatusCode.Created, accepted.StatusCode);
        var acceptedBody = await accepted.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>(TestApp.Json);
        var token = acceptedBody.GetProperty("tokenRevoca").GetString();

        var stored = App.WithDb(db => db.Consensi.Single(x => x.EmailNormalizzata == "person@example.com"));
        Assert.True(stored.Concesso);
        Assert.Equal("demo", stored.Modulo);
        Assert.Equal("submission-1", stored.SubmissionId);
        Assert.False(string.IsNullOrWhiteSpace(stored.Prova));

        var revoked = await publicClient.PostAsync($"/api/public/consensi/{token}/revoca", null);
        Assert.Equal(HttpStatusCode.NoContent, revoked.StatusCode);
        App.WithDb(db =>
        {
            var consensi = db.Consensi.Where(x => x.EmailNormalizzata == "person@example.com").OrderBy(x => x.RegistratoIl).ToList();
            Assert.Equal(2, consensi.Count);
            Assert.Null(consensi[0].RevocatoIl);
            Assert.NotNull(consensi[1].RevocatoIl);
            return 0;
        });

        var privacyRequest = await publicClient.PostAsJsonAsync("/api/public/privacy-requests", new
        {
            email = "person@example.com",
            tipo = "Accesso",
            descrizione = "Richiedo copia dei dati",
        });
        Assert.Equal(HttpStatusCode.Accepted, privacyRequest.StatusCode);

        var rejected = await publicClient.PostAsJsonAsync("/api/public/consensi", new
        {
            email = "other@example.com",
            finalita = "gestione-richiesta",
            versioneInformativa = "1.0",
            concesso = false,
        });
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
    }

    [Fact]
    public async Task HostedModule_CreatesLeadAndAppliesMapping()
    {
        var client = await App.ClientAsync();
        var config = new
        {
            campi = new[] { new { chiave = "email", obbligatorio = true } },
            mappature = new { email = "email" },
            defaults = new { azienda = "Azienda di default" },
            finalitaObbligatorie = Array.Empty<string>(),
        };
        var created = await client.PostJsonAsync("/api/admin/moduli-web", new
        {
            slug = "demo-lead",
            nome = "Demo Lead",
            attivo = true,
            configurazione = config,
            htmlTemplate = "<h1>Demo</h1><form method=post action={{form.action}}><input name=email></form>",
            cssTemplate = "main { color: navy; }",
        });
        Assert.Equal("demo-lead", created.GetProperty("slug").GetString());
        Assert.Equal("Bozza", created.GetProperty("stato").GetString());
        var moduleId = created.GetProperty("id").GetInt32();

        using var publicClient = App.CreateClient();
        var unpublishedPage = await publicClient.GetAsync("/moduli-web/demo-lead");
        Assert.Equal(HttpStatusCode.NotFound, unpublishedPage.StatusCode);

        var privatePreview = await publicClient.GetAsync($"/api/admin/moduli-web/{moduleId}/anteprima");
        Assert.Equal(HttpStatusCode.Unauthorized, privatePreview.StatusCode);

        var preview = await client.GetAsync($"/api/admin/moduli-web/{moduleId}/anteprima");
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        var previewHtml = await preview.Content.ReadAsStringAsync();
        Assert.Contains("Demo", previewHtml);
        Assert.Contains("form-action 'none'", previewHtml);
        Assert.DoesNotContain("/api/public/moduli-web/demo-lead/submit", previewHtml);

        await client.PostJsonAsync($"/api/admin/moduli-web/{moduleId}/pubblica", new { });
        var page = await publicClient.GetAsync("/moduli-web/demo-lead");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Contains("Content-Security-Policy", page.Headers.ToString());

        var submitted = await publicClient.PostAsJsonAsync("/api/public/moduli-web/demo-lead/submit", new
        {
            campi = new Dictionary<string, string?> { ["email"] = "lead@example.com" },
            submissionId = "web-1",
        });
        Assert.True(submitted.IsSuccessStatusCode, await submitted.Content.ReadAsStringAsync());
        Assert.True(LeadRecordTestHelper.Esiste(App, c => LeadRecordTestHelper.Testo(c, "email") == "lead@example.com"
            && LeadRecordTestHelper.Testo(c, "moduloWeb") == "demo-lead" && LeadRecordTestHelper.Testo(c, "aziendaDichiarata") == "Azienda di default"));
    }

    [Fact]
    public async Task LeadScoringAndConversion_AreAvailableAsExplicitActions()
    {
        var client = await App.ClientAsync();
        var created = await client.PostJsonAsync("/api/leads", new { nome = "Grace", email = "grace@example.com", azienda = "Compilers Inc" });
        var id = created.GetProperty("id").GetInt32();

        await client.PostJsonAsync("/api/admin/sales/regole-scoring", new { nome = "Email presente", campo = "email", operatore = "exists", punti = 25, attiva = true });
        var score = await client.PostJsonAsync($"/api/leads/{id}/score", new { });
        Assert.Equal(25, score.GetProperty("punteggio").GetInt32());

        var conversion = await client.PostJsonAsync($"/api/leads/{id}/converti", new { ragioneSociale = "Compilers Inc", nomeOpportunita = "Licenza annuale" });
        Assert.True(conversion.GetProperty("aziendaId").GetInt32() > 0);
        Assert.True(conversion.GetProperty("contattoId").GetInt32() > 0);
        Assert.True(conversion.GetProperty("opportunitaId").GetInt32() > 0);
        Assert.NotNull(LeadRecordTestHelper.Testo(LeadRecordTestHelper.Campi(App, id), "convertitoIl"));
    }

    [Fact]
    public async Task ConvertLead_TwiceConflictsAndCreatesOneOpportunity()
    {
        var client = await App.ClientAsync();
        var created = await client.PostJsonAsync("/api/leads", new { nome = "Ada", email = $"ada-{Guid.NewGuid():N}@example.com" });
        var id = created.GetProperty("id").GetInt32();

        var prima = await client.PostJsonAsync($"/api/leads/{id}/converti", new { ragioneSociale = "Analytical Engines", nomeOpportunita = "Primo" });
        var opportunitaId = prima.GetProperty("opportunitaId").GetInt32();
        var seconda = await client.PostAsync($"/api/leads/{id}/converti", new { ragioneSociale = "Analytical Engines", nomeOpportunita = "Secondo" });
        Assert.Equal(HttpStatusCode.Conflict, seconda.StatusCode);

        // Una sola opportunità, quella della prima conversione: la seconda non crea nulla.
        Assert.Equal(1, App.WithDb(db => db.RecordOggetto.Count(x => x.Id == opportunitaId && x.Titolo == "Primo")));
        Assert.Equal(0, App.WithDb(db => db.RecordOggetto.Count(x => x.Titolo == "Secondo")));
    }

    [Fact]
    public async Task MarketingConsent_RequiresDoubleOptInAndCanBeConfirmed()
    {
        var client = await App.ClientAsync();
        await client.PutJsonAsync("/api/admin/sales/finalita/marketing", new { conservazioneGiorni = 365, richiedeDoubleOptIn = true, attiva = true });
        while (App.Mail.Sent.TryDequeue(out _)) { }

        using var publicClient = App.CreateClient();
        var email = $"double-{Guid.NewGuid():N}@example.com";
        var response = await publicClient.PostAsJsonAsync("/api/public/consensi", new
        {
            email, finalita = "marketing", versioneInformativa = "1.0", concesso = true,
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var mail = Assert.Single(App.Mail.Sent);
        var token = Regex.Match(mail.Text, @"/api/public/consensi/opt-in/([A-F0-9]+)").Groups[1].Value;
        Assert.NotEmpty(token);
        var confirmed = await publicClient.PostAsync($"/api/public/consensi/opt-in/{token}", null);
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        Assert.True(App.WithDb(db => db.Consensi.Single(x => x.EmailNormalizzata == email).Concesso));
    }

    [Fact]
    public async Task RetentionRun_AnonymizesExpiredLeadAndConsent()
    {
        var client = await App.ClientAsync();
        var email = $"retention-{Guid.NewGuid():N}@example.com";
        var lead = await client.PostJsonAsync("/api/leads", new { nome = "Da anonimizzare", email });
        using var publicClient = App.CreateClient();
        var consent = await publicClient.PostAsJsonAsync("/api/public/consensi", new
        {
            email, finalita = "profilazione", versioneInformativa = "1.0", concesso = true,
        });
        Assert.Equal(HttpStatusCode.Created, consent.StatusCode);
        App.WithDb(db =>
        {
            var old = DateTime.UtcNow.AddDays(-10);
            db.Database.ExecuteSqlInterpolated($"UPDATE RecordOggetto SET CreatedAt = {old} WHERE Id = {lead.GetProperty("id").GetInt32()}");
            var record = db.Consensi.Single(x => x.EmailNormalizzata == email);
            record.RegistratoIl = old;
            db.FinalitaTrattamenti.Single(x => x.Codice == "profilazione").ConservazioneGiorni = 1;
            db.SaveChanges();
            return 0;
        });
        var result = await client.PostJsonAsync("/api/admin/sales/retention/run", new { });
        Assert.True(result.GetProperty("leadAnonimizzati").GetInt32() >= 1);
        Assert.Null(LeadRecordTestHelper.Testo(LeadRecordTestHelper.Campi(App, lead.GetProperty("id").GetInt32()), "email"));
        Assert.True(App.WithDb(db => db.Consensi.Single(x => x.Id > 0 && x.EmailNormalizzata == null && x.AnonimizzatoIl != null) is not null));
    }

    [Fact]
    public async Task HostedModule_AcceptsBrowserFormPostAndRedirectsToThankYou()
    {
        var client = await App.ClientAsync();
        var slug = $"form-{Guid.NewGuid():N}"[..20];
        var created = await client.PostJsonAsync("/api/admin/moduli-web", new
        {
            slug,
            nome = "Form browser",
            attivo = true,
            configurazione = new { campi = new[] { new { chiave = "email", obbligatorio = true } }, mappature = new { email = "email" }, finalitaObbligatorie = Array.Empty<string>() },
            htmlTemplate = "",
            cssTemplate = "",
        });
        await client.PostJsonAsync($"/api/admin/moduli-web/{created.GetProperty("id").GetInt32()}/pubblica", new { });

        using var publicClient = App.CreateClient();
        var email = $"form-{Guid.NewGuid():N}@example.com";
        var page = await publicClient.GetAsync($"/moduli-web/{slug}");
        Assert.Contains("name=email", await page.Content.ReadAsStringAsync());

        // Il browser invia il form come application/x-www-form-urlencoded e segue il redirect alla pagina di conferma.
        var submitted = await publicClient.PostAsync($"/api/public/moduli-web/{slug}/submit", new FormUrlEncodedContent(new Dictionary<string, string> { ["email"] = email }));
        Assert.Equal(HttpStatusCode.OK, submitted.StatusCode);
        Assert.Contains("Abbiamo ricevuto la tua richiesta", await submitted.Content.ReadAsStringAsync());
        Assert.True(LeadRecordTestHelper.Esiste(App, c => LeadRecordTestHelper.Testo(c, "email") == email && LeadRecordTestHelper.Testo(c, "moduloWeb") == slug));
    }

    [Fact]
    public async Task UpdateOpportunita_MovesPhaseUpdatesFieldsAndConflictsOnStaleVersion()
    {
        var client = await App.ClientAsync();
        var created = await client.PostJsonAsync("/api/leads", new { nome = "Peggy", email = "peggy@example.com" });
        var leadId = created.GetProperty("id").GetInt32();
        var conversione = await client.PostJsonAsync($"/api/leads/{leadId}/converti", new { ragioneSociale = "Noether Labs", nomeOpportunita = "Licenza annuale", valore = 1000m });
        var oppId = conversione.GetProperty("opportunitaId").GetInt32();

        // Le fasi sono visibili agli utenti autenticati: l'UI di vendita ne ha bisogno per il selettore.
        var fasi = await client.GetJsonAsync("/api/fasi-opportunita");
        var negoziazione = fasi.EnumerateArray().Single(f => f.GetProperty("codice").GetString() == "negoziazione");
        var vinta = fasi.EnumerateArray().Single(f => f.GetProperty("codice").GetString() == "vinta");

        var dettaglio = await client.GetJsonAsync($"/api/opportunita/{oppId}");
        var versione = dettaglio.GetProperty("version").GetInt32();

        var aggiornata = await client.PutJsonAsync($"/api/opportunita/{oppId}?version={versione}", new
        {
            faseId = negoziazione.GetProperty("id").GetInt32(),
            valore = 2500m,
            chiusuraPrevista = new DateTime(2026, 12, 15),
            note = "In attesa di budget",
        });
        Assert.Equal("negoziazione", aggiornata.GetProperty("fase").GetProperty("codice").GetString());
        Assert.Equal(70, aggiornata.GetProperty("probabilita").GetInt32());
        Assert.Equal(2500m, aggiornata.GetProperty("valore").GetDecimal());
        Assert.Equal("In attesa di budget", aggiornata.GetProperty("note").GetString());
        Assert.NotNull(aggiornata.GetProperty("chiusuraPrevista").GetString());

        // Versione superata: il concorso ottimistico blocca la sovrascrittura.
        var conflitto = await client.PutAsync($"/api/opportunita/{oppId}?version={versione}", new { note = "sovrascrittura" });
        Assert.Equal(HttpStatusCode.Conflict, conflitto.StatusCode);

        // Spostamento su una fase chiusa chiude l'opportunita (vinta).
        var versioneCorrente = aggiornata.GetProperty("version").GetInt32();
        var chiusa = await client.PutJsonAsync($"/api/opportunita/{oppId}?version={versioneCorrente}", new { faseId = vinta.GetProperty("id").GetInt32() });
        Assert.True(chiusa.GetProperty("fase").GetProperty("chiusa").GetBoolean());
        Assert.True(chiusa.GetProperty("fase").GetProperty("vinta").GetBoolean());
        Assert.Equal(100, chiusa.GetProperty("probabilita").GetInt32());
    }

    [Fact]
    public async Task AnonimizzaLead_RemovesPersonalData_IsIdempotent_AndBlocksFurtherEdits()
    {
        var client = await App.ClientAsync();
        var email = $"anonimizza-{Guid.NewGuid():N}@example.com";
        var created = await client.PostJsonAsync("/api/leads", new { nome = "Da rimuovere", cognome = "Dati", email, telefono = "+39 333 1234567" });
        var id = created.GetProperty("id").GetInt32();
        var version = created.GetProperty("version").GetInt32();

        var prima = await client.GetJsonAsync($"/api/leads/{id}");
        Assert.Null(prima.GetProperty("anonimizzatoIl").GetString());

        var done = await client.PostJsonAsync($"/api/admin/sales/leads/{id}/anonimizza", new { });
        Assert.False(done.GetProperty("giàAnonimizzato").GetBoolean());
        Assert.NotNull(done.GetProperty("anonimizzatoIl").GetString());

        // Idempotente: una seconda esecuzione non fallisce.
        var again = await client.PostJsonAsync($"/api/admin/sales/leads/{id}/anonimizza", new { });
        Assert.True(again.GetProperty("giàAnonimizzato").GetBoolean());

        var dopo = await client.GetJsonAsync($"/api/leads/{id}");
        Assert.Null(dopo.GetProperty("nome").GetString());
        Assert.Null(dopo.GetProperty("cognome").GetString());
        Assert.Null(dopo.GetProperty("email").GetString());
        Assert.Null(dopo.GetProperty("telefono").GetString());
        Assert.NotNull(dopo.GetProperty("anonimizzatoIl").GetString());

        // Un lead anonimizzato non può essere ri-editato (i dati personali sono rimossi).
        var edit = await client.PutAsync($"/api/leads/{id}?version={version}", new { nome = "Rivitalizzato" });
        Assert.Equal(HttpStatusCode.Conflict, edit.StatusCode);
    }

    [Fact]
    public async Task ConsensoPagine_GetNonModificaLoStato_PostDalFormConfermaERevoca_UsoRipetutoDaErrore()
    {
        var client = await App.ClientAsync();
        await client.PutJsonAsync("/api/admin/sales/finalita/marketing", new { conservazioneGiorni = 365, richiedeDoubleOptIn = true, attiva = true });
        while (App.Mail.Sent.TryDequeue(out _)) { }

        using var publicClient = App.CreateClient();
        var email = $"pagine-{Guid.NewGuid():N}@example.com";
        await publicClient.PostAsJsonAsync("/api/public/consensi", new { email, finalita = "marketing", versioneInformativa = "1.0", concesso = true });
        var mail = Assert.Single(App.Mail.Sent);
        var optIn = Regex.Match(mail.Text, @"/api/public/consensi/opt-in/([A-F0-9]+)").Groups[1].Value;
        var revoca = Regex.Match(mail.Text, @"/api/public/consensi/([A-F0-9]+)/revoca").Groups[1].Value;
        Assert.NotEmpty(optIn);
        Assert.NotEmpty(revoca);

        // Il GET (anche quello di uno scanner) mostra la pagina ma non conferma né revoca.
        var pagina = await publicClient.GetAsync($"/api/public/consensi/opt-in/{optIn}");
        Assert.Equal(HttpStatusCode.OK, pagina.StatusCode);
        Assert.Contains("Conferma il consenso", await pagina.Content.ReadAsStringAsync());
        Assert.False(App.WithDb(db => db.Consensi.Single(x => x.EmailNormalizzata == email).Concesso));

        var paginaRevoca = await publicClient.GetAsync($"/api/public/consensi/{revoca}/revoca");
        Assert.Equal(HttpStatusCode.OK, paginaRevoca.StatusCode);
        Assert.Null(App.WithDb(db => db.Consensi.Single(x => x.EmailNormalizzata == email).RevocatoIl));

        // Il POST del form risponde con una pagina di esito e cambia lo stato.
        var conferma = await publicClient.PostAsync($"/api/public/consensi/opt-in/{optIn}?form=1", null);
        Assert.Equal(HttpStatusCode.OK, conferma.StatusCode);
        Assert.Contains("Consenso confermato", await conferma.Content.ReadAsStringAsync());
        Assert.True(App.WithDb(db => db.Consensi.Single(x => x.EmailNormalizzata == email).Concesso));

        var revocato = await publicClient.PostAsync($"/api/public/consensi/{revoca}/revoca?form=1", null);
        Assert.Equal(HttpStatusCode.OK, revocato.StatusCode);
        Assert.Contains("Consenso revocato", await revocato.Content.ReadAsStringAsync());
        App.WithDb(db =>
        {
            var consensi = db.Consensi.Where(x => x.EmailNormalizzata == email).OrderBy(x => x.RegistratoIl).ToList();
            Assert.Equal(2, consensi.Count);
            Assert.Null(consensi[0].RevocatoIl);
            Assert.NotNull(consensi[1].RevocatoIl);
            return 0;
        });

        // Un link già usato non riesegue l'azione e mostra la pagina di errore.
        var riuso = await publicClient.PostAsync($"/api/public/consensi/{revoca}/revoca?form=1", null);
        Assert.Equal(HttpStatusCode.NotFound, riuso.StatusCode);
        Assert.Contains("Link non valido", await riuso.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task PrivacyRichiestaForm_RegistraLaRichiestaERifiutaUnEmailNonValida()
    {
        using var publicClient = App.CreateClient();
        var pagina = await publicClient.GetAsync("/api/public/privacy-requests/modulo");
        Assert.Equal(HttpStatusCode.OK, pagina.StatusCode);
        Assert.Contains("name=tipo", await pagina.Content.ReadAsStringAsync());

        var email = $"oblio-{Guid.NewGuid():N}@example.com";
        var inviata = await publicClient.PostAsync("/api/public/privacy-requests/modulo", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["email"] = email, ["tipo"] = "Cancellazione", ["descrizione"] = "  Vi prego di cancellarmi  ",
        }));
        Assert.Equal(HttpStatusCode.OK, inviata.StatusCode);
        Assert.Contains("Richiesta ricevuta", await inviata.Content.ReadAsStringAsync());
        var richiesta = App.WithDb(db => db.RichiesteInteressati.Single(x => x.Email == email));
        Assert.Equal(TipoRichiestaInteressato.Cancellazione, richiesta.Tipo);
        Assert.Equal("Vi prego di cancellarmi", richiesta.Descrizione);
        Assert.True(richiesta.Scadenza > DateTime.UtcNow.AddDays(29));

        var errata = await publicClient.PostAsync("/api/public/privacy-requests/modulo", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["email"] = "non-una-mail", ["tipo"] = "Accesso",
        }));
        Assert.Equal(HttpStatusCode.BadRequest, errata.StatusCode);
    }
}
