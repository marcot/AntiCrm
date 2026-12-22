using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Arricchimento;

/// <summary>
/// azienda.trova-contatto-principale: sceglie fra i Contatti già presenti quello con la priorità migliore nei Ruoli
/// cercati, applicando la stessa regola usata da «Trova referenti».
/// </summary>
public sealed class TrovaContattoPrincipale : IArricchimento
{
    public string Tipo => "azienda.trova-contatto-principale";
    public EntitaTipo Entita => EntitaTipo.Azienda;
    public string Nome => "Trova Contatto Principale";
    public string Descrizione => "Assegna come Contatto principale il contatto già presente con la priorità migliore nei Ruoli cercati.";
    public string Risorsa => Risorse.Locale;
    public double SecondiStimati => 1;

    /// <summary>Questo arricchimento lavora solo sui dati già presenti e non richiede servizi esterni.</summary>
    public Task<string?> NonDisponibileAsync(IServiceProvider sp, CancellationToken ct) => Task.FromResult<string?>(null);

    /// <summary>Assegna il principale se manca, rispettando l'ordine corrente dei Ruoli cercati.</summary>
    public async Task<EsitoArricchimento> EseguiAsync(ContestoItem ctx, CancellationToken ct)
    {
        _ = await AiutiAzienda.AziendaAsync(ctx, ctx.EntitaId, ct);

        var contatti = await ctx.Db.Contatti.AsNoTracking()
            .Where(c => c.AziendaId == ctx.EntitaId)
            .Select(c => new { c.Principale, c.RuoloCercato })
            .ToListAsync(ct);

        if (contatti.Any(c => c.Principale))
            return EsitoArricchimento.Saltato("L'Azienda ha già un Contatto principale", EsitiItem.GiaAggiornato);

        if (contatti.Count == 0)
            return EsitoArricchimento.Saltato("L'Azienda non ha Contatti da eleggere", EsitiItem.NessunaModifica);

        if (!contatti.Any(c => c.RuoloCercato is not null))
            return EsitoArricchimento.Saltato("Nessun Contatto rientra nei Ruoli cercati", EsitiItem.NessunaModifica);

        var risultato = await PrincipaleAzienda.RegolaAsync(ctx, ctx.EntitaId, ct);
        return risultato.Promosso is { } nome
            ? new EsitoArricchimento
            {
                Codice = EsitiItem.Elaborato,
                Riepilogo = $"Contatto principale assegnato: {nome}",
            }
            : EsitoArricchimento.Saltato("Il principale è stato assegnato nel frattempo", EsitiItem.GiaAggiornato);
    }
}
