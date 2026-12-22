using System.Net;
using System.Text.Json;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Arricchimento;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

public class PianificazioniTests(TestApp app) : ApiTest(app)
{
    private static async Task<JsonElement> CreaAsync(ApiClient c, bool attiva = true, bool conRecord = true)
    {
        var nome = $"Pianificata {Guid.NewGuid():N}";
        if (conRecord) await c.CreaAziendaAsync(nome);
        var vista = await c.PostJsonAsync("/api/viste", new
        {
            entita = "Azienda", nome, condivisa = false,
            definizione = new { filters = new[] { new { field = "ragioneSociale", op = "eq", value = nome } }, columns = new[] { "ragioneSociale" } },
        });
        return await c.PostJsonAsync("/api/admin/pianificazioni", new
        {
            nome, tipo = "azienda.verifica-sito", vistaId = vista.GetProperty("id").GetInt32(), frequenzaGiorni = 30, attiva,
        });
    }

    private static JsonElement Riga(JsonElement lista, int id) =>
        lista.EnumerateArray().Single(x => x.GetProperty("id").GetInt32() == id);

    [Fact]
    public async Task ArricchimentiEsclusiDallePianificazioni_RestanoVisibiliNelCatalogo()
    {
        var c = await App.ClientAsync();
        var tipi = await c.GetJsonAsync("/api/arricchimenti/tipi");
        foreach (var tipo in new[]
        {
            "linkedin.cerca-contatto", "linkedin.importa-profilo", "linkedin.verifica-impiego", "azienda.trova-referenti",
        })
        {
            var riga = tipi.EnumerateArray().Single(x => x.GetProperty("tipo").GetString() == tipo);
            Assert.False(riga.GetProperty("pianificabile").GetBoolean());
        }

        var nome = $"Pianificata esclusa {Guid.NewGuid():N}";
        var aziendaId = await c.CreaAziendaAsync(nome);
        var vista = await c.PostJsonAsync("/api/viste", new
        {
            entita = "Azienda", nome, condivisa = false,
            definizione = new { filters = new[] { new { field = "ragioneSociale", op = "eq", value = nome } }, columns = new[] { "ragioneSociale" } },
        });
        var risposta = await c.PostAsync("/api/admin/pianificazioni", new
        {
            nome, tipo = "azienda.trova-referenti", vistaId = vista.GetProperty("id").GetInt32(), frequenzaGiorni = 30, attiva = true,
        });
        Assert.Equal(HttpStatusCode.BadRequest, risposta.StatusCode);
        Assert.False(App.WithDb(db => db.Pianificazioni.Any(p => p.Nome == nome)));
        Assert.NotEqual(0, aziendaId);
    }

    [Theory]
    [InlineData("linkedin.cerca-contatto")]
    [InlineData("linkedin.importa-profilo")]
    [InlineData("linkedin.verifica-impiego")]
    public async Task ArricchimentiContattoEsclusiDallePianificazioni(string tipo)
    {
        var c = await App.ClientAsync();
        var nome = $"Contatto escluso {Guid.NewGuid():N}";
        var aziendaId = await c.CreaAziendaAsync(nome);
        await c.CreaContattoAsync(aziendaId, nome);
        var vista = await c.PostJsonAsync("/api/viste", new
        {
            entita = "Contatto", nome, condivisa = false,
            definizione = new { filters = new[] { new { field = "nome", op = "eq", value = nome } }, columns = new[] { "nomeCompleto" } },
        });
        var risposta = await c.PostAsync("/api/admin/pianificazioni", new
        {
            nome, tipo, vistaId = vista.GetProperty("id").GetInt32(), frequenzaGiorni = 30, attiva = true,
        });
        Assert.Equal(HttpStatusCode.BadRequest, risposta.StatusCode);
        Assert.False(App.WithDb(db => db.Pianificazioni.Any(p => p.Nome == nome)));
    }

