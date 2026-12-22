using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Sicurezza;
using AntiCrm.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Assistente;

public sealed record CreaConversazioneRequest(string? Titolo);
public sealed record StatoAssistenteRequest(bool Attivo);

/// <summary>
/// Conversazioni con una richiesta in elaborazione in questo processo. La UI la usa per l'attesa: un messaggio utente
/// senza risposta (richiesta fallita o processo riavviato) non deve bloccare la conversazione.
/// </summary>
public sealed class ElaborazioniAssistente
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, byte> _inCorso = new();
    public bool Inizia(int conversazioneId) => _inCorso.TryAdd(conversazioneId, 0);
    public void Termina(int conversazioneId) => _inCorso.TryRemove(conversazioneId, out _);
    public bool InCorso(int conversazioneId) => _inCorso.ContainsKey(conversazioneId);
}

public static class AssistenteEndpoints
{
    public static void MapAssistente(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/assistente").RequireAuthorization();

        g.MapGet("/stato", async (AssistenteService service, CancellationToken ct) =>
            Results.Ok(new { attivo = await service.AttivoAsync(ct) }));

        g.MapGet("/conversazioni", async (AppDbContext db, HttpContext ctx, CancellationToken ct) =>
            Results.Ok(await db.ConversazioniAssistente.AsNoTracking().Where(x => x.UtenteId == ctx.User.Id())
                .OrderByDescending(x => x.AggiornatoIl).Take(50)
                .Select(x => new { x.Id, x.Titolo, x.CreatoIl, x.AggiornatoIl }).ToListAsync(ct)));

        g.MapPost("/conversazioni", async (CreaConversazioneRequest req, AppDbContext db, HttpContext ctx, CancellationToken ct) =>
        {
            var c = new ConversazioneAssistente
            {
                UtenteId = ctx.User.Id(),
                Titolo = string.IsNullOrWhiteSpace(req.Titolo) ? "Nuova conversazione" : req.Titolo.Trim()[..Math.Min(req.Titolo.Trim().Length, 160)],
            };
            db.ConversazioniAssistente.Add(c);
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { c.Id, c.Titolo, c.CreatoIl, c.AggiornatoIl });
        });

        g.MapGet("/conversazioni/{id:int}", async (int id, AppDbContext db, ElaborazioniAssistente elaborazioni, HttpContext ctx, CancellationToken ct) =>
        {
            var c = await db.ConversazioniAssistente.AsNoTracking().Include(x => x.Messaggi).Include(x => x.Azioni)
                .FirstOrDefaultAsync(x => x.Id == id && x.UtenteId == ctx.User.Id(), ct);
            return c is null ? Errore.NotFound() : Results.Ok(new
            {
                c.Id, c.Titolo, c.CreatoIl, c.AggiornatoIl,
                messaggi = c.Messaggi.OrderBy(x => x.Id).Select(AssistenteService.Dto),
                azioni = c.Azioni.OrderBy(x => x.Id).Select(AssistenteService.Dto),
                inElaborazione = elaborazioni.InCorso(c.Id),
            });
        });

