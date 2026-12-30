using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.BlackList;
using AntiCrm.Api.Features.Entita;
using AntiCrm.Enrichment.Email;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Features.Arricchimento;

/// <summary>
/// azienda.email-personale: se il Contatto principale dell'Azienda ha un'email generica (info@, contatti@…) cerca un
/// indirizzo personale con le stesse varianti di «Indovina email» e lo propone al suo posto. La generica sostituita
/// viene poi marcata come esclusa (ProposteService.ApplicaAsync), così gli altri arricchimenti non la riproporranno.
/// </summary>
public sealed class EmailPersonaleReferente(EmailVerifier verifier) : IArricchimento
{
    public const string TipoJob = "azienda.email-personale";

    public string Tipo => TipoJob;
    public EntitaTipo Entita => EntitaTipo.Azienda;
    public string Nome => "Email personale del referente";
    public string Descrizione => "Se il contatto principale ha un'email generica (info@, contatti@…) cerca via SMTP un indirizzo personale con nome e cognome e lo propone al suo posto. La generica sostituita viene esclusa. Se manca un principale lo identifica tra i contatti dell'azienda.";
    public string Risorsa => Risorse.Smtp;
    public double SecondiStimati => 25;
    public Task<string?> NonDisponibileAsync(IServiceProvider sp, CancellationToken ct) => Task.FromResult<string?>(null);

