using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Entita;
using AntiCrm.Api.Features.SharePoint;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Features.Arricchimento;

/// <summary>Parametri persistiti per un invio Outlook in attesa del rapporto di consegna.</summary>
public sealed record ParametriMonitorConsegnaOutlook(string Destinatario, string Oggetto, DateTime InviataIl, int? AttivitaId, string? UtenteId = null);

/// <summary>Dati minimi di un'attività email inviata da aggiungere a un job di controllo massivo.</summary>
public sealed record EmailOutlookDaControllare(int ContattoId, int AttivitaId, string Destinatario, string Oggetto, DateTime InviataIl);

/// <summary>Risultato dell'accodamento massivo, con il numero di attività già monitorate.</summary>
public sealed record EsitoAccodamentoControlliOutlook(int? JobId, int Accodate, int GiaInCorso);

/// <summary>Cooldown persistente condiviso tra le istanze per le richieste Outlook della stessa casella.</summary>
internal static class PausaCasellaOutlook
{
    private const string Prefisso = "outlook.graph.pause.";

    public static async Task<bool> AttivaAsync(AppDbContext db, string utenteId, DateTime ora, CancellationToken ct)
    {
        var valore = await db.Impostazioni.AsNoTracking().Where(i => i.Chiave == Chiave(utenteId))
            .Select(i => i.Valore).FirstOrDefaultAsync(ct);
        return DateTime.TryParse(valore, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var riprendiIl)
            && riprendiIl > ora;
    }

    public static async Task ImpostaAsync(AppDbContext db, string utenteId, DateTime riprendiIl, CancellationToken ct)
    {
        var chiave = Chiave(utenteId);
        var valore = riprendiIl.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
        var riga = await db.Impostazioni.FindAsync([chiave], ct);
        if (riga is not null)
        {
            if (DateTime.TryParse(riga.Valore, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var esistente)
                && esistente > riprendiIl) return;
            riga.Valore = valore;
            await db.SaveChangesAsync(ct);
            return;
        }

        db.Impostazioni.Add(new Impostazione { Chiave = chiave, Valore = valore });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException)
        {
            // Due istanze possono osservare contemporaneamente che la chiave non esiste ancora.
            db.ChangeTracker.Clear();
            var aggiornate = await db.Impostazioni.Where(i => i.Chiave == chiave)
                .ExecuteUpdateAsync(u => u.SetProperty(i => i.Valore, valore), ct);
            if (aggiornate == 0) throw;
        }
    }

    private static string Chiave(string utenteId) => $"{Prefisso}{utenteId}";
}

