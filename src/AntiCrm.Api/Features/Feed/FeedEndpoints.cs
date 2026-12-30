using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Feed;

public static class FeedEndpoints
{
    public static void MapFeed(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/feed").RequireAuthorization();

        api.MapGet("", async (DateTime? da, DateTime? a, string? tipo, string? stato, string? paese,
            string? settore, int? aziendaId, int? page, int? pageSize, AppDbContext db, HttpContext ctx, CancellationToken ct) =>
        {
            var q = Visibili(db, ctx).AsNoTracking();
            if (da is { } dal) q = q.Where(e => e.RilevatoIl >= dal.ToUniversalTime());
            if (a is { } al) q = q.Where(e => e.RilevatoIl < al.ToUniversalTime().AddDays(1));
            if (!string.IsNullOrWhiteSpace(tipo)) q = q.Where(e => e.Tipo == tipo);
            if (!string.IsNullOrWhiteSpace(stato)) q = q.Where(e => e.Stato == stato);
            if (!string.IsNullOrWhiteSpace(paese)) q = q.Where(e => e.Paese == paese);
            if (!string.IsNullOrWhiteSpace(settore)) q = q.Where(e => e.Settore == settore);
            if (aziendaId is { } aid) q = q.Where(e => e.AziendaId == aid);
            var total = await q.CountAsync(ct);
            var p = Math.Max(page ?? 1, 1);
            var size = Math.Clamp(pageSize ?? 30, 1, 100);
            var eventi = await q.OrderByDescending(e => e.RilevatoIl).ThenByDescending(e => e.Id)
                .Skip((p - 1) * size).Take(size).ToListAsync(ct);
            var aziendaIds = eventi.Where(e => e.AziendaId is not null).Select(e => e.AziendaId!.Value).Distinct().ToArray();
            var aziende = await db.Aziende.AsNoTracking().Where(a => aziendaIds.Contains(a.Id))
                .ToDictionaryAsync(a => a.Id, ct);
            var jobIds = eventi.Where(e => e.JobId is not null).Select(e => e.JobId!.Value).Distinct().ToArray();
            var jobs = await JobVisibili(db, ctx).AsNoTracking().Where(j => jobIds.Contains(j.Id))
                .Select(j => new { j.Id, j.Tipo, j.Descrizione, j.Stato }).ToDictionaryAsync(j => j.Id, ct);
            var contattoIds = eventi.Where(e => e.Entita == EntitaTipo.Contatto).Select(e => e.EntitaId).Distinct().ToArray();
            var contatti = await db.Contatti.AsNoTracking().Where(c => contattoIds.Contains(c.Id))
                .ToDictionaryAsync(c => c.Id, c => c.NomeCompleto, ct);
            var rows = eventi.Where(e => e.AziendaId is null || aziende.ContainsKey(e.AziendaId.Value)).Select(e => new
            {
                e.Id, e.Tipo, entita = e.Entita.ToString(), e.EntitaId, e.Stato, e.Confidenza,
                // Il job di una voce si mostra solo se chi guarda può vederlo: altrimenti il link e la descrizione spariscono.
                e.ValoreVecchio, e.ValoreNuovo, e.Evidenze, jobId = e.JobId is { } jv && jobs.ContainsKey(jv) ? jv : (int?)null,
                e.JobItemId, e.AttivitaId, e.RilevatoIl,
                azienda = e.AziendaId is { } aid && aziende.TryGetValue(aid, out var az)
                    ? new { az.Id, az.RagioneSociale, az.Paese, az.Settore } : null,
                contatto = e.Entita == EntitaTipo.Contatto ? contatti.GetValueOrDefault(e.EntitaId) : null,
                job = e.JobId is { } jid && jobs.TryGetValue(jid, out var jb)
                    ? new { jb.Id, jb.Tipo, jb.Descrizione, stato = jb.Stato.ToString() } : null,
            }).ToList();
            return Results.Ok(new { total, page = p, pageSize = size, rows });
        });

        api.MapGet("/statistiche", async (DateTime? da, DateTime? a, string? raggruppa, AppDbContext db, HttpContext ctx, CancellationToken ct) =>
        {
            var dal = (da ?? DateTime.UtcNow.AddDays(-30)).ToUniversalTime().Date;
            var al = (a ?? DateTime.UtcNow).ToUniversalTime().Date.AddDays(1);
            var eventi = Visibili(db, ctx).AsNoTracking().Where(e => e.RilevatoIl >= dal && e.RilevatoIl < al && e.Stato != StatiEventoFeed.DaConfermare);
            var gruppo = raggruppa?.ToLowerInvariant() switch
            {
                "paese" => "paese",
                "settore" => "settore",
                _ => "qualifica",
            };
            var eventiLetti = await eventi.ToListAsync(ct);
            var stock = await (from s in db.SnapshotImpieghi.AsNoTracking()
                               join c in db.Contatti.AsNoTracking() on s.ContattoId equals c.Id
                               join az in db.Aziende.AsNoTracking() on c.AziendaId equals az.Id
                               where s.OsservatoIl < dal
                               select new { az.Paese, az.Settore, az.QualificaId }).ToListAsync(ct);
            var rows = eventiLetti.GroupBy(e => new { e.Paese, e.Settore, e.QualificaId })
                .Select(g => new
                {
                    paese = g.Key.Paese,
                    settore = g.Key.Settore,
                    qualificaId = g.Key.QualificaId,
                    ingressi = g.Count(e => e.Tipo == TipiEventoFeed.EntratoInAzienda),
                    uscite = g.Count(e => e.Tipo == TipiEventoFeed.UscitoDaAzienda || e.Tipo == TipiEventoFeed.CambioAzienda),
                    cambiRuolo = g.Count(e => e.Tipo == TipiEventoFeed.CambioRuolo),
                    stockIniziale = stock.Count(s => s.Paese == g.Key.Paese && s.Settore == g.Key.Settore && s.QualificaId == g.Key.QualificaId),
                }).ToList();
            var qualifiche = await db.Qualifiche.AsNoTracking().ToDictionaryAsync(q => q.Id, q => q.Nome, ct);
            return Results.Ok(new
            {
                da = dal, a = al.AddDays(-1), raggruppa = gruppo,
                righe = rows.Select(r => new
                {
                    r.paese, r.settore, qualifica = r.qualificaId is { } q ? qualifiche.GetValueOrDefault(q) : null,
                    r.ingressi, r.uscite, r.cambiRuolo, r.stockIniziale,
                    tassoTurnover = r.stockIniziale == 0 ? 0 : Math.Round((decimal)(r.ingressi + r.uscite) / r.stockIniziale * 100, 2),
                }),
            });
        });
    }

