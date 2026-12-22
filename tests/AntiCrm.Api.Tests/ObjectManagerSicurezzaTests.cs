using System.Net;
using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

/// <summary>
/// Object Manager, fase 7 punto 3: sicurezza a livello di campo per ruolo. Un campo Nascosto non esce da dettaglio,
/// catalogo e record e non si scrive; un campo in Sola lettura si legge ma non cambia. Senza permessi salvati, tutto
/// resta come prima (Modifica).
/// </summary>
public class ObjectManagerSicurezzaTests(TestApp app) : ApiTest(app)
{
    private const string PasswordUtente = "password-utente-123";
    private const string Admin = "admin";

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

    /// <summary>Oggetto custom con un campo «nota» (Testo).</summary>
    private static async Task<(string Codice, int Id)> OggettoAsync(ApiClient admin)
    {
        var codice = "sic_" + Guid.NewGuid().ToString("N")[..10];
        var o = await admin.PostJsonAsync("/api/admin/oggetti", new { name = codice, nome = "Pratica", plurale = "Pratiche", attivo = true });
        var id = o.GetProperty("id").GetInt32();
        await admin.PostJsonAsync($"/api/admin/oggetti/{id}/campi", new
        {
            name = "nota", etichetta = "Nota", tipo = "Testo", opzioni = (string[]?)null, obbligatorio = false, ordine = 10,
            attivo = true, visibileInLista = true, unico = false, @default = (string?)null,
        });
        return (codice, id);
    }

    private static Task<HttpResponseMessage> ImpostaAsync(ApiClient c, string oggetto, params object[] livelli) =>
        c.PutAsync($"/api/admin/object-manager/oggetti/{oggetto}/permessi-campo", livelli);

    private static object Livello(string chiave, string ruolo, string livello) => new { chiave, ruolo, livello };

    private static List<string> Chiavi(JsonElement lista, string proprieta = "chiave") =>
        lista.EnumerateArray().Select(x => x.GetProperty(proprieta).GetString()!).ToList();

    private static bool HaCampo(JsonElement lista, string chiave) => Chiavi(lista).Contains(chiave);

    // ---------- senza permessi: comportamento invariato ----------

    [Fact]
    public async Task SenzaPermessi_LUtenteVedeEModificaIlCampo()
    {
        var u = await UtenteAsync();
        var creata = await u.PostJsonAsync("/api/aziende", new { campi = new Dictionary<string, string?> { ["ragioneSociale"] = "Alfa", ["telefono"] = "011" } });
        var id = creata.GetProperty("id").GetInt32();

        var dettaglio = await u.GetJsonAsync($"/api/aziende/{id}");
        Assert.Equal("011", dettaglio.GetProperty("campi").GetProperty("telefono").GetString());
    }

    // ---------- Nascosto: non esce e non si scrive ----------

    [Fact]
    public async Task Nascosto_IlCampoAzienda_NonEsceNelDettaglioPerUtenteMaSiVedeAdAdmin()
    {
        var admin = await App.ClientAsync();
        var u = await UtenteAsync();
        var id = (await u.PostJsonAsync("/api/aziende", new { campi = new Dictionary<string, string?> { ["ragioneSociale"] = "Beta", ["fatturato"] = "100" } }))
            .GetProperty("id").GetInt32();
        Assert.Equal(HttpStatusCode.NoContent, (await ImpostaAsync(admin, "azienda", Livello("fatturato", Ruoli.User, LivelloCampo.Nascosto))).StatusCode);

        var perUtente = await u.GetJsonAsync($"/api/aziende/{id}");
        Assert.False(perUtente.GetProperty("campi").TryGetProperty("fatturato", out _));
        Assert.True(perUtente.GetProperty("campi").TryGetProperty("ragioneSociale", out _));

        var perAdmin = await admin.GetJsonAsync($"/api/aziende/{id}");
        Assert.True(perAdmin.GetProperty("campi").TryGetProperty("fatturato", out _));
        await ImpostaAsync(admin, "azienda", Livello("fatturato", Ruoli.User, LivelloCampo.Modifica));
    }

