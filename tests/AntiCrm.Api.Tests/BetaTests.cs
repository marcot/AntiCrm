using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Beta;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

/// <summary>Strumenti comuni alle prove sull'iscrizione alla beta.</summary>
public abstract class BetaProve(TestApp app)
{
    protected TestApp App => app;
    protected static readonly string[] Parole = ["zero", "uno", "due", "tre", "quattro", "cinque", "sei", "sette", "otto", "nove", "dieci"];
    private sealed class Orologio { public DateTime Ora = DateTime.UtcNow; }
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TestApp, Orologio> Orologi = new();
    /// <summary>L'orologio simulato di questa applicazione (le classi di prova girano in parallelo, ognuna con la sua).</summary>
    protected DateTime _ora { get => Orologi.GetOrCreateValue(App).Ora; set => Orologi.GetOrCreateValue(App).Ora = value; }

    protected BetaSfida Sfida => App.Services.GetRequiredService<BetaSfida>();

    /// <summary>Un browser anonimo, senza sessione e senza token CSRF: come il sito pubblico.</summary>
    protected HttpClient Anonimo(string? indirizzo = null)
    {
        var c = App.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        if (indirizzo is not null) c.DefaultRequestHeaders.Add("X-Forwarded-For", indirizzo);
        return c;
    }

    protected static int Risolvi(string domanda)
    {
        var numeri = domanda.Split([' ', '?', '.', ','], StringSplitOptions.RemoveEmptyEntries).Select(w => Array.IndexOf(Parole, w)).Where(i => i >= 0).ToList();
        Assert.Equal(2, numeri.Count);
        return numeri.Sum();
    }

    protected async Task<(string Token, string Risposta)> NuovaSfidaAsync(HttpClient c)
    {
        Sfida.Adesso = () => _ora;
        var r = await c.GetFromJsonAsync<JsonElement>("/api/beta/sfida");
        Assert.Contains("Quanto fa", r.GetProperty("domanda").GetString());
        // Il modulo reale lascia passare qualche secondo prima che l'utente lo invii.
        _ora = _ora.AddSeconds(10);
        return (r.GetProperty("token").GetString()!, Risolvi(r.GetProperty("domanda").GetString()!).ToString());
    }

    protected async Task<HttpResponseMessage> IscriviAsync(HttpClient c, string nome, string email, bool consenso = true, string? sito = null, string? token = null, string? risposta = null)
    {
        if (token is null) (token, risposta) = await NuovaSfidaAsync(c);
        return await c.PostAsJsonAsync("/api/beta", new { nome, email, consenso, token, risposta, sito });
    }

    protected static string Unica() => Guid.NewGuid().ToString("N")[..10];
    protected int Righe(string email) => App.WithDb(db => db.InteressiBeta.Count(x => x.EmailNormalizzata == email.ToLowerInvariant()));

}

/// <summary>Iscrizione alla beta dal sito pubblico: modulo, controlli anti-bot, dati e notifiche.</summary>
public class BetaTests(TestApp app) : BetaProve(app), IClassFixture<TestApp>
{
    [Fact]
    public async Task Un_visitatore_anonimo_si_iscrive_e_gli_Admin_ricevono_un_avviso()
    {
        var c = Anonimo();
        while (App.Mail.Sent.TryDequeue(out _)) { }
        var email = $"Anna.Neri-{Unica()}@Esempio.it";
        var r = await IscriviAsync(c, "  Anna   Neri ", email);
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var riga = App.WithDb(db => db.InteressiBeta.Single(x => x.EmailNormalizzata == email.ToLowerInvariant()));
        Assert.Equal("Anna Neri", riga.Nome);                         // spazi ridotti
        Assert.Equal(email, riga.Email);                              // l'email resta come scritta, la chiave è in minuscolo
        Assert.Equal(BetaEndpoints.VersioneInformativa, riga.VersioneInformativa);
        Assert.True(DateTime.UtcNow - riga.ConsensoIl < TimeSpan.FromMinutes(1));
        var mail = Assert.Single(App.Mail.Sent);
        Assert.Equal(TestApp.AdminEmail, mail.To);
        Assert.Contains("nuova iscrizione", mail.Subject);
        Assert.DoesNotContain(riga.Nome, mail.Subject);               // niente dati dell'iscritto nell'oggetto
    }

