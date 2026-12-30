using System.Security.Claims;
using System.Threading.RateLimiting;
using AntiCrm.Api.Auth;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features;
using AntiCrm.Api.Features.Arricchimento;
using AntiCrm.Api.Features.Entita;
using AntiCrm.Api.Infrastructure;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

// .env cercato risalendo dalla cartella corrente (in sviluppo è nella radice del repository); mai nei test.
string? envDir = null;
if (!builder.Environment.IsEnvironment("Testing") && FindEnvDir() is { } dir)
{
    DotNetEnv.Env.NoClobber().Load(Path.Combine(dir, ".env"));
    builder.Configuration.AddEnvironmentVariables();
    envDir = dir;
}
var settings = AppSettings.FromConfiguration(builder.Configuration, envDir ?? builder.Environment.ContentRootPath);
builder.Services.AddSingleton(settings);
builder.Services.AddSingleton(new AntiCrm.Api.Domain.ChiaveBlackList(settings.BlackListKey, settings.DataProtectionPath));
var codaLogSistema = new CodaLogSistema();
builder.Services.AddSingleton(codaLogSistema);
builder.Services.AddSingleton<RegistroLogSistema>();
builder.Services.AddHostedService<ScrittoreLogSistema>();

builder.Host.UseSerilog((ctx, cfg) => cfg
    .ReadFrom.Configuration(ctx.Configuration)
    .MinimumLevel.Information()
    .MinimumLevel.Override("Microsoft.AspNetCore", Serilog.Events.LogEventLevel.Warning)
    .MinimumLevel.Override("Microsoft.EntityFrameworkCore", Serilog.Events.LogEventLevel.Warning)
    .Enrich.FromLogContext()
    .WriteTo.Console()
    .WriteTo.Sink(new LogSistemaSink(codaLogSistema)));

Directory.CreateDirectory(Path.GetDirectoryName(settings.DbPath)!);
Directory.CreateDirectory(settings.DataProtectionPath);
Directory.CreateDirectory(settings.UploadPath);

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<IAuditContext, AuditContext>();
builder.Services.AddScoped<IVisibilitaContext, VisibilitaContext>();
builder.Services.AddScoped<AntiCrm.Api.Features.BlackList.ContattabilitaService>();
builder.Services.AddScoped<AntiCrm.Api.Features.BlackList.BlackListService>();
builder.Services.AddDbContext<AppDbContext>(o => o
    .UseSqlite($"Data Source={settings.DbPath};Foreign Keys=True")
    // I PRAGMA di performance per-connessione (synchronous, cache, mmap, …) vanno applicati a ogni apertura.
    .AddInterceptors(new SqlitePragmaInterceptor()));

// Dietro Coolify serve lo schema HTTPS; non usare X-Forwarded-For non fidato per il rate limit.
builder.Services.Configure<ForwardedHeadersOptions>(o => o.ForwardedHeaders = ForwardedHeaders.XForwardedProto);

builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(settings.DataProtectionPath))
    .SetApplicationName("anticrm");

builder.Services.AddIdentity<AppUser, IdentityRole>(o =>
    {
        o.User.RequireUniqueEmail = true;
        o.Password.RequiredLength = 12;
        o.Password.RequireDigit = false;
        o.Password.RequireLowercase = false;
        o.Password.RequireUppercase = false;
        o.Password.RequireNonAlphanumeric = false;
        o.Lockout.MaxFailedAccessAttempts = 5;
        o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
        o.Lockout.AllowedForNewUsers = true;
    })
    .AddEntityFrameworkStores<AppDbContext>()
    .AddDefaultTokenProviders()
    .AddErrorDescriber<ItalianIdentityErrorDescriber>();
builder.Services.Configure<DataProtectionTokenProviderOptions>(o => o.TokenLifespan = TimeSpan.FromHours(1));
builder.Services.Configure<SecurityStampValidatorOptions>(o =>
{
    o.ValidationInterval = TimeSpan.FromMinutes(1);
    o.OnRefreshingPrincipal = ImpersonazioneEndpoints.PreservaSuRefresh;
});

builder.Services.ConfigureApplicationCookie(o =>
{
    o.Cookie.Name = "anticrm.auth";
    o.Cookie.HttpOnly = true;
    o.Cookie.SameSite = SameSiteMode.Lax;
    // Coolify termina TLS nel reverse proxy: Kestrel riceve HTTP, ma il cookie pubblico deve restare Secure.
    o.Cookie.SecurePolicy = builder.Environment.IsDevelopment() || builder.Environment.IsEnvironment("Testing")
        ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
    o.ExpireTimeSpan = TimeSpan.FromHours(8);
    o.SlidingExpiration = true;
    o.Events.OnSigningIn = ctx =>
    {
        // IsPersistent da solo conserva il cookie alla chiusura del browser, ma non allunga il ticket.
        // Con «Ricordami» il ticket e il cookie persistono per 30 giorni.
        // La durata del ticket viene mantenuta anche dai rinnovi del cookie e del security stamp.
        if (ctx.Properties.IsPersistent && ctx.Properties.IssuedUtc is { } inizio)
            ctx.Properties.ExpiresUtc = inizio.AddDays(30);
        return Task.CompletedTask;
    };
    o.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = StatusCodes.Status401Unauthorized; return Task.CompletedTask; };
    o.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = StatusCodes.Status403Forbidden; return Task.CompletedTask; };
});
builder.Services.AddAntiforgery(o =>
{
    o.HeaderName = "X-XSRF-TOKEN";
    o.Cookie.Name = "anticrm.af";
    o.Cookie.SameSite = SameSiteMode.Strict;
    o.Cookie.SecurePolicy = builder.Environment.IsDevelopment() || builder.Environment.IsEnvironment("Testing")
        ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
});
builder.Services.AddAuthorization();

builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    // Limite su ogni richiesta che raggiunge il middleware (API, app, 404): per utente autenticato,
    // per IP se anonimo (dietro il proxy l'IP è condiviso, quindi il budget anonimo è globale — come per il login).
    // Gli Amministratori sono esenti dal limite globale; le politiche per endpoint (login) restano più restrittive.
    o.GlobalLimiter = new FinestraPerPartizione(
        ctx => ctx.User.Identity?.IsAuthenticated != true
            ? "ip:" + (ctx.Connection.RemoteIpAddress?.ToString() ?? "ip")
            : ctx.User.FindFirstValue("mcp_token") is { } mcp ? "mcp:" + mcp
            // Con chiave API il budget è della chiave (piano): un servizio non consuma quello delle altre chiavi dell'utente.
            : ctx.User.FindFirstValue("chiave_api") is { } chiave ? "chiave:" + chiave
            : "utente:" + (ctx.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "anon"),
        settings.ApiRateLimit,
        TimeSpan.FromMinutes(1),
        ctx => ctx.User.IsInRole(Ruoli.Admin));
    o.OnRejected = async (context, ct) =>
    {
        var http = context.HttpContext;
        if (http.Request.Path == "/api/auth/login")
            await http.RequestServices.GetRequiredService<RegistroLogSistema>()
                .SicurezzaAsync(http, "auth.login.limitato", "Accesso respinto dal limite di frequenza", ct: ct);
        else if (http.User.Identity?.IsAuthenticated == true)
            http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("RateLimit").LogWarning(
                "Richiesta {Metodo} {Percorso} respinta dal limite API (utente {Utente})",
                http.Request.Method, http.Request.Path, http.User.FindFirstValue(ClaimTypes.NameIdentifier));
    };
    o.AddPolicy(AuthEndpoints.LoginPolicy, ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "ip",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = settings.LoginRateLimit, Window = TimeSpan.FromMinutes(1) }));
});

// Email: chiave e mittente si impostano da Setup › Impostazioni (Modello AI, Ricerca web, Email) (oppure da RESEND_API_KEY / MAIL_FROM).
builder.Services.AddHttpClient("postino");
builder.Services.AddSingleton<PostinoDinamico>();
builder.Services.AddSingleton<IMailSender>(sp => new AntiCrm.Api.Features.BlackList.BloccoEmailCommerciali(
    sp.GetRequiredService<PostinoDinamico>(), sp.GetRequiredService<IServiceScopeFactory>(),
    sp.GetRequiredService<ILogger<AntiCrm.Api.Features.BlackList.BloccoEmailCommerciali>>()));

builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
});

builder.Services.AddAntiCrmFeatures(settings);

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await db.Database.MigrateAsync();
    await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;");
    // Aggiorna le statistiche del query planner (no-op su database vuoto, utile dopo le migrazioni e nel tempo).
    await db.Database.ExecuteSqlRawAsync("PRAGMA optimize;");
    await Seeder.SeedAsync(scope.ServiceProvider, settings, app.Logger);
    if (settings.SeedDemo) await DemoSeeder.SeedAsync(db, app.Logger);
    await RuoliCercati.ClassificaContattiAsync(db, app.Logger, CancellationToken.None);
    await CategorieRuolo.ClassificaContattiAsync(db, app.Logger, CancellationToken.None);
}

app.UseExceptionHandler();
app.UseSerilogRequestLogging(options =>
{
    options.GetLevel = (httpContext, _, exception) =>
        exception is not null || httpContext.Response.StatusCode >= 500
            ? Serilog.Events.LogEventLevel.Error
            : httpContext.Request.Path == "/api/health" && httpContext.Response.StatusCode == 200
                ? Serilog.Events.LogEventLevel.Verbose
                : Serilog.Events.LogEventLevel.Information;
});
app.UseMiddleware<SicurezzaHeadersMiddleware>();
app.UseMiddleware<SitoPubblicoMiddleware>();
app.UseDefaultFiles();
app.UseStaticFiles();
// Il routing dopo i file statici: se sceglie un endpoint (anche il fallback) prima, i file del sito non vengono più serviti.
app.UseRouting();
// L'iscrizione alla beta è pubblica: il corpo è piccolo per costruzione, e un tetto di dimensione ferma richieste enormi prima che si legga qualcosa.
app.Use(async (ctx, next) =>
{
    if (ctx.Request.Path.Equals("/api/beta", StringComparison.OrdinalIgnoreCase) && ctx.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } f)
        f.MaxRequestBodySize = 8 * 1024;
    await next();
});
// L'autenticazione precede il rate limiter: la partizione del limite API usa l'identità della sessione.
app.UseAuthentication();
app.UseMiddleware<AntiCrm.Api.Auth.ImpersonazioneMiddleware>();
app.UseMiddleware<AntiCrm.Api.Auth.McpTokenMiddleware>();
app.UseMiddleware<AntiCrm.Api.Auth.ChiaveApiMiddleware>();
app.UseRateLimiter();
app.UseMiddleware<ContestoLogMiddleware>();
app.UseAuthorization();
app.UseMiddleware<AntiforgeryMiddleware>();

app.MapGet("/api/health", () => Results.Ok(new { status = "ok" }));
app.MapAuth();
app.MapImpersonazione();
app.MapAntiCrmFeatures();
app.MapLinkBrevi();
app.MapSitoPubblico();

app.Run();

static string? FindEnvDir()
{
    var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
    while (dir is not null && !File.Exists(Path.Combine(dir.FullName, ".env"))) dir = dir.Parent;
    return dir?.FullName;
}

public partial class Program;