    [Fact]
    public async Task Nascosto_IlCampoAzienda_UtenteNonLoCambia()
    {
        var admin = await App.ClientAsync();
        var u = await UtenteAsync();
        var id = (await u.PostJsonAsync("/api/aziende", new { campi = new Dictionary<string, string?> { ["ragioneSociale"] = "Gamma", ["sito"] = "gamma.it" } }))
            .GetProperty("id").GetInt32();
        await ImpostaAsync(admin, "azienda", Livello("sito", Ruoli.User, LivelloCampo.Nascosto));

        var versione = (await admin.GetJsonAsync($"/api/aziende/{id}")).GetProperty("version").GetInt32();
        var r = await u.PutAsync($"/api/aziende/{id}", new { version = versione, campi = new Dictionary<string, string?> { ["sito"] = "altro.it" } });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("non è disponibile per il tuo ruolo", await r.Content.ReadAsStringAsync());
        await ImpostaAsync(admin, "azienda", Livello("sito", Ruoli.User, LivelloCampo.Modifica));
    }

    [Fact]
    public async Task Nascosto_NelCatalogoDellOggetto_IlCampoNonCompare()
    {
        var admin = await App.ClientAsync();
        var (codice, id) = await OggettoAsync(admin);
        var u = await UtenteAsync();
        var prima = await u.GetJsonAsync($"/api/oggetti/{id}/catalogo");
        Assert.Contains("custom.nota", Chiavi(prima, "key"));

        await ImpostaAsync(admin, codice, Livello("custom.nota", Ruoli.User, LivelloCampo.Nascosto));

        var dopo = await u.GetJsonAsync($"/api/oggetti/{id}/catalogo");
        Assert.DoesNotContain("custom.nota", Chiavi(dopo, "key"));
        var perAdmin = await admin.GetJsonAsync($"/api/oggetti/{id}/catalogo");
        Assert.Contains("custom.nota", Chiavi(perAdmin, "key"));
    }

    [Fact]
    public async Task Nascosto_NelRecordCustom_NonEscoELaScritturaSiRifiuta()
    {
        var admin = await App.ClientAsync();
        var (codice, id) = await OggettoAsync(admin);
        var u = await UtenteAsync();
        var record = await u.PostJsonAsync($"/api/oggetti/{id}/records", new { campi = new { name = "Pratica 1", nota = "riservata" } });
        var recordId = record.GetProperty("id").GetInt32();
        await ImpostaAsync(admin, codice, Livello("custom.nota", Ruoli.User, LivelloCampo.Nascosto));

        var letto = await u.GetJsonAsync($"/api/oggetti/{id}/records/{recordId}");
        Assert.False(letto.GetProperty("campi").TryGetProperty("nota", out _));

        var versione = letto.GetProperty("version").GetInt32();
        var r = await u.PutAsync($"/api/oggetti/{id}/records/{recordId}", new { version = versione, campi = new { nota = "modificata" } });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);