    [Fact]
    public async Task Chi_e_gia_iscritto_riceve_la_stessa_risposta_e_non_si_duplica()
    {
        var c = Anonimo();
        var email = $"doppio-{Unica()}@esempio.it";
        var prima = await IscriviAsync(c, "Mario Rossi", email);
        while (App.Mail.Sent.TryDequeue(out _)) { }
        var seconda = await IscriviAsync(c, "Altro Nome", email.ToUpperInvariant());
        Assert.Equal(prima.StatusCode, seconda.StatusCode);
        Assert.Equal(await prima.Content.ReadAsStringAsync(), await seconda.Content.ReadAsStringAsync());
        Assert.Equal(1, Righe(email));
        Assert.Equal("Mario Rossi", App.WithDb(db => db.InteressiBeta.Single(x => x.EmailNormalizzata == email).Nome));
        Assert.Empty(App.Mail.Sent);                                   // nessun secondo avviso
    }

    [Theory]
    [InlineData("", "a@b.it", "nome")]
    [InlineData("A", "a@b.it", "nome")]
    [InlineData("<script>alert(1)</script>", "a@b.it", "nome")]
    [InlineData("1234", "a@b.it", "nome")]
    [InlineData("Anna\u0007Neri", "a@b.it", "nome")]
    [InlineData("Anna Neri", "", "email")]
    [InlineData("Anna Neri", "senza-chiocciola.it", "email")]
    [InlineData("Anna Neri", "anna@", "email")]
    [InlineData("Anna Neri", "@esempio.it", "email")]
    [InlineData("Anna Neri", "anna@esempio", "email")]
    [InlineData("Anna Neri", "anna@esempio..it", "email")]
    [InlineData("Anna Neri", ".anna@esempio.it", "email")]
    [InlineData("Anna Neri", "an na@esempio.it", "email")]
    [InlineData("Anna Neri", "Anna Neri <anna@esempio.it>", "email")]
    [InlineData("Anna Neri", "anna@esempio.it,altro@esempio.it", "email")]
    [InlineData("Anna Neri", "anna@-esempio.it", "email")]
    [InlineData("Anna Neri", "anna@esempio.i", "email")]
    public async Task Nome_ed_email_non_validi_sono_rifiutati_con_il_campo_giusto(string nome, string email, string campo)
    {
        var r = await IscriviAsync(Anonimo(), nome, email);
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        var corpo = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(corpo.GetProperty("errors").TryGetProperty(campo, out _), corpo.ToString());
        Assert.False(App.WithDb(db => db.InteressiBeta.Any(x => x.Email == email && email != "")));
    }

    [Fact]
    public async Task Email_troppo_lunga_o_nome_troppo_lungo_sono_rifiutati()
    {
        var lunga = new string('a', 250) + "@esempio.it";
        Assert.Equal(HttpStatusCode.BadRequest, (await IscriviAsync(Anonimo(), "Anna Neri", lunga)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await IscriviAsync(Anonimo(), new string('x', 81), $"a-{Unica()}@esempio.it")).StatusCode);
    }

