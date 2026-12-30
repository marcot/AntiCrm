using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Entita;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Arricchimento;

/// <summary>Esito della regola del principale: chi è stato promosso, oppure la sostituzione proposta.</summary>
public sealed record EsitoPrincipale(string? Promosso, PropostaNuova? Sostituzione, string? Proposto);

/// <summary>
/// Regola del Contatto principale, condivisa da «Trova referenti» e «Sito e Contatto Principale con Reportaziende».
/// Se l'Azienda non ha un principale lo diventa il Contatto migliore fra quelli nei Ruoli cercati. Se ne ha uno e un
/// altro Contatto ha una priorità migliore, ne propone la sostituzione (la decide l'utente). Un principale senza
/// categoria è superato da chiunque ne abbia una.
/// </summary>
public static class PrincipaleAzienda
{
    /// <summary>
    /// Priorità della categoria nell'ordine corrente dei Ruoli cercati (1 = la migliore); <see cref="int.MaxValue"/> se il
    /// Contatto non è fra i Ruoli cercati (o la categoria non è più nell'ordine).
    /// </summary>
    public static int Priorita(IReadOnlyList<string> ordine, string? categoria)
    {
        if (categoria is null) return int.MaxValue;
        var i = ordine.ToList().IndexOf(categoria);
        return i < 0 ? int.MaxValue : i + 1;
    }

    /// <summary>Il Contatto migliore fra quelli nei Ruoli cercati: priorità più bassa, a parità il nome.</summary>
    public static Contatto? Migliore(IEnumerable<Contatto> candidati, IReadOnlyList<string> ordine) =>
        candidati.Where(c => c.RuoloCercato != null)
            .OrderBy(c => Priorita(ordine, c.RuoloCercato)).ThenBy(c => c.NomeCompleto.ToLowerInvariant(), StringComparer.Ordinal)
            .FirstOrDefault();

    public static async Task<EsitoPrincipale> RegolaAsync(ContestoItem ctx, int aziendaId, CancellationToken ct)
    {
        var entita = ctx.Services.GetRequiredService<EntitaService>();
        var ordine = await RuoliCercati.InOrdineAsync(ctx.Db, ct);
        int Priorita(string? categoria) => PrincipaleAzienda.Priorita(ordine, categoria);

        var contatti = await ctx.Db.Contatti.Where(c => c.AziendaId == aziendaId).ToListAsync(ct);
        var attuale = contatti.FirstOrDefault(c => c.Principale);
        var migliore = Migliore(contatti.Where(c => !c.Principale), ordine);
        if (migliore is not null && attuale is null)
        {
            await entita.ImpostaPrincipaleAsync(migliore, ct);
            return new EsitoPrincipale(migliore.NomeCompleto, null, null);
        }
        if (migliore is not null && attuale is not null && Priorita(migliore.RuoloCercato) < Priorita(attuale.RuoloCercato))
        {
            var pm = Priorita(migliore.RuoloCercato);
            var di = attuale.RuoloCercato is null ? "fuori dai Ruoli cercati" : $"{attuale.RuoloCercato}, priorità {Priorita(attuale.RuoloCercato)}";
            var sostituzione = new PropostaNuova(CampiSpeciali.Principale, "true", Math.Max(50, 90 - 2 * (pm - 1)),
                $"{migliore.NomeCompleto} — {migliore.Ruolo} ({migliore.RuoloCercato}, priorità {pm}) al posto di {attuale.NomeCompleto} ({di})",
                EntitaTipo.Contatto, migliore.Id, "false");
            return new EsitoPrincipale(null, sostituzione, migliore.NomeCompleto);
        }
        return new EsitoPrincipale(null, null, null);
    }
}
