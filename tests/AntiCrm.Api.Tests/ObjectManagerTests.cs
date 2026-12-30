using System.Net;
using System.Text.Json;
using AntiCrm.Api.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

/// <summary>Object Manager, fase 1: elenco unificato, campi normalizzati e rinomina Nome/Plurale.</summary>
public class ObjectManagerTests(TestApp app) : ApiTest(app)
{
    private const string PasswordUtente = "password-utente-123";

    private async Task<string> OggettoAsync(ApiClient admin)
    {
        var codice = "om_" + Guid.NewGuid().ToString("N")[..10];
        await admin.PostJsonAsync("/api/admin/oggetti", new { name = codice, nome = "Progetto", plurale = "Progetti", attivo = true });
        return codice;
    }

    private async Task<ApiClient> UtenteAsync()
    {
        var email = $"om-user{Guid.NewGuid():N}@test.local";
        using var scope = App.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var u = new AppUser { UserName = email, Email = email, EmailConfirmed = true, NomeVisualizzato = "Utente" };
        Assert.True((await users.CreateAsync(u, PasswordUtente)).Succeeded);
        Assert.True((await users.AddToRoleAsync(u, Ruoli.User)).Succeeded);
        return await App.ClientAsync(email, PasswordUtente);
    }

    private static JsonElement Trova(JsonElement lista, string name) =>
        lista.EnumerateArray().Single(x => x.GetProperty("name").GetString() == name);

    [Fact]
    public async Task Elenco_MostraStandardECustomConTipo()
    {
        var c = await App.ClientAsync();
        var codice = await OggettoAsync(c);

        var lista = await c.GetJsonAsync("/api/admin/object-manager/oggetti");
        var azienda = Trova(lista, "azienda");
        Assert.Equal("standard", azienda.GetProperty("tipo").GetString());
        Assert.False(azienda.GetProperty("modificabile").GetBoolean());
        Assert.Equal("contatto", Trova(lista, "contatto").GetProperty("name").GetString());

        var custom = Trova(lista, codice);
        Assert.Equal("custom", custom.GetProperty("tipo").GetString());
        Assert.True(custom.GetProperty("modificabile").GetBoolean());
        Assert.Equal(1, custom.GetProperty("numeroCampi").GetInt32()); // solo il campo di sistema Name
    }

    [Fact]
    public async Task Campi_Azienda_SonoCoreConEtichettaEObbligatorieta()
    {
        var c = await App.ClientAsync();
        var campi = await c.GetJsonAsync("/api/admin/object-manager/oggetti/azienda/campi");

        var ragione = Trova(campi, "ragioneSociale");
        Assert.Equal("core", ragione.GetProperty("origine").GetString());
        Assert.True(ragione.GetProperty("obbligatorio").GetBoolean());
        Assert.False(ragione.GetProperty("eliminabile").GetBoolean());
        Assert.True(ragione.GetProperty("modificabile").GetProperty("etichetta").GetBoolean());
        Assert.True(ragione.GetProperty("modificabile").GetProperty("default").GetBoolean());
        Assert.False(string.IsNullOrWhiteSpace(ragione.GetProperty("etichetta").GetString()));
    }

    [Fact]
    public async Task Campi_OggettoCustom_HaCampoDiSistemaNonEliminabile()
    {
        var c = await App.ClientAsync();
        var codice = await OggettoAsync(c);

        var campi = await c.GetJsonAsync($"/api/admin/object-manager/oggetti/{codice}/campi");
        var name = Trova(campi, "name");
        Assert.Equal("sistema", name.GetProperty("origine").GetString());
        Assert.True(name.GetProperty("protettoDalCodice").GetBoolean());
        Assert.False(name.GetProperty("eliminabile").GetBoolean());
    }