    [Fact]
    public async Task Senza_consenso_non_si_registra_nulla()
    {
        var email = $"senza-consenso-{Unica()}@esempio.it";
        var r = await IscriviAsync(Anonimo(), "Anna Neri", email, consenso: false);
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.True((await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors").TryGetProperty("consenso", out _));
        Assert.Equal(0, Righe(email));
    }

    [Fact]
    public async Task La_sfida_sbagliata_scaduta_riusata_o_troppo_presto_non_vale()
    {
        var c = Anonimo();
        string Email() => $"sfida-{Unica()}@esempio.it";

        // risposta sbagliata
        var (t1, ok1) = await NuovaSfidaAsync(c);
        var sbagliata = await IscriviAsync(c, "Anna Neri", Email(), token: t1, risposta: (int.Parse(ok1) + 1).ToString());
        Assert.Equal(HttpStatusCode.BadRequest, sbagliata.StatusCode);
        Assert.True((await sbagliata.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors").TryGetProperty("risposta", out _));

        // una domanda vale un solo tentativo: dopo un errore, nemmeno la risposta giusta passa sullo stesso token
        var dopoErrore = Email();
        Assert.Equal(HttpStatusCode.BadRequest, (await IscriviAsync(c, "Anna Neri", dopoErrore, token: t1, risposta: ok1)).StatusCode);
        Assert.Equal(0, Righe(dopoErrore));

        // risposta non numerica
        var (t2, _) = await NuovaSfidaAsync(c);
        Assert.Equal(HttpStatusCode.BadRequest, (await IscriviAsync(c, "Anna Neri", Email(), token: t2, risposta: "sette")).StatusCode);

        // risposta giusta una volta sola
        var (t3, ok3) = await NuovaSfidaAsync(c);
        var buona = Email();
        Assert.Equal(HttpStatusCode.Created, (await IscriviAsync(c, "Anna Neri", buona, token: t3, risposta: ok3)).StatusCode);
        var riuso = Email();
        Assert.Equal(HttpStatusCode.BadRequest, (await IscriviAsync(c, "Anna Neri", riuso, token: t3, risposta: ok3)).StatusCode);
        Assert.Equal(0, Righe(riuso));

        // troppo presto (modulo inviato all'istante)
        Sfida.Adesso = () => _ora;
        var r = await c.GetFromJsonAsync<JsonElement>("/api/beta/sfida");
        var presto = Email();
        var subito = await IscriviAsync(c, "Anna Neri", presto, token: r.GetProperty("token").GetString(), risposta: Risolvi(r.GetProperty("domanda").GetString()!).ToString());
        Assert.Equal(HttpStatusCode.BadRequest, subito.StatusCode);
        Assert.Equal(0, Righe(presto));

        // scaduta
        _ora = _ora.AddMinutes(25);
        var scaduta = Email();
        var rs = await c.GetFromJsonAsync<JsonElement>("/api/beta/sfida");
        _ora = _ora.AddMinutes(21);
        Assert.Equal(HttpStatusCode.BadRequest, (await IscriviAsync(c, "Anna Neri", scaduta, token: rs.GetProperty("token").GetString(), risposta: Risolvi(rs.GetProperty("domanda").GetString()!).ToString())).StatusCode);
        Assert.Equal(0, Righe(scaduta));

        // token inventato o troncato
        Assert.Equal(HttpStatusCode.BadRequest, (await IscriviAsync(c, "Anna Neri", Email(), token: "inventato", risposta: "5")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await IscriviAsync(c, "Anna Neri", Email(), token: t3[..^5], risposta: ok3)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await IscriviAsync(c, "Anna Neri", Email(), token: new string('A', 5000), risposta: "5")).StatusCode);
    }

    [Fact]
    public async Task Non_si_puo_indovinare_la_risposta_provandole_tutte_sullo_stesso_token()
    {
        var c = Anonimo();
        var (token, giusta) = await NuovaSfidaAsync(c);
        var esiti = new List<HttpStatusCode>();
        // La risposta giusta va per ultima: il primo tentativo è sempre sbagliato e brucia la domanda.
        var risposte = Enumerable.Range(4, 15).Select(n => n.ToString()).OrderBy(r => r == giusta ? 1 : 0);
        foreach (var risposta in risposte)
            esiti.Add((await IscriviAsync(c, "Anna Neri", $"brute-{Unica()}@esempio.it", token: token, risposta: risposta)).StatusCode);
        Assert.DoesNotContain(HttpStatusCode.Created, esiti);          // nemmeno la risposta giusta, perché il primo tentativo ha bruciato la domanda
        Assert.Contains(giusta, Enumerable.Range(4, 15).Select(x => x.ToString()));
    }

    [Fact]
    public async Task Un_corpo_enorme_o_campi_smisurati_sono_respinti_prima_di_essere_elaborati()
    {
        var c = Anonimo();
        var email = $"grande-{Unica()}@esempio.it";
        var enorme = await c.PostAsJsonAsync("/api/beta", new { nome = new string('x', 200_000), email, consenso = true, token = "t", risposta = "5" });
        Assert.True((int)enorme.StatusCode is >= 400 and < 500, enorme.StatusCode.ToString());
        var lungo = await c.PostAsJsonAsync("/api/beta", new { nome = new string('x', 500), email, consenso = true, token = "t", risposta = "5" });
        Assert.Equal(HttpStatusCode.BadRequest, lungo.StatusCode);
        Assert.Equal(0, Righe(email));
    }

    [Fact]
    public async Task Il_campo_trappola_riempito_finge_successo_e_non_registra()
    {
        var email = $"bot-{Unica()}@esempio.it";
        while (App.Mail.Sent.TryDequeue(out _)) { }
        var r = await IscriviAsync(Anonimo(), "Bot Spam", email, sito: "https://spam.example");
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        Assert.Equal(0, Righe(email));
        Assert.Empty(App.Mail.Sent);
    }

    [Fact]
    public async Task Nell_avviso_agli_Admin_i_dati_dell_iscritto_sono_codificati()
    {
        while (App.Mail.Sent.TryDequeue(out _)) { }
        var email = $"o.brien-{Unica()}@esempio.it";
        Assert.Equal(HttpStatusCode.Created, (await IscriviAsync(Anonimo(), "O'Brien & \"Figli\"", email)).StatusCode);
        var mail = Assert.Single(App.Mail.Sent);
        Assert.Contains("O&#39;Brien &amp; &quot;Figli&quot;", mail.Html);
        Assert.DoesNotContain("<script", mail.Html);
    }

    [Fact]
    public async Task L_elenco_l_esportazione_e_la_cancellazione_sono_solo_per_gli_Admin()
    {
        var email = $"admin-{Unica()}@esempio.it";
        await IscriviAsync(Anonimo(), "=HYPERLINK(\"http://x\")", email);
        var anonimo = await App.ClientAsync(email: null);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonimo.GetAsync("/api/admin/beta")).StatusCode);

        var utenteEmail = $"utente-{Unica()}@test.local";
        using (var scope = App.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var u = new AppUser { UserName = utenteEmail, Email = utenteEmail, EmailConfirmed = true, NomeVisualizzato = "Utente" };
            Assert.True((await users.CreateAsync(u, "password-utente-123")).Succeeded);
            Assert.True((await users.AddToRoleAsync(u, Ruoli.User)).Succeeded);
        }
        var utente = await App.ClientAsync(utenteEmail, "password-utente-123");
        Assert.Equal(HttpStatusCode.Forbidden, (await utente.GetAsync("/api/admin/beta")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await utente.GetAsync("/api/admin/beta/export")).StatusCode);

        var admin = await App.ClientAsync();
        var elenco = await admin.GetJsonAsync("/api/admin/beta");
        var riga = elenco.GetProperty("righe").EnumerateArray().Single(x => x.GetProperty("email").GetString() == email);
        Assert.True(elenco.GetProperty("totale").GetInt32() >= 1);

        var csv = await (await admin.GetAsync("/api/admin/beta/export")).Content.ReadAsStringAsync();
        Assert.Contains(email, csv);
        Assert.DoesNotContain("\"=HYPERLINK", csv);                    // niente formule eseguibili in Excel
        Assert.Contains("\"'=HYPERLINK", csv);

        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/admin/beta/{riga.GetProperty("id").GetInt32()}")).StatusCode);
        Assert.Equal(0, Righe(email));
        Assert.Equal(HttpStatusCode.NotFound, (await admin.DeleteAsync($"/api/admin/beta/{riga.GetProperty("id").GetInt32()}")).StatusCode);
    }

    [Fact]
    public async Task Le_altre_rotte_in_scrittura_restano_protette_dal_token_CSRF()
    {
        var r = await Anonimo().PostAsJsonAsync("/api/auth/login", new { email = "x@y.it", password = "x" });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);         // senza token CSRF: rifiutata prima di guardare le credenziali
    }
}

/// <summary>Applicazione con tetti molto bassi, per provare che si applicano.</summary>
public sealed class BetaLimitataApp : TestApp
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("ANTICRM_BETA_RATE_LIMIT", "3");      // per partizione di indirizzo
        builder.UseSetting("ANTICRM_BETA_RATE_GLOBALE", "5");    // in tutto il sito
        builder.UseSetting("ANTICRM_BETA_EMAIL_ORA", "2");       // email agli Admin
    }
}

