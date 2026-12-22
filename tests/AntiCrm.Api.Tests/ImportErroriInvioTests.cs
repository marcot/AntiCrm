using System.Net;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Arricchimento;
using AntiCrm.Api.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

public sealed class ImportErroriInvioTests(TestApp app) : ApiTest(app)
{
    [Fact]
    public async Task Importa_EscludeEmail_RiportaAziendaEAccodaIndovinaEmail()
    {
        var admin = await App.ClientAsync();
        var email = $"rimbalzo-{Guid.NewGuid():N}@example.com";
        var azienda = await admin.CreaAziendaAsync($"Errori invio {Guid.NewGuid():N}");
        var contatto = await admin.CreaContattoAsync(azienda, "Mario Rossi", new() { ["email"] = email });
        App.WithDb(db =>
        {
            var q = db.Qualifiche.First(x => x.Nome == Qualifica.BozzaEmailCreata);
            db.Aziende.First(a => a.Id == azienda).QualificaId = q.Id;
            db.SaveChanges();
            return true;
        });

        var csv = $"data_ora_ricezione,mittente_ndr,destinatario_originale,motivo_errore\n\"2026-11-05\",\"mailer\",\"{email.ToUpperInvariant()}\",\"sconosciuto\"\n"
            + $"\"2026-11-05\",\"mailer\",\"assente-{Guid.NewGuid():N}@example.com\",\"x\"\n";
        var anteprima = await admin.PostJsonAsync("/api/import/errori-invio/anteprima", new { csv });
        Assert.Equal("destinatario_originale", anteprima.GetProperty("colonnaSuggerita").GetString());

        var esito = await admin.PostJsonAsync("/api/import/errori-invio", new { csv });
        Assert.Equal(1, esito.GetProperty("contattiTrovati").GetInt32());
        Assert.Equal(1, esito.GetProperty("nonTrovate").GetInt32());
        Assert.Equal(1, esito.GetProperty("aziendeRiportate").GetInt32());
        Assert.True(esito.GetProperty("jobId").GetInt32() > 0);

        Assert.True(App.WithDb(db => db.Proposte.Any(p => p.EntitaId == contatto
            && p.Tipo == CampiSpeciali.TipoEsclusioneEmailManuale && p.Stato == StatoProposta.Rifiutata)));
        Assert.Equal(Qualifica.DaValutare, App.WithDb(db => db.Aziende.Include(a => a.Qualifica).First(a => a.Id == azienda).Qualifica!.Nome));
        Assert.True(App.WithDb(db => db.JobItems.Any(i => i.EntitaId == contatto && i.JobId == esito.GetProperty("jobId").GetInt32())));
    }

    [Fact]
    public async Task Importa_ConColonnaScelta_ENonContattabileResta()
    {
        var admin = await App.ClientAsync();
        var email = $"rimbalzo-{Guid.NewGuid():N}@example.com";
        var azienda = await admin.CreaAziendaAsync($"Errori invio NC {Guid.NewGuid():N}");
        await admin.CreaContattoAsync(azienda, "Anna Bianchi", new() { ["email"] = email });
        App.WithDb(db =>
        {
            var q = db.Qualifiche.First(x => x.Nome == Qualifica.NonContattabile);
            db.Aziende.First(a => a.Id == azienda).QualificaId = q.Id;
            db.SaveChanges();
            return true;
        });

        var csv = $"indirizzo;altro\n{email};x\n";
        var anteprima = await admin.PostJsonAsync("/api/import/errori-invio/anteprima", new { csv });
        Assert.Equal(System.Text.Json.JsonValueKind.Null, anteprima.GetProperty("colonnaSuggerita").ValueKind);
        var esito = await admin.PostJsonAsync("/api/import/errori-invio", new { csv, colonna = "indirizzo" });
        Assert.Equal(1, esito.GetProperty("contattiTrovati").GetInt32());
        Assert.Equal(0, esito.GetProperty("aziendeRiportate").GetInt32());
        Assert.Equal(Qualifica.NonContattabile, App.WithDb(db => db.Aziende.Include(a => a.Qualifica).First(a => a.Id == azienda).Qualifica!.Nome));
    }

    [Fact]
    public async Task Importa_RestaRiservatoAgliAdmin()
    {
        var email = $"errori-invio-{Guid.NewGuid():N}@test.local";
        using (var scope = App.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var user = new AppUser { UserName = email, Email = email, EmailConfirmed = true, NomeVisualizzato = "Utente" };
            Assert.True((await users.CreateAsync(user, "password-utente-123")).Succeeded);
            Assert.True((await users.AddToRoleAsync(user, Ruoli.User)).Succeeded);
        }
        var client = await App.ClientAsync(email, "password-utente-123");
        var r = await client.PostAsync("/api/import/errori-invio", new { csv = "destinatario_originale\na@example.com" });
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }
}
