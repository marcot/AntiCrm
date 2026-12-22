using System.Security.Claims;
using System.Threading.Channels;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using Serilog.Context;
using Serilog.Core;
using Serilog.Events;

namespace AntiCrm.Api.Infrastructure;

public sealed record NuovoLogSistema(
    DateTime Data,
    string Livello,
    string Evento,
    string Categoria,
    string Messaggio,
    string? Dettagli = null,
    string? UtenteId = null,
    string? UtenteEmail = null,
    string? IndirizzoIp = null,
    string? ProvenienzaIp = null,
    string? Metodo = null,
    string? Percorso = null,
    string? TraceId = null);

/// <summary>Coda limitata degli errori prodotti tramite ILogger/Serilog.</summary>
public sealed class CodaLogSistema
{
    private readonly Channel<NuovoLogSistema> _channel = Channel.CreateBounded<NuovoLogSistema>(new BoundedChannelOptions(2_000)
    {
        SingleReader = true,
        FullMode = BoundedChannelFullMode.DropOldest,
    });

    public ChannelReader<NuovoLogSistema> Lettore => _channel.Reader;
    public void Accoda(NuovoLogSistema log) => _channel.Writer.TryWrite(log);
}

/// <summary>Porta nel registro persistente tutti gli eventi Serilog di livello Error o Fatal.</summary>
public sealed class LogSistemaSink(CodaLogSistema coda) : ILogEventSink
{
    public void Emit(LogEvent logEvent)
    {
        if (logEvent.Level < LogEventLevel.Error) return;
        var categoria = Proprieta(logEvent, "SourceContext") ?? "Applicazione";
        // L'exception handler registra già l'errore originale: il riepilogo HTTP 500 sarebbe un duplicato.
        if (categoria == "Serilog.AspNetCore.RequestLoggingMiddleware") return;
        coda.Accoda(new NuovoLogSistema(
            logEvent.Timestamp.UtcDateTime,
            logEvent.Level == LogEventLevel.Fatal ? "Critico" : "Errore",
            Proprieta(logEvent, "EventId_Name") ?? "errore.applicazione",
            categoria,
            Tronca(logEvent.RenderMessage(), 8_000) ?? "",
            Tronca(logEvent.Exception?.ToString(), 32_000),
            Proprieta(logEvent, "UtenteId"),
            Proprieta(logEvent, "UtenteEmail"),
            Proprieta(logEvent, "IndirizzoIp"),
            Proprieta(logEvent, "ProvenienzaIp"),
            Proprieta(logEvent, "Metodo"),
            Proprieta(logEvent, "Percorso"),
            Proprieta(logEvent, "TraceId")));
    }

    private static string? Proprieta(LogEvent evento, string nome) =>
        evento.Properties.TryGetValue(nome, out var valore)
            ? valore is ScalarValue { Value: string s } ? s : valore.ToString().Trim('"')
            : null;

    private static string? Tronca(string? valore, int massimo) =>
        valore is null || valore.Length <= massimo ? valore : valore[..massimo];
}

/// <summary>Scrittura affidabile degli eventi espliciti (accessi, password e altri eventi di sicurezza).</summary>
public sealed class RegistroLogSistema(IServiceScopeFactory scopes)
{
    public async Task ScriviAsync(NuovoLogSistema nuovo, CancellationToken ct = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.LogSistema.Add(new LogSistema
        {
            Data = nuovo.Data,
            Livello = nuovo.Livello,
            Evento = nuovo.Evento,
            Categoria = nuovo.Categoria,
            Messaggio = nuovo.Messaggio,
            Dettagli = nuovo.Dettagli,
            UtenteId = nuovo.UtenteId,
            UtenteEmail = nuovo.UtenteEmail,
            IndirizzoIp = nuovo.IndirizzoIp,
            ProvenienzaIp = nuovo.ProvenienzaIp,
            Metodo = nuovo.Metodo,
            Percorso = nuovo.Percorso,
            TraceId = nuovo.TraceId,
        });
        await db.SaveChangesAsync(ct);
    }

