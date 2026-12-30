using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Arricchimento;
using AntiCrm.Api.Features.Entita;
using AntiCrm.Enrichment.Email;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

public sealed class EmailEsclusioneTests(TestApp app) : ApiTest(app)
{
    [Fact]
    public async Task EscludiEmail_SvuotaIlCampoEMostraLEmailEsclusa()
    {
        var c = await App.ClientAsync();
        var email = $"escludi-{Guid.NewGuid():N}@example.com";
        var azienda = await c.CreaAziendaAsync($"Esclusione email {Guid.NewGuid():N}");
        var contatto = await c.CreaContattoAsync(azienda, "Mario Rossi", new() { ["email"] = email });
        var prima = await c.GetJsonAsync($"/api/contatti/{contatto}");

        var response = await c.PostAsync($"/api/contatti/{contatto}/email-escludi", new { version = prima.GetProperty("version").GetInt32() });
        await ApiClient.Ok(response);
        var dopo = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>(TestApp.Json);

        Assert.Equal(JsonValueKind.Null, dopo.GetProperty("campi").GetProperty("email").ValueKind);
        Assert.Equal([email], dopo.GetProperty("emailEscluse").EnumerateArray().Select(x => x.GetString()!).ToArray());
        Assert.True(App.WithDb(db => db.Proposte.Any(p => p.Entita == EntitaTipo.Contatto && p.EntitaId == contatto
            && p.Campo == "email" && p.Tipo == CampiSpeciali.TipoEsclusioneEmailManuale
            && p.ValoreProposto == email && p.Stato == StatoProposta.Rifiutata)));
    }

    [Fact]
    public async Task EscludiEmail_AccodaIndovinaEmailSulContatto()
    {
        var c = await App.ClientAsync();
        var azienda = await c.CreaAziendaAsync($"Accoda indovina {Guid.NewGuid():N}");
        var contatto = await c.CreaContattoAsync(azienda, "Mario Rossi", new() { ["email"] = $"mario-{Guid.NewGuid():N}@example.com" });
        var dettaglio = await c.GetJsonAsync($"/api/contatti/{contatto}");

        await ApiClient.Ok(await c.PostAsync($"/api/contatti/{contatto}/email-escludi", new
        {
            version = dettaglio.GetProperty("version").GetInt32(),
        }));

        var job = App.WithDb(db => db.Jobs
            .Include(x => x.Items)
            .Single(x => x.Tipo == OrigineJob.TipoIndovinaEmail && x.Items.Any(i => i.EntitaId == contatto)));
        Assert.Equal(OrigineJob.TipoIndovinaEmail, job.Tipo);
        Assert.Equal(OrigineJob.EmailEsclusaAutomatico, job.Parametri);
        Assert.Equal([contatto], job.Items.Select(x => x.EntitaId).ToArray());
    }

    [Fact]
    public async Task EmailEsclusa_NonVieneRipropostaDallArricchimento()
    {
        var c = await App.ClientAsync();
        var azienda = await c.CreaAziendaAsync($"Esclusione algoritmo {Guid.NewGuid():N}");
        var contatto = await c.CreaContattoAsync(azienda, "Mario Rossi");
        var email = $"mario-{Guid.NewGuid():N}@example.com";

        await using var scope = App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Proposte.Add(new Proposta
        {
            Entita = EntitaTipo.Contatto, EntitaId = contatto, AziendaId = azienda,
            Tipo = CampiSpeciali.TipoEsclusioneEmailManuale, Campo = "email", ValoreProposto = email,
            Stato = StatoProposta.Rifiutata, CreataIl = DateTime.UtcNow, DecisaIl = DateTime.UtcNow,
        });
        var item = new JobItem { EntitaId = contatto, Stato = StatoItem.Completato };
        var job = new Job
        {
            Tipo = "email.indovina", Entita = EntitaTipo.Contatto, UtenteId = AuditContext.Sistema,
            Stato = StatoJob.Completato, Totale = 1, CreatoIl = DateTime.UtcNow, Items = [item],
        };
        db.Jobs.Add(job);
        await db.SaveChangesAsync();
        var rif = await Riferimenti.LoadAsync(db, default);
        var risultato = await scope.ServiceProvider.GetRequiredService<ProposteService>().RegistraAsync(
            job, item, [new PropostaNuova("email", email, 90, "Test")], rif, default);

        Assert.Equal(0, risultato.Create);
        Assert.Equal(1, App.WithDb(x => x.Proposte.Count(p => p.EntitaId == contatto && p.Campo == "email")));
    }

