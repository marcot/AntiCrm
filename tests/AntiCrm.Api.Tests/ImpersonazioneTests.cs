using System.Net;
using System.Security.Claims;
using System.Text.Json;
using AntiCrm.Api.Auth;
using Microsoft.AspNetCore.Identity;
using System.Text.RegularExpressions;
using System.Web;

namespace AntiCrm.Api.Tests;

public partial class ImpersonazioneTests(TestApp app) : ApiTest(app)
{
    [Fact]
    public async Task Admin_VedeLeAzioniConIPermessiDelTarget_EPuoTornareAdAdmin()
    {
        var admin = await App.ClientAsync();
        var (utente, emailUtente) = await CreaUtenteAsync(admin, "User");
        var idUtente = await IdUtenteAsync(admin, emailUtente);

        await ApiClient.Ok(await admin.PostAsync($"/api/auth/impersona/{idUtente}", new { }));
        await admin.CsrfAsync(); // il token antiforgery è legato all'identità: dopo il cambio va rinfrescato

        var durante = await admin.GetJsonAsync("/api/auth/me");
        Assert.Equal(emailUtente, durante.GetProperty("email").GetString());
        Assert.False(durante.GetProperty("isAdmin").GetBoolean());
        Assert.Equal(TestApp.AdminEmail, durante.GetProperty("impersonazione").GetProperty("utenteOriginale").GetProperty("email").GetString());

        await ApiClient.Ok(await admin.PostAsync("/api/auth/impersona/termina", new { }));
        await admin.CsrfAsync();

        var dopo = await admin.GetJsonAsync("/api/auth/me");
        Assert.Equal(TestApp.AdminEmail, dopo.GetProperty("email").GetString());
        Assert.True(dopo.GetProperty("isAdmin").GetBoolean());
        Assert.Equal(JsonValueKind.Null, dopo.GetProperty("impersonazione").ValueKind);
    }

    [Fact]
    public async Task UtenteNormale_NonPuoAvviareUnaImpersonazione()
    {
        var admin = await App.ClientAsync();
        var (utente, _) = await CreaUtenteAsync(admin, "User");
        var idAdmin = (await admin.GetJsonAsync("/api/auth/me")).GetProperty("id").GetString();

        Assert.Equal(HttpStatusCode.Forbidden, (await utente.PostAsync($"/api/auth/impersona/{idAdmin}", new { })).StatusCode);
    }

