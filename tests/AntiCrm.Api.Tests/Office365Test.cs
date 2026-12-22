using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AntiCrm.Api.Features.SharePoint;
using AntiCrm.Api.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace AntiCrm.Api.Tests;

/// <summary>Applicazione di prova con Microsoft simulato per l'email.</summary>
public sealed class EmailApp : TestApp
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(s =>
        {
            s.AddSingleton<MicrosoftFinto>();
            s.AddHttpClient("graph").ConfigurePrimaryHttpMessageHandler(sp => sp.GetRequiredService<MicrosoftFinto>());
            s.AddHttpClient("entra").ConfigurePrimaryHttpMessageHandler(sp => sp.GetRequiredService<MicrosoftFinto>());
        });
    }
}

public sealed class Office365Test(EmailApp app) : IClassFixture<EmailApp>
{
    private readonly EmailApp _app = app;

    // ---- Admin configurazione

    [Fact] public async Task admin_salva_config_disattivata()
    {
        var c = await _app.ClientAsync();
        var r = await c.PutAsync("/api/admin/email", new { attiva = false, tenantId = "T-1", clientId = "11111111-2222-3333-4444-555555555555" });
        Assert.Equal(HttpStatusCode.NoContent, r.StatusCode);
    }

    [Fact] public async Task admin_legge_redirect_email_diverso_da_sharepoint()
    {
        var c = await _app.ClientAsync();
        var r = await c.GetJsonAsync("/api/admin/email");
        var uri = r.GetProperty("redirectUri").GetString()!;
        Assert.EndsWith("/api/integrazioni/email/callback", uri);
        Assert.DoesNotContain("/microsoft/callback", uri);
    }

    [Theory]
    [InlineData("", "11111111-2222-3333-4444-555555555555")]
    [InlineData("T-1", "")]
    [InlineData("T-1", "non-guid")]
    public async Task admin_valida_config(string tenant, string clientId)
    {
        var c = await _app.ClientAsync();
        var r = await c.PutAsync("/api/admin/email", new { attiva = true, tenantId = tenant, clientId });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task admin_config_attiva_richiede_segreto_proprio()
    {
        var c = await _app.ClientAsync();
        var r = await c.PutAsync("/api/admin/email", new
        {
            attiva = true,
            tenantId = "T-1",
            clientId = "11111111-2222-3333-4444-555555555555",
        });

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task admin_salva_segreto_outlook_separato_e_cifrato()
    {
        var c = await _app.ClientAsync();
        var r = await c.PutAsync("/api/admin/email", new
        {
            attiva = true,
            tenantId = "T-1",
            clientId = "11111111-2222-3333-4444-555555555555",
            segreto = "outlook-secret",
        });

        Assert.Equal(HttpStatusCode.NoContent, r.StatusCode);
        var stato = await c.GetJsonAsync("/api/admin/email");
        Assert.True(stato.GetProperty("segretoImpostato").GetBoolean());
        var salvato = _app.WithDb(db => db.Impostazioni.Single(x => x.Chiave == Office365Store.KeySecret).Valore);
        Assert.NotEqual("outlook-secret", salvato);
    }

    [Fact]
    public async Task utente_legge_stato_email_separato_da_sharepoint()
    {
        var c = await _app.ClientAsync();
        var r = await c.GetJsonAsync("/api/email");

        Assert.False(r.GetProperty("collegato").GetBoolean());
        Assert.NotEqual(JsonValueKind.Undefined, r.GetProperty("emailConfigurata").ValueKind);
    }

    // ---- Utente: bozza

    [Fact] public async Task utente_bozza_config_disattivata_rifiuta()
    {
        var c = await _app.ClientAsync();
        var r = await c.PostAsync("/api/email/bozza", new { a = "a@b.it", oggetto = "Ciao", body = "Corpo" });
        Assert.Equal(HttpStatusCode.NotImplemented, r.StatusCode);
    }

    // ---- Utente: firma

    [Fact] public async Task utente_legge_firma_vuota()
    {
        var c = await _app.ClientAsync();
        var r = await c.GetJsonAsync("/api/email/firma");
        Assert.Null(r.GetProperty("firma").GetString());
    }

    [Fact] public async Task utente_salva_firma()
    {
        var c = await _app.ClientAsync();
        var firma = "<div>Ciao — Marco</div>";
        var r = await c.PutAsync("/api/email/firma", new { firma });
        Assert.Equal(HttpStatusCode.NoContent, r.StatusCode);
        var leggi = await c.GetJsonAsync("/api/email/firma");
        Assert.Equal(firma, leggi.GetProperty("firma").GetString());
    }

    [Fact] public async Task utente_salva_firma_fino_a_10000_caratteri()
    {
        var c = await _app.ClientAsync();
        var r = await c.PutAsync("/api/email/firma", new { firma = new string('x', 10_000) });
        Assert.Equal(HttpStatusCode.NoContent, r.StatusCode);
        // La fixture è condivisa: si lascia la firma vuota come prima.
        await c.PutAsync("/api/email/firma", new { firma = "" });
    }

    [Fact] public async Task utente_firma_troppa_lunga_rifiuta()
    {
        var c = await _app.ClientAsync();
        var troppa = new string('x', 10_001);
        var r = await c.PutAsync("/api/email/firma", new { firma = troppa });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact] public async Task stato_utente_spiega_i_motivi_e_li_scrive_nei_log_di_sistema()
    {
        var c = await _app.ClientAsync();
        await c.PutAsync("/api/admin/email", new { attiva = false, tenantId = "T-1", clientId = "11111111-2222-3333-4444-555555555555" });
        var r = await c.GetJsonAsync("/api/email");
        Assert.False(r.GetProperty("abilitata").GetBoolean());
        var codici = r.GetProperty("motivi").EnumerateArray().Select(m => m.GetProperty("codice").GetString()).ToList();
        Assert.Contains("config.non-attiva", codici);
        Assert.Contains("utente.non-collegato", codici);
        foreach (var m in r.GetProperty("motivi").EnumerateArray())
            Assert.False(string.IsNullOrWhiteSpace(m.GetProperty("dettagli").GetString()));

        var log = await c.GetJsonAsync("/api/admin/log-sistema?q=office365.non-abilitata");
        Assert.True(log.GetProperty("totale").GetInt32() >= 1);
    }

    [Fact] public async Task configurazione_rifiutata_viene_registrata_nei_log_di_sistema()
    {
        var c = await _app.ClientAsync();
        var r = await c.PutAsync("/api/admin/email", new { attiva = true, tenantId = "", clientId = "" });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        var log = await c.GetJsonAsync("/api/admin/log-sistema?q=office365.config.rifiutata");
        Assert.True(log.GetProperty("totale").GetInt32() >= 1);
    }
}
