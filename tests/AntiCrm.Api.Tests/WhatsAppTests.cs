using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

public sealed class WhatsAppApp : TestApp
{
    public const string Segreto = "segreto-di-prova-whatsapp-0123456789abcdef";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("WHATSAPP_BRIDGE_SECRET", Segreto);
    }
}

/// <summary>Associazione mittente→utente, codici monouso, PIN e deduplicazione dei messaggi del bridge WhatsApp.</summary>
public class WhatsAppTests(WhatsAppApp app) : IClassFixture<WhatsAppApp>
{
    private const string Password = "password-utente-123";
    private readonly WhatsAppApp _app = app;

    private async Task<(string Id, string Email)> CreaUtenteAsync()
    {
        var email = $"wa{Guid.NewGuid():N}@test.local";
        using var scope = _app.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var u = new AppUser { UserName = email, Email = email, EmailConfirmed = true, NomeVisualizzato = "Prova WhatsApp" };
        Assert.True((await users.CreateAsync(u, Password)).Succeeded);
        Assert.True((await users.AddToRoleAsync(u, Ruoli.User)).Succeeded);
        return (u.Id, email);
    }

    private static string Mittente() => $"39333{Random.Shared.Next(1000000, 9999999)}@s.whatsapp.net";

    private async Task<string> InviaAsync(string from, string text, string? messageId = null, string? token = WhatsAppApp.Segreto)
    {
        using var http = _app.CreateClient();
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/internal/whatsapp/messages")
        {
            Content = JsonContent.Create(new { messageId = messageId ?? Guid.NewGuid().ToString("N"), from, text }),
        };
        if (token is not null) req.Headers.Add("X-Bridge-Token", token);
        using var res = await http.SendAsync(req);
        if (res.StatusCode != HttpStatusCode.OK) return $"HTTP {(int)res.StatusCode}";
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("reply").GetString() ?? "";
    }

    private static async Task<string> GeneraCodiceAsync(ApiClient c) =>
        (await c.PostJsonAsync("/api/whatsapp/link", new { })).GetProperty("code").GetString()!;

    [Theory]
    [InlineData(null)]
    [InlineData("sbagliato")]
    public async Task Bridge_SenzaSegretoValido_ERifiutato(string? token)
    {
        Assert.Equal("HTTP 401", await InviaAsync(Mittente(), "ciao", token: token));
    }

    [Fact]
    public async Task MittenteNonCollegato_NonAccedeAlCrm()
    {
        // Nessuna risposta: né dati né istruzioni a chi non è collegato.
        Assert.Equal("", await InviaAsync(Mittente(), "elenca le aziende"));
        Assert.Equal("", await InviaAsync(Mittente(), "CONFERMA 1 123456"));
    }

    [Fact]
    public async Task Codice_CollegaIlMittenteUnaSolaVolta()
    {
        var (_, email) = await CreaUtenteAsync();
        var client = await _app.ClientAsync(email, Password);
        var code = await GeneraCodiceAsync(client);
        var mittente = Mittente();

        Assert.Equal("WhatsApp collegato ad AntiCrm.", await InviaAsync(mittente, $"COLLEGA {code}"));
        Assert.Equal("Codice non valido o scaduto.", await InviaAsync(Mittente(), $"COLLEGA {code}"));

        var stato = await client.GetJsonAsync("/api/whatsapp/status");
        Assert.True(stato.GetProperty("connected").GetBoolean());
        Assert.Equal(mittente, stato.GetProperty("sender").GetString());
    }

    [Fact]
    public async Task Codice_ScadutoNonCollega()
    {
        var (id, email) = await CreaUtenteAsync();
        var client = await _app.ClientAsync(email, Password);
        var code = await GeneraCodiceAsync(client);
        _app.WithDb(db => db.WhatsAppLinks.Where(x => x.UserId == id)
            .ExecuteUpdate(s => s.SetProperty(x => x.CodeExpiresAt, DateTime.UtcNow.AddMinutes(-1))));

        Assert.Equal("Codice non valido o scaduto.", await InviaAsync(Mittente(), $"COLLEGA {code}"));
    }