    [Fact]
    public async Task PropostaEmailGiaEsclusa_NonVieneApplicata()
    {
        var c = await App.ClientAsync();
        var email = $"stale-{Guid.NewGuid():N}@example.com";
        var azienda = await c.CreaAziendaAsync($"Esclusione race {Guid.NewGuid():N}");
        var contatto = await c.CreaContattoAsync(azienda, "Mario Rossi", new() { ["email"] = email });
        var dettaglio = await c.GetJsonAsync($"/api/contatti/{contatto}");

        await ApiClient.Ok(await c.PostAsync($"/api/contatti/{contatto}/email-escludi", new
        {
            version = dettaglio.GetProperty("version").GetInt32(),
        }));

        var propostaId = App.WithDb(db =>
        {
            var proposta = new Proposta
            {
                Entita = EntitaTipo.Contatto, EntitaId = contatto, AziendaId = azienda,
                Tipo = OrigineJob.TipoIndovinaEmail, Campo = "email", ValoreProposto = email,
                Confidenza = 99, Stato = StatoProposta.InAttesa, CreataIl = DateTime.UtcNow,
            };
            db.Proposte.Add(proposta);
            db.SaveChanges();
            return proposta.Id;
        });

        var decisione = await c.PostJsonAsync("/api/proposte/decidi", new
        {
            ids = new[] { propostaId }, azione = "applica",
        });

        Assert.Equal(0, decisione.GetProperty("ok").GetInt32());
        Assert.Contains("esclusa", decisione.GetProperty("errori")[0].GetString(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(JsonValueKind.Null,
            (await c.GetJsonAsync($"/api/contatti/{contatto}")).GetProperty("campi").GetProperty("email").ValueKind);
        Assert.Equal(StatoProposta.Superata,
            App.WithDb(db => db.Proposte.Single(p => p.Id == propostaId).Stato));
    }

    [Fact]
    public void IndovinaEmail_LaMiglioreSaltaLeEmailEscluse()
    {
        EmailCandidate C(string e, int conf) => new(e, conf, true, false, false, false, []);
        var r = new AntiCrm.Enrichment.Email.EmailCandidates("example.com", 3, false, "s.manicardi@example.com", 90,
            [C("s.manicardi@example.com", 90), C("silvia.manicardi@example.com", 80), C("smanicardi@example.com", 70)]);

        var filtrato = IndovinaEmail.SenzaEscluse(r, ["s.manicardi@example.com"]);

        Assert.Equal("silvia.manicardi@example.com", filtrato.BestEmail);
        Assert.Equal(80, filtrato.BestConfidence);
        Assert.DoesNotContain(filtrato.Candidates, x => x.Email == "s.manicardi@example.com");

        var tutte = IndovinaEmail.SenzaEscluse(r, r.Candidates.Select(x => x.Email.ToUpperInvariant().ToLowerInvariant()).ToHashSet());
        Assert.Equal("", tutte.BestEmail);
    }

    [Fact]
    public async Task EscludiEmail_RichiedeLaVersioneCorrente()
    {
        var c = await App.ClientAsync();
        var azienda = await c.CreaAziendaAsync($"Esclusione permessi {Guid.NewGuid():N}");
        var contatto = await c.CreaContattoAsync(azienda, "Mario Rossi", new() { ["email"] = "mario@example.com" });
        var dettaglio = await c.GetJsonAsync($"/api/contatti/{contatto}");
        var response = await c.PostAsync($"/api/contatti/{contatto}/email-escludi", new { version = dettaglio.GetProperty("version").GetInt32() - 1 });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task CancellazioneGdpr_RimuoveAncheLeEmailEscluse()
    {
        var c = await App.ClientAsync();
        var email = $"gdpr-esclusa-{Guid.NewGuid():N}@example.com";
        var azienda = await c.CreaAziendaAsync($"GDPR email esclusa {Guid.NewGuid():N}");
        var contatto = await c.CreaContattoAsync(azienda, "Mario Rossi", new() { ["email"] = email });
        var dettaglio = await c.GetJsonAsync($"/api/contatti/{contatto}");
        await ApiClient.Ok(await c.PostAsync($"/api/contatti/{contatto}/email-escludi", new { version = dettaglio.GetProperty("version").GetInt32() }));

        await ApiClient.Ok(await c.PostAsync($"/api/contatti/{contatto}/cancella-gdpr", new { }));
        var dopo = await c.GetJsonAsync($"/api/contatti/{contatto}");

        Assert.Empty(dopo.GetProperty("emailEscluse").EnumerateArray());
        Assert.False(App.WithDb(db => db.Proposte.Any(p => p.EntitaId == contatto && p.Tipo == CampiSpeciali.TipoEsclusioneEmailManuale)));
    }
}
