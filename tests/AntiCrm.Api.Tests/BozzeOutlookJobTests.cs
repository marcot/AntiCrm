using System.Net;
using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.SharePoint;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

/// <summary>App con worker attivo e Microsoft simulato: serve al job «Crea bozze Outlook».</summary>
public sealed class BozzeJobApp : TestApp
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("ANTICRM_WORKER_ENABLED", "true");
        builder.ConfigureTestServices(s =>
        {
            s.AddSingleton<MicrosoftFinto>();
            s.AddHttpClient("graph").ConfigurePrimaryHttpMessageHandler(sp => sp.GetRequiredService<MicrosoftFinto>());
            s.AddHttpClient("entra").ConfigurePrimaryHttpMessageHandler(sp => sp.GetRequiredService<MicrosoftFinto>());
        });
    }
}

public sealed class BozzeOutlookJobTests(BozzeJobApp app) : IClassFixture<BozzeJobApp>
{
    private string UserId() => app.WithDb(db => db.Users.Single(x => x.Email == TestApp.AdminEmail).Id);

    private async Task PreparaAsync(bool collegato = true, bool invioDiretto = false)
    {
        app.Services.GetRequiredService<MicrosoftFinto>().Azzera();
        var userId = UserId();
        using var scope = app.Services.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<Office365Store>();
        await store.SalvaConfigAsync(new ConfigOffice365(true, "T-1", "11111111-2222-3333-4444-555555555555", invioDiretto), default);
        await store.SalvaSegretoAsync("SECRET-VALUE", default);
        if (collegato) await store.SalvaCredenzialiAsync(userId, "admin@test.local", "RT-0", default);
        else await store.CancellaCredenzialiAsync(userId, default);
        app.WithDb(db =>
        {
            db.Users.Single(x => x.Id == userId).Office365AccountEmail = "admin@test.local";
            db.ModelliEmailPersonali.RemoveRange(db.ModelliEmailPersonali.Where(t => t.UtenteId == userId));
            db.SaveChanges();
            return 0;
        });
    }

    private static string Unico(string baseNome) => $"{baseNome} {Guid.NewGuid():N}"[..Math.Min(40, baseNome.Length + 9)];

    private async Task<int> TemplateAsync(ApiClient c, string nome, string? tipo, bool predefinito)
    {
        var r = await c.PostJsonAsync("/api/email-templates", new
        {
            name = nome, subject = $"Oggetto {nome}", htmlBody = $"<p>Ciao {{{{nome}}}} da {nome}</p>",
            tipoAzienda = tipo, predefinito, attivo = true,
        });
        return r.GetProperty("id").GetInt32();
    }

    private async Task<int> AziendaConContattoAsync(ApiClient c, string nome, string? tipo, string qualifica, string? email)
    {
        var campi = new Dictionary<string, string?> { ["qualifica"] = qualifica };
        if (tipo is not null) campi["tipoAzienda"] = tipo;
        var id = await c.CreaAziendaAsync(Unico(nome), campi);
        if (email is not null) await c.CreaContattoAsync(id, "Mario Rossi", new() { ["email"] = $"{Guid.NewGuid():N}-{email}" });
        return id;
    }

    private string QualificaDi(int aziendaId) => app.WithDb(db => db.Aziende.Where(a => a.Id == aziendaId).Select(a => a.Qualifica!.Nome).Single());

    private static async Task<JsonElement> AttendiAsync(ApiClient c, int jobId, int secondi = 60)
    {
        for (var i = 0; i < secondi * 10; i++)
        {
            var j = await c.GetJsonAsync($"/api/jobs/{jobId}");
            if (j.GetProperty("job").GetProperty("stato").GetString() is "Completato" or "Fallito" or "InPausa") return j;
            await Task.Delay(100);
        }
        throw new TimeoutException($"Job {jobId} non concluso in {secondi} s");
    }

