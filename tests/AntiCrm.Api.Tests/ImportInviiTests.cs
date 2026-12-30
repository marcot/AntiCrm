using AntiCrm.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Tests;

public sealed class ImportInviiTests(TestApp app) : ApiTest(app)
{
    private string QualificaDi(int aziendaId) =>
        App.WithDb(db => db.Aziende.Include(a => a.Qualifica).First(a => a.Id == aziendaId).Qualifica!.Nome);

    [Fact]
    public async Task ColonnaUnicaSenzaIntestazione_CambiaSoloDaValutare()
    {
        var admin = await App.ClientAsync();
        var e1 = $"invio-{Guid.NewGuid():N}@example.com";
        var e2 = $"invio-{Guid.NewGuid():N}@example.com";
        var a1 = await admin.CreaAziendaAsync($"Invii A {Guid.NewGuid():N}");
        var a2 = await admin.CreaAziendaAsync($"Invii B {Guid.NewGuid():N}");
        await admin.CreaContattoAsync(a1, "Mario Rossi", new() { ["email"] = e1 });
        await admin.CreaContattoAsync(a2, "Anna Bianchi", new() { ["email"] = e2 });
        App.WithDb(db =>
        {
            db.Aziende.First(a => a.Id == a2).QualificaId = db.Qualifiche.First(q => q.Nome == Qualifica.NonContattabile).Id;
            db.SaveChanges();
            return true;
        });

        var csv = $"{e1.ToUpperInvariant()}\n{e2}\nassente-{Guid.NewGuid():N}@example.com\n";
        var anteprima = await admin.PostJsonAsync("/api/import/invii/anteprima", new { csv });
        Assert.Equal("email", anteprima.GetProperty("colonnaSuggerita").GetString());
        var esito = await admin.PostJsonAsync("/api/import/invii", new { csv });

        Assert.Equal(3, esito.GetProperty("lette").GetInt32());
        Assert.Equal(2, esito.GetProperty("contattiTrovati").GetInt32());
        Assert.Equal(1, esito.GetProperty("aziendeAggiornate").GetInt32());
        Assert.Equal(1, esito.GetProperty("aziendeInvariate").GetInt32());
        Assert.Equal(Qualifica.ContattatoViaEmail, QualificaDi(a1));
        Assert.Equal(Qualifica.NonContattabile, QualificaDi(a2));
    }

    [Fact]
    public async Task PiuColonne_ChiedeLaColonna()
    {
        var admin = await App.ClientAsync();
        var email = $"invio-{Guid.NewGuid():N}@example.com";
        var azienda = await admin.CreaAziendaAsync($"Invii C {Guid.NewGuid():N}");
        await admin.CreaContattoAsync(azienda, "Luca Verdi", new() { ["email"] = email });

        var csv = $"data;indirizzo\n2026-11-05;{email}\n";
        var anteprima = await admin.PostJsonAsync("/api/import/invii/anteprima", new { csv });
        Assert.Equal(System.Text.Json.JsonValueKind.Null, anteprima.GetProperty("colonnaSuggerita").ValueKind);
        var esito = await admin.PostJsonAsync("/api/import/invii", new { csv, colonna = "indirizzo" });
        Assert.Equal(1, esito.GetProperty("aziendeAggiornate").GetInt32());
        Assert.Equal(Qualifica.ContattatoViaEmail, QualificaDi(azienda));
    }

    [Fact]
    public async Task BozzaEmailCreata_PassaAContattato()
    {
        var admin = await App.ClientAsync();
        var email = $"invio-{Guid.NewGuid():N}@example.com";
        var azienda = await admin.CreaAziendaAsync($"Invii D {Guid.NewGuid():N}");
        await admin.CreaContattoAsync(azienda, "Sara Neri", new() { ["email"] = email });
        App.WithDb(db =>
        {
            db.Aziende.First(a => a.Id == azienda).QualificaId = db.Qualifiche.First(q => q.Nome == Qualifica.BozzaEmailCreata).Id;
            db.SaveChanges();
            return true;
        });

        var esito = await admin.PostJsonAsync("/api/import/invii", new { csv = email + "\n" });
        Assert.Equal(1, esito.GetProperty("aziendeAggiornate").GetInt32());
        Assert.Equal(Qualifica.ContattatoViaEmail, QualificaDi(azienda));
    }
}