/// <summary>Accoda il monitoraggio asincrono dopo che Microsoft Graph ha accettato l'invio.</summary>
public sealed class MonitoraggioInviiOutlookService(AppDbContext db, JobWorker worker, ILogger<MonitoraggioInviiOutlookService> logger)
{
    /// <summary>Accoda in un unico job i controlli email non già attivi e collega il job a ogni attività.</summary>
    /// <param name="utenteId">Utente Outlook proprietario della casella da controllare.</param>
    /// <param name="email">Attività inviate appartenenti a quella casella.</param>
    /// <param name="ct">Token di annullamento della richiesta.</param>
    /// <returns>Job creato, email accodate e attività che avevano già un controllo attivo.</returns>
    public async Task<EsitoAccodamentoControlliOutlook> AccodaMassaAsync(string utenteId,
        IReadOnlyCollection<EmailOutlookDaControllare> email, CancellationToken ct)
    {
        if (email.Count == 0) return new(null, 0, 0);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var ids = email.Select(x => x.AttivitaId).Distinct().ToList();
        var attivita = await db.RecordOggetto.Where(r => ids.Contains(r.Id)).ToDictionaryAsync(r => r.Id, ct);
        var jobIds = attivita.Values.Select(r =>
        {
            var campi = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(r.CustomFields) ?? [];
            return campi.TryGetValue("monitorConsegnaJobId", out var valore) && valore.TryGetInt32(out var jobId) ? jobId : 0;
        }).Where(x => x > 0).Distinct().ToList();
        List<int> attivi = jobIds.Count == 0 ? [] : await db.Jobs.AsNoTracking()
            .Where(j => jobIds.Contains(j.Id) && j.Tipo == OrigineJob.TipoMonitorConsegnaOutlook &&
                (j.Stato == StatoJob.InCoda || j.Stato == StatoJob.InCorso || j.Stato == StatoJob.InPausa))
            .Select(j => j.Id).ToListAsync(ct);
        var daAccodare = email.Where(x => attivita.TryGetValue(x.AttivitaId, out var r) && !JobAttivo(r, attivi)).ToList();
        var giaInCorso = email.Count - daAccodare.Count;
        if (daAccodare.Count == 0) return new(null, 0, giaInCorso);

        var job = new Job
        {
            Tipo = OrigineJob.TipoMonitorConsegnaOutlook, Entita = EntitaTipo.Contatto, Stato = StatoJob.InCoda,
            Totale = daAccodare.Count, UtenteId = utenteId, CreatoIl = DateTime.UtcNow,
            Descrizione = $"Controlla la consegna di {daAccodare.Count} email inviate da Outlook",
        };
        db.Jobs.Add(job);
        await db.SaveChangesAsync(ct);
        foreach (var emailDaControllare in daAccodare)
        {
            db.JobItems.Add(new JobItem
            {
                JobId = job.Id, EntitaId = emailDaControllare.ContattoId, Stato = StatoItem.InCoda,
                Parametri = JsonSerializer.Serialize(new ParametriMonitorConsegnaOutlook(emailDaControllare.Destinatario,
                    emailDaControllare.Oggetto, emailDaControllare.InviataIl, emailDaControllare.AttivitaId), ProposteService.Json),
            });
            if (attivita.TryGetValue(emailDaControllare.AttivitaId, out var record))
            {
                var campi = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(record.CustomFields) ?? [];
                campi["monitorConsegnaJobId"] = JsonSerializer.SerializeToElement(job.Id);
                record.CustomFields = JsonSerializer.Serialize(campi);
            }
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        db.ChangeTracker.Clear();
        worker.Sveglia();
        logger.LogInformation("Accodato il monitoraggio Outlook per {Conteggio} attività nel job {JobId}", daAccodare.Count, job.Id);
        return new(job.Id, daAccodare.Count, giaInCorso);
    }

    /// <summary>Accoda o riusa il controllo di una singola email dopo l'invio diretto da Outlook.</summary>
    /// <param name="utenteId">Utente Outlook proprietario della casella da controllare.</param>
    /// <param name="contattoId">Contatto collegato all'email; se manca non viene creato un job.</param>
    /// <param name="destinatario">Indirizzo a cui è stata inviata l'email.</param>
    /// <param name="oggetto">Oggetto da confrontare con i rapporti di mancata consegna.</param>
    /// <param name="inviataIl">Data e ora dell'invio.</param>
    /// <param name="attivitaId">Attività da collegare al monitoraggio.</param>
    /// <param name="ct">Token di annullamento della richiesta.</param>
    /// <param name="jobInvioId">Job di invio massivo, se il controllo ne dipende.</param>
    /// <returns>Id del job di monitoraggio oppure zero se l'email non ha un contatto collegato.</returns>
    public async Task<int> AccodaAsync(string utenteId, int? contattoId, string destinatario, string oggetto, DateTime inviataIl,
        int? attivitaId, CancellationToken ct, int? jobInvioId = null)
    {
        if (contattoId is null) return 0;
        var parametri = JsonSerializer.Serialize(new ParametriMonitorConsegnaOutlook(destinatario, oggetto, inviataIl, attivitaId, utenteId), ProposteService.Json);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var attivita = attivitaId is { } idAttivita
            ? await db.RecordOggetto.FirstOrDefaultAsync(r => r.Id == idAttivita, ct)
            : null;
        if (attivita is not null)
        {
            var campiAttivita = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(attivita.CustomFields) ?? [];
            if (campiAttivita.TryGetValue("monitorConsegnaJobId", out var jobIdSalvato) && jobIdSalvato.TryGetInt32(out var jobIdAttivo) &&
                await db.Jobs.AsNoTracking().AnyAsync(j => j.Id == jobIdAttivo && j.Tipo == OrigineJob.TipoMonitorConsegnaOutlook &&
                    (j.Stato == StatoJob.InCoda || j.Stato == StatoJob.InCorso || j.Stato == StatoJob.InPausa), ct))
                return jobIdAttivo;
        }
        var job = jobInvioId is { } invioMassivoId
            ? await db.Jobs.Where(j => j.Tipo == OrigineJob.TipoMonitorConsegnaOutlook && j.DopoJobId == invioMassivoId
                    && j.UtenteId == utenteId && (j.Stato == StatoJob.InCoda || j.Stato == StatoJob.InCorso || j.Stato == StatoJob.InPausa))
                .OrderByDescending(j => j.Id).FirstOrDefaultAsync(ct)
            : null;
        if (job is null)
        {
            job = new Job
            {
                Tipo = OrigineJob.TipoMonitorConsegnaOutlook, Entita = EntitaTipo.Contatto, Stato = StatoJob.InCoda, Totale = 1,
                UtenteId = utenteId, CreatoIl = DateTime.UtcNow, Parametri = parametri, DopoJobId = jobInvioId,
                Descrizione = jobInvioId is null ? $"Controlla la consegna dell'email a {destinatario}" : "Controlla la consegna delle email inviate da Outlook",
            };
            db.Jobs.Add(job);
            await db.SaveChangesAsync(ct);
        }
        else
        {
            job.Totale++;
            job.Descrizione = $"Controlla la consegna di {job.Totale} email inviate da Outlook";
            await db.SaveChangesAsync(ct);
        }
        // I parametri vanno sull'item: in un invio massivo il job è condiviso e ogni email ha destinatario, oggetto e ora propri.
        db.JobItems.Add(new JobItem { JobId = job.Id, EntitaId = contattoId.Value, Stato = StatoItem.InCoda, Parametri = parametri });
        if (attivita is not null)
        {
            var campi = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(attivita.CustomFields) ?? [];
            campi["monitorConsegnaJobId"] = JsonSerializer.SerializeToElement(job.Id);
            attivita.CustomFields = JsonSerializer.Serialize(campi);
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        db.ChangeTracker.Clear();
        worker.Sveglia();
        logger.LogInformation("Accodato il monitoraggio Outlook per il contatto {ContattoId}, job {JobId} (invio massivo {InvioJobId})",
            contattoId, job.Id, jobInvioId);
        return job.Id;
    }

    /// <summary>Verifica se l'ultimo job associato all'attività è ancora in coda, in esecuzione o in pausa.</summary>
    private static bool JobAttivo(RecordOggetto attivita, IReadOnlyCollection<int> jobAttivi)
    {
        var campi = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(attivita.CustomFields) ?? [];
        return campi.TryGetValue("monitorConsegnaJobId", out var valore) && valore.TryGetInt32(out var jobId) && jobAttivi.Contains(jobId);
    }
}

/// <summary>Monitora Posta in arrivo e cartelle «Errori» per la durata configurata e gestisce gli NDR associati all'invio.</summary>
public sealed class MonitorConsegnaOutlook : IArricchimento
{
    private static readonly Regex CodiceErrore = new(@"\b[45]\.\d{1,3}\.\d{1,3}\b", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex Html = new("<[^>]+>", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>Ogni quanti minuti il monitor rilegge la casella; l'ultimo controllo cade comunque alla scadenza.</summary>
    public const int IntervalloControlloMinuti = 5;

    public const string TipoJob = OrigineJob.TipoMonitorConsegnaOutlook;
    public string Tipo => TipoJob;
    public EntitaTipo Entita => EntitaTipo.Contatto;
    public string Nome => "Controlla consegna Outlook";
    public string Descrizione => "Monitora gli errori di consegna dell'email inviata da Outlook per la durata configurata dall'amministratore (default un'ora).";
    public string Risorsa => Risorse.Graph;
    public double SecondiStimati => 2;
    public Task<string?> NonDisponibileAsync(IServiceProvider sp, CancellationToken ct) => Task.FromResult<string?>(null);

    public async Task<EsitoArricchimento> EseguiAsync(ContestoItem ctx, CancellationToken ct)
    {
        // Prima i parametri dell'item; quelli del job valgono solo per gli item accodati prima che esistessario.
        var p = LeggiParametri(ctx.ParametriItem) ?? LeggiParametri(ctx.Job.Parametri);
        if (p is null || KeyNormalizer.Email(p.Destinatario) is not { } email)
            throw new ArricchimentoException(TipoErrore.NonValido, "Parametri del monitoraggio Outlook mancanti o non validi");

        var contatto = await ctx.Db.Contatti.AsNoTracking().Where(c => c.Id == ctx.EntitaId)
            .Select(c => new { c.Id, c.AziendaId, c.CancellazioneGdprIl }).FirstOrDefaultAsync(ct);
        if (contatto is null) return EsitoArricchimento.Saltato("Il contatto non esiste più", EsitiItem.NonTrovato);
        if (contatto.CancellazioneGdprIl is not null)
            return EsitoArricchimento.Saltato("Contatto cancellato su richiesta GDPR", EsitiItem.PrerequisitoMancante);
        var minutiMonitor = await ctx.Services.GetRequiredService<ImpostazioniArricchimento>().MonitorInvioOutlookMinutiAsync(ct);
        var durataMonitor = TimeSpan.FromMinutes(minutiMonitor);
        var intervalloControllo = TimeSpan.FromMinutes(IntervalloControlloMinuti);

        var utenteInvioId = p.UtenteId ?? ctx.Job.UtenteId;
        var store = ctx.Services.GetRequiredService<Office365Store>();
        var config = await store.ConfigAsync(ct);
        var token = await store.TokenAsync(utenteInvioId, ct);
        var segreto = await store.SegretoAsync(ct);
        if (!config.Attiva || config.TenantId is null || config.ClientId is null || token is null || segreto is null)
            throw new ArricchimentoException(TipoErrore.NonValido, "Account Office 365 non disponibile per controllare la Posta in arrivo");

        var profilo = await store.StatoUtenteAsync(utenteInvioId, ct);
        RispostaToken risposta;
        try
        {
            risposta = await ctx.Services.GetRequiredService<GraphClient>().RinnovaMailAsync(
                config.TenantId, config.ClientId, segreto, token, ct, GraphClient.ScopeMailInvio);
        }
        catch (TokenException ex)
        {
            throw new ArricchimentoException(ex.Transitorio ? TipoErrore.Transitorio : TipoErrore.NonValido,
                $"Impossibile accedere alla casella Outlook: {ex.Message}", ex);
        }
        await store.SalvaCredenzialiAsync(utenteInvioId, profilo.Login ?? "", risposta.RefreshToken ?? token, ct);

        var graph = ctx.Services.GetRequiredService<GraphClient>();
        MessaggioOutlook? ndr = null;
        var testo = "";
        var rapporto = "";
        try
        {
            var messaggi = await graph.MessaggiPostaConsegnaAsync(utenteInvioId,
                ctx.Job.Id.ToString(CultureInfo.InvariantCulture), risposta.AccessToken, p.InviataIl.AddMinutes(-1), ct);
            foreach (var m in messaggi.Where(m => m.RicevutoIl >= p.InviataIl.AddMinutes(-1) && SembraNdr(m)))
            {
                var corpo = CorpoTesto(m.Corpo);
                // Nell'allegato possono trovarsi destinatario, oggetto e codice d'errore anche quando
                // il corpo esterno contiene già l'indirizzo del destinatario.
                var allegato = m.ConAllegati ? await graph.TestoAllegatiAsync(risposta.AccessToken, m.Id, ct) : "";
                if (allegato.Length > 0) corpo = $"{corpo} {CorpoTesto(allegato)}".Trim();
                if (!corpo.Contains(email, StringComparison.OrdinalIgnoreCase) &&
                    !allegato.Contains(email, StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.IsNullOrWhiteSpace(p.Oggetto) && !m.Oggetto.Contains(p.Oggetto, StringComparison.OrdinalIgnoreCase)
                    && !corpo.Contains(p.Oggetto, StringComparison.OrdinalIgnoreCase)
                    && !allegato.Contains(p.Oggetto, StringComparison.OrdinalIgnoreCase)) continue;
                ndr = m;
                testo = corpo;
                rapporto = allegato;
                break;
            }
        }
        catch (GraphException ex)
        {
            if (ex.Stato == 404 && ex.Codice.Equals("ErrorItemNotFound", StringComparison.OrdinalIgnoreCase))
                return new EsitoArricchimento
                {
                    Riepilogo = "Rapporto Outlook spostato durante il controllo; verifica riprogrammata",
                    RiprovaIl = DateTime.UtcNow.Add(intervalloControllo),
                };
            if (ex.Stato == 429)
            {
                var attesa = ex.RiprovaDopo is { } suggerita && suggerita > TimeSpan.Zero
                    ? suggerita : TimeSpan.FromMinutes(1);
                var prossimoControllo = DateTime.UtcNow.Add(attesa);
                await PausaCasellaOutlook.ImpostaAsync(ctx.Db, utenteInvioId, prossimoControllo, ct);
                ctx.Services.GetRequiredService<ILogger<MonitorConsegnaOutlook>>().LogWarning(
                    "Microsoft Graph ha limitato la casella Outlook {UtenteId}; controlli in pausa fino a {RipresaIl} ({Dettagli})",
                    utenteInvioId, prossimoControllo, ex.Dettagli);
                return new EsitoArricchimento
                {
                    Riepilogo = "Outlook ha limitato temporaneamente l'accesso alla casella; controllo riprogrammato",
                    RiprovaIl = prossimoControllo,
                };
            }
            throw new ArricchimentoException(ex.Transitoria ? TipoErrore.Transitorio : TipoErrore.NonValido,
                $"Impossibile leggere la Posta in arrivo Outlook ({ex.Dettagli})", ex);
        }

        if (ndr is null)
        {
            var scadenza = p.InviataIl + durataMonitor;
            var adesso = DateTime.UtcNow;
            if (adesso < scadenza)
                return new EsitoArricchimento
                {
                    Riepilogo = "In attesa di un rapporto di mancata consegna",
                    RiprovaIl = adesso.Add(intervalloControllo) < scadenza ? adesso.Add(intervalloControllo) : scadenza,
                };
            await MarcaConsegnaControllataAsync(ctx.Db, p.AttivitaId, ct);
            return new EsitoArricchimento { Codice = EsitiItem.Elaborato, Riepilogo = $"Nessun errore di consegna rilevato entro {DurataLeggibile(minutiMonitor)}" };
        }

        try
        {
            await graph.SegnaMessaggioComeLettoAsync(risposta.AccessToken, ndr.Id, ct);
            if (!ndr.InErrori)
                await graph.SpostaMessaggioInErroriAsync(risposta.AccessToken, ndr.Id, ct);
        }
        catch (GraphException ex)
        {
            if (ex.Stato == 404 && ex.Codice.Equals("ErrorItemNotFound", StringComparison.OrdinalIgnoreCase))
                return new EsitoArricchimento
                {
                    Riepilogo = "Rapporto Outlook spostato durante il controllo; verifica riprogrammata",
                    RiprovaIl = DateTime.UtcNow.Add(intervalloControllo),
                };
            throw new ArricchimentoException(ex.Transitoria ? TipoErrore.Transitorio : TipoErrore.NonValido,
                $"Impossibile marcare come letto il rapporto di mancata consegna Outlook ({ex.Dettagli})", ex);
        }

        var interpretazione = InterpretaNdr(testo, rapporto, email);
        var dettaglio = DettaglioNdr(ndr, testo, interpretazione.Codice, email);
        await AggiornaAttivitaAsync(ctx.Db, p.AttivitaId, dettaglio, ct);
        if (interpretazione.Codice.StartsWith("5.", StringComparison.Ordinal))
        {
            await MancataConsegnaOutlook.GestisciCasellaInesistenteAsync(ctx.Db, ctx.Services, ctx.EntitaId, utenteInvioId, email, dettaglio, ct);
            return new EsitoArricchimento
            {
                Codice = EsitiItem.DatoDiverso,
                Riepilogo = $"Errore SMTP {interpretazione.Codice}: email esclusa ({email}).",
                Anomalia = dettaglio,
                Grezzo = new { p.Destinatario, ndr.Oggetto, ndr.Mittente, interpretazione.Codice, interpretazione.Categoria, Errore = dettaglio },
            };
        }

        var esito = new EsitoArricchimento
        {
            Codice = EsitiItem.DatoIncerto,
            Riepilogo = $"{interpretazione.Descrizione}: {email}",
            Anomalia = dettaglio,
            Grezzo = new { p.Destinatario, ndr.Oggetto, ndr.Mittente, interpretazione.Codice, interpretazione.Categoria, Errore = dettaglio },
        };
        await MancataConsegnaOutlook.RiportaADaValutareAsync(ctx.Db, contatto.AziendaId, ct);
        if (interpretazione.Categoria == "da_revisionare")
            esito.Proposte.Add(new PropostaNuova(CampiSpeciali.MancataConsegnaEmail, dettaglio, 0,
                $"Outlook ha segnalato un errore di consegna per {email}. Applicando la proposta confermi la mancata consegna: l'email viene esclusa e l'azienda torna a «Da valutare» se era «Contattato via email»."));
        return esito;
    }

    private static ParametriMonitorConsegnaOutlook? LeggiParametri(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<ParametriMonitorConsegnaOutlook>(json, ProposteService.Json); }
        catch (JsonException) { return null; }
    }

    private static bool SembraNdr(MessaggioOutlook m)
    {
        var mittente = m.Mittente.ToLowerInvariant();
        var oggetto = m.Oggetto.ToLowerInvariant();
        return mittente.Contains("postmaster", StringComparison.Ordinal) || mittente.Contains("mailer-daemon", StringComparison.Ordinal)
            || oggetto.Contains("undeliver", StringComparison.Ordinal) || oggetto.Contains("delivery status", StringComparison.Ordinal)
            || oggetto.Contains("delivery failure", StringComparison.Ordinal) || oggetto.Contains("non-delivery", StringComparison.Ordinal)
            || oggetto.Contains("mancata consegna", StringComparison.Ordinal) || oggetto.Contains("non recapit", StringComparison.Ordinal)
            || oggetto.Contains("errore di recapito", StringComparison.Ordinal);
    }

    private static string CorpoTesto(string corpo) => WebUtility.HtmlDecode(Html.Replace(corpo, " ")).Replace('\r', ' ').Replace('\n', ' ').Trim();

    private static string DurataLeggibile(int minuti) => minuti % 60 == 0
        ? $"{minuti / 60} {(minuti == 60 ? "ora" : "ore")}" : $"{minuti} minuti";

    private sealed record EsitoNdr(string Categoria, string Descrizione, string Codice, bool CasellaInesistente = false);

    /// <summary>Interpreta il codice e la diagnostica del destinatario, senza confondere problemi del mittente con indirizzi inesistenti.</summary>
    private static EsitoNdr InterpretaNdr(string testo, string rapporto, string email)
    {
        var diagnostica = DiagnosticaDestinatario(rapporto, email) ??
            (rapporto.Contains("Final-Recipient:", StringComparison.OrdinalIgnoreCase) ? "" : testo);
        var stato = Regex.Match(diagnostica, @"\bStatus:\s*([45]\.\d{1,3}\.\d{1,3})\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var codice = stato.Success ? stato.Groups[1].Value : CodiceErrore.Match(diagnostica).Value;
        if (diagnostica.Length == 0) return new("da_revisionare", "Rapporto senza diagnostica del destinatario", "");
        if (codice.StartsWith("4.", StringComparison.Ordinal)) return new("temporaneo", "Errore temporaneo di consegna", codice);
        if (Regex.IsMatch(diagnostica, @"\b[45]\.2\.2\b|mailbox (?:is )?full|quota (?:exceeded|limit)|casella piena",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return new("casella_piena", "Casella piena o limite di ricezione", codice);
        var indirizzoSconosciuto = Regex.IsMatch(diagnostica,
            @"recipient(?: address)? (?:not found|does not exist|doesn't exist|unknown)|recipientnotfound|mailbox (?:was )?not found|mailbox does not exist|(?:email account|email address) (?:that you tried to reach )?(?:does not exist|could not be found)|no such (?:user|mailbox)|user unknown|unknown (?:user|recipient)|address not found|(?:wasn't|was not) found at|casella (?:di posta )?(?:inesistente|non trovata)|destinatario non trovato|indirizzo (?:del )?destinatario sconosciuto|non (?:è|e') stato trovato in",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        // Gli header del messaggio originale possono contenere SPF/DKIM/DMARC anche quando il destinatario è inesistente.
        // Codice definitivo o diagnostica esplicita della casella hanno quindi precedenza sui segnali generici di policy.
        var codiceCasella = codice is "5.1.1" or "5.1.10"
            || (codice == "5.5.0" && diagnostica.Contains("mailbox unavailable", StringComparison.OrdinalIgnoreCase)
                && (email.EndsWith("@hotmail.com", StringComparison.OrdinalIgnoreCase)
                    || email.EndsWith("@outlook.com", StringComparison.OrdinalIgnoreCase)))
            || (codice == "5.4.1" && diagnostica.Contains("Recipient address rejected: Access denied", StringComparison.OrdinalIgnoreCase));
        if (indirizzoSconosciuto || codiceCasella)
            return new("casella_inesistente", "Casella non trovata", codice, true);
        if (codice.StartsWith("5.7.", StringComparison.Ordinal) || Regex.IsMatch(diagnostica,
            @"\b(?:SPF|DKIM|DMARC)\b|spam|sender (?:denied|blocked)|policy (?:violation|rejection)|delivery not authorized",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            return new("blocco", "Consegna bloccata da autorizzazione o policy", codice);
        if (Regex.IsMatch(diagnostica, @"relay access denied|unable to relay|routing loop|message expired|cannot connect|connection refused",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            return new("instradamento", "Problema di instradamento o del server destinatario", codice);
        // 5.4.1 da solo può indicare relay/DNS; senza una diagnostica esplicita resta da revisionare.
        return new("da_revisionare", "Errore di consegna da revisionare", codice);
    }

    /// <summary>RFC 3464: le righe Final-Recipient, Action, Status e Diagnostic-Code sono specifiche del destinatario.</summary>
    private static string? DiagnosticaDestinatario(string rapporto, string email)
    {
        if (string.IsNullOrWhiteSpace(rapporto)) return null;
        var righe = rapporto.ReplaceLineEndings("\n").Split('\n');
        for (var i = 0; i < righe.Length; i++)
        {
            if (!righe[i].StartsWith("Final-Recipient:", StringComparison.OrdinalIgnoreCase) ||
                !righe[i].Contains(email, StringComparison.OrdinalIgnoreCase)) continue;
            var parti = new List<string>();
            for (var j = i; j < righe.Length && !string.IsNullOrWhiteSpace(righe[j]) &&
                 !righe[j].StartsWith("--", StringComparison.Ordinal); j++) parti.Add(righe[j]);
            return string.Join(" ", parti);
        }
        return null;
    }

    private static string DettaglioNdr(MessaggioOutlook m, string testo, string codice, string email)
    {
        var dettaglio = $"{email} · {m.Oggetto}{(codice.Length == 0 ? "" : $" · codice {codice}")}: {testo}";
        return dettaglio.Length > 4000 ? dettaglio[..4000] : dettaglio;
    }

    private static async Task AggiornaAttivitaAsync(AppDbContext db, int? attivitaId, string dettaglio, CancellationToken ct)
    {
        if (attivitaId is null) return;
        var attivita = await db.RecordOggetto.FirstOrDefaultAsync(x => x.Id == attivitaId, ct);
        if (attivita is null) return;
        var campi = JsonSerializer.Deserialize<Dictionary<string, object?>>(attivita.CustomFields) ?? [];
        campi["stato"] = EmailAttivitaService.StatoMancataConsegna;
        campi["erroreConsegna"] = dettaglio;
        campi["consegnaControllata"] = true;
        attivita.CustomFields = JsonSerializer.Serialize(campi);
        await db.SaveChangesAsync(ct);
    }

    private static async Task MarcaConsegnaControllataAsync(AppDbContext db, int? attivitaId, CancellationToken ct)
    {
        if (attivitaId is null) return;
        var attivita = await db.RecordOggetto.FirstOrDefaultAsync(x => x.Id == attivitaId, ct);
        if (attivita is null) return;
        var campi = JsonSerializer.Deserialize<Dictionary<string, object?>>(attivita.CustomFields) ?? [];
        campi["consegnaControllata"] = true;
        attivita.CustomFields = JsonSerializer.Serialize(campi);
        await db.SaveChangesAsync(ct);
    }
}

/// <summary>
/// Cosa succede quando un'email inviata da Outlook risulta non consegnabile: lo usano il monitor, se riconosce da solo
/// la casella inesistente, e l'applicazione della proposta «mancata consegna» confermata da un utente.
/// </summary>
public static class MancataConsegnaOutlook
{
    /// <summary>
    /// Esclude l'email dal contatto (o, se nel frattempo è cambiata, la registra come esclusa), riporta l'azienda da
    /// «Contattato via email» a «Da valutare» e, se il contatto resta senza email, accoda «Indovina email».
    /// </summary>
    public static async Task GestisciCasellaInesistenteAsync(AppDbContext db, IServiceProvider services, int contattoId, string utenteId,
        string email, string dettaglio, CancellationToken ct)
    {
        var contatto = await db.Contatti.FirstOrDefaultAsync(c => c.Id == contattoId, ct);
        if (contatto is null || contatto.CancellazioneGdprIl is not null) return;
        var attuale = KeyNormalizer.Email(contatto.Email);
        if (attuale == email)
        {
            await services.GetRequiredService<EntitaService>().EscludiEmailAsync(contatto, utenteId, ct);
            await db.SaveChangesAsync(ct);
        }
        else if (!await db.Proposte.AnyAsync(p => p.Entita == EntitaTipo.Contatto && p.EntitaId == contatto.Id
                     && p.Tipo == CampiSpeciali.TipoEsclusioneEmailManuale && p.Campo == "email" && p.ValoreProposto == email
                     && p.Stato == StatoProposta.Rifiutata, ct))
        {
            db.Proposte.Add(new Proposta
            {
                Entita = EntitaTipo.Contatto, EntitaId = contatto.Id, AziendaId = contatto.AziendaId,
                Tipo = CampiSpeciali.TipoEsclusioneEmailManuale, Campo = "email", ValoreAttuale = email, ValoreProposto = email,
                Confidenza = 0, Evidenze = $"Email non recapitabile: {dettaglio}", Stato = StatoProposta.Rifiutata,
                CreataIl = DateTime.UtcNow, DecisaIl = DateTime.UtcNow, DecisaDa = utenteId,
            });
            await db.SaveChangesAsync(ct);
        }

        await RiportaADaValutareAsync(db, contatto.AziendaId, ct);

        if (contatto.Email is not null) return;
        var giaInCoda = await db.JobItems.AnyAsync(i => i.EntitaId == contatto.Id && i.Job!.Tipo == OrigineJob.TipoIndovinaEmail
            && (i.Job.Stato == StatoJob.InCoda || i.Job.Stato == StatoJob.InCorso || i.Job.Stato == StatoJob.InPausa)
            && (i.Stato == StatoItem.InCoda || i.Stato == StatoItem.InCorso), ct);
        if (giaInCoda) return;
        var indovina = services.GetRequiredService<RegistroArricchimenti>().Trova(OrigineJob.TipoIndovinaEmail);
        if (indovina is null) return;
        await ArricchimentoEndpoints.CreaJobAsync(db, indovina, [contatto.Id], utenteId,
            "Indovina email dopo mancata consegna Outlook", null, OrigineJob.EmailEsclusaAutomatico, ct);
        services.GetRequiredService<JobWorker>().Sveglia();
    }

    /// <summary>
    /// Riporta a «Da valutare» solo le aziende qualificate automaticamente come «Contattato via email»:
    /// se l'email non è arrivata, il contatto non c'è stato. Le altre qualifiche (es. «Già in contatto»,
    /// impostata a mano dopo l'invio) restano come sono.
    /// </summary>
    public static async Task RiportaADaValutareAsync(AppDbContext db, int aziendaId, CancellationToken ct)
    {
        var azienda = await db.Aziende.Include(a => a.Qualifica).FirstOrDefaultAsync(a => a.Id == aziendaId, ct);
        if (azienda?.Qualifica?.Nome != Qualifica.ContattatoViaEmail) return;
        var daValutare = await db.Qualifiche.FirstOrDefaultAsync(q => q.Nome == Qualifica.DaValutare, ct);
        if (daValutare is null) return;
        azienda.QualificaId = daValutare.Id;
        azienda.Qualifica = daValutare;
        await db.SaveChangesAsync(ct);
    }
}
