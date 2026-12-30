using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Entita;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Arricchimento;

/// <summary>
/// azienda.rivaluta-contatto-principale: riassegna il Contatto principale secondo l'ordine corrente dei Ruoli cercati,
/// anche se l'Azienda ne ha già uno (a differenza di «Trova Contatto Principale», che lo assegna solo se manca, e di
/// «Trova referenti», che propone la sostituzione). Lavora sulle Aziende con almeno due Contatti attivi. Se il principale
/// cambia (o viene assegnato per la prima volta), la Qualifica passa a «Da rivalutare», ma solo dalle Qualifiche iniziali
/// del contatto commerciale: le altre (es. «Già in contatto», «Non contattabile») restano.
/// </summary>
public sealed class RivalutaContattoPrincipale : IArricchimento
{
    public const string TipoJob = "azienda.rivaluta-contatto-principale";

    /// <summary>Qualifiche da cui si passa a «Da rivalutare» quando il principale cambia (confronto senza maiuscole).</summary>
    public static readonly IReadOnlySet<string> QualificheRivalutabili = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        Qualifica.DaValutare,
        Qualifica.ContattatoViaEmail,
        Qualifica.ContattatoViaLinkedIn,
    };

    public string Tipo => TipoJob;
    public EntitaTipo Entita => EntitaTipo.Azienda;
    public string Nome => "Rivaluta Contatto Principale";
    public string Descrizione =>
        "Riassegna il Contatto principale secondo l'ordine attuale dei Ruoli cercati, fra i Contatti attivi; se cambia, la Qualifica passa a «Da rivalutare».";
    public string Risorsa => Risorse.Locale;
    public double SecondiStimati => 1;

    /// <summary>Lavora solo sui dati già presenti e non richiede servizi esterni.</summary>
    public Task<string?> NonDisponibileAsync(IServiceProvider sp, CancellationToken ct) => Task.FromResult<string?>(null);

    /// <summary>
    /// Attivo per la regola: non disattivato, non uscito dall'azienda secondo la verifica d'impiego e senza cancellazione GDPR
    /// (ha chiesto di non essere ricontattato).
    /// </summary>
    public static bool ContattoAttivo(Contatto c) =>
        c.Attivo && c.StatoImpiego != StatiImpiego.Cambiato && c.CancellazioneGdprIl == null;

    public async Task<EsitoArricchimento> EseguiAsync(ContestoItem ctx, CancellationToken ct)
    {
        _ = await AiutiAzienda.AziendaAsync(ctx, ctx.EntitaId, ct);

        var contatti = await ctx.Db.Contatti.Where(c => c.AziendaId == ctx.EntitaId).ToListAsync(ct);
        var attivi = contatti.Where(ContattoAttivo).ToList();
        if (attivi.Count < 2)
            return EsitoArricchimento.Saltato("Meno di 2 Contatti attivi", EsitiItem.NessunaModifica);

        var ordine = await RuoliCercati.InOrdineAsync(ctx.Db, ct);
        var migliore = PrincipaleAzienda.Migliore(attivi, ordine);
        if (migliore is null)
            return EsitoArricchimento.Saltato("Nessun Contatto attivo rientra nei Ruoli cercati", EsitiItem.NessunaModifica);

        var attuale = contatti.FirstOrDefault(c => c.Principale);
        // Un principale disattivato o uscito dall'azienda non difende il posto: chiunque nei Ruoli lo supera.
        var prioritaAttuale = attuale is not null && ContattoAttivo(attuale)
            ? PrincipaleAzienda.Priorita(ordine, attuale.RuoloCercato)
            : int.MaxValue;
        var prioritaMigliore = PrincipaleAzienda.Priorita(ordine, migliore.RuoloCercato);
        // A parità di priorità resta l'attuale: due persone equivalenti non si scambiano a ogni giro.
        if (attuale is not null && (attuale.Id == migliore.Id || prioritaMigliore >= prioritaAttuale))
            return EsitoArricchimento.Saltato("Il principale è già il migliore secondo i Ruoli cercati", EsitiItem.GiaAggiornato);

        var entita = ctx.Services.GetRequiredService<EntitaService>();
        await using var tx = await ctx.Db.Database.BeginTransactionAsync(ct);
        await entita.ImpostaPrincipaleAsync(migliore, ct);

        var azienda = await ctx.Db.Aziende.Include(a => a.Qualifica).FirstAsync(a => a.Id == ctx.EntitaId, ct);
        var qualificaPrima = azienda.Qualifica?.Nome;
        string esitoQualifica;
        var qualificaCambiata = false;
        if (qualificaPrima is null || !QualificheRivalutabili.Contains(qualificaPrima))
            esitoQualifica = $"Qualifica invariata ({qualificaPrima ?? "nessuna"})";
        else if (await ctx.Db.Qualifiche.FirstOrDefaultAsync(q => q.Nome == Qualifica.DaRivalutare && q.Attiva, ct) is not { } nuova)
            esitoQualifica = $"Qualifica invariata: «{Qualifica.DaRivalutare}» non esiste o non è attiva";
        else
        {
            azienda.QualificaId = nuova.Id;
            azienda.Qualifica = nuova;
            await ctx.Db.SaveChangesAsync(ct);
            esitoQualifica = $"Qualifica {qualificaPrima} → {Qualifica.DaRivalutare}";
            qualificaCambiata = true;
        }
        await tx.CommitAsync(ct);

        var prima = attuale is null ? "nessuno" : attuale.NomeCompleto;
        return new EsitoArricchimento
        {
            Codice = EsitiItem.Elaborato,
            Riepilogo = $"Principale: {prima} → {migliore.NomeCompleto} ({migliore.RuoloCercato}, priorità {prioritaMigliore}) · {esitoQualifica}",
            Grezzo = new
            {
                PrincipalePrecedenteId = attuale?.Id,
                PrincipaleNuovoId = migliore.Id,
                Priorita = prioritaMigliore,
                QualificaPrecedente = qualificaPrima,
                QualificaCambiata = qualificaCambiata,
            },
        };
    }
}
