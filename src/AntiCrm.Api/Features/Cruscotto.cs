using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Recenti;
using AntiCrm.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features;

public static class Cruscotto
{
    public static void MapCruscotto(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/cruscotto", async (AppDbContext db, VisualizzazioniRecentiService recenti, HttpContext ctx, CancellationToken ct) =>
        {
            var perQualifica = await db.Qualifiche.OrderBy(q => q.Ordine)
                .Select(q => new { q.Nome, q.Colore, N = db.Aziende.Count(a => a.QualificaId == q.Id) })
                .ToListAsync(ct);
            var settimana = DateTime.UtcNow.AddDays(-7);
            return Results.Ok(new
            {
                aziende = await db.Aziende.CountAsync(ct),
                contatti = await db.Contatti.CountAsync(ct),
                contattiConEmail = await db.Contatti.CountAsync(c => c.Email != null, ct),
                emailVerificate = await db.Contatti.CountAsync(c => c.EsitoVerificaEmail == "safe", ct),
                agganciatiLinkedIn = await db.Contatti.CountAsync(c => c.LinkedInAgganciatoIl != null, ct),
                nonPiuInAzienda = await db.Contatti.CountAsync(c => c.StatoImpiego == StatiImpiego.Cambiato, ct),
                modificheSettimana = await db.Storico.CountAsync(s => s.Data >= settimana, ct),
                proposteInAttesa = await db.Proposte.CountAsync(p => p.Stato == StatoProposta.InAttesa, ct),
                jobAttivi = await db.Jobs.CountAsync(j => j.Stato == StatoJob.InCoda || j.Stato == StatoJob.InCorso || j.Stato == StatoJob.InPausa, ct),
                perQualifica,
                ultimiImport = await db.LottiImport.Where(l => l.Stato == StatoLotto.Applicato).OrderByDescending(l => l.Id).Take(5)
                    .Select(l => new { l.Id, l.NomeFile, l.Nuovi, l.Aggiornati, l.ApplicatoIl }).ToListAsync(ct),
                visualizzazioniRecenti = await recenti.ElencoAsync(ctx.User.Id(), null, null, 10, ct),
            });
        }).RequireAuthorization();
    }
}