    public async Task<EsitoArricchimento> EseguiAsync(ContestoItem ctx, CancellationToken ct)
    {
        var aziendaId = ctx.EntitaId;
        if (!await ctx.Db.Aziende.AsNoTracking().AnyAsync(a => a.Id == aziendaId, ct))
            throw new ArricchimentoException(TipoErrore.NonTrovato, "Azienda inesistente");

        // 1. Il contatto principale: se manca lo si identifica tra i contatti dell'azienda, altrimenti manca il requisito.
        var principale = await ctx.Db.Contatti.FirstOrDefaultAsync(c => c.AziendaId == aziendaId && c.Principale, ct);
        string? identificato = null;
        if (principale is null)
        {
            // Impostare il principale scrive sull'Azienda: un record condiviso in sola lettura non si modifica da un job
            // (le proposte, invece, hanno già lo stesso controllo al momento dell'applicazione).
            if (!await PermessiModifica.PuoModificareAsync(ctx.Db, ctx.Services.GetRequiredService<IVisibilitaContext>(),
                    EntitaCondivisibili.Azienda, aziendaId, ct))
                return EsitoArricchimento.Saltato("Azienda condivisa in sola lettura: il contatto principale non si può impostare", EsitiItem.PrerequisitoMancante);
            var id = await ctx.Services.GetRequiredService<EntitaService>().IdentificaPrincipaleAsync(aziendaId, ct);
            if (id is null)
                return EsitoArricchimento.Saltato("Nessun contatto principale: l'azienda non ha contatti", EsitiItem.PrerequisitoMancante);
            principale = await ctx.Db.Contatti.FirstAsync(c => c.Id == id, ct);
            await ctx.Services.GetRequiredService<EntitaService>().ImpostaPrincipaleAsync(principale, ct);
            identificato = principale.NomeCompleto;
        }
        var prefisso = identificato is null ? "" : $"Principale identificato: {identificato}. ";

        // 2. Il worker controlla la contattabilità solo sui job di Contatto: qui il Contatto è un effetto dell'Azienda.
        if (principale.CancellazioneGdprIl is not null)
            return EsitoArricchimento.Saltato($"{prefisso}Il contatto principale è stato cancellato su richiesta GDPR", EsitiItem.PrerequisitoMancante);
        var contattabilita = await ctx.Services.GetRequiredService<ContattabilitaService>().ValutaContattoAsync(principale.Id, ct);
        if (contattabilita is { Contattabile: false })
            return EsitoArricchimento.Saltato($"{prefisso}Contatto bloccato: {contattabilita.Blocchi[0].Descrizione}", EsitiItem.PrerequisitoMancante);

        // 3. Solo chi ha un'email generica: vuota è compito di «Indovina email», già personale non serve nulla.
        if (string.IsNullOrWhiteSpace(principale.Email))
            return EsitoArricchimento.Saltato($"{prefisso}Il contatto principale non ha un'email: usa \"Indovina email\"", EsitiItem.PrerequisitoMancante);
        if (!EmailGenerica.Is(principale.Email))
            return EsitoArricchimento.Saltato($"{prefisso}L'email del contatto principale è già personale ({principale.Email})", EsitiItem.NessunaModifica);

        // 4. Prerequisiti dell'indovina.
        if (string.IsNullOrWhiteSpace(principale.Cognome) || principale.Nome.Contains('@'))
            return EsitoArricchimento.Saltato($"{prefisso}Servono nome e cognome del contatto principale", EsitiItem.PrerequisitoMancante);
        var dominio = await IndovinaEmail.DominioAziendaAsync(ctx, aziendaId, ct);
        if (dominio is null)
            return EsitoArricchimento.Saltato($"{prefisso}L'azienda non ha un sito: impossibile ricavare il dominio", EsitiItem.PrerequisitoMancante);

        // 5. Varianti verificate via SMTP. Contano solo quelle accettate dal server: una variante rifiutata ha comunque una
        // confidenza di partenza, ma sostituire una generica funzionante con un indirizzo che non esiste sarebbe un danno.
        // I candidati generici (es. «info» da un nome corto) non servono.
        var r = IndovinaEmail.SenzaEscluse(await IndovinaEmail.VerificaCandidatiAsync(verifier, ctx, principale.Nome, principale.Cognome, dominio, ct),
            await IndovinaEmail.EmailEscluseAsync(ctx, principale.Id, ct));
        var migliore = r.Candidates.Where(x => x.SmtpAccepted && !x.Skipped && x.Confidence > 0 && !EmailGenerica.Is(x.Email))
            .OrderByDescending(x => x.Confidence).FirstOrDefault();

        var esito = new EsitoArricchimento { Grezzo = r };
        if (migliore is null)
        {
            esito.Codice = EsitiItem.NonTrovato;
            esito.Riepilogo = $"{prefisso}Nessuna email personale trovata: resta {principale.Email}";
            esito.Anomalia = r.Error is { Length: > 0 }
                ? $"Impossibile verificare le varianti: {r.Error}"
                : $"Nessuna variante accettata dal server di posta di {r.Domain}";
            return esito;
        }

        esito.Codice = r.CatchAll ? EsitiItem.DatoIncerto : EsitiItem.Elaborato;
        esito.Riepilogo = $"{prefisso}Personale proposta: {migliore.Email} ({migliore.Confidence}/100) al posto di {principale.Email}"
            + (r.CatchAll ? " · dominio catch-all" : "");
        if (r.CatchAll)
            esito.Anomalia = $"Il dominio {r.Domain} accetta qualsiasi indirizzo: la variante proposta non è dimostrata";
        var dominioGenerica = principale.Email[(principale.Email.IndexOf('@') + 1)..];
        var evidenze = $"Sostituisce l'email generica {principale.Email}. Varianti provate su {r.Domain}: {r.Tested}"
            + (r.CatchAll ? " (catch-all: l'accettazione non prova l'esistenza)" : "")
            + (string.Equals(dominioGenerica, r.Domain, StringComparison.OrdinalIgnoreCase) ? "" : $". Attenzione: il dominio della generica ({dominioGenerica}) è diverso da quello dell'azienda ({r.Domain})")
            + $". Migliori: {string.Join("; ", r.Candidates.Where(x => x.SmtpAccepted && !EmailGenerica.Is(x.Email)).Take(5).Select(x => $"{x.Email} {x.Confidence}"))}";
        esito.Proposte.Add(new PropostaNuova("email", migliore.Email, migliore.Confidence, evidenze,
            EntitaTipo.Contatto, principale.Id, principale.Email));
        return esito;
    }
}