    [Fact]
    public async Task NonSiImpersonaSeStessiNeUnAltroAdmin()
    {
        var admin = await App.ClientAsync();
        var idAdmin = (await admin.GetJsonAsync("/api/auth/me")).GetProperty("id").GetString();
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync($"/api/auth/impersona/{idAdmin}", new { })).StatusCode);

        var (_, emailAltroAdmin) = await CreaUtenteAsync(admin, "Admin");
        var idAltroAdmin = await IdUtenteAsync(admin, emailAltroAdmin);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsync($"/api/auth/impersona/{idAltroAdmin}", new { })).StatusCode);
    }

    [Fact]
    public async Task InImpersonazione_LeScrittureSonoRifiutate_MaIlRitornoFunziona()
    {
        var admin = await App.ClientAsync();
        var (_, emailUtente) = await CreaUtenteAsync(admin, "User");
        var idUtente = await IdUtenteAsync(admin, emailUtente);
        await ApiClient.Ok(await admin.PostAsync($"/api/auth/impersona/{idUtente}", new { }));
        await admin.CsrfAsync(); // il token antiforgery è legato all'identità: dopo il cambio va rinfrescato

        var scrittura = await admin.PutAsync("/api/auth/linkedin", new { cookieLinkedIn = "valore", cancellaCookie = false });
        Assert.Equal(HttpStatusCode.Forbidden, scrittura.StatusCode);
        var creazione = await admin.PostAsync("/api/aziende", new { campi = new { ragioneSociale = "Vietata" } });
        Assert.Equal(HttpStatusCode.Forbidden, creazione.StatusCode);

        await ApiClient.Ok(await admin.PostAsync("/api/auth/impersona/termina", new { }));
        await admin.CsrfAsync();
    }

    [Fact]
    public async Task InImpersonazione_LeLettureConIntegrazioniEsterneSonoChiuse_MaIlWorkspaceSi()
    {
        var admin = await App.ClientAsync();
        var (_, emailUtente) = await CreaUtenteAsync(admin, "User");
        var idUtente = await IdUtenteAsync(admin, emailUtente);
        await ApiClient.Ok(await admin.PostAsync($"/api/auth/impersona/{idUtente}", new { }));
        await admin.CsrfAsync();

        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/dashboard/home")).StatusCode);
        // Odoo, diagnostica e le altre integrazioni usano credenziali personali: chiuse anche in lettura.
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync("/api/aziende/1/odoo")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync("/api/diagnostica/email")).StatusCode);

        await ApiClient.Ok(await admin.PostAsync("/api/auth/impersona/termina", new { }));
        await admin.CsrfAsync();
    }

    [Fact]
    public async Task CambioPasswordDellAdmin_RevocaLImpersonazioneInCorso()
    {
        var master = await App.ClientAsync();
        var (adminB, emailB) = await CreaUtenteAsync(master, "Admin");
        var (_, emailUtente) = await CreaUtenteAsync(master, "User");
        var idUtente = await IdUtenteAsync(master, emailUtente);
        await ApiClient.Ok(await adminB.PostAsync($"/api/auth/impersona/{idUtente}", new { }));
        await adminB.CsrfAsync();

        // Lo stesso Admin cambia password da un'altra sessione: la sessione impersonata non deve poter tornare Admin.
        var altra = await App.ClientAsync(emailB, "password-impers-123");
        await altra.CsrfAsync();
        await ApiClient.Ok(await altra.PostAsync("/api/auth/change-password", new { attuale = "password-impers-123", nuova = "nuova-password-impers-456" }));

        Assert.Equal(HttpStatusCode.Unauthorized, (await adminB.PostAsync("/api/auth/impersona/termina", new { })).StatusCode);
    }

    [Fact]
    public async Task RefreshDelloStamp_ConservaLImpersonazione()
    {
        // Il validatore dello stamp ricostruisce il principal: i claim di impersonazione devono sopravvivere.
        var corrente = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ImpersonazioneEndpoints.ClaimAdmin, "admin-id"), new Claim(ImpersonazioneEndpoints.ClaimScadenza, "2030-01-01T00:00:00.0000000Z")],
            "test"));
        var ricostruito = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "target-id")], "test"));
        var contesto = new SecurityStampRefreshingPrincipalContext { CurrentPrincipal = corrente, NewPrincipal = ricostruito };

        await ImpersonazioneEndpoints.PreservaSuRefresh(contesto);

        Assert.Equal("admin-id", ricostruito.FindFirst(ImpersonazioneEndpoints.ClaimAdmin)?.Value);
        Assert.NotNull(ricostruito.FindFirst(ImpersonazioneEndpoints.ClaimScadenza));
    }

    [Fact]
    public async Task TerminaSenzaImpersonazione_400()
    {
        var admin = await App.ClientAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync("/api/auth/impersona/termina", new { })).StatusCode);
    }

    private async Task<(ApiClient Client, string Email)> CreaUtenteAsync(ApiClient admin, string ruolo)
    {
        var email = $"imp-{Guid.NewGuid():N}@test.local";
        await ApiClient.Ok(await admin.PostAsync("/api/users", new { email, nome = "Utente di prova", ruolo }));
        var (_, token) = EstraiLink(App.Mail.Sent.Last(m => m.To == email).Text);
        var anon = await App.ClientAsync(email: null);
        await ApiClient.Ok(await anon.PostAsync("/api/auth/reset-password", new { email, token, password = "password-impers-123" }));
        return (await App.ClientAsync(email, "password-impers-123"), email);
    }

    private static async Task<string> IdUtenteAsync(ApiClient admin, string email)
    {
        var elenco = await admin.GetJsonAsync("/api/users");
        return elenco.EnumerateArray().First(u => u.GetProperty("email").GetString() == email).GetProperty("id").GetString()!;
    }

    private static (string Email, string Token) EstraiLink(string text)
    {
        var url = LinkRegex().Match(text).Value;
        var q = HttpUtility.ParseQueryString(new Uri(url).Query);
        return (q["email"]!, q["token"]!);
    }

    [GeneratedRegex(@"http://test\.local/app/reset-password\S+")] private static partial Regex LinkRegex();
}
