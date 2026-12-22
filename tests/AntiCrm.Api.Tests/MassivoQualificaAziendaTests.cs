using System.Text.Json;
using AntiCrm.Api.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

/// <summary>Aggiornamento massivo dei Contatti: «Qualifica azienda» scrive la Qualifica dell'Azienda collegata.</summary>
public sealed class MassivoQualificaAziendaTests(TestApp app) : ApiTest(app)
{
    private const string Anteprima = "/api/aggiornamenti-massivi/anteprima";
    private const string PasswordUtente = "password-utente-123";

    private static object Richiesta(int[] ids, params object[] assegnazioni) =>
        new { entita = "contatto", selezione = new { ids }, assegnazioni };

    private static object Costante(string campo, string? valore) => new { campo, modo = "costante", valore };

    [Fact]
    public async Task Campi_DelContatto_ComprendonoLaQualificaAzienda()
    {
        var c = await App.ClientAsync();
        var campi = await c.GetJsonAsync("/api/aggiornamenti-massivi/campi/contatto");
        var campo = campi.EnumerateArray().Single(x => x.GetProperty("key").GetString() == "qualificaAzienda");
        Assert.Equal("Qualifica azienda", campo.GetProperty("label").GetString());
        Assert.Contains(Qualifica.ContattatoViaEmail, campo.GetProperty("opzioni").EnumerateArray().Select(x => x.GetString()));
    }

    [Fact]
    public async Task Applica_CambiaLaQualificaDelleAziendeUnaVoltaERipristina()
    {
        var c = await App.ClientAsync();
        var token = Guid.NewGuid().ToString("N")[..8];
        var prima = await c.CreaAziendaAsync($"Massivo qualifica A {token}");
        var seconda = await c.CreaAziendaAsync($"Massivo qualifica B {token}");
        var c1 = await c.CreaContattoAsync(prima, $"Uno{token} Rossi");
        var c2 = await c.CreaContattoAsync(prima, $"Due{token} Bianchi");
        var c3 = await c.CreaContattoAsync(seconda, $"Tre{token} Verdi");
        var originale = QualificaDi(prima);
        Assert.NotEqual(Qualifica.ContattatoViaEmail, originale);

        var anteprima = await c.PostJsonAsync(Anteprima, Richiesta([c1, c2, c3],
            Costante("qualificaAzienda", Qualifica.ContattatoViaEmail), Costante("note", $"nota {token}")));
        Assert.Equal(originale, QualificaDi(prima));
        var lotto = anteprima.GetProperty("testata").GetProperty("id").GetInt32();

        var applicato = await c.PostJsonAsync($"/api/aggiornamenti-massivi/{lotto}/applica", new { });
        Assert.Equal("Applicato", applicato.GetProperty("testata").GetProperty("stato").GetString());
        Assert.Equal(Qualifica.ContattatoViaEmail, QualificaDi(prima));
        Assert.Equal(Qualifica.ContattatoViaEmail, QualificaDi(seconda));
        Assert.Equal($"nota {token}", App.WithDb(db => db.Contatti.Single(x => x.Id == c2).Note));
        // L'Azienda condivisa cambia una volta: il secondo Contatto vede già il valore nuovo e cambia solo la nota.
        var differenze = Righe(applicato).ToDictionary(r => r.GetProperty("entitaId").GetInt32(),
            r => r.GetProperty("differenze").EnumerateArray().Select(d => d.GetProperty("campo").GetString()).ToArray());
        Assert.Contains("qualificaAzienda", differenze[c1]);
        Assert.DoesNotContain("qualificaAzienda", differenze[c2]);
        Assert.Contains("qualificaAzienda", differenze[c3]);
        Assert.True(App.WithDb(db => db.Storico.Any(s => s.Origine == Origine.Massivo && s.OrigineId == lotto && s.EntitaId == prima)));

        var ripristinato = await c.PostJsonAsync($"/api/aggiornamenti-massivi/{lotto}/ripristina", new { });
        Assert.Equal("Ripristinato", ripristinato.GetProperty("testata").GetProperty("stato").GetString());
        Assert.Equal(originale, QualificaDi(prima));
        Assert.Equal(originale, QualificaDi(seconda));
    }

    [Fact]
    public async Task Anteprima_QualificaSconosciuta_ErroreDiRiga()
    {
        var c = await App.ClientAsync();
        var azienda = await c.CreaAziendaAsync($"Massivo qualifica errata {Guid.NewGuid():N}");
        var contatto = await c.CreaContattoAsync(azienda, "Errata Neri");
        var anteprima = await c.PostJsonAsync(Anteprima, Richiesta([contatto], Costante("qualificaAzienda", "Non esiste")));
        var riga = Assert.Single(Righe(anteprima));
        Assert.Equal("Errore", riga.GetProperty("esito").GetString());
        Assert.Contains("Qualifica sconosciuta", riga.GetProperty("messaggio").GetString());
    }

    [Fact]
    public async Task Anteprima_QualificaInSolaLettura_NonSiCambia()
    {
        var admin = await App.ClientAsync();
        var utente = await UtenteAsync();
        var azienda = await utente.CreaAziendaAsync($"Massivo qualifica sola lettura {Guid.NewGuid():N}");
        var contatto = await utente.CreaContattoAsync(azienda, "Lettura Gialli");
        await ApiClient.Ok(await admin.PutAsync("/api/admin/object-manager/oggetti/azienda/permessi-campo",
            new[] { new { chiave = "qualifica", ruolo = Ruoli.User, livello = LivelloCampo.SolaLettura } }));
        try
        {
            var anteprima = await utente.PostJsonAsync(Anteprima, Richiesta([contatto], Costante("qualificaAzienda", Qualifica.ContattatoViaEmail)));
            Assert.NotEqual("Modificato", Assert.Single(Righe(anteprima)).GetProperty("esito").GetString());
        }
        finally
        {
            await admin.PutAsync("/api/admin/object-manager/oggetti/azienda/permessi-campo",
                new[] { new { chiave = "qualifica", ruolo = Ruoli.User, livello = LivelloCampo.Modifica } });
        }
    }

    private string QualificaDi(int azienda) =>
        App.WithDb(db => db.Aziende.Where(a => a.Id == azienda).Select(a => a.Qualifica!.Nome).Single());

    private static List<JsonElement> Righe(JsonElement dettaglio) =>
        dettaglio.GetProperty("righe").GetProperty("righe").EnumerateArray().ToList();

    private async Task<ApiClient> UtenteAsync()
    {
        var email = $"user{Guid.NewGuid():N}@test.local";
        using var scope = App.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var u = new AppUser { UserName = email, Email = email, EmailConfirmed = true, NomeVisualizzato = "Utente" };
        Assert.True((await users.CreateAsync(u, PasswordUtente)).Succeeded);
        Assert.True((await users.AddToRoleAsync(u, Ruoli.User)).Succeeded);
        return await App.ClientAsync(email, PasswordUtente);
    }
}