    public async Task SicurezzaAsync(HttpContext ctx, string evento, string messaggio, string? utenteId = null,
        string? utenteEmail = null, string livello = "Sicurezza", CancellationToken ct = default)
    {
        var origine = Origine(ctx);
        try
        {
            await ScriviAsync(new NuovoLogSistema(
                DateTime.UtcNow,
                livello,
                evento,
                "Sicurezza",
                messaggio,
                UtenteId: utenteId ?? ctx.User.FindFirstValue(ClaimTypes.NameIdentifier),
                UtenteEmail: utenteEmail ?? ctx.User.Identity?.Name,
                IndirizzoIp: origine.Client,
                ProvenienzaIp: origine.Catena,
                Metodo: ctx.Request.Method,
                Percorso: ctx.Request.Path.Value,
                TraceId: ctx.TraceIdentifier), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Un guasto al registro non deve impedire un accesso o un cambio password.
            Console.Error.WriteLine($"Impossibile persistere l'evento di sicurezza {evento}: {ex.Message}");
        }
    }

    public static (string? Client, string? Catena) Origine(HttpContext ctx)
    {
        static string? Pulisci(string? value, int max)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            var pulito = value.Replace('\r', ' ').Replace('\n', ' ').Trim();
            return pulito.Length <= max ? pulito : pulito[..max];
        }
        var cf = Pulisci(ctx.Request.Headers["CF-Connecting-IP"].FirstOrDefault(), 64);
        var reale = Pulisci(ctx.Request.Headers["X-Real-IP"].FirstOrDefault(), 64);
        var inoltrato = Pulisci(ctx.Request.Headers["X-Forwarded-For"].FirstOrDefault(), 384);
        var remoto = Pulisci(ctx.Connection.RemoteIpAddress?.ToString(), 64);
        var client = cf ?? reale ?? inoltrato?.Split(',')[0].Trim() ?? remoto;
        var parti = new[] { cf is null ? null : $"cf={cf}", reale is null ? null : $"real={reale}",
            inoltrato is null ? null : $"forwarded={inoltrato}", remoto is null ? null : $"remote={remoto}" };
        return (client, Pulisci(string.Join("; ", parti.Where(x => x is not null)), 512));
    }
}

/// <summary>Consuma fuori dalla richiesta gli errori prodotti dal sink, senza rallentare la funzione che li ha generati.</summary>
public sealed class ScrittoreLogSistema(CodaLogSistema coda, RegistroLogSistema registro) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var log in coda.Lettore.ReadAllAsync(stoppingToken))
        {
            try { await registro.ScriviAsync(log, stoppingToken); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Non usare ILogger qui: un errore del registro rientrerebbe nella stessa coda.
                Console.Error.WriteLine($"Impossibile persistere il log di sistema: {ex.Message}");
            }
        }
    }
}

/// <summary>Aggiunge a ogni evento Serilog il contesto HTTP, senza registrare query string o corpi della richiesta.</summary>
public sealed class ContestoLogMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext ctx)
    {
        var origine = RegistroLogSistema.Origine(ctx);
        using (LogContext.PushProperty("TraceId", ctx.TraceIdentifier))
        using (LogContext.PushProperty("Metodo", ctx.Request.Method))
        using (LogContext.PushProperty("Percorso", ctx.Request.Path.Value ?? ""))
        using (LogContext.PushProperty("IndirizzoIp", origine.Client ?? ""))
        using (LogContext.PushProperty("ProvenienzaIp", origine.Catena ?? ""))
        using (LogContext.PushProperty("UtenteId", ctx.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? ""))
        using (LogContext.PushProperty("UtenteEmail", ctx.User.Identity?.Name ?? ""))
            await next(ctx);
    }
}