public class BetaLimiteTests(BetaLimitataApp app) : BetaProve(app), IClassFixture<BetaLimitataApp>
{
    private BetaLimite Limite => App.Services.GetRequiredService<BetaLimite>();
    private static string Unico() => Guid.NewGuid().ToString("N")[..10];

    private async Task<HttpStatusCode> InviaAsync(HttpClient c) => (await IscriviAsync(c, "Anna Neri", $"limite-{Unico()}@esempio.it")).StatusCode;

    /// <summary>Due indirizzi che cadono in partizioni diverse (la partizione dipende dal solo indirizzo).</summary>
    private static (string A, string B) DueIndirizzi()
    {
        var a = "203.0.113.1";
        var b = Enumerable.Range(2, 250).Select(i => $"203.0.113.{i}").First(x => BetaLimite.Partizione(x) != BetaLimite.Partizione(a));
        return (a, b);
    }

    [Fact]
    public async Task Un_visitatore_che_esagera_non_blocca_gli_altri_e_la_domanda_non_ha_limiti()
    {
        Limite.Azzera();
        var (a, b) = DueIndirizzi();
        var abusivo = Anonimo(a);
        for (var i = 0; i < 3; i++) Assert.Equal(HttpStatusCode.Created, await InviaAsync(abusivo));
        Assert.Equal(HttpStatusCode.TooManyRequests, await InviaAsync(abusivo));
        // un altro visitatore, in un'altra partizione, si iscrive senza problemi
        Assert.Equal(HttpStatusCode.Created, await InviaAsync(Anonimo(b)));
        // la domanda del modulo non è mai limitata: non deve impedire a nessuno di arrivare al modulo
        for (var i = 0; i < 30; i++) Assert.Equal(HttpStatusCode.OK, (await abusivo.GetAsync("/api/beta/sfida")).StatusCode);
    }

