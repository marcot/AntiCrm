using AntiCrm.Api.Domain;
using AntiCrm.Enrichment.Email;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Features.Arricchimento;

/// <summary>email.verifica: verifica SMTP dell'email di un Contatto (verify_email, con guessing se rifiutata).</summary>
public sealed class VerificaEmail(EmailVerifier verifier) : IArricchimento
{
    public string Tipo => "email.verifica";
    public EntitaTipo Entita => EntitaTipo.Contatto;
    public string Nome => "Verifica email";
    public string Descrizione => "Controlla via SMTP (fino a RCPT TO, senza inviare nulla) se la casella esiste. Se è rifiutata prova le varianti del nome.";
    public string Risorsa => Risorse.Smtp;
    public double SecondiStimati => 8;
    public Task<string?> NonDisponibileAsync(IServiceProvider sp, CancellationToken ct) => Task.FromResult<string?>(null);

    public async Task<EsitoArricchimento> EseguiAsync(ContestoItem ctx, CancellationToken ct)
    {
        var c = await ctx.Db.Contatti.AsNoTracking().FirstOrDefaultAsync(x => x.Id == ctx.EntitaId, ct)
            ?? throw new ArricchimentoException(TipoErrore.NonTrovato, "Contatto inesistente");
        if (c.Email is null) return EsitoArricchimento.Saltato("Il contatto non ha un'email: usa \"Indovina email\"", EsitiItem.PrerequisitoMancante);
        var input = string.IsNullOrWhiteSpace(c.Cognome) ? c.Email : $"{c.Nome} {c.Cognome} <{c.Email}>";
        var proxyEmail = await ctx.Services.GetRequiredService<ImpostazioniArricchimento>().ProxyEmailPubbliciAsync(ct);
        EmailResult r;
        try
        {
            r = await verifier.VerifyAsync(input, ct: ct, usePublicProxies: proxyEmail);
        }
        catch (ProxyPoolValidationException ex)
        {
            throw new ArricchimentoException(TipoErrore.BloccoRisorsa, ex.Message, ex);
        }
        if (r.Error.StartsWith("risoluzione MX non riuscita"))
            throw new ArricchimentoException(TipoErrore.Transitorio, r.Error);
        // Una risposta SMTP temporanea (4xx, incluso il timeout quando il server non risponde al RCPT) è
        // transitoria: va ritentata dal worker come la risoluzione MX, non chiusa come «da confermare». Se
        // persiste oltre i tentativi, l'item finisce Fallito (errore), non DatoIncerto. Catch-all e unknown
        // genuini (risposte ambigue non-4xx) restano invece legittimamente «da confermare».
        if (r.GuessedEmail is null && r.SmtpClassName == SmtpClass.Temporary)
            throw new ArricchimentoException(TipoErrore.Transitorio,
                $"Verifica non conclusiva: il server di posta non ha risposto (temporary{(r.SmtpStatus is { Length: > 0 } ss ? $": {ss}" : "")})");

        var esito = new EsitoArricchimento
        {
            Codice = r.Skipped ? EsitiItem.DatoIncerto
                : r.GuessedEmail is not null ? EsitiItem.DatoDiverso
                : r.Esito switch
                {
                    "invalid" => EsitiItem.DatoDiverso,
                    "catch-all" or "unknown" => EsitiItem.DatoIncerto,
                    _ => EsitiItem.Elaborato,
                },
            Riepilogo = r.Skipped ? r.SkipReason : $"{r.Esito} · confidenza {r.Confidence}/100" + (r.GuessedEmail is null ? "" : $" · trovata {r.GuessedEmail}"),
            Grezzo = new
            {
                r.Email, Esito = r.Esito, r.Confidence, Classe = r.SmtpClassName, r.SmtpStatus, r.MxRecords, r.IsCatchall, r.IsRole, r.IsFree,
                r.IsDisposable, r.Warnings, r.GuessedEmail, Guessing = r.Guessing.Select(g => new { g.Email, g.Accepted }),
            },
            AggiornamentiDiretti = (db, _) =>
            {
                var t = db.Contatti.First(x => x.Id == c.Id);
                // Se il guessing ha trovato un altro indirizzo, l'esito riguarda quello: l'originale non è confermato.
                t.EsitoVerificaEmail = r.GuessedEmail is null ? r.Esito : "invalid";
                t.ConfidenzaEmail = r.GuessedEmail is null ? r.Confidence : Math.Min(r.Confidence, 20);
                t.EmailVerificataIl = DateTime.UtcNow;
            },
        };
        esito.Anomalia = r.Skipped ? null
            : r.GuessedEmail is not null ? $"L'email {c.Email} è stata rifiutata dal server; accettata invece {r.GuessedEmail}"
            : r.Esito == "invalid" ? $"L'email {c.Email} non risulta valida ({(r.Error.Length > 0 ? r.Error : r.SmtpClassName)})"
            : r.SmtpClassName == SmtpClass.ClientBlocked ? "Verifica non conclusiva: il server di posta blocca le verifiche da questo IP"
            : r.Esito == "unknown" ? $"Verifica non conclusiva ({r.SmtpClassName}{(r.SmtpStatus is { Length: > 0 } st ? $": {st}" : "")})"
            : r.Esito == "catch-all" ? "Il dominio accetta qualsiasi indirizzo (catch-all): l'esistenza della casella non è dimostrabile"
            : null;
        if (r.GuessedEmail is not null)
            esito.Proposte.Add(new PropostaNuova("email", r.GuessedEmail, r.Confidence,
                $"L'indirizzo {c.Email} è stato rifiutato dal server; {r.GuessedEmail} è stato accettato."));
        return esito;
    }
}