    [Fact]
    public async Task PianificazioneEsclusaGiaSalvata_NonVieneAvviata()
    {
        var c = await App.ClientAsync();
        var p = await CreaAsync(c);
        var id = p.GetProperty("id").GetInt32();
        App.WithDb(db =>
        {
            db.Pianificazioni.Single(x => x.Id == id).Tipo = "azienda.trova-referenti";
            db.SaveChanges();
            return 0;
        });

        using var scope = App.Services.CreateScope();
        var esito = await scope.ServiceProvider.GetRequiredService<EsecuzionePianificazioni>()
            .AvviaAsync(id, "sistema", automatica: false, CancellationToken.None);
        Assert.Null(esito.Job);
        Assert.Contains("non è disponibile", esito.Errore);
        Assert.Equal(0, App.WithDb(db => db.Jobs.Count(j => j.PianificazioneId == id)));
    }

    [Fact]
    public async Task ClassificaTipoAzienda_SiPianificaEAvviaSuUnaVistaDiAziendeSenzaTipo()
    {
        var c = await App.ClientAsync();
        var nome = $"Senza tipo {Guid.NewGuid():N}";
        await c.CreaAziendaAsync(nome);
        var vista = await c.PostJsonAsync("/api/viste", new
        {
            entita = "Azienda", nome, condivisa = false,
            definizione = new { filters = new[] { new { field = "ragioneSociale", op = "eq", value = nome } }, columns = new[] { "ragioneSociale" } },
        });
        var p = await c.PostJsonAsync("/api/admin/pianificazioni", new
        {
            nome, tipo = "azienda.classifica-tipo", vistaId = vista.GetProperty("id").GetInt32(), frequenzaGiorni = 7, attiva = false,
        });

        var job = await c.PostJsonAsync($"/api/admin/pianificazioni/{p.GetProperty("id").GetInt32()}/avvia", new { });

        Assert.Equal("InCoda", job.GetProperty("stato").GetString());
        Assert.Equal("azienda.classifica-tipo", job.GetProperty("tipo").GetString());
    }