    [Fact]
    public async Task anteprima_raggruppa_per_tipo_e_segnala_il_template_mancante()
    {
        await PreparaAsync();
        var c = await app.ClientAsync();
        var specifico = await TemplateAsync(c, "Software", "SoftwareHouse", true);
        var generico = await TemplateAsync(c, "Generico", null, true);
        var a1 = await AziendaConContattoAsync(c, "Soft", "SoftwareHouse", Qualifica.DaValutare, "a@x.test");
        var a2 = await AziendaConContattoAsync(c, "Cons", "Consulenza", "Già in contatto", "b@x.test");
        var a3 = await AziendaConContattoAsync(c, "Senza tipo", null, Qualifica.DaValutare, null);

        var r = await c.PostJsonAsync("/api/jobs/bozze-outlook/anteprima", new { selezione = new { ids = new[] { a1, a2, a3 } } });

        Assert.Equal(3, r.GetProperty("totale").GetInt32());
        Assert.Equal(1, r.GetProperty("senzaContattoConEmail").GetInt32());
        Assert.Equal(1, r.GetProperty("nonDaValutare").GetInt32());
        Assert.Empty(r.GetProperty("motivi").EnumerateArray());
        var gruppi = r.GetProperty("gruppi").EnumerateArray().ToDictionary(g => g.GetProperty("tipo").GetString()!);
        Assert.False(gruppi["SoftwareHouse"].GetProperty("warning").GetBoolean());
        Assert.Equal(specifico, gruppi["SoftwareHouse"].GetProperty("templateProposto").GetProperty("id").GetInt32());
        // Nessun template per «Consulenza»: warning e si propone il generico predefinito.
        Assert.True(gruppi["Consulenza"].GetProperty("warning").GetBoolean());
        Assert.Equal(generico, gruppi["Consulenza"].GetProperty("templateProposto").GetProperty("id").GetInt32());
        // Senza tipo: il template «specifico» è il generico predefinito, quindi nessun warning.
        Assert.False(gruppi["_nessuno"].GetProperty("warning").GetBoolean());
    }

    [Fact]
    public async Task anteprima_senza_template_generico_propone_il_primo_disponibile_con_warning()
    {
        await PreparaAsync();
        var c = await app.ClientAsync();
        var solo = await TemplateAsync(c, "Solo agenzie", "Agenzia", false);
        var a = await AziendaConContattoAsync(c, "Cons", "Consulenza", Qualifica.DaValutare, "a@x.test");

        var r = await c.PostJsonAsync("/api/jobs/bozze-outlook/anteprima", new { selezione = new { ids = new[] { a } } });

        var g = r.GetProperty("gruppi")[0];
        Assert.True(g.GetProperty("warning").GetBoolean());
        Assert.Equal(solo, g.GetProperty("templateProposto").GetProperty("id").GetInt32());
    }