/// <summary>email.indovina: genera le varianti da nome, cognome e dominio dell'Azienda e le verifica (verify_email_candidates).</summary>
public sealed class IndovinaEmail(EmailVerifier verifier) : IArricchimento
{
    public string Tipo => "email.indovina";
    public EntitaTipo Entita => EntitaTipo.Contatto;
    public string Nome => "Indovina email";
    public string Descrizione => "Prova le 14 combinazioni di nome e cognome sul dominio dell'azienda e propone quella con la confidenza più alta.";
    public string Risorsa => Risorse.Smtp;
    public double SecondiStimati => 25;
    public Task<string?> NonDisponibileAsync(IServiceProvider sp, CancellationToken ct) => Task.FromResult<string?>(null);

    public static async Task<string?> DominioAziendaAsync(ContestoItem ctx, int aziendaId, CancellationToken ct)
    {
        var a = await ctx.Db.Aziende.AsNoTracking().Include(x => x.ChiaviEsterne).FirstAsync(x => x.Id == aziendaId, ct);
        if (ctx.Rif.Tipi.TryGetValue("dominio_sito", out var t) && a.ChiaviEsterne.FirstOrDefault(k => k.TipoId == t.Id) is { } k)
            return k.Valore;
        return string.IsNullOrWhiteSpace(a.Sito) ? null : EmailVerifier.HostDi(a.Sito);
    }

    /// <summary>Verifica le varianti nome/cognome sul dominio, rispettando la configurazione dei proxy: condivisa con «Email personale del referente».</summary>
    public static async Task<EmailCandidates> VerificaCandidatiAsync(EmailVerifier verifier, ContestoItem ctx, string nome, string cognome,
        string dominio, CancellationToken ct)
    {
        var proxyEmail = await ctx.Services.GetRequiredService<ImpostazioniArricchimento>().ProxyEmailPubbliciAsync(ct);
        try
        {
            return await verifier.VerifyCandidatesAsync(nome, cognome, dominio, ct: ct, usePublicProxies: proxyEmail);
        }
        catch (ProxyPoolValidationException ex)
        {
            throw new ArricchimentoException(TipoErrore.BloccoRisorsa, ex.Message, ex);
        }
    }

    /// <summary>Email che l'utente ha escluso dalle proposte future del Contatto («Escludi email»), normalizzate.</summary>
    public static async Task<HashSet<string>> EmailEscluseAsync(ContestoItem ctx, int contattoId, CancellationToken ct)
    {
        var valori = await ctx.Db.Proposte.AsNoTracking()
            .Where(p => p.Entita == EntitaTipo.Contatto && p.EntitaId == contattoId && p.Campo == "email"
                && p.Tipo == CampiSpeciali.TipoEsclusioneEmailManuale && p.Stato == StatoProposta.Rifiutata && p.ValoreProposto != null)
            .Select(p => p.ValoreProposto!).ToListAsync(ct);
        return valori.Select(v => v.Trim().ToLowerInvariant()).ToHashSet();
    }

    /// <summary>Toglie dall'esito le varianti escluse dall'utente, così la «migliore» è la prima non esclusa.</summary>
    public static EmailCandidates SenzaEscluse(EmailCandidates r, HashSet<string> escluse)
    {
        if (escluse.Count == 0) return r;
        var candidati = r.Candidates.Where(x => !escluse.Contains(x.Email.Trim().ToLowerInvariant())).ToList();
        var best = candidati.FirstOrDefault();
        return r with
        {
            Candidates = candidati,
            BestEmail = best is { Confidence: > 0 } ? best.Email : "",
            BestConfidence = best?.Confidence ?? 0,
        };
    }

