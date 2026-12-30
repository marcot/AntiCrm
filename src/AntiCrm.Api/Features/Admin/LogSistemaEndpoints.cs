using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Admin;

public static class LogSistemaEndpoints
{
    private const int PerPagina = 50;

    public static void MapLogSistema(this IEndpointRouteBuilder app)
    {
        var admin = app.MapGroup("/api/admin/log-sistema")
            .RequireAuthorization(p => p.RequireRole(Ruoli.Admin));

        admin.MapGet("", async (string? q, DateTimeOffset? da, DateTimeOffset? a, string? livello,
            string? ordine, bool? desc, int? page, AppDbContext db, CancellationToken ct) =>
        {
            var pagina = Math.Max(1, page ?? 1);
            var query = db.LogSistema.AsNoTracking();
            if (da is not null) query = query.Where(x => x.Data >= da.Value.UtcDateTime);
            if (a is not null) query = query.Where(x => x.Data <= a.Value.UtcDateTime);
            if (!string.IsNullOrWhiteSpace(livello))
            {
                var valore = livello.Trim();
                query = query.Where(x => x.Livello == valore);
            }
            if (!string.IsNullOrWhiteSpace(q))
            {
                var testo = q.Trim().ToLower();
                query = query.Where(x => x.Messaggio.ToLower().Contains(testo) || x.Evento.ToLower().Contains(testo) ||
                    x.Categoria.ToLower().Contains(testo) || (x.Dettagli != null && x.Dettagli.ToLower().Contains(testo)) ||
                    (x.UtenteEmail != null && x.UtenteEmail.ToLower().Contains(testo)) ||
                    (x.IndirizzoIp != null && x.IndirizzoIp.Contains(testo)) ||
                    (x.Percorso != null && x.Percorso.ToLower().Contains(testo)));
            }

            var totale = await query.CountAsync(ct);
            var discendente = desc ?? true;
            query = (ordine ?? "data") switch
            {
                "livello" => discendente ? query.OrderByDescending(x => x.Livello).ThenByDescending(x => x.Data)
                    : query.OrderBy(x => x.Livello).ThenByDescending(x => x.Data),
                "evento" => discendente ? query.OrderByDescending(x => x.Evento).ThenByDescending(x => x.Data)
                    : query.OrderBy(x => x.Evento).ThenByDescending(x => x.Data),
                "utente" => discendente ? query.OrderByDescending(x => x.UtenteEmail).ThenByDescending(x => x.Data)
                    : query.OrderBy(x => x.UtenteEmail).ThenByDescending(x => x.Data),
                "ip" => discendente ? query.OrderByDescending(x => x.IndirizzoIp).ThenByDescending(x => x.Data)
                    : query.OrderBy(x => x.IndirizzoIp).ThenByDescending(x => x.Data),
                _ => discendente ? query.OrderByDescending(x => x.Data) : query.OrderBy(x => x.Data),
            };

            var righe = await query.Skip((pagina - 1) * PerPagina).Take(PerPagina).Select(x => new
            {
                x.Id,
                x.Data,
                x.Livello,
                x.Evento,
                x.Categoria,
                x.Messaggio,
                x.Dettagli,
                x.UtenteId,
                x.UtenteEmail,
                x.IndirizzoIp,
                x.ProvenienzaIp,
                x.Metodo,
                x.Percorso,
                x.TraceId,
            }).ToListAsync(ct);
            return Results.Ok(new { totale, pagina, perPagina = PerPagina, righe });
        });
    }
}