    [Fact]
    public async Task job_crea_le_bozze_e_cambia_la_qualifica_solo_se_da_valutare()
    {
        await PreparaAsync();
        var c = await app.ClientAsync();
        var tSoft = await TemplateAsync(c, "Software", "SoftwareHouse", true);
        var tAlt = await TemplateAsync(c, "Alternativo", null, true);
        var daValutare = await AziendaConContattoAsync(c, "Soft1", "SoftwareHouse", Qualifica.DaValutare, "uno@x.test");
        var giaInContatto = await AziendaConContattoAsync(c, "Soft2", "SoftwareHouse", "Già in contatto", "due@x.test");
        var consulenza = await AziendaConContattoAsync(c, "Cons", "Consulenza", Qualifica.DaValutare, "tre@x.test");

        var creato = await c.PostJsonAsync("/api/jobs/bozze-outlook", new
        {
            selezione = new { ids = new[] { daValutare, giaInContatto, consulenza } },
            templatePerTipo = new Dictionary<string, int> { ["SoftwareHouse"] = tSoft, ["Consulenza"] = tAlt },
        });
        var jobId = creato.GetProperty("job").GetProperty("id").GetInt32();
        var j = await AttendiAsync(c, jobId);

        Assert.Equal("Completato", j.GetProperty("job").GetProperty("stato").GetString());
        Assert.Equal(3, j.GetProperty("job").GetProperty("completati").GetInt32());
        Assert.Equal(3, app.Services.GetRequiredService<MicrosoftFinto>().Richieste.Count(x => x == "GRAPH POST /v1.0/me/mailFolders/drafts/messages"));
        Assert.Equal(Qualifica.BozzaEmailCreata, QualificaDi(daValutare));
        Assert.Equal("Già in contatto", QualificaDi(giaInContatto));
        Assert.Equal(Qualifica.BozzaEmailCreata, QualificaDi(consulenza));
        // Il template scelto per tipo è quello usato per la bozza (registrato sull'attività).
        var attivita = app.WithDb(db => db.RecordOggetto.Where(r => r.Titolo != null && r.Titolo.StartsWith("Oggetto ")).Select(r => r.CustomFields).ToList());
        Assert.Contains(attivita, x => x.Contains($"\"templateId\":{tSoft}"));
        Assert.Contains(attivita, x => x.Contains($"\"templateId\":{tAlt}"));
        var log = await c.GetJsonAsync("/api/admin/log-sistema?q=office365.job.creato");
        Assert.True(log.GetProperty("totale").GetInt32() >= 1);
    }

    [Fact]
    public async Task job_salta_l_azienda_senza_contatto_con_email()
    {
        await PreparaAsync();
        var c = await app.ClientAsync();
        var t = await TemplateAsync(c, "Generico", null, true);
        var senzaEmail = await AziendaConContattoAsync(c, "Vuota", null, Qualifica.DaValutare, null);

        var creato = await c.PostJsonAsync("/api/jobs/bozze-outlook", new
        {
            selezione = new { ids = new[] { senzaEmail } },
            templatePerTipo = new Dictionary<string, int> { ["_nessuno"] = t },
        });
        var j = await AttendiAsync(c, creato.GetProperty("job").GetProperty("id").GetInt32());

        Assert.Equal(1, j.GetProperty("job").GetProperty("saltati").GetInt32());
        Assert.Equal(Qualifica.DaValutare, QualificaDi(senzaEmail));
        Assert.DoesNotContain("GRAPH POST /v1.0/me/mailFolders/drafts/messages", app.Services.GetRequiredService<MicrosoftFinto>().Richieste);
    }

    [Fact]
    public async Task creazione_rifiuta_template_mancanti_non_validi_e_account_scollegato()
    {
        await PreparaAsync();
        var c = await app.ClientAsync();
        await TemplateAsync(c, "Generico", null, true);
        var a = await AziendaConContattoAsync(c, "Soft", "SoftwareHouse", Qualifica.DaValutare, "a@x.test");
        var sel = new { ids = new[] { a } };

        var senzaTemplate = await c.PostAsync("/api/jobs/bozze-outlook", new { selezione = sel, templatePerTipo = new Dictionary<string, int>() });
        Assert.Equal(HttpStatusCode.BadRequest, senzaTemplate.StatusCode);
        var inesistente = await c.PostAsync("/api/jobs/bozze-outlook", new { selezione = sel, templatePerTipo = new Dictionary<string, int> { ["SoftwareHouse"] = 999999 } });
        Assert.Equal(HttpStatusCode.BadRequest, inesistente.StatusCode);

        await PreparaAsync(collegato: false);
        var t2 = await TemplateAsync(c, "Generico", null, true);
        var scollegato = await c.PostAsync("/api/jobs/bozze-outlook", new { selezione = sel, templatePerTipo = new Dictionary<string, int> { ["SoftwareHouse"] = t2 } });
        Assert.Equal(HttpStatusCode.BadRequest, scollegato.StatusCode);
        var anteprima = await c.PostJsonAsync("/api/jobs/bozze-outlook/anteprima", new { selezione = sel });
        Assert.Contains(anteprima.GetProperty("motivi").EnumerateArray(), m => m.GetProperty("codice").GetString() == "utente.non-collegato");
    }

