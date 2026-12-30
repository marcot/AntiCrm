using System.Net;
using System.Text.Json;
using AntiCrm.Api.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

/// <summary>
/// Object Manager, fase 7 punto 4: layout di pagina per oggetto. Senza layout la scheda resta com'è; con un layout l'Admin
/// sceglie sezioni, colonne e campi; chi legge riceve il layout senza i campi nascosti per il suo ruolo.
/// </summary>
public class ObjectManagerLayoutTests(TestApp app) : ApiTest(app)
{
    private const string PasswordUtente = "password-utente-123";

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

    /// <summary>Oggetto custom con i campi «nota» e «prezzo» (oggetto nuovo: nessun layout né permesso preesistente).</summary>
    private static async Task<(string Codice, int Id)> OggettoAsync(ApiClient admin)
    {
        var codice = "lay_" + Guid.NewGuid().ToString("N")[..10];
        var id = (await admin.PostJsonAsync("/api/admin/oggetti", new { name = codice, nome = "Pratica", plurale = "Pratiche", attivo = true }))
            .GetProperty("id").GetInt32();
        foreach (var (nome, tipo) in new[] { ("nota", "Testo"), ("prezzo", "Numero") })
            await admin.PostJsonAsync($"/api/admin/oggetti/{id}/campi", new
            {
                name = nome, etichetta = nome, tipo, opzioni = (string[]?)null, obbligatorio = false, ordine = 10,
                attivo = true, visibileInLista = true, unico = false, @default = (string?)null,
            });
        return (codice, id);
    }

    private static object Sezione(string id, string titolo, int colonne, params string[] campi) =>
        new { id, titolo, colonne, campi };

    private static IEnumerable<string> CampiDi(JsonElement layout) =>
        layout.GetProperty("sezioni").EnumerateArray().SelectMany(s => s.GetProperty("campi").EnumerateArray().Select(c => c.GetString()!));

    [Fact]
    public async Task SenzaLayout_LaSchedaRestaQuellaDiDefault()
    {
        var admin = await App.ClientAsync();
        var (codice, _) = await OggettoAsync(admin);
        var u = await UtenteAsync();

        Assert.Empty((await admin.GetJsonAsync($"/api/admin/object-manager/oggetti/{codice}/layout")).GetProperty("sezioni").EnumerateArray());
        Assert.Empty((await u.GetJsonAsync($"/api/layout/{codice}")).GetProperty("sezioni").EnumerateArray());
    }