    [Fact]
    public async Task Il_tetto_complessivo_vale_anche_cambiando_indirizzo_a_ogni_richiesta()
    {
        Limite.Azzera();
        var esiti = new List<HttpStatusCode>();
        for (var i = 0; i < 8; i++) esiti.Add(await InviaAsync(Anonimo($"198.51.100.{i + 1}")));
        Assert.Equal(5, esiti.Count(x => x != HttpStatusCode.TooManyRequests));
        Assert.Equal(3, esiti.Count(x => x == HttpStatusCode.TooManyRequests));
        // la finestra scorre: dopo un'ora si riparte
        var inizio = DateTime.UtcNow;
        Limite.Adesso = () => inizio.AddHours(2);
        Assert.NotEqual(HttpStatusCode.TooManyRequests, await InviaAsync(Anonimo("198.51.100.200")));
    }

    [Fact]
    public async Task I_tentativi_non_validi_non_consumano_il_tetto_complessivo()
    {
        Limite.Azzera();
        // molti invii spazzatura da indirizzi diversi: nessuno deve togliere un posto alle iscrizioni vere
        for (var i = 0; i < 30; i++) Assert.Equal(HttpStatusCode.BadRequest, (await IscriviAsync(Anonimo($"198.18.0.{i + 1}"), "", "non-valida")).StatusCode);
        var esiti = new List<HttpStatusCode>();
        for (var i = 0; i < 7; i++) esiti.Add(await InviaAsync(Anonimo($"198.19.0.{i + 1}")));
        Assert.Equal(5, esiti.Count(x => x == HttpStatusCode.Created));        // il tetto complessivo è 5 iscrizioni vere
        Assert.Equal(2, esiti.Count(x => x == HttpStatusCode.TooManyRequests));
    }

