using System.Net;
using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Odoo;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

/// <summary>
/// Integrazione Odoo nella scheda azienda con Odoo simulato: configurazione admin, credenziali personali
/// verificate con Odoo, esiti del lookup per Partita IVA (ok, non trovato, non autorizzato, irraggiungibile), chiave
/// mai in chiaro e validazione dell'indirizzo.
/// </summary>
public partial class OdooTests(OdooApp app) : IClassFixture<OdooApp>
{
    private const string Url = "https://odoo.test";
    private const string Database = "prod";
    private const string Login = "marco@cliente.it";
    private const string Chiave = "chiave-odoo-segreta-987654";
    private const string PartitaIva = "07207120010";
    private const string PasswordUtente = "password-utente-123";

    private OdooFinto Odoo => app.Services.GetRequiredService<OdooFinto>();

    /// <summary>Riparte da zero: configurazione e credenziali dell'admin azzerate, Odoo vuoto, cache svuotata.</summary>
    private async Task<ApiClient> PreparaAsync(bool configura = true)
    {
        Odoo.Azzera();
        (app.Services.GetRequiredService<IMemoryCache>() as MemoryCache)?.Compact(1.0);
        app.WithDb(db =>
        {
            db.Impostazioni.Where(i => i.Chiave == OdooStore.KeyConfig).ExecuteDelete();
            db.Users.Where(u => u.Email == TestApp.AdminEmail).ExecuteUpdate(s => s
                .SetProperty(u => u.OdooLogin, (string?)null)
                .SetProperty(u => u.OdooChiaveProtetta, (string?)null));
            return 0;
        });
        var admin = await app.ClientAsync();
        if (configura)
            (await admin.PutAsync("/api/admin/odoo", new { url = Url, database = Database })).EnsureSuccessStatusCode();
        return admin;
    }

    /// <summary>Un partner in Odoo con i campi che il lookup legge.</summary>
    private static Dictionary<string, object?> Partner(int id, string nome, string? vat, bool societa = true, bool conGenitore = false,
        int clienti = 0, int fornitori = 0) => new()
    {
        ["id"] = id,
        ["name"] = nome,
        ["vat"] = vat ?? (object)false,
        ["is_company"] = societa,
        ["parent_id"] = conGenitore ? new List<object?> { 1, "Gruppo" } : (object)false,
        ["customer_rank"] = clienti,
        ["supplier_rank"] = fornitori,
    };

    private static async Task<JsonElement> PrendiAsync(ApiClient c, string url)
    {
        var r = await c.GetAsync(url);
        r.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();
    }

    /// <summary>L'azienda con questa P.IVA, creata se manca: la P.IVA è unica e i test la condividono.</summary>
    private async Task<int> AziendaAsync(string? piva = PartitaIva)
    {
        if (piva is not null && app.WithDb(db => db.Aziende.IgnoreQueryFilters()
                .Where(a => a.PartitaIva == piva).Select(a => (int?)a.Id).FirstOrDefault()) is { } esistente)
            return esistente;
        var campi = piva is null ? new Dictionary<string, string?>() : new Dictionary<string, string?> { ["partitaIva"] = piva };
        return await (await app.ClientAsync()).CreaAziendaAsync("Acme Srl", campi);
    }

    private static async Task<ApiClient> ConCredenzialiAsync(ApiClient c)
    {
        var r = await c.PutAsync("/api/auth/odoo", new { login = Login, chiave = Chiave });
        Assert.Equal(HttpStatusCode.NoContent, r.StatusCode);
        return c;
    }

    [Fact]
    public async Task SenzaConfigurazione_RispondeNonConfigurato()
    {
        var admin = await PreparaAsync(configura: false);
        var id = await AziendaAsync();
        var r = await PrendiAsync(admin, $"/api/aziende/{id}/odoo");
        Assert.Equal(StatoOdoo.NonConfigurato, r.GetProperty("stato").GetString());
    }

    [Fact]
    public async Task SenzaChiavePersonale_RispondeSenzaChiave()
    {
        var admin = await PreparaAsync();
        var id = await AziendaAsync();
        var r = await PrendiAsync(admin, $"/api/aziende/{id}/odoo");
        Assert.Equal(StatoOdoo.SenzaChiave, r.GetProperty("stato").GetString());
    }

    [Fact]
    public async Task SenzaPartitaIva_RispondeSenzaPiva()
    {
        var admin = await PreparaAsync();
        Odoo.Utenti[Login] = Chiave;
        admin = await ConCredenzialiAsync(admin);
        var id = await AziendaAsync(piva: null);
        var r = await PrendiAsync(admin, $"/api/aziende/{id}/odoo");
        Assert.Equal(StatoOdoo.SenzaPiva, r.GetProperty("stato").GetString());
    }