        var perAdmin = await admin.GetJsonAsync($"/api/oggetti/{id}/records/{recordId}");
        Assert.Equal("riservata", perAdmin.GetProperty("campi").GetProperty("nota").GetString());
    }

    [Fact]
    public async Task Nascosto_ChiaveConMaiuscoleNonAggiraIlPermesso()
    {
        var admin = await App.ClientAsync();
        var (codice, id) = await OggettoAsync(admin);
        var u = await UtenteAsync();
        var recordId = (await u.PostJsonAsync($"/api/oggetti/{id}/records", new { campi = new { name = "Pratica 3", nota = "x" } }))
            .GetProperty("id").GetInt32();
        await ImpostaAsync(admin, codice, Livello("custom.nota", Ruoli.User, LivelloCampo.Nascosto));
        var versione = (await u.GetJsonAsync($"/api/oggetti/{id}/records/{recordId}")).GetProperty("version").GetInt32();

        var r = await u.PutAsync($"/api/oggetti/{id}/records/{recordId}", new { version = versione, campi = new { NOTA = "modificata" } });
        Assert.NotEqual(HttpStatusCode.OK, r.StatusCode);
        await ImpostaAsync(admin, codice, Livello("custom.nota", Ruoli.User, LivelloCampo.Modifica));
    }

    // ---------- Sola lettura: si legge, non si cambia ----------

    [Fact]
    public async Task SolaLettura_IlCampoSiLegge_IlCambioSiRifiutaMaLoStessoValorePasa()
    {
        var admin = await App.ClientAsync();
        var (codice, id) = await OggettoAsync(admin);
        var u = await UtenteAsync();
        var recordId = (await u.PostJsonAsync($"/api/oggetti/{id}/records", new { campi = new { name = "Pratica 2", nota = "originale" } }))
            .GetProperty("id").GetInt32();
        await ImpostaAsync(admin, codice, Livello("custom.nota", Ruoli.User, LivelloCampo.SolaLettura));

        var letto = await u.GetJsonAsync($"/api/oggetti/{id}/records/{recordId}");
        Assert.Equal("originale", letto.GetProperty("campi").GetProperty("nota").GetString());
        var versione = letto.GetProperty("version").GetInt32();

        var cambio = await u.PutAsync($"/api/oggetti/{id}/records/{recordId}", new { version = versione, campi = new { nota = "nuova" } });
        Assert.Equal(HttpStatusCode.BadRequest, cambio.StatusCode);
        Assert.Contains("sola lettura", await cambio.Content.ReadAsStringAsync());

        var stesso = await u.PutAsync($"/api/oggetti/{id}/records/{recordId}", new { version = versione, campi = new { nota = "originale" } });
        Assert.Equal(HttpStatusCode.OK, stesso.StatusCode);
    }

    // ---------- Endpoint di amministrazione ----------

    [Fact]
    public async Task Endpoint_SoloAdmin_ElencaIProteggibiliSenzaName()
    {
        var admin = await App.ClientAsync();
        var (codice, _) = await OggettoAsync(admin);
        var u = await UtenteAsync();

        var r = await u.GetAsync($"/api/admin/object-manager/oggetti/{codice}/permessi-campo");
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);

        var elenco = await admin.GetJsonAsync($"/api/admin/object-manager/oggetti/{codice}/permessi-campo");
        Assert.True(HaCampo(elenco, "custom.nota"));
        Assert.False(HaCampo(elenco, "name"));
        Assert.False(HaCampo(elenco, "custom.nome"));
    }

    [Fact]
    public async Task Endpoint_RifiutaCampoNonProteggibileRuoloENivelloSconosciuti()
    {
        var admin = await App.ClientAsync();
        var (codice, _) = await OggettoAsync(admin);

        Assert.Equal(HttpStatusCode.BadRequest, (await ImpostaAsync(admin, codice, Livello("name", Ruoli.User, LivelloCampo.Nascosto))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ImpostaAsync(admin, codice, Livello("custom.nota", "Ospite", LivelloCampo.Nascosto))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ImpostaAsync(admin, codice, Livello("custom.nota", Ruoli.User, "Rossa"))).StatusCode);
    }

    [Fact]
    public async Task Endpoint_ModificaTornaAlDefaultSenzaRiga()
    {
        var admin = await App.ClientAsync();
        var (codice, _) = await OggettoAsync(admin);
        await ImpostaAsync(admin, codice, Livello("custom.nota", Ruoli.User, LivelloCampo.Nascosto));
        await ImpostaAsync(admin, codice, Livello("custom.nota", Ruoli.User, LivelloCampo.Modifica));

        var elenco = await admin.GetJsonAsync($"/api/admin/object-manager/oggetti/{codice}/permessi-campo");
        var nota = elenco.EnumerateArray().Single(x => x.GetProperty("chiave").GetString() == "custom.nota");
        Assert.Equal(LivelloCampo.Modifica, nota.GetProperty("user").GetString());
        Assert.Equal(LivelloCampo.Modifica, nota.GetProperty("admin").GetString());
    }
}
