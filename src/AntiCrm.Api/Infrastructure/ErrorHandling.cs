using System.Security.Claims;
using AntiCrm.Api.Data;
using AntiCrm.Api.Features.Entita;
using AntiCrm.Api.Features.Query;
using Microsoft.AspNetCore.Diagnostics;
using Serilog.Context;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Infrastructure;

/// <summary>Traduce le eccezioni di dominio in risposte { message, errors }.</summary>
public sealed class DomainExceptionHandler(ILogger<DomainExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext ctx, Exception ex, CancellationToken ct)
    {
        // Due richieste concorrenti possono superare entrambe il controllo applicativo e scontrarsi sul vincolo UNIQUE.
        // Rileggendo il DB si restituisce lo stesso errore strutturato, col link al record vincente, invece del 409 generico.
        if (ex is DbUpdateException { InnerException: SqliteException { SqliteErrorCode: 19 } } vincolo)
        {
            try
            {
                var errori = await ConflittiUnicita.TrovaDopoVincoloAsync(
                    ctx.RequestServices.GetRequiredService<AppDbContext>(), vincolo.Entries.Select(e => e.Entity), ct);
                if (errori.Count > 0)
                {
                    ctx.Response.StatusCode = StatusCodes.Status409Conflict;
                    await ctx.Response.WriteAsJsonAsync(new
                    {
                        message = string.Join(" ", errori.SelectMany(e => e.Value)),
                        errors = errori,
                        conflitti = errori.Conflitti,
                    }, ct);
                    return true;
                }
            }
            catch (Exception lookupEx) when (lookupEx is not OperationCanceledException)
            {
                // Il recupero del record è un miglioramento UX: se il DB non è rileggibile, resta il 409 generico sotto.
                logger.LogWarning(lookupEx, "Impossibile identificare il record che ha causato il vincolo UNIQUE");
            }
        }

        (int status, object body)? r = ex switch
        {
            ValidazioneException v => (400, new { message = v.Message, errors = v.Errori, conflitti = v.Errori.Conflitti }),
            QueryException q => (400, new { message = q.Message }),
            BadHttpRequestException b => (400, new { message = "Richiesta non valida: " + b.Message }),
            DbUpdateConcurrencyException => (409, new { message = "Il record è stato modificato da un altro utente: ricarica la pagina e riprova." }),
            DbUpdateException { InnerException: SqliteException { SqliteErrorCode: 19 } s } =>
                (409, new { message = "Valore duplicato o in conflitto con un altro record: " + s.Message }),
            _ => null,
        };
        if (r is null)
        {
            var origine = RegistroLogSistema.Origine(ctx);
            using (LogContext.PushProperty("TraceId", ctx.TraceIdentifier))
            using (LogContext.PushProperty("Metodo", ctx.Request.Method))
            using (LogContext.PushProperty("Percorso", ctx.Request.Path.Value ?? ""))
            using (LogContext.PushProperty("IndirizzoIp", origine.Client ?? ""))
            using (LogContext.PushProperty("ProvenienzaIp", origine.Catena ?? ""))
            using (LogContext.PushProperty("UtenteId", ctx.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? ""))
            using (LogContext.PushProperty("UtenteEmail", ctx.User.Identity?.Name ?? ""))
                logger.LogError(ex, "Errore non gestito su {Path}", ctx.Request.Path);
            ctx.Response.StatusCode = 500;
            await ctx.Response.WriteAsJsonAsync(new { message = "Errore interno: riprova o contatta l'amministratore." }, ct);
            return true;
        }
        ctx.Response.StatusCode = r.Value.status;
        await ctx.Response.WriteAsJsonAsync(r.Value.body, ct);
        return true;
    }
}
