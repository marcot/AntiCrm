namespace AntiCrm.Api.Features.SharePoint;

using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Arricchimento;
using AntiCrm.Api.Features.BlackList;
using AntiCrm.Api.Features.EmailTemplates;
using AntiCrm.Api.Features.Entita;
using Microsoft.EntityFrameworkCore;

/// <summary>Errore di business nella creazione di una bozza Outlook, con lo stato HTTP da restituire.</summary>
public sealed class BozzaOutlookException(int stato, string messaggio, string? dettagli = null, bool invioIncerto = false) : Exception(messaggio)
{
    public int Stato { get; } = stato;
    /// <summary>
    /// L'invio può essere partito anche se la risposta è un errore (rete caduta, timeout, 5xx dopo la richiesta): non va
    /// ritentato in automatico, altrimenti il destinatario rischia di ricevere due volte la stessa email.
    /// </summary>
    public bool InvioIncerto { get; } = invioIncerto;
    /// <summary>Dettaglio tecnico (codice Entra/Graph, request-id) da mostrare all'amministratore e scrivere nei log di sistema.</summary>
    public string? Dettagli { get; } = dettagli;
}

/// <summary>
/// Crea bozze Outlook, o invia direttamente, con l'account Office 365 dell'utente: rinnovo token, firma personale e
/// barriera della lista di esclusione. Condiviso fra endpoint utente, job massivi e assistente AI, così le strade non divergono.
/// </summary>
public sealed class BozzaOutlookService(Office365Store store, GraphClient graph, AppDbContext db,
    EmailAttivitaService attivita, MonitoraggioInviiOutlookService monitoraggio, ContattabilitaService contattabilita,
    EntitaService entita, RegistroArricchimenti arricchimenti, JobWorker worker, Office365Log log)
{
    /// <summary>Restituisce gli identificativi della bozza, che non viene mai inviata da questa operazione.</summary>
    public Task<BozzaOutlookResult> CreaAsync(string utenteId, CreaBozzaRequest r, CancellationToken ct) =>
        EseguiAsync(utenteId, r, invio: false, ct);

    /// <summary>
    /// Invia subito l'email dall'account Office 365 dell'utente: stessa composizione, firma, barriera della lista
    /// di esclusione e attività della bozza, ma con <c>sendMail</c>. Richiede l'invio abilitato dall'Admin e il permesso
    /// Mail.Send concesso al collegamento. Il risultato non ha identificativi: Graph non li restituisce.
    /// </summary>
    public Task<BozzaOutlookResult> InviaAsync(string utenteId, CreaBozzaRequest r, CancellationToken ct, int? jobInvioId = null) =>
        EseguiAsync(utenteId, r, invio: true, ct: ct, jobInvioId: jobInvioId);

    private async Task<BozzaOutlookResult> EseguiAsync(string utenteId, CreaBozzaRequest r, bool invio, CancellationToken ct,
        int? jobInvioId = null)
    {
        var cfg = await store.ConfigAsync(ct);
        if (!cfg.Attiva) throw new BozzaOutlookException(StatusCodes.Status501NotImplemented, "La configurazione email Office 365 non è abilitata",
            $"Impostazione «{Office365Store.KeyConfig}» con attiva=false");
        if (invio && !cfg.InvioDiretto)
            throw new BozzaOutlookException(StatusCodes.Status501NotImplemented, "L'invio diretto delle email non è abilitato dall'amministratore",
                $"Impostazione «{Office365Store.KeyConfig}» con invioDiretto=false");

        var refreshToken = await store.TokenAsync(utenteId, ct);
        if (refreshToken is null)
            throw new BozzaOutlookException(StatusCodes.Status401Unauthorized, "Non hai collegato il tuo account Office 365",
                "Nessun refresh token salvato o non decifrabile (chiavi Data Protection cambiate?)");

        var profilo = await store.StatoUtenteAsync(utenteId, ct);
        if (profilo.AccountEmail is null)
            throw new BozzaOutlookException(StatusCodes.Status401Unauthorized, "Account Office 365 non trovato", "Email dell'account Microsoft non salvata: ricollega l'account");

        var composizione = await ComponiAsync(utenteId, r, invio, ct);
        var (destinatario, oggetto, bodyHtml, bodyText, templateVersion, contattoId, aziendaId) = composizione;
        if (invio && string.IsNullOrWhiteSpace(oggetto))
            throw new BozzaOutlookException(StatusCodes.Status400BadRequest, "L'oggetto è obbligatorio per inviare l'email");
        var richiestaAttivita = r with { A = destinatario, Oggetto = oggetto, ContattoId = contattoId, AziendaId = aziendaId };
        var attivitaId = await attivita.IniziaAsync(utenteId, richiestaAttivita, bodyHtml, bodyText, templateVersion, ct);
        try
        {
            var segreto = await store.SegretoAsync(ct);
            if (segreto is null)
                throw new BozzaOutlookException(StatusCodes.Status501NotImplemented, "Il segreto dell'app Outlook non è configurato",
                    $"Impostazione «{Office365Store.KeySecret}» assente o non decifrabile");
            // Il refresh token può ruotare: si conserva quello nuovo, mentre l'access token resta solo nella richiesta a Graph.
            // Per l'invio si chiede anche Mail.Send: se l'account è stato collegato prima che l'invio fosse abilitato, Entra rifiuta.
            var risposta = await graph.RinnovaMailAsync(cfg.TenantId!, cfg.ClientId!, segreto, refreshToken, ct,
                invio ? GraphClient.ScopeMailInvio : GraphClient.ScopeMail);
            await store.SalvaCredenzialiAsync(utenteId, profilo.Login ?? profilo.AccountEmail ?? "",
                risposta.RefreshToken ?? refreshToken, ct);
            refreshToken = risposta.AccessToken;
        }
        catch (TokenException ex)
        {
            // Per l'invio un rifiuto può voler dire solo «Mail.Send non concesso»: le credenziali restano, così le bozze funzionano ancora.
            var errore = ex.Transitorio ? "Microsoft non è raggiungibile: riprova tra poco"
                : invio ? "L'account Microsoft non autorizza l'invio: ricollega l'account da Impostazioni del profilo › Office 365"
                : "L'accesso Microsoft non è più valido: ricollega l'account";
            if (!ex.Transitorio && !invio) await store.CancellaCredenzialiAsync(utenteId, ct);
            await attivita.EsitoAsync(attivitaId, "Errore", null, errore, ct);
            throw new BozzaOutlookException(
                ex.Transitorio ? StatusCodes.Status502BadGateway : StatusCodes.Status401Unauthorized,
                errore, $"codice={ex.Codice}; transitorio={ex.Transitorio}; scope={(invio ? "invio" : "bozza")}; descrizione={(string.IsNullOrEmpty(ex.Message) ? "-" : ex.Message)}");
        }
        catch (BozzaOutlookException ex)
        {
            await attivita.EsitoAsync(attivitaId, "Errore", null, ex.Message, ct);
            throw;
        }

        try
        {
            BozzaOutlookResult esito;
            if (invio)
            {
                await graph.InviaMailAsync(refreshToken, destinatario, oggetto, bodyHtml, ct);
                // L'email è partita: da qui nessun errore deve risalire, o il job la ritenterebbe e la invierebbe di nuovo.
                try
                {
                    await attivita.EsitoAsync(attivitaId, EmailAttivitaService.StatoInviata, null, null, ct, canaleInvio: "Outlook");
                }
                catch (Exception ex)
                {
                    await log.ScriviAsync(Office365Log.Errore, "office365.invio.registrazione-errore",
                        "Email inviata, ma la registrazione dell'esito in AntiCRM è fallita", ex.ToString(), utenteId: utenteId, ct: CancellationToken.None);
                }
                try
                {
                    await monitoraggio.AccodaAsync(utenteId, contattoId, destinatario, oggetto, DateTime.UtcNow, attivitaId,
                        CancellationToken.None, jobInvioId);
                }
                catch (Exception ex)
                {
                    await log.ScriviAsync(Office365Log.Errore, "office365.invio.monitoraggio-errore",
                        "Email inviata, ma il monitoraggio della consegna non è stato accodato", ex.ToString(), utenteId: utenteId, ct: CancellationToken.None);
                }
                return new BozzaOutlookResult("", "") with { QualificaAggiornata = await ImpostaQualificaAsync(utenteId, aziendaId, invio, CancellationToken.None) };
            }
            else
            {
                esito = await graph.CreaBozzaAsync(refreshToken, destinatario, oggetto, bodyHtml, ct);
                await attivita.EsitoAsync(attivitaId, EmailAttivitaService.StatoBozza, esito, null, ct);
            }
            var qualificaAggiornata = await ImpostaQualificaAsync(utenteId, aziendaId, invio, ct);
            return esito with { QualificaAggiornata = qualificaAggiornata };
        }
        catch (GraphException ex) when (ex.Stato == StatusCodes.Status403Forbidden)
        {
            await attivita.EsitoAsync(attivitaId, "Errore", null, ex.Message, ct);
            throw invio
                ? new BozzaOutlookException(StatusCodes.Status403Forbidden,
                    "Microsoft ha rifiutato l'invio: la casella non consente di inviare o manca il permesso Mail.Send", ex.Dettagli)
                : new BozzaOutlookException(StatusCodes.Status403Forbidden,
                    "Destinatario non contattabile: barriera lista di esclusione", ex.Dettagli);
        }
        catch (GraphException ex) when (invio && (ex.Stato == 0 || ex.Stato >= 500))
        {
            // Rete caduta, timeout o errore del server dopo aver spedito la richiesta: Exchange può averla già accettata.
            const string errore = "Esito dell'invio incerto: controlla in Posta inviata prima di riprovare";
            await attivita.EsitoAsync(attivitaId, "Errore", null, errore, ct);
            throw new BozzaOutlookException(StatusCodes.Status502BadGateway, errore, $"{ex.Dettagli}; messaggio={ex.Message}", invioIncerto: true);
        }
        catch (Exception ex) when (ex is GraphException or BozzaOutlookException)
        {
            await attivita.EsitoAsync(attivitaId, "Errore", null, ex.Message, ct);
            if (ex is BozzaOutlookException bozza) throw;
            var graphError = (GraphException)ex;
            throw new BozzaOutlookException(graphError.NonAutorizzato ? StatusCodes.Status401Unauthorized : StatusCodes.Status502BadGateway,
                $"Microsoft Graph ha risposto con un errore ({graphError.Dettagli})", $"{graphError.Dettagli}; messaggio={graphError.Message}");
        }
    }

    /// <summary>
    /// Graph ha confermato l'operazione. Bozza: l'Azienda passa a «Creata la bozza email» solo se è ancora «Da valutare».
    /// Invio: imposta sempre «Contattato via email», qualunque sia la qualifica attuale.
    /// Un errore qui non deve far fallire l'operazione (la mail esiste già in Outlook): si scrive nei log di sistema.
    /// </summary>
    private async Task<bool> ImpostaQualificaAsync(string utenteId, int? aziendaId, bool invio, CancellationToken ct)
    {
        if (aziendaId is null) return false;
        var destinazione = invio ? Qualifica.ContattatoViaEmail : Qualifica.BozzaEmailCreata;
        var operazione = invio ? "l'invio dell'email" : "la creazione della bozza";
        try
        {
            for (var tentativo = 0; tentativo < 2; tentativo++)
            {
                var azienda = await db.Aziende.Include(x => x.Qualifica).FirstOrDefaultAsync(x => x.Id == aziendaId, ct);
                if (azienda is null) return false;
                var attuale = azienda.Qualifica?.Nome;
                var ammessa = invio || attuale == Qualifica.DaValutare;
                if (!ammessa) return false;
                var nuova = await db.Qualifiche.FirstOrDefaultAsync(x => x.Nome == destinazione, ct);
                if (nuova is null)
                {
                    await log.ScriviAsync(Office365Log.Avviso, invio ? "office365.invio.qualifica-mancante" : "office365.bozza.qualifica-mancante",
                        $"Qualifica «{destinazione}» non trovata: lo stato dell'azienda non è stato aggiornato",
                        $"aziendaId={aziendaId}", utenteId: utenteId, ct: ct);
                    return false;
                }
                azienda.QualificaId = nuova.Id;
                azienda.Qualifica = nuova;
                try { await db.SaveChangesAsync(ct); }
                catch (DbUpdateConcurrencyException ex)
                {
                    // Modificata da altri nel frattempo: si rilegge e si rivaluta lo stato.
                    foreach (var voce in ex.Entries) await voce.ReloadAsync(ct);
                    continue;
                }
                await log.ScriviAsync(Office365Log.Informazione, invio ? "office365.invio.qualifica-aggiornata" : "office365.bozza.qualifica-aggiornata",
                    $"Azienda passata da «{attuale}» a «{destinazione}» dopo {operazione}",
                    $"aziendaId={aziendaId}", utenteId: utenteId, ct: ct);
                return true;
            }
            return false;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await log.ScriviAsync(Office365Log.Errore, invio ? "office365.invio.qualifica-errore" : "office365.bozza.qualifica-errore",
                $"{(invio ? "Email inviata" : "Bozza creata")}, ma l'aggiornamento dello stato dell'azienda è fallito", ex.ToString(), utenteId: utenteId, ct: ct);
            return false;
        }
    }

    private async Task<(string Destinatario, string Oggetto, string Html, string Text, int? TemplateVersion, int? ContattoId, int? AziendaId)> ComponiAsync(
        string userId, CreaBozzaRequest request, bool invio, CancellationToken ct)
    {
        var contatto = request.ContattoId is { } contactId
            ? await db.Contatti.AsNoTracking().FirstOrDefaultAsync(x => x.Id == contactId, ct)
            : null;
        if (contatto is null && !string.IsNullOrWhiteSpace(request.A))
        {
            var email = request.A.Trim().ToLowerInvariant();
            contatto = await db.Contatti.AsNoTracking().FirstOrDefaultAsync(x => x.Email != null && x.Email.ToLower() == email, ct);
        }
        var azienda = request.AziendaId is { } companyId
            ? await db.Aziende.AsNoTracking().FirstOrDefaultAsync(x => x.Id == companyId, ct)
            : contatto is null ? null : await db.Aziende.AsNoTracking().FirstOrDefaultAsync(x => x.Id == contatto.AziendaId, ct);
        var destinatario = string.IsNullOrWhiteSpace(request.A) ? contatto?.Email : request.A;
        if (string.IsNullOrWhiteSpace(destinatario)) throw new BozzaOutlookException(StatusCodes.Status400BadRequest, "Il destinatario è obbligatorio");
        if (contatto is null) throw new BozzaOutlookException(StatusCodes.Status400BadRequest, invio
            ? "Puoi inviare email solo a contatti presenti in AntiCRM" : "Puoi creare bozze solo verso contatti presenti in AntiCRM");
        if (request.AziendaId is { } requestedCompany && requestedCompany != contatto.AziendaId)
            throw new BozzaOutlookException(StatusCodes.Status400BadRequest, "Il contatto non appartiene all'azienda indicata");
        var emailNormalizzata = KeyNormalizer.Email(destinatario);
        if (emailNormalizzata is null || !ValoriCampo.EmailValida(emailNormalizzata))
        {
            var emailContatto = KeyNormalizer.Email(contatto.Email);
            var esclusa = emailContatto is not null && string.Equals(emailContatto, emailNormalizzata, StringComparison.OrdinalIgnoreCase)
                && !ValoriCampo.EmailValida(emailContatto)
                && await EscludiEmailMalformataEIndovinaAsync(contatto.Id, userId, emailContatto, ct);
            var dettaglio = esclusa
                ? "Email con formato non valido: esclusa dal contatto e arricchimento «Indovina Email» accodato o già in corso"
                : "Il destinatario non ha un formato email valido";
            throw new BozzaOutlookException(StatusCodes.Status400BadRequest, dettaglio);
        }
        destinatario = emailNormalizzata;
        // Indirizzo, Contatto e Azienda (P.IVA): un'azienda esclusa non riceve bozze nemmeno se la singola email non è elencata.
        var esitoContattabilita = await contattabilita.ValutaDestinatarioAsync(destinatario, contatto.Id, ct);
        if (!esitoContattabilita.Contattabile)
            throw new BozzaOutlookException(StatusCodes.Status403Forbidden, $"Destinatario non contattabile: {esitoContattabilita.Blocchi[0].Descrizione}");
        var template = request.TemplateId is { } id
            ? await db.ModelliEmailPersonali.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.UtenteId == userId && x.Attivo, ct)
            : TemplateEmailService.Seleziona(await db.ModelliEmailPersonali.AsNoTracking().Where(x => x.UtenteId == userId).ToListAsync(ct), azienda?.TipoAzienda);
        if (request.TemplateId is not null && template is null)
            throw new BozzaOutlookException(StatusCodes.Status404NotFound, "Template email non trovato");
        var nomeNormalizzato = NormalizzaNomePersona(contatto?.Nome);
        var cognomeNormalizzato = NormalizzaNomePersona(contatto?.Cognome);
        var valori = new Dictionary<string, string?>
        {
            ["nome"] = nomeNormalizzato, ["cognome"] = cognomeNormalizzato, ["azienda"] = azienda?.RagioneSociale,
            ["email"] = destinatario, ["contact.firstName"] = nomeNormalizzato, ["contact.lastName"] = cognomeNormalizzato,
            ["company.name"] = azienda?.RagioneSociale,
        };
        var interpolato = TemplateEmailService.Interpola(
            string.IsNullOrWhiteSpace(request.Body) ? EmailHtmlNormalizer.RimuoviContenitoreLegacy(template?.CorpoHtml ?? "") : request.Body, valori);
        var firma = await store.FirmaAsync(userId, ct);
        var html = string.IsNullOrWhiteSpace(firma) ? interpolato.Html : $"{interpolato.Html}<br>{firma}";
        var text = string.IsNullOrWhiteSpace(firma) ? interpolato.Text : $"{interpolato.Text}\n{firma}";
        var oggetto = TemplateEmailService.Interpola(
            string.IsNullOrWhiteSpace(request.Oggetto) ? template?.Oggetto ?? "" : request.Oggetto, valori).Text;
        var contattoFinale = contatto!;
        return (destinatario.Trim(), oggetto.Trim(), html, text, template?.Version, contattoFinale.Id, azienda?.Id ?? contattoFinale.AziendaId);
    }

    /// <summary>
    /// Esclude l'indirizzo ancora presente sul Contatto e accoda «Indovina email» nella stessa transazione, evitando
    /// di sovrascrivere un indirizzo corretto nel frattempo o di duplicare un arricchimento già attivo.
    /// </summary>
    private async Task<bool> EscludiEmailMalformataEIndovinaAsync(int contattoId, string utenteId, string emailMalformata,
        CancellationToken ct)
    {
        var indovinaEmail = arricchimenti.Trova(OrigineJob.TipoIndovinaEmail)
            ?? throw new InvalidOperationException("Arricchimento «Indovina Email» non registrato");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var contatto = await db.Contatti.FirstOrDefaultAsync(c => c.Id == contattoId, ct);
        var emailAttuale = KeyNormalizer.Email(contatto?.Email);
        if (contatto is null || contatto.CancellazioneGdprIl is not null || emailAttuale is null
            || !string.Equals(emailAttuale, emailMalformata, StringComparison.OrdinalIgnoreCase)
            || ValoriCampo.EmailValida(emailAttuale))
            return false;

        await entita.EscludiEmailAsync(contatto, utenteId, ct,
            "Formato email non valido: esclusa automaticamente prima della creazione della bozza o dell'invio Outlook");
        await db.SaveChangesAsync(ct);

        var giaInCoda = await db.JobItems.AnyAsync(i => i.EntitaId == contatto.Id && i.Job!.Tipo == OrigineJob.TipoIndovinaEmail
            && (i.Job.Stato == StatoJob.InCoda || i.Job.Stato == StatoJob.InCorso || i.Job.Stato == StatoJob.InPausa)
            && (i.Stato == StatoItem.InCoda || i.Stato == StatoItem.InCorso), ct);
        var avviato = giaInCoda;
        if (!giaInCoda)
        {
            await ArricchimentoEndpoints.CreaJobAsync(db, indovinaEmail, [contatto.Id], utenteId,
                "Indovina email dopo esclusione per formato non valido", null, OrigineJob.EmailEsclusaAutomatico, ct);
            avviato = true;
        }

        await tx.CommitAsync(ct);
        db.ChangeTracker.Clear();
        if (!giaInCoda) worker.Sveglia();
        return avviato;
    }

    /// <summary>
    /// Normalizza un nome o cognome: solo l'iniziale di ogni parola in maiuscolo, il resto in minuscolo
    /// ("MARIO rossi" → "Mario Rossi"; "anna-maria" → "Anna-Maria"; "DELL'ORTO" → "Dell'Orto"). Spazi multipli ridotti a uno.
    /// </summary>
    public static string? NormalizzaNomePersona(string? valore)
    {
        if (string.IsNullOrWhiteSpace(valore)) return valore;
        var testo = string.Join(' ', valore.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var risultato = new System.Text.StringBuilder(testo.Length);
        var inizioParola = true;
        foreach (var ch in testo)
        {
            risultato.Append(inizioParola ? char.ToUpperInvariant(ch) : char.ToLowerInvariant(ch));
            inizioParola = ch is ' ' or '-' or '\'' or '’';
        }
        return risultato.ToString();
    }
}