    [Fact]
    public async Task Chi_e_gia_iscritto_e_la_trappola_non_consumano_posti_nel_tetto_complessivo()
    {
        Limite.Azzera();
        var email = $"gia-{Unico()}@esempio.it";
        Assert.Equal(HttpStatusCode.Created, (await IscriviAsync(Anonimo("198.20.0.1"), "Anna Neri", email)).StatusCode);
        for (var i = 0; i < 20; i++) Assert.Equal(HttpStatusCode.Created, (await IscriviAsync(Anonimo($"198.20.1.{i + 1}"), "Anna Neri", email)).StatusCode);
        for (var i = 0; i < 20; i++) Assert.Equal(HttpStatusCode.Created, (await IscriviAsync(Anonimo($"198.20.2.{i + 1}"), "Bot", $"bot-{Unico()}@esempio.it", sito: "x")).StatusCode);
        var nuove = new List<HttpStatusCode>();
        for (var i = 0; i < 4; i++) nuove.Add(await InviaAsync(Anonimo($"198.20.3.{i + 1}")));
        Assert.All(nuove, x => Assert.Equal(HttpStatusCode.Created, x));      // 1 + 4 = 5 iscrizioni vere: dentro il tetto
    }

    [Fact]
    public void La_memoria_dei_limiti_non_cresce_con_gli_indirizzi_visti()
    {
        Limite.Azzera();
        for (var i = 0; i < 20_000; i++) Limite.Consenti($"10.{i % 250}.{i / 250 % 250}.{i % 7}-{i}");
        Assert.True(Limite.InUso <= BetaLimite.Partizioni, $"{Limite.InUso} partizioni");
    }

    [Fact]
    public async Task Le_email_agli_Admin_hanno_un_tetto_ma_le_iscrizioni_si_registrano_tutte()
    {
        Limite.Azzera();
        while (App.Mail.Sent.TryDequeue(out _)) { }
        var prima = App.WithDb(db => db.InteressiBeta.Count());
        var inviate = 0;
        for (var i = 0; i < 3; i++)
            if (await InviaAsync(Anonimo($"192.0.2.{i + 10}")) == HttpStatusCode.Created) inviate++;
        Assert.Equal(3, inviate);
        Assert.Equal(prima + 3, App.WithDb(db => db.InteressiBeta.Count()));
        Assert.Equal(2, App.Mail.Sent.Count);                                 // il tetto è 2 all'ora
    }
}

/// <summary>Applicazione con un massimo di due righe nell'elenco della beta.</summary>
public sealed class BetaPienaApp : TestApp
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("ANTICRM_BETA_MASSIMO", "2");
    }
}

public class BetaMassimoTests(BetaPienaApp app) : BetaProve(app), IClassFixture<BetaPienaApp>
{
    [Fact]
    public async Task Raggiunto_il_massimo_di_righe_le_iscrizioni_si_chiudono_con_un_messaggio_chiaro()
    {
        string Email() => $"pieno-{Guid.NewGuid():N}@esempio.it";
        Assert.Equal(HttpStatusCode.Created, (await IscriviAsync(Anonimo("192.0.2.1"), "Anna Neri", Email())).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await IscriviAsync(Anonimo("192.0.2.2"), "Mario Rossi", Email())).StatusCode);
        var r = await IscriviAsync(Anonimo("192.0.2.3"), "Luisa Verdi", Email());
        Assert.Equal(HttpStatusCode.ServiceUnavailable, r.StatusCode);
        Assert.Contains("chiuse", await r.Content.ReadAsStringAsync());
        Assert.Equal(2, App.WithDb(db => db.InteressiBeta.Count()));
    }
}