    /// <summary>
    /// Eventi del feed visibili a chi chiede, filtrati sulle Aziende accessibili. Gli eventi di un'Attività email seguono
    /// anche la visibilità dell'Attività (proprietario e condivisioni, query filter di RecordOggetto): chi vede l'Azienda
    /// ma non l'Attività non ne legge oggetto e destinatario.
    /// </summary>
    private static IQueryable<EventoFeed> Visibili(AppDbContext db, HttpContext ctx) =>
        db.EventiFeed.Where(e => e.AziendaId != null && db.Aziende.Any(a => a.Id == e.AziendaId)
            // Un evento email senza Attività non si mostra (fail-closed): oggetto e destinatario restano protetti.
            && (e.AttivitaId == null
                ? e.Tipo != TipiEventoFeed.BozzaEmail && e.Tipo != TipiEventoFeed.EmailInviata
                : db.RecordOggetto.Any(r => r.Id == e.AttivitaId)));

    /// <summary>I job che chi chiede può vedere: stessa regola di <c>JobAccesso.PuoVedere</c>.</summary>
    private static IQueryable<Job> JobVisibili(AppDbContext db, HttpContext ctx)
    {
        var uid = ctx.User.Id();
        var admin = ctx.User.IsAdmin();
        return db.Jobs.Where(j => admin || j.UtenteId == uid || j.Tipo == "linkedin.traccia-impiego");
    }
}