    /// <summary>Riduce di 10 punti la confidenza del pattern cognome.nome, meno comune di nome.cognome.</summary>
    public static EmailCandidates DeclassaCognomeNome(EmailCandidates r, string nome, string cognome)
    {
        var pattern = $"{EmailRules.NormalizeName(cognome)}.{EmailRules.NormalizeName(nome)}@{r.Domain}";
        var candidati = r.Candidates
            .Select((c, i) => (Candidato: string.Equals(c.Email, pattern, StringComparison.OrdinalIgnoreCase)
                ? c with { Confidence = Math.Max(0, c.Confidence - 10) }
                : c, Ordine: i))
            .OrderByDescending(x => x.Candidato.Confidence)
            .ThenBy(x => x.Ordine)
            .Select(x => x.Candidato)
            .ToList();
        var migliore = candidati.FirstOrDefault();
        return r with
        {
            Candidates = candidati,
            BestEmail = migliore is { Confidence: > 0 } ? migliore.Email : "",
            BestConfidence = migliore?.Confidence ?? 0,
        };
    }

    public async Task<EsitoArricchimento> EseguiAsync(ContestoItem ctx, CancellationToken ct)
    {
        var c = await ctx.Db.Contatti.AsNoTracking().FirstOrDefaultAsync(x => x.Id == ctx.EntitaId, ct)
            ?? throw new ArricchimentoException(TipoErrore.NonTrovato, "Contatto inesistente");
        if (c.CancellazioneGdprIl is not null) return EsitoArricchimento.Saltato("Contatto cancellato su richiesta GDPR", EsitiItem.PrerequisitoMancante);
        // Lanciato da un Contatto che è diventato principale: solo se l'email è ancora vuota al momento dell'esecuzione.
        if (ctx.Job.Parametri == OrigineJob.PrincipaleAutomatico && !string.IsNullOrWhiteSpace(c.Email))
            return EsitoArricchimento.Saltato("Il contatto principale ha già un'email: nessuna ricerca automatica", EsitiItem.GiaAggiornato);
        if (c.Email is not null && c.EsitoVerificaEmail == "safe") return EsitoArricchimento.Saltato("Ha già un'email verificata", EsitiItem.GiaAggiornato);
        if (string.IsNullOrWhiteSpace(c.Cognome) || c.Nome.Contains('@')) return EsitoArricchimento.Saltato("Servono nome e cognome", EsitiItem.PrerequisitoMancante);
        var dominio = await DominioAziendaAsync(ctx, c.AziendaId, ct);
        if (dominio is null) return EsitoArricchimento.Saltato("L'azienda non ha un sito: impossibile ricavare il dominio", EsitiItem.PrerequisitoMancante);

        var verificate = await VerificaCandidatiAsync(verifier, ctx, c.Nome, c.Cognome, dominio, ct);
        var declassate = DeclassaCognomeNome(verificate, c.Nome, c.Cognome);
        var r = SenzaEscluse(declassate, await EmailEscluseAsync(ctx, c.Id, ct));
        var esito = new EsitoArricchimento
        {
            Codice = r.BestEmail.Length == 0 ? EsitiItem.NonTrovato
                : r.BestEmail != c.Email ? (r.CatchAll ? EsitiItem.DatoIncerto : EsitiItem.Elaborato)
                : null,
            Riepilogo = r.BestEmail.Length > 0 ? $"Migliore: {r.BestEmail} ({r.BestConfidence}/100){(r.CatchAll ? " · dominio catch-all" : "")}" : "Nessuna variante plausibile",
            Grezzo = r,
        };
        if (r.BestEmail.Length == 0)
            esito.Anomalia = r.Error is { Length: > 0 } ? $"Impossibile verificare le varianti: {r.Error}" : $"Nessuna variante accettata dal server di posta di {r.Domain}";
        else if (r.CatchAll)
            esito.Anomalia = $"Il dominio {r.Domain} accetta qualsiasi indirizzo: la variante proposta non è dimostrata";
        if (r.BestEmail.Length > 0 && r.BestEmail != c.Email)
        {
            var top = string.Join("; ", r.Candidates.Take(5).Select(x => $"{x.Email} {x.Confidence}"));
            esito.Proposte.Add(new PropostaNuova("email", r.BestEmail, r.BestConfidence,
                $"Varianti provate su {r.Domain}: {r.Tested}{(r.CatchAll ? " (catch-all: l'accettazione non prova l'esistenza)" : "")}. Migliori: {top}"));
        }
        return esito;
    }
}