        g.MapDelete("/conversazioni/{id:int}", async (int id, AppDbContext db, HttpContext ctx, CancellationToken ct) =>
        {
            var c = await db.ConversazioniAssistente.FirstOrDefaultAsync(x => x.Id == id && x.UtenteId == ctx.User.Id(), ct);
            if (c is null) return Errore.NotFound();
            db.ConversazioniAssistente.Remove(c);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        // Ogni errore restituito all'utente finisce anche nel log, con l'operazione e il messaggio che l'utente ha visto.
        g.MapPost("/conversazioni/{id:int}/messaggi", async (int id, NuovoMessaggioAssistente req,
            IServiceScopeFactory scopes, AppDbContext db, ElaborazioniAssistente elaborazioni, HttpContext ctx, IHostApplicationLifetime vita,
            ILogger<AssistenteService> log) =>
        {
            var utenteId = ctx.User.Id();
            var adminUtente = ctx.User.IsAdmin();
            // Prima la proprietà: chi non possiede la conversazione non deve sapere se è in elaborazione.
            if (!await db.ConversazioniAssistente.AnyAsync(x => x.Id == id && x.UtenteId == utenteId, ctx.RequestAborted))
                return Registra(log, "messaggio", id, utenteId, new KeyNotFoundException(), Errore.NotFound());
            if (!elaborazioni.Inizia(id))
                return Registra(log, "messaggio", id, utenteId, new AssistenteException("richiesta già in elaborazione"),
                    Errore.Conflict("L'assistente sta ancora elaborando la richiesta precedente"));
            // Lo scope del lavoro sopravvive alla richiesta HTTP: il browser può chiudersi mentre il planner lavora.
            Task<IResult> lavoro = Task.Run(async () =>
            {
                await using var scope = scopes.CreateAsyncScope();
                // Chiusa la richiesta l'HttpContext sparisce: senza delega il lavoro vedrebbe tutti i record come un Admin
                // e scriverebbe l'audit come «system».
                try
                {
                    scope.ServiceProvider.GetRequiredService<IVisibilitaContext>().ImpostaUtente(utenteId, adminUtente);
                    scope.ServiceProvider.GetRequiredService<IAuditContext>().Imposta(utenteId, Origine.Utente);
                    var service = scope.ServiceProvider.GetRequiredService<AssistenteService>();
                    return (IResult)Results.Ok(await service.InviaAsync(id, req, utenteId, adminUtente, vita.ApplicationStopping));
                }
                catch (KeyNotFoundException ex) { return Registra(log, "messaggio", id, utenteId, ex, Errore.NotFound()); }
                catch (UnauthorizedAccessException ex) { return Registra(log, "messaggio", id, utenteId, ex, Errore.Forbidden(ex.Message)); }
                catch (AssistenteException ex) { return Registra(log, "messaggio", id, utenteId, ex, Errore.Bad(ex.Message)); }
                catch (OperationCanceledException ex) when (vita.ApplicationStopping.IsCancellationRequested)
                {
                    log.LogWarning(ex, "Assistente AI interrotto dall'arresto del server nella conversazione {ConversazioneId}", id);
                    return Errore.Conflict("L'assistente è stato interrotto dall'arresto del server");
                }
                catch (Exception ex)
                {
                    log.LogError(ex, "Assistente AI: eccezione inattesa nella conversazione {ConversazioneId} per l'utente {UtenteId}", id, utenteId);
                    return Results.Json(new { message = "L'assistente ha incontrato un errore. Riprova tra poco" }, statusCode: 500);
                }
                finally { elaborazioni.Termina(id); }
            });
            try { return await lavoro.WaitAsync(ctx.RequestAborted); }
            catch (OperationCanceledException) when (ctx.RequestAborted.IsCancellationRequested)
            {
                log.LogInformation("Assistente AI: client scollegato, elaborazione in corso nella conversazione {ConversazioneId}", id);
                return Results.Empty;
            }
        });

        g.MapPost("/azioni/{id:int}/conferma", async (int id, AssistenteService service, HttpContext ctx,
            ILogger<AssistenteService> log, CancellationToken ct) =>
        {
            try { return Results.Ok(await service.ConfermaAsync(id, ctx.User.Id(), ctx.User.IsAdmin(), ct)); }
            catch (KeyNotFoundException ex) { return Registra(log, "conferma", id, ctx.User.Id(), ex, Errore.NotFound()); }
            catch (UnauthorizedAccessException ex) { return Registra(log, "conferma", id, ctx.User.Id(), ex, Errore.Forbidden(ex.Message)); }
            catch (AssistenteException ex) { return Registra(log, "conferma", id, ctx.User.Id(), ex, Errore.Conflict(ex.Message)); }
        });

        g.MapPost("/azioni/{id:int}/annulla", async (int id, AssistenteService service, HttpContext ctx,
            ILogger<AssistenteService> log, CancellationToken ct) =>
        {
            try { await service.AnnullaAsync(id, ctx.User.Id(), ct); return Results.NoContent(); }
            catch (KeyNotFoundException ex) { return Registra(log, "annulla", id, ctx.User.Id(), ex, Errore.NotFound()); }
            catch (AssistenteException ex) { return Registra(log, "annulla", id, ctx.User.Id(), ex, Errore.Conflict(ex.Message)); }
        });

        var admin = app.MapGroup("/api/admin/assistente").RequireAuthorization(p => p.RequireRole(Ruoli.Admin));
        admin.MapGet("", async (AppDbContext db, CancellationToken ct) =>
        {
            var valore = await db.Impostazioni.AsNoTracking().Where(x => x.Chiave == "assistente.ai.attivo").Select(x => x.Valore).FirstOrDefaultAsync(ct);
            return Results.Ok(new { attivo = !string.Equals(valore, "false", StringComparison.OrdinalIgnoreCase) });
        });
        admin.MapPut("", async (StatoAssistenteRequest req, AppDbContext db, CancellationToken ct) =>
        {
            var i = await db.Impostazioni.FindAsync(["assistente.ai.attivo"], ct);
            if (i is null) db.Impostazioni.Add(new Impostazione { Chiave = "assistente.ai.attivo", Valore = req.Attivo ? "true" : "false" });
            else i.Valore = req.Attivo ? "true" : "false";
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });
    }

    /// <summary>Scrive nel log l'errore che l'Assistente restituisce all'utente e restituisce la risposta.</summary>
    private static IResult Registra(ILogger log, string operazione, int id, string utenteId, Exception ex, IResult risposta)
    {
        // Gli errori di «messaggio» sono già registrati da AssistenteService.InviaAsync, con la conversazione.
        if (operazione == "messaggio" && ex is AssistenteException) return risposta;
        var messaggio = ex.Message.Length > 300 ? ex.Message[..300] + "…" : ex.Message;
        // Conferma e annulla: gli AssistenteException sono conflitti di stato (già eseguita, scaduta), l'errore vero di
        // un'esecuzione è già registrato dal servizio. Per il resto è un errore dell'Assistente da portare nel log di sistema.
        log.Log(ex is AssistenteException ? LogLevel.Warning : LogLevel.Error, ex,
            "Assistente AI, errore su {Operazione} {Id} per l'utente {UtenteId}: {Eccezione} {Messaggio}",
            operazione, id, utenteId, ex.GetType().Name, messaggio.ReplaceLineEndings(" "));
        return risposta;
    }
}

/// <summary>Scade le proposte non confermate e elimina conversazioni e proposte oltre 90 giorni.</summary>
public sealed class AssistenteRetentionWorker(IServiceScopeFactory scopes, ILogger<AssistenteRetentionWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var scadute = await scope.ServiceProvider.GetRequiredService<AssistenteService>().ScadiPendentiAsync(stoppingToken);
                if (scadute > 0) log.LogInformation("Scadute {Totale} proposte AI non confermate", scadute);

                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var limite = DateTime.UtcNow.AddDays(-90);
                var vecchie = await db.ConversazioniAssistente.Where(x => x.AggiornatoIl < limite).ToListAsync(stoppingToken);
                if (vecchie.Count > 0)
                {
                    db.ConversazioniAssistente.RemoveRange(vecchie);
                    await db.SaveChangesAsync(stoppingToken);
                    log.LogInformation("Eliminate {Totale} conversazioni AI oltre la conservazione di 90 giorni", vecchie.Count);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { log.LogError(ex, "Pulizia conversazioni AI non riuscita"); }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
