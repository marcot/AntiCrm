using System.Text.Json;
using AntiCrm.Api.Features.Arricchimento;
using AntiCrm.Enrichment.Http;
using AntiCrm.Enrichment.LinkedIn;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

/// <summary>
/// LinkedIn finto che, alla prima richiesta, ruota il li_at come farebbe un Set-Cookie. Il comportamento dipende dal cookie
/// con cui è aperta la sessione, così ogni test usa il suo.
/// </summary>
public sealed class LinkedInRuotante(string cookie) : ILinkedInHttp
{
    public const string Ok = "li-at-prova-ruota-ok";
    public const string Errore = "li-at-prova-ruota-errore";
    public const string Revocato = "li-at-prova-ruota-revocato";
    public const string Vuoto = "li-at-prova-ruota-vuoto";
    public const string Ruotato = "li-at-ruotato-NUOVO-123456";
    public static readonly DateTime Scadenza = new(2027, 11, 1, 8, 0, 0, DateTimeKind.Utc);

    public string? LiAtCorrente { get; private set; } = cookie;
    public DateTime? LiAtScadeIl { get; private set; }

    public Task<HttpRisposta> GetAsync(string url, string accept, CancellationToken ct)
    {
        switch (cookie)
        {
            case Ok or Errore:
                LiAtCorrente = Ruotato;
                LiAtScadeIl = Scadenza;
                break;
            case Revocato: LiAtCorrente = null; break;
            case Vuoto: LiAtCorrente = ""; break;
        }
        // Il job fallito: LinkedIn rifiuta la sessione dopo aver ruotato il cookie.
        if (cookie == Errore) throw new LinkedInAuthException("sessione rifiutata");
        return Task.FromResult(new HttpRisposta(200, url, "<html><body>nessun risultato</body></html>"));
    }
}

public sealed class CookieRuotatoApp : TestApp
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("ANTICRM_WORKER_ENABLED", "true");
        builder.ConfigureTestServices(s =>
        {
            s.AddSingleton<IWebFetcher, FetcherWebFinto>();
            s.AddSingleton(sp => new LinkedInServizio(c => new LinkedInRuotante(c), TimeSpan.Zero, TimeSpan.Zero));
        });
    }
}

/// <summary>Il li_at ruotato da LinkedIn si salva cifrato, così il cookie si rinnova con l'uso.</summary>
public class CookieLinkedInRuotatoTests(CookieRuotatoApp app) : IClassFixture<CookieRuotatoApp>
{
    private string UtenteAdmin => app.WithDb(db => db.Users.Single(u => u.Email == TestApp.AdminEmail).Id);

    private async Task<ApiClient> ConCookieAsync(string cookie)
    {
        var c = await app.ClientAsync();
        await ApiClient.Ok(await c.PutAsync("/api/auth/linkedin", new { cookieLinkedIn = cookie, cancellaCookie = false }));
        return c;
    }

    private async Task<string?> CookieSalvatoAsync()
    {
        using var scope = app.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ImpostazioniArricchimento>().CookieProprioAsync(UtenteAdmin, CancellationToken.None);
    }

    private static async Task AttendiJobAsync(ApiClient c, int jobId)
    {
        for (var i = 0; i < 600; i++)
        {
            var job = (await c.GetJsonAsync($"/api/jobs/{jobId}")).GetProperty("job");
            if (job.GetProperty("stato").GetString() is "Completato" or "Fallito" or "InPausa") return;
            await Task.Delay(100);
        }
        throw new TimeoutException($"Job {jobId} non concluso");
    }

    private async Task<int> LanciaAsync(ApiClient c)
    {
        var id = await c.CreaAziendaAsync($"Ruota {Guid.NewGuid():N}", new() { ["citta"] = "Roma" });
        var r = await c.PostJsonAsync("/api/jobs", new { tipo = "azienda.trova-linkedin", selezione = new { ids = new[] { id } } });
        var jobId = r.GetProperty("job").GetProperty("id").GetInt32();
        await AttendiJobAsync(c, jobId);
        return jobId;
    }

    [Fact]
    public async Task CookieRuotato_AFineJob_SiSalvaCifrato_ConScadenza()
    {
        var c = await ConCookieAsync(LinkedInRuotante.Ok);
        var prima = await c.GetJsonAsync("/api/auth/linkedin");
        Assert.Equal(JsonValueKind.String, prima.GetProperty("aggiornatoIl").ValueKind);
        Assert.Equal(JsonValueKind.Null, prima.GetProperty("scadeIl").ValueKind);

        await LanciaAsync(c);

        Assert.Equal(LinkedInRuotante.Ruotato, await CookieSalvatoAsync());
        // Cifrato a riposo: nel database non c'è il valore in chiaro.
        var protetto = app.WithDb(db => db.Users.Single(u => u.Email == TestApp.AdminEmail).LinkedinCookieProtetto);
        Assert.DoesNotContain(LinkedInRuotante.Ruotato, protetto);
        var dopo = await c.GetJsonAsync("/api/auth/linkedin");
        Assert.Equal(ImpostazioniArricchimento.Maschera(LinkedInRuotante.Ruotato), dopo.GetProperty("cookie").GetString());
        // Come le altre date dell'API: UTC, con o senza suffisso Z (il web le legge sempre come UTC).
        Assert.Equal(LinkedInRuotante.Scadenza, DateTime.SpecifyKind(dopo.GetProperty("scadeIl").GetDateTime(), DateTimeKind.Utc));
    }

