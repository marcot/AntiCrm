using System.Security.Cryptography;
using System.Text;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Feed;

public sealed record NuovoEventoFeed(
    string Tipo,
    EntitaTipo Entita,
    int EntitaId,
    int AziendaId,
    string Stato,
    int Confidenza,
    string? Vecchio,
    string? Nuovo,
    string? Evidenze,
    int? JobId,
    long? JobItemId,
    DateTime RilevatoIl,
    // Distingue eventi altrimenti identici (due email con lo stesso oggetto allo stesso contatto): entra nella chiave di dedup.
    string? Discriminante = null,
    int? AttivitaId = null);

public sealed class FeedService
{
    public async Task<EventoFeed?> RegistraAsync(AppDbContext db, NuovoEventoFeed n, CancellationToken ct)
    {
        var chiave = Chiave(n);
        if (await db.EventiFeed.AnyAsync(e => e.ChiaveDedup == chiave, ct)) return null;
        var dimensioni = await db.Aziende.AsNoTracking().Where(a => a.Id == n.AziendaId)
            .Select(a => new { a.Paese, a.Settore, a.QualificaId }).FirstOrDefaultAsync(ct);
        if (dimensioni is null) return null;
        var e = new EventoFeed
        {
            Tipo = n.Tipo, Entita = n.Entita, EntitaId = n.EntitaId, AziendaId = n.AziendaId,
            Stato = n.Stato, Confidenza = Math.Clamp(n.Confidenza, 0, 100), ValoreVecchio = n.Vecchio,
            ValoreNuovo = n.Nuovo, Evidenze = n.Evidenze, JobId = n.JobId, JobItemId = n.JobItemId, AttivitaId = n.AttivitaId,
            Paese = dimensioni.Paese, Settore = dimensioni.Settore, QualificaId = dimensioni.QualificaId,
            RilevatoIl = n.RilevatoIl, ChiaveDedup = chiave,
        };
        db.EventiFeed.Add(e);
        return e;
    }

    public static string Chiave(NuovoEventoFeed n)
    {
        var raw = string.Join("|", n.Tipo, n.Entita, n.EntitaId, n.Vecchio?.Trim(), n.Nuovo?.Trim());
        // Senza discriminante la chiave resta quella di sempre, così gli eventi già registrati continuano a deduplicare.
        if (n.Discriminante is { Length: > 0 } d) raw += "|" + d;
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw))).ToLowerInvariant();
    }
}