    [Fact]
    public async Task AvvioManuale_Sospesa_CreaJobEBloccaDuplicati_FermaERiavvia()
    {
        var c = await App.ClientAsync();
        var p = await CreaAsync(c, attiva: false);
        var id = p.GetProperty("id").GetInt32();

        var primo = await c.PostJsonAsync($"/api/admin/pianificazioni/{id}/avvia", new { });
        var jobId = primo.GetProperty("id").GetInt32();
        Assert.Equal("InCoda", primo.GetProperty("stato").GetString());
        Assert.Equal(id, primo.GetProperty("pianificazioneId").GetInt32());
        Assert.Equal("Trova e verifica sito aziendale su 1 azienda", primo.GetProperty("descrizione").GetString());
        Assert.Equal(1, App.WithDb(db => db.JobItems.Count(i => i.JobId == jobId)));

        var riga = Riga(await c.GetJsonAsync("/api/admin/pianificazioni"), id);
        Assert.False(riga.GetProperty("attiva").GetBoolean());
        Assert.Equal(jobId, riga.GetProperty("jobAttivoId").GetInt32());
        Assert.Equal("InCoda", riga.GetProperty("statoJob").GetString());
        Assert.NotEqual(JsonValueKind.Null, riga.GetProperty("ultimaEsecuzione").ValueKind);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsync($"/api/admin/pianificazioni/{id}/avvia", new { })).StatusCode);

        var fermato = await c.PostJsonAsync($"/api/admin/pianificazioni/{id}/ferma", new { });
        Assert.Equal("Annullato", fermato.GetProperty("stato").GetString());
        Assert.Equal(StatoItem.Annullato, App.WithDb(db => db.JobItems.Single(i => i.JobId == jobId).Stato));
        riga = Riga(await c.GetJsonAsync("/api/admin/pianificazioni"), id);
        Assert.Equal(JsonValueKind.Null, riga.GetProperty("jobAttivoId").ValueKind);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsync($"/api/admin/pianificazioni/{id}/ferma", new { })).StatusCode);

        var secondo = await c.PostJsonAsync($"/api/admin/pianificazioni/{id}/avvia", new { });
        var secondoId = secondo.GetProperty("id").GetInt32();
        Assert.NotEqual(jobId, secondoId);
        App.WithDb(db =>
        {
            db.Jobs.Single(j => j.Id == secondoId).Stato = StatoJob.InPausa;
            db.SaveChanges();
            return 0;
        });
        Assert.Equal("InPausa", Riga(await c.GetJsonAsync("/api/admin/pianificazioni"), id).GetProperty("statoJob").GetString());
        Assert.Equal("Annullato", (await c.PostJsonAsync($"/api/admin/pianificazioni/{id}/ferma", new { })).GetProperty("stato").GetString());
    }

    [Theory]
    [InlineData(1, "Verifica email su 1 contatto")]
    [InlineData(2, "Verifica email su 2 contatti")]
    public async Task AvvioAutomatico_DescriveNumeroDiContattiDellaVista(int quanti, string descrizione)
    {
        var c = await App.ClientAsync();
        var nome = $"Pianificata{Guid.NewGuid():N}";
        var aziendaId = await c.CreaAziendaAsync(nome);
        for (var i = 0; i < quanti; i++) await c.CreaContattoAsync(aziendaId, $"{nome} Cognome{i}");
        var vista = await c.PostJsonAsync("/api/viste", new
        {
            entita = "Contatto", nome, condivisa = false,
            definizione = new { filters = new[] { new { field = "nome", op = "eq", value = nome } }, columns = new[] { "nomeCompleto" } },
        });
        var p = await c.PostJsonAsync("/api/admin/pianificazioni", new
        {
            nome, tipo = "email.verifica", vistaId = vista.GetProperty("id").GetInt32(), frequenzaGiorni = 30, attiva = true,
        });
        using var scope = App.Services.CreateScope();
        var esito = await scope.ServiceProvider.GetRequiredService<EsecuzionePianificazioni>()
            .AvviaAsync(p.GetProperty("id").GetInt32(), "sistema", automatica: true, CancellationToken.None);
        Assert.NotNull(esito.Job);
        Assert.Equal(quanti, esito.Job.Totale);
        Assert.Equal(descrizione, esito.Job.Descrizione);
    }

    [Fact]
    public async Task Pianificatore_UsaIlCookiePersonaleDelProprietario()
    {
        var c = await App.ClientAsync();
        await ApiClient.Ok(await c.PutAsync("/api/auth/linkedin", new { cookieLinkedIn = "li_at-pianificazione-abc123", cancellaCookie = false }));
        var nome = $"Pianificata LinkedIn {Guid.NewGuid():N}";
        await c.CreaAziendaAsync(nome);
        var vista = await c.PostJsonAsync("/api/viste", new
        {
            entita = "Azienda", nome, condivisa = false,
            definizione = new { filters = new[] { new { field = "ragioneSociale", op = "eq", value = nome } }, columns = new[] { "ragioneSociale" } },
        });
        var p = await c.PostJsonAsync("/api/admin/pianificazioni", new
        {
            nome, tipo = "azienda.trova-linkedin", vistaId = vista.GetProperty("id").GetInt32(), frequenzaGiorni = 30, attiva = true,
        });
        var id = p.GetProperty("id").GetInt32();

        await App.Services.GetRequiredService<Pianificatore>().GiroAsync(CancellationToken.None);

        var job = App.WithDb(db => db.Jobs.SingleOrDefault(j => j.PianificazioneId == id));
        Assert.NotNull(job);
        Assert.Equal("azienda.trova-linkedin", job.Tipo);
    }

    [Fact]
    public async Task Pianificatore_NonAvviaDiNuovoSeJobAncoraAttivo()
    {
        var c = await App.ClientAsync();
        var p = await CreaAsync(c);
        var id = p.GetProperty("id").GetInt32();
        var jobId = (await c.PostJsonAsync($"/api/admin/pianificazioni/{id}/avvia", new { })).GetProperty("id").GetInt32();
        App.WithDb(db =>
        {
            db.Pianificazioni.Single(x => x.Id == id).UltimaEsecuzione = DateTime.UtcNow.AddDays(-60);
            db.SaveChanges();
            return 0;
        });

        await App.Services.GetRequiredService<Pianificatore>().GiroAsync(CancellationToken.None);
        Assert.Equal(new[] { jobId }, App.WithDb(db => db.Jobs.Where(j => j.PianificazioneId == id).Select(j => j.Id).ToList()));
    }

    [Fact]
    public async Task VistaVuota_NonCreaJob_NeAggiornaUltimaEsecuzione()
    {
        var c = await App.ClientAsync();
        var p = await CreaAsync(c, conRecord: false);
        var id = p.GetProperty("id").GetInt32();
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsync($"/api/admin/pianificazioni/{id}/avvia", new { })).StatusCode);
        var riga = Riga(await c.GetJsonAsync("/api/admin/pianificazioni"), id);
        Assert.Equal(JsonValueKind.Null, riga.GetProperty("ultimaEsecuzione").ValueKind);
        Assert.Equal(JsonValueKind.Null, riga.GetProperty("jobAttivoId").ValueKind);
    }

    [Fact]
    public async Task VerificaInCorso_SiPuoFermareSenzaPerdereIlRecordGiaAvviato()
    {
        var c = await App.ClientAsync();
        var p = await CreaAsync(c);
        var id = p.GetProperty("id").GetInt32();
        await c.CreaAziendaAsync(p.GetProperty("nome").GetString()!);
        var job = await c.PostJsonAsync($"/api/admin/pianificazioni/{id}/avvia", new { });
        var jobId = job.GetProperty("id").GetInt32();
        Assert.Equal(2, job.GetProperty("totale").GetInt32());
        Assert.Equal("Trova e verifica sito aziendale su 2 aziende", job.GetProperty("descrizione").GetString());
        App.WithDb(db =>
        {
            db.Jobs.Single(j => j.Id == jobId).Stato = StatoJob.InCorso;
            db.JobItems.Where(i => i.JobId == jobId).OrderBy(i => i.Id).First().Stato = StatoItem.InCorso;
            db.SaveChanges();
            return 0;
        });
        var riga = Riga(await c.GetJsonAsync("/api/admin/pianificazioni"), id);
        Assert.Equal("InCorso", riga.GetProperty("statoJob").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await c.DeleteAsync($"/api/admin/pianificazioni/{id}")).StatusCode);

        var fermato = await c.PostJsonAsync($"/api/admin/pianificazioni/{id}/ferma", new { });
        Assert.Equal("Annullato", fermato.GetProperty("stato").GetString());
        Assert.Equal(new[] { StatoItem.InCorso, StatoItem.Annullato }, App.WithDb(db => db.JobItems.Where(i => i.JobId == jobId)
            .OrderBy(i => i.Id).Select(i => i.Stato).ToArray()));
    }

    [Fact]
    public async Task DueAvviiContemporanei_NonCreanoDoppiJob()
    {
        var c = await App.ClientAsync();
        var p = await CreaAsync(c);
        var id = p.GetProperty("id").GetInt32();
        var url = $"/api/admin/pianificazioni/{id}/avvia";
        var risposte = await Task.WhenAll(c.PostAsync(url, new { }), c.PostAsync(url, new { }));
        Assert.Equal(new[] { HttpStatusCode.OK, HttpStatusCode.Conflict }, risposte.Select(r => r.StatusCode).Order().ToArray());
        Assert.Equal(1, App.WithDb(db => db.Jobs.Count(j => j.PianificazioneId == id)));
    }

    [Fact]
    public async Task SoloAdmin_PuoAvviareEFermare()
    {
        var admin = await App.ClientAsync();
        var p = await CreaAsync(admin);
        var id = p.GetProperty("id").GetInt32();
        var anonimo = await App.ClientAsync(email: null);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonimo.PostAsync($"/api/admin/pianificazioni/{id}/avvia", new { })).StatusCode);

        var email = $"utente-{Guid.NewGuid():N}@test.local";
        const string password = "password-utente-123";
        using (var scope = App.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var user = new AppUser { UserName = email, Email = email, EmailConfirmed = true, NomeVisualizzato = "Utente" };
            Assert.True((await users.CreateAsync(user, password)).Succeeded);
            Assert.True((await users.AddToRoleAsync(user, Ruoli.User)).Succeeded);
        }
        var c = await App.ClientAsync(email, password);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync("/api/admin/pianificazioni")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAsync($"/api/admin/pianificazioni/{id}/avvia", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAsync($"/api/admin/pianificazioni/{id}/ferma", new { })).StatusCode);
    }
}