    [Fact]
    public async Task CookieRuotato_SiSalvaAncheSeIlJobFallisce()
    {
        var c = await ConCookieAsync(LinkedInRuotante.Errore);

        await LanciaAsync(c);

        Assert.Equal(LinkedInRuotante.Ruotato, await CookieSalvatoAsync());
    }

    [Theory]
    [InlineData(LinkedInRuotante.Revocato)]
    [InlineData(LinkedInRuotante.Vuoto)]
    public async Task CookieRevocatoOVuoto_NonSovrascriveQuelloSalvato(string cookie)
    {
        var c = await ConCookieAsync(cookie);

        await LanciaAsync(c);

        Assert.Equal(cookie, await CookieSalvatoAsync());
    }

    [Fact]
    public async Task SalvaRuotato_NonSovrascriveUnCookieCambiatoNelFrattempo()
    {
        await ConCookieAsync("li-at-incollato-dopo");
        using var scope = app.Services.CreateScope();
        var imp = scope.ServiceProvider.GetRequiredService<ImpostazioniArricchimento>();

        Assert.False(await imp.SalvaCookieRuotatoAsync(UtenteAdmin, "li-at-vecchio-della-sessione", "li-at-nuovo-ruotato", null, CancellationToken.None));
        Assert.False(await imp.SalvaCookieRuotatoAsync(UtenteAdmin, "li-at-incollato-dopo", "delete me", null, CancellationToken.None));
        Assert.False(await imp.SalvaCookieRuotatoAsync(UtenteAdmin, "li-at-incollato-dopo", "  ", null, CancellationToken.None));
        Assert.Equal("li-at-incollato-dopo", await CookieSalvatoAsync());

        Assert.True(await imp.SalvaCookieRuotatoAsync(UtenteAdmin, "li-at-incollato-dopo", "li-at-nuovo-ruotato", null, CancellationToken.None));
        Assert.Equal("li-at-nuovo-ruotato", await CookieSalvatoAsync());
    }

    [Fact]
    public async Task ProssimoJob_UsaIlCookieRuotato_ESalvaSoloSeCambia()
    {
        var c = await ConCookieAsync(LinkedInRuotante.Ok);
        await LanciaAsync(c);
        var aggiornato = app.WithDb(db => db.Users.AsNoTracking().Single(u => u.Email == TestApp.AdminEmail).LiAtAggiornatoIl);

        // Un secondo job con la sessione già ruotata non riscrive nulla: il valore è lo stesso.
        await LanciaAsync(c);

        Assert.Equal(LinkedInRuotante.Ruotato, await CookieSalvatoAsync());
        Assert.Equal(aggiornato, app.WithDb(db => db.Users.AsNoTracking().Single(u => u.Email == TestApp.AdminEmail).LiAtAggiornatoIl));
    }

    [Fact]
    public async Task DueJobParalleli_DelloStessoUtente_SalvanoUnaVolta_ESiCondividonoLaSessioneRuotata()
    {
        var c = await ConCookieAsync(LinkedInRuotante.Ok);
        var ids = new List<int>();
        for (var i = 0; i < 2; i++)
        {
            var id = await c.CreaAziendaAsync($"Parallelo {Guid.NewGuid():N}", new() { ["citta"] = "Roma" });
            var r = await c.PostJsonAsync("/api/jobs", new { tipo = "azienda.trova-linkedin", selezione = new { ids = new[] { id } } });
            ids.Add(r.GetProperty("job").GetProperty("id").GetInt32());
        }
        foreach (var id in ids) await AttendiJobAsync(c, id);

        Assert.Equal(LinkedInRuotante.Ruotato, await CookieSalvatoAsync());

        // Salvataggi concorrenti sulle stesse sessioni: nessun errore, valore finale coerente, un solo aggiornamento effettivo.
        var servizio = app.Services.GetRequiredService<LinkedInServizio>();
        var aggiornato = app.WithDb(db => db.Users.AsNoTracking().Single(u => u.Email == TestApp.AdminEmail).LiAtAggiornatoIl);
        await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
        {
            using var scope = app.Services.CreateScope();
            await servizio.SalvaCookieRuotatoAsync(UtenteAdmin, scope.ServiceProvider.GetRequiredService<ImpostazioniArricchimento>(), CancellationToken.None);
        }));
        Assert.Equal(LinkedInRuotante.Ruotato, await CookieSalvatoAsync());
        Assert.Equal(aggiornato, app.WithDb(db => db.Users.AsNoTracking().Single(u => u.Email == TestApp.AdminEmail).LiAtAggiornatoIl));
    }
}
