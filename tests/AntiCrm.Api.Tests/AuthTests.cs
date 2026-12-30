using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Web;

namespace AntiCrm.Api.Tests;

public partial class AuthTests(TestApp app) : ApiTest(app)
{
    [Fact]
    public async Task LoginCorretto_RestituisceUtente()
    {
        var c = await App.ClientAsync();
        var me = await c.GetJsonAsync("/api/auth/me");
        Assert.Equal(TestApp.AdminEmail, me.GetProperty("email").GetString());
        Assert.True(me.GetProperty("isAdmin").GetBoolean());
    }

    [Fact]
    public async Task SenzaLogin_401()
    {
        var c = await App.ClientAsync(email: null);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.PostAsync("/api/aziende/query", new { })).StatusCode);
    }

    [Fact]
    public async Task PasswordErrata_401()
    {
        var c = await App.ClientAsync(email: null);
        var r = await c.PostAsync("/api/auth/login", new { email = TestApp.AdminEmail, password = "sbagliata", ricordami = false });
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }

    [Fact]
    public async Task SenzaTokenAntiforgery_400()
    {
        var c = await App.ClientAsync();
        c.Http.DefaultRequestHeaders.Remove("X-XSRF-TOKEN");
        var r = await c.PostAsync("/api/aziende", new { campi = new { ragioneSociale = "X" } });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task InvitoUtente_ImpostaPassword_Login_E_RuoloUser()
    {
        var admin = await App.ClientAsync();
        var email = $"user{Guid.NewGuid():N}@test.local";
        await admin.PostJsonAsync("/api/users", new { email, nome = "Mario Rossi", ruolo = "User" });

        var msg = App.Mail.Sent.Last(m => m.To == email);
        Assert.Contains("Benvenuto", msg.Subject);
        var (mailParam, token) = EstraiLink(msg.Text);
        Assert.Equal(email, mailParam);

        var anon = await App.ClientAsync(email: null);
        var reset = await anon.PostAsync("/api/auth/reset-password", new { email, token, password = "nuova-password-sicura" });
        await ApiClient.Ok(reset);
        // Il link vale una sola volta
        var again = await anon.PostAsync("/api/auth/reset-password", new { email, token, password = "altra-password-sicura" });
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);

        var user = await App.ClientAsync(email, "nuova-password-sicura");
        var me = await user.GetJsonAsync("/api/auth/me");
        Assert.False(me.GetProperty("isAdmin").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync("/api/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.PostAsync("/api/admin/qualifiche", new { nome = "X", colore = "red", ordine = 1, attiva = true })).StatusCode);
    }

    [Fact]
    public async Task ForgotPassword_RispostaIdentica_PerEmailInesistente()
    {
        var c = await App.ClientAsync(email: null);
        var n = App.Mail.Sent.Count;
        var r1 = await c.PostAsync("/api/auth/forgot-password", new { email = "nessuno@test.local" });
        var r2 = await c.PostAsync("/api/auth/forgot-password", new { email = TestApp.AdminEmail });
        Assert.Equal(await r1.Content.ReadAsStringAsync(), await r2.Content.ReadAsStringAsync());
        Assert.Equal(n + 1, App.Mail.Sent.Count);
    }

    [Fact]
    public async Task UtenteDisattivato_NonAccede()
    {
        var admin = await App.ClientAsync();
        var email = $"off{Guid.NewGuid():N}@test.local";
        var u = await admin.PostJsonAsync("/api/users", new { email, nome = "Off", ruolo = "User" });
        var (_, token) = EstraiLink(App.Mail.Sent.Last(m => m.To == email).Text);
        var anon = await App.ClientAsync(email: null);
        await ApiClient.Ok(await anon.PostAsync("/api/auth/reset-password", new { email, token, password = "password-utente-off" }));
        await admin.PutJsonAsync($"/api/users/{u.GetProperty("id").GetString()}", new { nome = "Off", ruolo = "User", attivo = false });
        var r = await anon.PostAsync("/api/auth/login", new { email, password = "password-utente-off", ricordami = false });
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }

    [Fact]
    public async Task UltimoAdmin_NonSiDeclassa()
    {
        var admin = await App.ClientAsync();
        var me = await admin.GetJsonAsync("/api/auth/me");
        var r = await admin.PutAsync($"/api/users/{me.GetProperty("id").GetString()}", new { nome = "Admin", ruolo = "User", attivo = true });
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }

    [Fact]
    public async Task Lockout_DopoCinqueTentativi()
    {
        var admin = await App.ClientAsync();
        var email = $"lock{Guid.NewGuid():N}@test.local";
        await admin.PostJsonAsync("/api/users", new { email, nome = "Lock", ruolo = "User" });
        var (_, token) = EstraiLink(App.Mail.Sent.Last(m => m.To == email).Text);
        var anon = await App.ClientAsync(email: null);
        await ApiClient.Ok(await anon.PostAsync("/api/auth/reset-password", new { email, token, password = "password-giusta-1" }));
        for (var i = 0; i < 5; i++)
            await anon.PostAsync("/api/auth/login", new { email, password = "sbagliata", ricordami = false });
        var r = await anon.PostAsync("/api/auth/login", new { email, password = "password-giusta-1", ricordami = false });
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
        Assert.Contains("bloccato", await r.Content.ReadAsStringAsync());
    }

    private static (string Email, string Token) EstraiLink(string text)
    {
        var url = LinkRegex().Match(text).Value;
        var q = HttpUtility.ParseQueryString(new Uri(url).Query);
        return (q["email"]!, q["token"]!);
    }

    [Fact]
    public async Task UtenteNormale_NonAccedeAlleAreeDellAmministrazione()
    {
        var admin = await App.ClientAsync();
        var email = $"utente-{Guid.NewGuid():N}@test.local";
        await ApiClient.Ok(await admin.PostAsync("/api/users", new { email, nome = "Utente di prova", ruolo = "User" }));
        var (_, token) = EstraiLink(App.Mail.Sent.Last(m => m.To == email).Text);
        var anon = await App.ClientAsync(email: null);
        await ApiClient.Ok(await anon.PostAsync("/api/auth/reset-password", new { email, token, password = "password-utente-123" }));
        var utente = await App.ClientAsync(email, "password-utente-123");

        // diagnostica temporanea
        // Aree dell'Amministrazione: chiuse anche lato API, non solo nel menu.
        Assert.Equal(HttpStatusCode.Forbidden, (await utente.GetAsync("/api/import/lotti")).StatusCode);
        // L'upload si prova come lo fa la UI: un file vero in multipart/form-data.
        static MultipartFormDataContent FileCsv()
        {
            var form = new MultipartFormDataContent();
            form.Add(new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes("Ragione sociale;Partita IVA\nProva E2E;12345678903\n")), "file", "prova.csv");
            return form;
        }
        using (var form = FileCsv())
            Assert.Equal(HttpStatusCode.Forbidden, (await utente.Http.PostAsync("/api/import/upload", form)).StatusCode);
        using (var form = FileCsv())
            await ApiClient.Ok(await admin.Http.PostAsync("/api/import/upload", form));
        Assert.Equal(HttpStatusCode.Forbidden, (await utente.GetAsync("/api/arricchimenti/ruoli")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await utente.PutAsync("/api/admin/ruoli", new { ordine = Array.Empty<string>() })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await utente.GetAsync("/api/admin/impostazioni")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await utente.GetAsync("/api/admin/log-sistema")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await utente.GetAsync("/api/users")).StatusCode);

        // Il resto resta accessibile all'utente normale.
        await ApiClient.Ok(await utente.PostAsync("/api/aziende/query", new { }));
        var tipi = await utente.GetJsonAsync("/api/arricchimenti/tipi");
        Assert.True(tipi.GetArrayLength() > 0);
    }

    [GeneratedRegex(@"http://test\.local/app/reset-password\S+")] private static partial Regex LinkRegex();

    [Fact]
    public async Task CookieLinkedIn_Individuale()
    {
        var c = await App.ClientAsync();
        // Nessun cookie personale.
        var vuoto = await c.GetJsonAsync("/api/auth/linkedin");
        Assert.True(vuoto.GetProperty("cookie").ValueKind is JsonValueKind.Null or JsonValueKind.Undefined);

        // Impostando il proprio, gli arricchimenti LinkedIn diventano disponibili per l'utente.
        await ApiClient.Ok(await c.PutAsync("/api/auth/linkedin", new { cookieLinkedIn = "li_at-di-prova-abc123", cancellaCookie = false }));
        var con = await c.GetJsonAsync("/api/auth/linkedin");
        Assert.Equal("…abc123", con.GetProperty("cookie").GetString());
        Assert.Equal("proprio", con.GetProperty("origine").GetString());
        var tipi = await c.GetJsonAsync("/api/arricchimenti/tipi");
        Assert.Equal(JsonValueKind.Null,
            tipi.EnumerateArray().Single(t => t.GetProperty("tipo").GetString() == "linkedin.cerca-contatto").GetProperty("nonDisponibile").ValueKind);

        // Rimuovendolo si torna senza cookie.
        await ApiClient.Ok(await c.PutAsync("/api/auth/linkedin", new { cancellaCookie = true }));
        var dopo = await c.GetJsonAsync("/api/auth/linkedin");
        Assert.True(dopo.GetProperty("cookie").ValueKind is JsonValueKind.Null or JsonValueKind.Undefined);
    }

    [Fact]
    public async Task CookieLinkedIn_PersonaleNonVieneEreditatoDaUnAltroUtente()
    {
        var admin = await App.ClientAsync();
        const string cookieAdmin = "li_at-solo-admin-abc123";
        await ApiClient.Ok(await admin.PutAsync("/api/auth/linkedin", new { cookieLinkedIn = cookieAdmin, cancellaCookie = false }));

        var email = $"utente-cookie-{Guid.NewGuid():N}@test.local";
        const string password = "password-utente-cookie-123";
        await ApiClient.Ok(await admin.PostAsync("/api/users", new { email, nome = "Utente cookie", ruolo = "User" }));
        var (_, token) = EstraiLink(App.Mail.Sent.Last(m => m.To == email).Text);
        var anonimo = await App.ClientAsync(email: null);
        await ApiClient.Ok(await anonimo.PostAsync("/api/auth/reset-password", new { email, token, password }));
        var utente = await App.ClientAsync(email, password);

        var sessione = await utente.GetJsonAsync("/api/auth/linkedin");
        Assert.Equal(JsonValueKind.Null, sessione.GetProperty("cookie").ValueKind);
        Assert.Equal(JsonValueKind.Null, sessione.GetProperty("origine").ValueKind);
        Assert.Contains("Manca il tuo cookie LinkedIn", sessione.GetProperty("motivo").GetString());
        var tipi = await utente.GetJsonAsync("/api/arricchimenti/tipi");
        Assert.NotEqual(JsonValueKind.Null,
            tipi.EnumerateArray().Single(t => t.GetProperty("tipo").GetString() == "linkedin.cerca-contatto").GetProperty("nonDisponibile").ValueKind);

        // L'Admin continua a vedere solo il proprio cookie, mai quello di un altro utente.
        var sessioneAdmin = await admin.GetJsonAsync("/api/auth/linkedin");
        Assert.Equal("…abc123", sessioneAdmin.GetProperty("cookie").GetString());
        Assert.Equal("proprio", sessioneAdmin.GetProperty("origine").GetString());
        await ApiClient.Ok(await admin.PutAsync("/api/auth/linkedin", new { cancellaCookie = true }));
    }
}