    [Fact]
    public async Task Revoca_TogliePiuAccessoAlMittente()
    {
        var (_, email) = await CreaUtenteAsync();
        var client = await _app.ClientAsync(email, Password);
        var mittente = Mittente();
        await InviaAsync(mittente, $"COLLEGA {await GeneraCodiceAsync(client)}");

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync("/api/whatsapp/link")).StatusCode);

        Assert.Equal("", await InviaAsync(mittente, "elenca le aziende"));
    }

    [Fact]
    public async Task MessaggioDuplicato_RestituisceLaStessaRispostaSenzaRielaborare()
    {
        var mittente = Mittente();
        var id = Guid.NewGuid().ToString("N");
        var prima = await InviaAsync(mittente, "ciao", id);
        var seconda = await InviaAsync(mittente, "ciao", id);

        Assert.Equal(prima, seconda);
        Assert.Equal(1, _app.WithDb(db => db.WhatsAppProcessedMessages.Count(x => x.MessageId == id)));
    }

    [Fact]
    public async Task Pin_ErratoPerCinqueVolteBloccaLaConferma()
    {
        var (_, email) = await CreaUtenteAsync();
        var client = await _app.ClientAsync(email, Password);
        var mittente = Mittente();
        await InviaAsync(mittente, $"COLLEGA {await GeneraCodiceAsync(client)}");
        Assert.Equal(HttpStatusCode.NoContent, (await client.PutAsync("/api/whatsapp/pin", new { pin = "123456" })).StatusCode);

        for (var i = 0; i < 5; i++)
            Assert.Equal("PIN non valido.", await InviaAsync(mittente, "CONFERMA 1 000000"));

        // Dopo il blocco anche il PIN giusto viene rifiutato.
        Assert.Equal("PIN bloccato temporaneamente.", await InviaAsync(mittente, "CONFERMA 1 123456"));
    }

    [Theory]
    [InlineData("12345")]
    [InlineData("12345a")]
    [InlineData("1234567")]
    public async Task Pin_DeveAvereSeiCifre(string pin)
    {
        var (_, email) = await CreaUtenteAsync();
        var client = await _app.ClientAsync(email, Password);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsync("/api/whatsapp/pin", new { pin })).StatusCode);
    }

    [Fact]
    public async Task StatoAdmin_ERiservatoAgliAmministratori()
    {
        var (_, email) = await CreaUtenteAsync();
        var client = await _app.ClientAsync(email, Password);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/admin/whatsapp/status")).StatusCode);
    }
    [Fact]
    public async Task Admin_VedeICollegamentiERevocaIlSingoloUtente()
    {
        var (id, email) = await CreaUtenteAsync();
        var utente = await _app.ClientAsync(email, Password);
        var mittente = Mittente();
        await InviaAsync(mittente, $"COLLEGA {await GeneraCodiceAsync(utente)}");
        var admin = await _app.ClientAsync();

        var elenco = await admin.GetJsonAsync("/api/admin/whatsapp/links");
        var riga = elenco.EnumerateArray().Single(x => x.GetProperty("userId").GetString() == id);
        Assert.Equal(mittente, riga.GetProperty("sender").GetString());
        Assert.False(riga.GetProperty("pinImpostato").GetBoolean());

        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/admin/whatsapp/links/{id}")).StatusCode);

        Assert.DoesNotContain(
            (await admin.GetJsonAsync("/api/admin/whatsapp/links")).EnumerateArray(),
            x => x.GetProperty("userId").GetString() == id);
        Assert.Equal("", await InviaAsync(mittente, "elenca le aziende"));
        Assert.False((await utente.GetJsonAsync("/api/whatsapp/status")).GetProperty("connected").GetBoolean());
    }

    [Fact]
    public async Task Revoca_DiUnUtenteSenzaCollegamento_Da404()
    {
        var (id, _) = await CreaUtenteAsync();
        var admin = await _app.ClientAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await admin.DeleteAsync($"/api/admin/whatsapp/links/{id}")).StatusCode);
    }

    [Fact]
    public async Task ElencoERevocaDeiCollegamenti_SonoRiservatiAgliAmministratori()
    {
        var (id, email) = await CreaUtenteAsync();
        var client = await _app.ClientAsync(email, Password);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/admin/whatsapp/links")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.DeleteAsync($"/api/admin/whatsapp/links/{id}")).StatusCode);
    }
}