    [Fact]
    public async Task Rinomina_CambiaNomeEPlurale_LasciaIlDeveloperName()
    {
        var c = await App.ClientAsync();
        var codice = await OggettoAsync(c);

        var r = await c.PutAsync($"/api/admin/object-manager/oggetti/{codice}", new { nome = "Commessa", plurale = "Commesse" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);

        var lista = await c.GetJsonAsync("/api/admin/object-manager/oggetti");
        var riga = Trova(lista, codice);
        Assert.Equal("Commessa", riga.GetProperty("nome").GetString());
        Assert.Equal("Commesse", riga.GetProperty("plurale").GetString());
    }

    [Fact]
    public async Task Rinomina_RifiutaNomeVuoto()
    {
        var c = await App.ClientAsync();
        var codice = await OggettoAsync(c);
        var r = await c.PutAsync($"/api/admin/object-manager/oggetti/{codice}", new { nome = " ", plurale = "Commesse" });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Rinomina_OggettoStandard_RispondeBadRequest()
    {
        var c = await App.ClientAsync();
        var r = await c.PutAsync("/api/admin/object-manager/oggetti/azienda", new { nome = "X", plurale = "Y" });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Oggetto_Sconosciuto_RispondeNotFound()
    {
        var c = await App.ClientAsync();
        var r = await c.Http.GetAsync("/api/admin/object-manager/oggetti/non_esiste/campi");
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task NomeRiservato_NonSiCreaComeOggettoCustom()
    {
        var c = await App.ClientAsync();
        var r = await c.PostAsync("/api/admin/oggetti", new { name = "azienda", nome = "Finta", plurale = "Finte", attivo = true });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Elenco_RichiedeRuoloAdmin()
    {
        var utente = await UtenteAsync();
        var r = await utente.Http.GetAsync("/api/admin/object-manager/oggetti");
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task CampoCore_EtichettaEVisibilitaCambianoEPossonoTornareAlBase()
    {
        var c = await App.ClientAsync();
        var base_ = Trova(await c.GetJsonAsync("/api/admin/object-manager/oggetti/azienda/campi"), "ragioneSociale");
        var etichettaBase = base_.GetProperty("etichetta").GetString();

        var r = await c.PutAsync("/api/admin/object-manager/oggetti/azienda/campi/ragioneSociale/core",
            new { etichetta = "Denominazione", visibileInLista = false });
        Assert.Equal(HttpStatusCode.NoContent, r.StatusCode);

        var cambiato = Trova(await c.GetJsonAsync("/api/admin/object-manager/oggetti/azienda/campi"), "ragioneSociale");
        Assert.Equal("Denominazione", cambiato.GetProperty("etichetta").GetString());
        Assert.False(cambiato.GetProperty("visibileInLista").GetBoolean());

        // Etichetta vuota e visibilità nulla = ritorno al valore di base.
        var ripristino = await c.PutAsync("/api/admin/object-manager/oggetti/azienda/campi/ragioneSociale/core",
            new { etichetta = "", visibileInLista = (bool?)null });
        Assert.Equal(HttpStatusCode.NoContent, ripristino.StatusCode);
        var tornato = Trova(await c.GetJsonAsync("/api/admin/object-manager/oggetti/azienda/campi"), "ragioneSociale");
        Assert.Equal(etichettaBase, tornato.GetProperty("etichetta").GetString());
    }

    [Fact]
    public async Task CampoCore_NonCoreOggettoCustomRifiutati()
    {
        var c = await App.ClientAsync();
        var codice = await OggettoAsync(c);
        var suCustom = await c.PutAsync($"/api/admin/object-manager/oggetti/{codice}/campi/name/core", new { etichetta = "X", visibileInLista = (bool?)null });
        Assert.Equal(HttpStatusCode.BadRequest, suCustom.StatusCode);
        var nonCore = await c.PutAsync("/api/admin/object-manager/oggetti/azienda/campi/campo_inesistente/core", new { etichetta = "X", visibileInLista = (bool?)null });
        Assert.Equal(HttpStatusCode.BadRequest, nonCore.StatusCode);
    }


    [Fact]
    public async Task NuovoCampo_SullOggettoCustom_ComparNellElencoComeCustom()
    {
        var c = await App.ClientAsync();
        var codice = await OggettoAsync(c);
        var oggetti = await c.GetJsonAsync("/api/admin/oggetti");
        var id = oggetti.EnumerateArray().Single(x => x.GetProperty("name").GetString() == codice).GetProperty("id").GetInt32();

        var r = await c.PostAsync($"/api/admin/oggetti/{id}/campi", new
        {
            name = "stato_pratica", etichetta = "Stato pratica", tipo = "Lista", opzioni = new[] { "Aperta", "Chiusa" },
            obbligatorio = false, ordine = 0, attivo = true, visibileInLista = true, unico = false, @default = (string?)null,
        });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);

        var campi = await c.GetJsonAsync($"/api/admin/object-manager/oggetti/{codice}/campi");
        var nuovo = Trova(campi, "stato_pratica");
        Assert.Equal("custom", nuovo.GetProperty("origine").GetString());
        Assert.True(nuovo.GetProperty("eliminabile").GetBoolean()); // campo custom di oggetto: eliminabile dall'Object Manager
    }

    [Fact]
    public async Task NuovoCampo_NomeRiservatoRifiutato()
    {
        var c = await App.ClientAsync();
        var codice = await OggettoAsync(c);
        var oggetti = await c.GetJsonAsync("/api/admin/oggetti");
        var id = oggetti.EnumerateArray().Single(x => x.GetProperty("name").GetString() == codice).GetProperty("id").GetInt32();
        var r = await c.PostAsync($"/api/admin/oggetti/{id}/campi", new
        {
            name = "name", etichetta = "Nome", tipo = "Testo", opzioni = (string[]?)null,
            obbligatorio = false, ordine = 0, attivo = true, visibileInLista = true, unico = false, @default = (string?)null,
        });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }
}