    [Fact]
    public async Task job_invio_diretto_invia_le_email_e_porta_le_aziende_a_contattato()
    {
        await PreparaAsync(invioDiretto: true);
        var c = await app.ClientAsync();
        var t = await TemplateAsync(c, "Generico", null, true);
        var daValutare = await AziendaConContattoAsync(c, "Inv1", null, Qualifica.DaValutare, "uno@x.test");
        var bozzaCreata = await AziendaConContattoAsync(c, "Inv2", null, Qualifica.BozzaEmailCreata, "due@x.test");
        var giaInContatto = await AziendaConContattoAsync(c, "Inv3", null, "Già in contatto", "tre@x.test");

        var creato = await c.PostJsonAsync("/api/jobs/bozze-outlook", new
        {
            selezione = new { ids = new[] { daValutare, bozzaCreata, giaInContatto } },
            templatePerTipo = new Dictionary<string, int> { ["_nessuno"] = t },
            invioDiretto = true,
        });
        var j = await AttendiAsync(c, creato.GetProperty("job").GetProperty("id").GetInt32());

        Assert.Equal("Completato", j.GetProperty("job").GetProperty("stato").GetString());
        Assert.Equal(3, j.GetProperty("job").GetProperty("completati").GetInt32());
        var finto = app.Services.GetRequiredService<MicrosoftFinto>();
        Assert.Equal(3, finto.Richieste.Count(x => x == "GRAPH POST /v1.0/me/sendMail"));
        Assert.DoesNotContain("GRAPH POST /v1.0/me/mailFolders/drafts/messages", finto.Richieste);
        Assert.Equal(Qualifica.ContattatoViaEmail, QualificaDi(daValutare));
        Assert.Equal(Qualifica.ContattatoViaEmail, QualificaDi(bozzaCreata));
        Assert.Equal(Qualifica.ContattatoViaEmail, QualificaDi(giaInContatto));
    }

    [Fact]
    public async Task job_invio_diretto_e_rifiutato_se_non_abilitato()
    {
        await PreparaAsync(invioDiretto: false);
        var c = await app.ClientAsync();
        var t = await TemplateAsync(c, "Generico", null, true);
        var a = await AziendaConContattoAsync(c, "Inv", null, Qualifica.DaValutare, "a@x.test");

        var r = await c.PostAsync("/api/jobs/bozze-outlook", new
        {
            selezione = new { ids = new[] { a } },
            templatePerTipo = new Dictionary<string, int> { ["_nessuno"] = t },
            invioDiretto = true,
        });

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("non è abilitato", await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task job_invio_con_esito_incerto_non_ritenta_e_non_invia_due_volte()
    {
        await PreparaAsync(invioDiretto: true);
        var c = await app.ClientAsync();
        var t = await TemplateAsync(c, "Generico", null, true);
        var a = await AziendaConContattoAsync(c, "Incerta", null, Qualifica.DaValutare, "a@x.test");
        var finto = app.Services.GetRequiredService<MicrosoftFinto>();
        // Exchange risponde 503 dopo aver ricevuto la richiesta: l'email potrebbe essere partita.
        finto.Intercetta = req => req.RequestUri!.AbsolutePath.EndsWith("/me/sendMail")
            ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) : null;

        var creato = await c.PostJsonAsync("/api/jobs/bozze-outlook", new
        {
            selezione = new { ids = new[] { a } },
            templatePerTipo = new Dictionary<string, int> { ["_nessuno"] = t },
            invioDiretto = true,
        });
        var j = await AttendiAsync(c, creato.GetProperty("job").GetProperty("id").GetInt32());

        Assert.Equal(1, j.GetProperty("job").GetProperty("falliti").GetInt32());
        Assert.Equal(1, finto.Richieste.Count(x => x == "GRAPH POST /v1.0/me/sendMail"));
        Assert.Equal(Qualifica.DaValutare, QualificaDi(a));
    }
}