    [Fact]
    public async Task Salvataggio_RoundTripEDueColonne()
    {
        var admin = await App.ClientAsync();
        var (codice, _) = await OggettoAsync(admin);
        var layout = new { sezioni = new[] { Sezione("a", "Principale", 2, "nota", "prezzo"), Sezione("b", "Altro", 1) } };

        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsync($"/api/admin/object-manager/oggetti/{codice}/layout", layout)).StatusCode);

        var letto = await admin.GetJsonAsync($"/api/admin/object-manager/oggetti/{codice}/layout");
        var sezioni = letto.GetProperty("sezioni").EnumerateArray().ToList();
        Assert.Equal(2, sezioni.Count);
        Assert.Equal(2, sezioni[0].GetProperty("colonne").GetInt32());
        Assert.Equal(new[] { "nota", "prezzo" }, sezioni[0].GetProperty("campi").EnumerateArray().Select(x => x.GetString()));
    }

    [Fact]
    public async Task Validazione_CampoSconosciutoRifiutato()
    {
        var admin = await App.ClientAsync();
        var (codice, _) = await OggettoAsync(admin);
        var r = await admin.PutAsync($"/api/admin/object-manager/oggetti/{codice}/layout", new { sezioni = new[] { Sezione("a", "A", 1, "campo_inesistente") } });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Validazione_UnCampoInDueSezioniTreColonneOIdRipetuto()
    {
        var admin = await App.ClientAsync();
        var (codice, _) = await OggettoAsync(admin);
        var url = $"/api/admin/object-manager/oggetti/{codice}/layout";

        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync(url, new { sezioni = new[] { Sezione("a", "A", 1, "nota"), Sezione("b", "B", 1, "nota") } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync(url, new { sezioni = new[] { Sezione("a", "A", 3, "nota") } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync(url, new { sezioni = new[] { Sezione("a", "A", 1), Sezione("a", "B", 1) } })).StatusCode);
    }

    [Fact]
    public async Task Svuotare_TornaAlDefault()
    {
        var admin = await App.ClientAsync();
        var (codice, _) = await OggettoAsync(admin);
        var url = $"/api/admin/object-manager/oggetti/{codice}/layout";
        await admin.PutAsync(url, new { sezioni = new[] { Sezione("a", "A", 1, "nota") } });

        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsync(url, new { sezioni = Array.Empty<object>() })).StatusCode);
        Assert.Empty((await admin.GetJsonAsync(url)).GetProperty("sezioni").EnumerateArray());
    }

    [Fact]
    public async Task SoloAdminScrive()
    {
        var admin = await App.ClientAsync();
        var (codice, _) = await OggettoAsync(admin);
        var u = await UtenteAsync();
        var r = await u.PutAsync($"/api/admin/object-manager/oggetti/{codice}/layout", new { sezioni = new[] { Sezione("a", "A", 1, "nota") } });
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task Utente_RiceveIlLayoutSenzaICampiNascosti()
    {
        var admin = await App.ClientAsync();
        var (codice, _) = await OggettoAsync(admin);
        await admin.PutAsync($"/api/admin/object-manager/oggetti/{codice}/layout",
            new { sezioni = new[] { Sezione("a", "Principale", 2, "nota", "prezzo") } });
        await admin.PutAsync($"/api/admin/object-manager/oggetti/{codice}/permessi-campo",
            new[] { new { chiave = "custom.prezzo", ruolo = Ruoli.User, livello = LivelloCampo.Nascosto } });
        var u = await UtenteAsync();

        var perUtente = await u.GetJsonAsync($"/api/layout/{codice}");
        Assert.Equal(new[] { "nota" }, CampiDi(perUtente));
        Assert.Equal(new[] { "prezzo" }, perUtente.GetProperty("nascosti").EnumerateArray().Select(x => x.GetString()));
        var perAdmin = await admin.GetJsonAsync($"/api/layout/{codice}");
        Assert.Equal(new[] { "nota", "prezzo" }, CampiDi(perAdmin));

        // Pulizia: il permesso non deve sopravvivere al test.
        await admin.PutAsync($"/api/admin/object-manager/oggetti/{codice}/permessi-campo",
            new[] { new { chiave = "custom.prezzo", ruolo = Ruoli.User, livello = LivelloCampo.Modifica } });
    }

    [Fact]
    public async Task Azienda_LayoutSalvatoERipristinatoAlDefault()
    {
        var admin = await App.ClientAsync();
        var url = "/api/admin/object-manager/oggetti/azienda/layout";
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsync(url, new { sezioni = new[] { Sezione("a", "Anagrafica", 2, "ragioneSociale", "telefono") } })).StatusCode);
        var u = await UtenteAsync();
        Assert.Equal(new[] { "ragioneSociale", "telefono" }, CampiDi(await u.GetJsonAsync("/api/layout/azienda")));

        // Il layout di Azienda è condiviso dalla suite: si ripristina il default a fine test.
        await admin.PutAsync(url, new { sezioni = Array.Empty<object>() });
    }

    [Fact]
    public async Task Relazioni_PossonoEssereMostrateNellaSchedaAncheSenzaSezioni()
    {
        var admin = await App.ClientAsync();
        var (destinazione, destinazioneId) = await OggettoAsync(admin);
        var (sorgente, sorgenteId) = await OggettoAsync(admin);
        await admin.PostJsonAsync("/api/admin/relazioni", new
        {
            sorgenteTipo = "oggetto", sorgenteOggettoId = sorgenteId,
            destinazioneTipo = "oggetto", destinazioneOggettoId = destinazioneId,
            name = "destinazione", etichetta = "Destinazione", etichettaInversa = "Sorgenti",
            obbligatoria = false, attiva = true,
        });

        var chiave = $"relazione-oggetto:{sorgenteId}";
        var prima = await admin.GetJsonAsync($"/api/admin/object-manager/oggetti/{destinazione}/layout");
        var relazionePredefinita = prima.GetProperty("relazioni").EnumerateArray().Single();
        Assert.Equal(chiave, relazionePredefinita.GetProperty("chiave").GetString());
        Assert.Equal("tab", relazionePredefinita.GetProperty("presentazione").GetString());

        var url = $"/api/admin/object-manager/oggetti/{destinazione}/layout";
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync(url, new
        {
            sezioni = Array.Empty<object>(),
            relazioni = new[] { new { chiave, presentazione = "inline" } },
        })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsync(url, new
        {
            sezioni = Array.Empty<object>(),
            relazioni = new[] { new { chiave, presentazione = "scheda" } },
        })).StatusCode);

        var salvato = await admin.GetJsonAsync(url);
        Assert.Equal("scheda", salvato.GetProperty("relazioni")[0].GetProperty("presentazione").GetString());
        var u = await UtenteAsync();
        var perUtente = await u.GetJsonAsync($"/api/layout/{destinazione}");
        Assert.Equal("scheda", perUtente.GetProperty("relazioni")[0].GetProperty("presentazione").GetString());
    }
}
