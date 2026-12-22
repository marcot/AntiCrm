using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Web;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Infrastructure;
using Serilog;

namespace AntiCrm.Api.Tests;

public partial class LogSistemaTests(TestApp app) : ApiTest(app)
{
    [Fact]
    public async Task SoloAdmin_PuoLeggereERicercareILog()
    {
        var marker = $"errore-{Guid.NewGuid():N}";
        App.WithDb(db =>
        {
            db.LogSistema.AddRange(
                new LogSistema { Data = DateTime.UtcNow.AddMinutes(-2), Livello = "Errore", Evento = "prova.z", Categoria = "Test", Messaggio = marker },
                new LogSistema { Data = DateTime.UtcNow.AddMinutes(-1), Livello = "Informazione", Evento = "prova.a", Categoria = "Test", Messaggio = "altro" });
            return db.SaveChanges();
        });

        var admin = await App.ClientAsync();
        var risultato = await admin.GetJsonAsync($"/api/admin/log-sistema?q={marker}&ordine=evento&desc=false");
        Assert.Equal(1, risultato.GetProperty("totale").GetInt32());
        Assert.Equal(marker, risultato.GetProperty("righe")[0].GetProperty("messaggio").GetString());

        var anon = await App.ClientAsync(email: null);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync("/api/admin/log-sistema")).StatusCode);
    }

    [Fact]
    public async Task LoginRiuscitoEFallito_RegistranoIpEProvenienza()
    {
        var anon = await App.ClientAsync(email: null);
        anon.Http.DefaultRequestHeaders.Add("X-Forwarded-For", "203.0.113.42, 10.0.0.2");
        var fallito = await anon.PostAsync("/api/auth/login", new { email = TestApp.AdminEmail, password = "sbagliata", ricordami = false });
        Assert.Equal(HttpStatusCode.Unauthorized, fallito.StatusCode);

        var admin = await App.ClientAsync();
        var risultato = await admin.GetJsonAsync("/api/admin/log-sistema?q=auth.login.fallito");
        var riga = risultato.GetProperty("righe").EnumerateArray()
            .First(x => x.GetProperty("evento").GetString() == "auth.login.fallito");
        Assert.Equal("203.0.113.42", riga.GetProperty("indirizzoIp").GetString());
        Assert.Contains("forwarded=203.0.113.42", riga.GetProperty("provenienzaIp").GetString());
    }

    [Fact]
    public async Task CambioPassword_RegistraSempreEsitoEUtente()
    {
        var admin = await App.ClientAsync();
        var email = $"password-{Guid.NewGuid():N}@test.local";
        await admin.PostJsonAsync("/api/users", new { email, nome = "Cambio Password", ruolo = "User" });
        var (_, token) = EstraiLink(App.Mail.Sent.Last(m => m.To == email).Text);
        var anon = await App.ClientAsync(email: null);
        await ApiClient.Ok(await anon.PostAsync("/api/auth/reset-password", new { email, token, password = "password-iniziale-123" }));
        var utente = await App.ClientAsync(email, "password-iniziale-123");

        await ApiClient.Ok(await utente.PostAsync("/api/auth/change-password", new { attuale = "password-iniziale-123", nuova = "password-nuova-456" }));
        var fallito = await utente.PostAsync("/api/auth/change-password", new { attuale = "errata", nuova = "password-altra-789" });
        Assert.Equal(HttpStatusCode.BadRequest, fallito.StatusCode);

        var risultato = await admin.GetJsonAsync($"/api/admin/log-sistema?q={Uri.EscapeDataString(email)}&ordine=data&desc=false");
        var eventi = risultato.GetProperty("righe").EnumerateArray().Select(x => x.GetProperty("evento").GetString()).ToList();
        Assert.Contains("auth.password.cambio-riuscito", eventi);
        Assert.Contains("auth.password.cambio-fallito", eventi);
    }

    [Fact]
    public void ErroriDaSerilog_VengonoAccodatiAutomaticamente()
    {
        var marker = $"sink-{Guid.NewGuid():N}";
        var coda = new CodaLogSistema();
        using var logger = new LoggerConfiguration().WriteTo.Sink(new LogSistemaSink(coda)).CreateLogger();
        logger.Error("Errore automatico {Marker}", marker);

        Assert.True(coda.Lettore.TryRead(out var log));
        Assert.Equal("Errore", log.Livello);
        Assert.Contains(marker, log.Messaggio);
    }

    [Fact]
    public async Task IntervalloDataEOrdinamento_SonoApplicati()
    {
        var marker = Guid.NewGuid().ToString("N");
        var baseDate = DateTime.UtcNow.AddDays(-3);
        App.WithDb(db =>
        {
            db.LogSistema.AddRange(
                new LogSistema { Data = baseDate, Livello = "Errore", Evento = marker + ".vecchio", Categoria = "Test", Messaggio = marker },
                new LogSistema { Data = baseDate.AddDays(1), Livello = "Errore", Evento = marker + ".centrale", Categoria = "Test", Messaggio = marker },
                new LogSistema { Data = baseDate.AddDays(2), Livello = "Errore", Evento = marker + ".recente", Categoria = "Test", Messaggio = marker });
            return db.SaveChanges();
        });
        var admin = await App.ClientAsync();
        var da = Uri.EscapeDataString(new DateTimeOffset(baseDate.AddHours(12), TimeSpan.Zero).ToString("O"));
        var a = Uri.EscapeDataString(new DateTimeOffset(baseDate.AddDays(2).AddHours(-12), TimeSpan.Zero).ToString("O"));
        var risultato = await admin.GetJsonAsync($"/api/admin/log-sistema?q={marker}&da={da}&a={a}&ordine=data&desc=false");
        Assert.Equal(1, risultato.GetProperty("totale").GetInt32());
        Assert.EndsWith(".centrale", risultato.GetProperty("righe")[0].GetProperty("evento").GetString());
    }

    private static (string Email, string Token) EstraiLink(string text)
    {
        var url = LinkRegex().Match(text).Value;
        var q = HttpUtility.ParseQueryString(new Uri(url).Query);
        return (q["email"]!, q["token"]!);
    }

    [GeneratedRegex(@"http://test\.local/app/reset-password\S+")] private static partial Regex LinkRegex();
}