    [Fact]
    public async Task Corrispondenza_NormalizzaLaPartitaIvaEMostraCampiELink()
    {
        var admin = await PreparaAsync();
        Odoo.Utenti[Login] = Chiave;
        Odoo.Partner.Add(Partner(42, "Acme Srl", "IT07207120010", clienti: 3));
        admin = await ConCredenzialiAsync(admin);
        var id = await AziendaAsync();

        var r = await PrendiAsync(admin, $"/api/aziende/{id}/odoo");

        Assert.Equal(StatoOdoo.Ok, r.GetProperty("stato").GetString());
        var righe = r.GetProperty("righe").EnumerateArray().ToList();
        Assert.Equal("Acme Srl", righe[0].GetProperty("valore").GetString());
        Assert.Equal("Cliente", righe[1].GetProperty("valore").GetString());
        Assert.Equal($"{Url}/web#id=42&model=res.partner&view_type=form", r.GetProperty("link").GetString());
        Assert.Equal(0, r.GetProperty("altri").GetInt32());
    }

    [Fact]
    public async Task PiuCorrispondenze_PrendeLaSocietaSenzaGenitore_ContaLeAltre()
    {
        var admin = await PreparaAsync();
        Odoo.Utenti[Login] = Chiave;
        Odoo.Partner.Add(Partner(10, "Acme Sede Nord", "IT07207120010", societa: false, conGenitore: true));
        Odoo.Partner.Add(Partner(11, "Acme Srl", "07207120010"));
        admin = await ConCredenzialiAsync(admin);
        var id = await AziendaAsync();

        var r = await PrendiAsync(admin, $"/api/aziende/{id}/odoo");

        Assert.Equal(StatoOdoo.Ok, r.GetProperty("stato").GetString());
        Assert.EndsWith("id=11&model=res.partner&view_type=form", r.GetProperty("link").GetString());
        Assert.Equal(1, r.GetProperty("altri").GetInt32());
    }

    [Fact]
    public async Task NessunaCorrispondenza_RispondeNonTrovato()
    {
        var admin = await PreparaAsync();
        Odoo.Utenti[Login] = Chiave;
        Odoo.Partner.Add(Partner(5, "Altra Srl", "IT99999999990"));
        admin = await ConCredenzialiAsync(admin);
        var id = await AziendaAsync();

        var r = await PrendiAsync(admin, $"/api/aziende/{id}/odoo");

        Assert.Equal(StatoOdoo.NonTrovato, r.GetProperty("stato").GetString());
    }

    [Fact]
    public async Task ChiaveRevocataDopoIlSalvataggio_RispondeNonAutorizzato()
    {
        var admin = await PreparaAsync();
        Odoo.Utenti[Login] = Chiave;
        admin = await ConCredenzialiAsync(admin);
        Odoo.Utenti.Clear();
        var id = await AziendaAsync();

        var r = await PrendiAsync(admin, $"/api/aziende/{id}/odoo");

        Assert.Equal(StatoOdoo.NonAutorizzato, r.GetProperty("stato").GetString());
    }

