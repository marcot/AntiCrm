using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace AntiCrm.Api.Tests;

/// <summary>Applicazione completa su un database SQLite temporaneo, con email finte.</summary>
public class TestApp : WebApplicationFactory<Program>
{
    public const string AdminEmail = "admin@test.local";
    public const string AdminPassword = "password-admin-123";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "anticrm-tests", Guid.NewGuid().ToString("N"));

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>
    /// Database già migrato, creato una volta per processo: ogni app di prova parte da una sua copia invece di applicare
    /// tutte le migrazioni da capo. All'avvio <c>MigrateAsync</c> trova lo schema aggiornato e il seed gira come sempre.
    /// </summary>
    private static readonly Lazy<string> TemplateDb = new(CreaTemplateDb, LazyThreadSafetyMode.ExecutionAndPublication);

    private static string CreaTemplateDb()
    {
        var dir = Path.Combine(Path.GetTempPath(), "anticrm-tests", "template-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "template.db");
        // Pooling=False: a fine migrazione la connessione si chiude davvero e il file è completo (nessun WAL pendente).
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={path};Foreign Keys=True;Pooling=False").Options;
        using (var db = new AppDbContext(options, new SistemaAuditContext(), new SistemaVisibilitaContext()))
            db.Database.Migrate();
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        };
        return path;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        Directory.CreateDirectory(_dir);
        var db = Path.Combine(_dir, "test.db");
        if (!File.Exists(db)) File.Copy(TemplateDb.Value, db);
        builder.UseEnvironment("Testing");
        builder.UseSetting("ANTICRM_DB_PATH", Path.Combine(_dir, "test.db"));
        builder.UseSetting("ANTICRM_DATA_PROTECTION_PATH", Path.Combine(_dir, "keys"));
        builder.UseSetting("ANTICRM_UPLOAD_PATH", Path.Combine(_dir, "uploads"));
        builder.UseSetting("ADMIN_EMAIL", AdminEmail);
        builder.UseSetting("ADMIN_PASSWORD", AdminPassword);
        builder.UseSetting("APP_BASE_URL", "http://test.local");
        builder.UseSetting("ANTICRM_WORKER_ENABLED", "false");
        builder.UseSetting("ANTICRM_LOGIN_RATE_LIMIT", "10000");
        builder.UseSetting("ANTICRM_API_RATE_LIMIT", "100000");
        builder.UseSetting("ANTICRM_BETA_RATE_LIMIT", "10000");
        builder.UseSetting("ANTICRM_BETA_RATE_GLOBALE", "10000");
        builder.UseSetting("ANTICRM_BETA_EMAIL_ORA", "10000");
        builder.ConfigureServices(s => s.AddSingleton<IMailSender, FakeMailSender>());
    }

    /// <summary>
    /// L'accodamento automatico di «Classifica tipo azienda» è spento di default nelle app di prova: ogni azienda creata dai
    /// test accoderebbe un job che i test non si aspettano. I test dedicati lo riaccendono con <see cref="AttivaClassificaTipoAutomatico"/>.
    /// </summary>
    protected override IHost CreateHost(IHostBuilder builder)
    {
        var host = base.CreateHost(builder);
        using var scope = host.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<AppDbContext>().Impostazioni
            .Add(new Impostazione { Chiave = "arricchimento.azienda.classifica-tipo", Valore = "false" });
        scope.ServiceProvider.GetRequiredService<AppDbContext>().SaveChanges();
        return host;
    }

    public void AttivaClassificaTipoAutomatico(bool attivo) => WithDb(db =>
    {
        var riga = db.Impostazioni.SingleOrDefault(i => i.Chiave == "arricchimento.azienda.classifica-tipo");
        if (attivo && riga is not null) db.Impostazioni.Remove(riga);
        else if (!attivo && riga is null) db.Impostazioni.Add(new Impostazione { Chiave = "arricchimento.azienda.classifica-tipo", Valore = "false" });
        db.SaveChanges();
        return 0;
    });

    public FakeMailSender Mail => (FakeMailSender)Services.GetRequiredService<IMailSender>();
    public ChiaveBlackList BlackListKey => Services.GetRequiredService<ChiaveBlackList>();

    /// <summary>Il database di prova: serve ai test che lavorano sui file (backup, ripristino).</summary>
    public string DbPath => Path.Combine(_dir, "test.db");

    public T WithDb<T>(Func<AppDbContext, T> f)
    {
        using var scope = Services.CreateScope();
        return f(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    public async Task<ApiClient> ClientAsync(string? email = AdminEmail, string password = AdminPassword)
    {
        var c = new ApiClient(CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true }));
        await c.CsrfAsync();
        if (email is not null)
        {
            var r = await c.PostAsync("/api/auth/login", new { email, password, ricordami = false });
            if (r.StatusCode != HttpStatusCode.OK) throw new InvalidOperationException($"Login fallito: {await r.Content.ReadAsStringAsync()}");
            await c.CsrfAsync();
        }
        return c;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

public sealed class ApiClient(HttpClient http)
{
    public HttpClient Http => http;

    public async Task CsrfAsync()
    {
        var r = await http.GetAsync("/api/auth/csrf");
        r.EnsureSuccessStatusCode();
        var cookie = r.Headers.GetValues("Set-Cookie").First(c => c.StartsWith("XSRF-TOKEN="));
        var token = cookie.Split(';')[0]["XSRF-TOKEN=".Length..];
        http.DefaultRequestHeaders.Remove("X-XSRF-TOKEN");
        http.DefaultRequestHeaders.Add("X-XSRF-TOKEN", Uri.UnescapeDataString(token));
    }

    public Task<HttpResponseMessage> PostAsync(string url, object body) => http.PostAsJsonAsync(url, body, TestApp.Json);
    public Task<HttpResponseMessage> PutAsync(string url, object body) => http.PutAsJsonAsync(url, body, TestApp.Json);
    public Task<HttpResponseMessage> GetAsync(string url) => http.GetAsync(url);
    public Task<HttpResponseMessage> DeleteAsync(string url) => http.DeleteAsync(url);

    public async Task<JsonElement> GetJsonAsync(string url)
    {
        var r = await http.GetAsync(url);
        await Ok(r);
        return await r.Content.ReadFromJsonAsync<JsonElement>(TestApp.Json);
    }

    public async Task<JsonElement> PostJsonAsync(string url, object body)
    {
        var r = await PostAsync(url, body);
        await Ok(r);
        return await r.Content.ReadFromJsonAsync<JsonElement>(TestApp.Json);
    }

    public async Task<JsonElement> PutJsonAsync(string url, object body)
    {
        var r = await PutAsync(url, body);
        await Ok(r);
        return await r.Content.ReadFromJsonAsync<JsonElement>(TestApp.Json);
    }

    public static async Task Ok(HttpResponseMessage r)
    {
        if (!r.IsSuccessStatusCode)
            throw new InvalidOperationException($"{(int)r.StatusCode} {r.RequestMessage?.RequestUri}: {await r.Content.ReadAsStringAsync()}");
    }

    public async Task<int> CreaAziendaAsync(string ragione, Dictionary<string, string?>? campi = null)
    {
        var c = new Dictionary<string, string?>(campi ?? []) { ["ragioneSociale"] = ragione };
        var a = await PostJsonAsync("/api/aziende", new { campi = c });
        return a.GetProperty("id").GetInt32();
    }

    public async Task<int> CreaContattoAsync(int aziendaId, string nome, Dictionary<string, string?>? campi = null)
    {
        var c = new Dictionary<string, string?>(campi ?? []) { ["nomeCompleto"] = nome };
        var a = await PostJsonAsync("/api/contatti", new { aziendaId, campi = c });
        return a.GetProperty("id").GetInt32();
    }
}

/// <summary>Una istanza dell'app condivisa da tutti i test di una classe.</summary>
public abstract class ApiTest(TestApp app) : IClassFixture<TestApp>
{
    protected TestApp App { get; } = app;
}
