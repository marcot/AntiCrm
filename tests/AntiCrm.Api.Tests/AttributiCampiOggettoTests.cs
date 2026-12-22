using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AntiCrm.Api.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

/// <summary>Visibilità in lista, valore di default e unicità dei campi degli oggetti custom.</summary>
public class AttributiCampiOggettoTests(TestApp app) : ApiTest(app)
{
    private static async Task<int> OggettoAsync(ApiClient c) =>
        (await c.PostJsonAsync("/api/admin/oggetti", new { name = $"a_{Guid.NewGuid():N}"[..20], nome = "Commessa", plurale = "Commesse", attivo = true }))
            .GetProperty("id").GetInt32();

    private static object Campo(string chiave, string tipo, bool visibile = true, string? predefinito = null, bool unico = false, string[]? opzioni = null) =>
        new { name = chiave, etichetta = chiave, tipo, opzioni, obbligatorio = false, ordine = 20, attivo = true, visibileInLista = visibile, @default = predefinito, unico };

    private async Task<ApiClient> UtenteAsync()
    {
        const string password = "password-utente-123";
        var email = $"attributi-campi-{Guid.NewGuid():N}@test.local";
        using var scope = App.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var user = new AppUser { UserName = email, Email = email, EmailConfirmed = true, NomeVisualizzato = "Utente" };
        Assert.True((await users.CreateAsync(user, password)).Succeeded);
        Assert.True((await users.AddToRoleAsync(user, Ruoli.User)).Succeeded);
        return await App.ClientAsync(email, password);
    }

    private static bool Visibile(JsonElement catalogo, string key) =>
        catalogo.EnumerateArray().Single(x => x.GetProperty("key").GetString() == key).GetProperty("defaultVisibile").GetBoolean();

    [Fact]
    public async Task Visibilita_in_lista_e_default_canonico()
    {
        var c = await App.ClientAsync();
        var tipo = await OggettoAsync(c);
        await c.PostJsonAsync($"/api/admin/oggetti/{tipo}/campi", Campo("note_interne", "Testo", visibile: false));
        var scadenza = await c.PostJsonAsync($"/api/admin/oggetti/{tipo}/campi", Campo("scadenza", "Data", predefinito: "31/12/2026"));
        Assert.Equal("2026-12-31", scadenza.GetProperty("default").GetString());
        var fase = await c.PostJsonAsync($"/api/admin/oggetti/{tipo}/campi", Campo("fase", "Lista", predefinito: "Avvio", opzioni: ["Avvio", "Chiusa"]));
        Assert.Equal("Avvio", fase.GetProperty("default").GetString());

        var errato = await c.PostAsync($"/api/admin/oggetti/{tipo}/campi", Campo("stato", "Lista", predefinito: "Altro", opzioni: ["A", "B"]));
        Assert.Equal(HttpStatusCode.BadRequest, errato.StatusCode);
        Assert.Contains("default non valido", await errato.Content.ReadAsStringAsync());

        // «Visibile in lista» vale per gli utenti; l'Admin vede di default tutte le colonne.
        var perUtente = await (await UtenteAsync()).GetJsonAsync($"/api/oggetti/{tipo}/catalogo");
        Assert.False(Visibile(perUtente, "custom.note_interne"));
        Assert.True(Visibile(perUtente, "custom.scadenza"));
        Assert.True(Visibile(perUtente, "custom.nome"));
        var perAdmin = await c.GetJsonAsync($"/api/oggetti/{tipo}/catalogo");
        Assert.True(Visibile(perAdmin, "custom.note_interne"));
    }

    [Fact]
    public async Task Admin_vede_di_default_tutte_le_colonne_di_Aziende_e_Contatti()
    {
        var admin = await App.ClientAsync();
        var utente = await UtenteAsync();
        foreach (var entita in new[] { "Azienda", "Contatto" })
        {
            var perAdmin = await admin.GetJsonAsync($"/api/catalogo/{entita}");
            Assert.All(perAdmin.EnumerateArray(), x => Assert.True(x.GetProperty("defaultVisibile").GetBoolean()));
            var perUtente = await utente.GetJsonAsync($"/api/catalogo/{entita}");
            Assert.Contains(perUtente.EnumerateArray(), x => !x.GetProperty("defaultVisibile").GetBoolean());
        }
    }

    [Fact]
    public async Task Campo_unico_rifiuta_doppioni_anche_con_maiuscole_diverse()
    {
        var c = await App.ClientAsync();
        var tipo = await OggettoAsync(c);
        await c.PostJsonAsync($"/api/admin/oggetti/{tipo}/campi", Campo("codice", "Testo", unico: true));
        var primo = await c.PostJsonAsync($"/api/oggetti/{tipo}/records", new { campi = new { nome = "Prima", codice = "C-001" } });

        var doppio = await c.PostAsync($"/api/oggetti/{tipo}/records", new { campi = new { nome = "Seconda", codice = "c-001" } });
        Assert.Equal(HttpStatusCode.Conflict, doppio.StatusCode);
        var errore = await doppio.Content.ReadFromJsonAsync<JsonElement>(TestApp.Json);
        Assert.Contains("già usato da «Prima»", errore.GetProperty("message").GetString());
        var conflitto = errore.GetProperty("conflitti").GetProperty("codice");
        var meta = await c.GetJsonAsync($"/api/oggetti/{tipo}");
        Assert.Equal(meta.GetProperty("oggetto").GetProperty("name").GetString(), conflitto.GetProperty("entita").GetString());
        Assert.Equal(primo.GetProperty("id").GetInt32(), conflitto.GetProperty("id").GetInt32());
        Assert.Equal("Prima", conflitto.GetProperty("etichetta").GetString());

        // Salvare il record con il proprio valore non è un doppione.
        var id = primo.GetProperty("id").GetInt32();
        await c.PutJsonAsync($"/api/oggetti/{tipo}/records/{id}", new
        {
            campi = new { nome = "Prima rinominata", codice = "C-001" }, version = primo.GetProperty("version").GetInt32(),
        });
        await c.PostJsonAsync($"/api/oggetti/{tipo}/records", new { campi = new { nome = "Terza", codice = "C-002" } });

        // Un campo con valori ripetuti non diventa unico.
        var rif = (await c.PostJsonAsync($"/api/admin/oggetti/{tipo}/campi", Campo("rif", "Testo"))).GetProperty("id").GetInt32();
        await c.PostJsonAsync($"/api/oggetti/{tipo}/records", new { campi = new { nome = "Quarta", codice = "C-004", rif = "X" } });
        await c.PostJsonAsync($"/api/oggetti/{tipo}/records", new { campi = new { nome = "Quinta", codice = "C-005", rif = "x" } });
        var r = await c.PutAsync($"/api/admin/oggetti/{tipo}/campi/{rif}", Campo("rif", "Testo", unico: true));
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Contains("valori ripetuti", await r.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.BadRequest,
            (await c.PostAsync($"/api/admin/oggetti/{tipo}/campi", Campo("flag", "Booleano", unico: true))).StatusCode);
    }
}