    [Fact]
    public async Task IstanzaIrraggiungibile_RispondeNonRaggiungibile_SenzaErrore()
    {
        var admin = await PreparaAsync();
        Odoo.Utenti[Login] = Chiave;
        admin = await ConCredenzialiAsync(admin);
        Odoo.Guasto = true;
        var id = await AziendaAsync();

        var risposta = await admin.GetAsync($"/api/aziende/{id}/odoo");

        Assert.Equal(HttpStatusCode.OK, risposta.StatusCode);
        var r = JsonDocument.Parse(await risposta.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(StatoOdoo.NonRaggiungibile, r.GetProperty("stato").GetString());
    }

    [Fact]
    public async Task CredenzialiErrate_NonVengonoSalvate()
    {
        var admin = await PreparaAsync();
        Odoo.Utenti[Login] = Chiave;

        var r = await admin.PutAsync("/api/auth/odoo", new { login = Login, chiave = "chiave-sbagliata" });

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        var stato = await PrendiAsync(admin, "/api/auth/odoo");
        Assert.Equal(JsonValueKind.Null, stato.GetProperty("login").ValueKind);
    }

    [Fact]
    public async Task LaChiaveNonEsceMaiInChiaro()
    {
        var admin = await PreparaAsync();
        Odoo.Utenti[Login] = Chiave;
        admin = await ConCredenzialiAsync(admin);

        var risposta = await admin.GetAsync("/api/auth/odoo");
        var testo = await risposta.Content.ReadAsStringAsync();

        Assert.DoesNotContain(Chiave, testo);
        Assert.Contains(Chiave[^6..], testo);
    }

    [Fact]
    public async Task Prova_ConCredenzialiValide_RispondeOk()
    {
        var admin = await PreparaAsync();
        Odoo.Utenti[Login] = Chiave;
        admin = await ConCredenzialiAsync(admin);

        var r = await admin.PostJsonAsync("/api/admin/odoo/prova", new { });

        Assert.True(r.GetProperty("ok").GetBoolean());
    }

    /// <summary>Un contatto con questa email sotto un'azienda di test, creato con un'email univoca per ogni test.</summary>
    private async Task<(int Id, string Email)> ContattoConEmailAsync()
    {
        var email = $"mario.{Guid.NewGuid().ToString("N")[..8]}@acme.it";
        var admin = await app.ClientAsync();
        var azienda = await AziendaAsync();
        var id = await admin.CreaContattoAsync(azienda, "Mario Rossi", new() { ["email"] = email });
        return (id, email);
    }

    [Fact]
    public async Task Persona_TrovataPerEmail_MostraCampiELinkDellaPersona()
    {
        var admin = await PreparaAsync();
        Odoo.Utenti[Login] = Chiave;
        admin = await ConCredenzialiAsync(admin);
        var (id, email) = await ContattoConEmailAsync();
        Odoo.Partner.Add(new()
        {
            ["id"] = 55,
            ["name"] = "Mario Rossi",
            ["email"] = email.ToUpperInvariant(),
            ["phone"] = "+39 02 1234",
            ["function"] = "Direttore acquisti",
            ["is_company"] = false,
            ["parent_id"] = new List<object?> { 1, "Acme Srl" },
            ["customer_rank"] = 0,
            ["supplier_rank"] = 0,
        });

        var r = await PrendiAsync(admin, $"/api/contatti/{id}/odoo");

        Assert.Equal(StatoOdoo.Ok, r.GetProperty("stato").GetString());
        var righe = r.GetProperty("righe").EnumerateArray().Select(x => x.GetProperty("valore").GetString()).ToList();
        Assert.Equal(["Mario Rossi", email.ToUpperInvariant(), "+39 02 1234", "Direttore acquisti", "Acme Srl", "Nessuno"], righe);
        Assert.Equal($"{Url}/web#id=55&model=res.partner&view_type=form", r.GetProperty("link").GetString());
    }

    /// <summary>Un utente User nuovo, con la stessa password dei test di permessi.</summary>
    private async Task<ApiClient> NuovoUtenteAsync()
    {
        var email = $"odoo{Guid.NewGuid():N}@test.local";
        using (var scope = app.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var u = new AppUser { UserName = email, Email = email, EmailConfirmed = true, NomeVisualizzato = "Utente" };
            Assert.True((await users.CreateAsync(u, PasswordUtente)).Succeeded);
            Assert.True((await users.AddToRoleAsync(u, Ruoli.User)).Succeeded);
        }
        return await app.ClientAsync(email, PasswordUtente);
    }

    [Fact]
    public async Task Persona_ContattoNonVisibile_RispondeNotFound()
    {
        // Il contatto è di un altro utente: il filtro di visibilità di AppDbContext lo nasconde, come nel dettaglio.
        var proprietario = await NuovoUtenteAsync();
        var altro = await NuovoUtenteAsync();
        var azienda = await proprietario.CreaAziendaAsync("Acme Srl", new Dictionary<string, string?>());
        var contatto = await proprietario.CreaContattoAsync(azienda, "Mario Rossi",
            new() { ["email"] = $"mario{Guid.NewGuid():N}@acme.it" });

        var risposta = await altro.GetAsync($"/api/contatti/{contatto}/odoo");
        Assert.Equal(HttpStatusCode.NotFound, risposta.StatusCode);

        var r = await PrendiAsync(proprietario, $"/api/contatti/{contatto}/odoo");
        Assert.False(string.IsNullOrEmpty(r.GetProperty("stato").GetString()));
    }

    [Fact]
    public async Task Persona_UnAziendaConLaStessaEmail_NonCorrisponde()
    {
        var admin = await PreparaAsync();
        Odoo.Utenti[Login] = Chiave;
        admin = await ConCredenzialiAsync(admin);
        var (id, email) = await ContattoConEmailAsync();
        Odoo.Partner.Add(new() { ["id"] = 56, ["name"] = "Acme Srl", ["email"] = email, ["is_company"] = true });

        var r = await PrendiAsync(admin, $"/api/contatti/{id}/odoo");

        Assert.Equal(StatoOdoo.NonTrovato, r.GetProperty("stato").GetString());
    }

    [Fact]
    public async Task Persona_SenzaEmail_RispondeSenzaEmail_SenzaInterrogareOdoo()
    {
        var admin = await PreparaAsync();
        Odoo.Utenti[Login] = Chiave;
        admin = await ConCredenzialiAsync(admin);
        var id = await admin.CreaContattoAsync(await AziendaAsync(), "Senza Email");
        Odoo.Guasto = true;

        var r = await PrendiAsync(admin, $"/api/contatti/{id}/odoo");

        Assert.Equal(StatoOdoo.SenzaEmail, r.GetProperty("stato").GetString());
    }

    [Fact]
    public async Task Persona_SezioneNascosta_RispondeDisattivato()
    {
        var admin = await PreparaAsync();
        Odoo.Utenti[Login] = Chiave;
        admin = await ConCredenzialiAsync(admin);
        var (id, _) = await ContattoConEmailAsync();
        (await admin.PutAsync("/api/admin/odoo", new { url = Url, database = Database, mostraNellaScheda = false })).EnsureSuccessStatusCode();
        Odoo.Guasto = true;

        var r = await PrendiAsync(admin, $"/api/contatti/{id}/odoo");

        Assert.Equal(StatoOdoo.Disattivato, r.GetProperty("stato").GetString());
    }

    [Fact]
    public async Task SezioneNascosta_RispondeDisattivato_SenzaInterrogareOdoo()
    {
        var admin = await PreparaAsync();
        var id = await AziendaAsync();
        Odoo.Partner.Add(Partner(42, "Acme Srl", PartitaIva));
        (await admin.PutAsync("/api/admin/odoo", new { url = Url, database = Database, mostraNellaScheda = false })).EnsureSuccessStatusCode();
        // Se il server chiamasse Odoo, otterrebbe «nonRaggiungibile»: «disattivato» prova che non l'ha chiamato.
        Odoo.Guasto = true;

        var r = await PrendiAsync(admin, $"/api/aziende/{id}/odoo");

        Assert.Equal(StatoOdoo.Disattivato, r.GetProperty("stato").GetString());
        var config = await PrendiAsync(admin, "/api/admin/odoo");
        Assert.False(config.GetProperty("mostraNellaScheda").GetBoolean());
    }

    [Fact]
    public async Task ConfigurazioneSalvata_DichiaraLaConfigurazioneAllaUi()
    {
        var admin = await PreparaAsync(configura: false);
        var prima = await PrendiAsync(admin, "/api/admin/odoo");
        Assert.False(prima.GetProperty("configurata").GetBoolean());

        (await admin.PutAsync("/api/admin/odoo", new { url = Url, database = Database })).EnsureSuccessStatusCode();

        var dopo = await PrendiAsync(admin, "/api/admin/odoo");
        Assert.True(dopo.GetProperty("configurata").GetBoolean());
    }

    [Theory]
    [InlineData("https://utente:password@odoo.test")]
    [InlineData("ftp://odoo.test")]
    [InlineData("http://169.254.169.254")]
    public async Task Configurazione_RifiutaCredenzialiSchemaESubnetDiLinkLocal(string url)
    {
        var admin = await PreparaAsync(configura: false);

        var r = await admin.PutAsync("/api/admin/odoo", new { url, database = Database });

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Configurazione_AccettaUnIstanzaSelfHostedSuRetePrivata()
    {
        var admin = await PreparaAsync(configura: false);

        var r = await admin.PutAsync("/api/admin/odoo", new { url = "http://10.0.0.5:8069", database = Database });

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
    }

    [Fact]
    public async Task Configurazione_SoloAdmin()
    {
        await PreparaAsync(configura: false);
        var email = $"odoo{Guid.NewGuid():N}@test.local";
        using (var scope = app.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var u = new AppUser { UserName = email, Email = email, EmailConfirmed = true, NomeVisualizzato = "Utente" };
            Assert.True((await users.CreateAsync(u, PasswordUtente)).Succeeded);
            Assert.True((await users.AddToRoleAsync(u, Ruoli.User)).Succeeded);
        }
        var utente = await app.ClientAsync(email, PasswordUtente);

        var r = await utente.PutAsync("/api/admin/odoo", new { url = Url, database = Database });

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }
}
