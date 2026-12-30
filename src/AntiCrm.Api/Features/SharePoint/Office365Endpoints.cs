using System.Collections.Concurrent;
using System.Text.Json;
using AntiCrm.Api.Features.Arricchimento;
using AntiCrm.Api.Features.Entita;
using AntiCrm.Api.Features.Query;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.EmailTemplates;
using AntiCrm.Api.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.SharePoint;

/// <summary>Accessi in corso per l'email: lo stato di ogni «Accedi con Office.com» (PKCE) vive pochi minuti in memoria.</summary>
public sealed class AccessiEmailInCorso
{
    private readonly ConcurrentDictionary<string, (string Verifier, string UserId, string Scope, DateTime Creato)> _stati = new();

    public string Apri(string verifier, string userId, string scope)
    {
        foreach (var vecchio in _stati.Where(x => DateTime.UtcNow - x.Value.Creato > TimeSpan.FromMinutes(15)).Select(x => x.Key))
            _stati.TryRemove(vecchio, out _);
        while (_stati.Count >= 50 && _stati.OrderBy(x => x.Value.Creato).Select(x => x.Key).FirstOrDefault() is { } piuVecchio)
            _stati.TryRemove(piuVecchio, out _);
        var state = GraphClient.Base64Url(System.Security.Cryptography.RandomNumberGenerator.GetBytes(24));
        _stati[state] = (verifier, userId, scope, DateTime.UtcNow);
        return state;
    }

    public (string Verifier, string UserId, string Scope)? Chiudi(string state) =>
        _stati.TryRemove(state, out var v) && DateTime.UtcNow - v.Creato < TimeSpan.FromMinutes(15) ? (v.Verifier, v.UserId, v.Scope) : null;
}

public static class Office365Endpoints
{
    /// <summary>Lunghezza massima della firma HTML (caratteri).</summary>
    public const int LimiteFirma = 10_000;

    public const string PercorsoCallback = "/api/integrazioni/email/callback";

    private static string RedirectUri(AppSettings settings) => settings.AppBaseUrl.TrimEnd('/') + PercorsoCallback;

    /// <summary>Traduce un errore di Microsoft in un messaggio per l'Admin o l'utente.</summary>
    private static IResult DaErrore(Exception ex) => ex switch
    {
        GraphException g when g.NonAutorizzato => Results.Json(new { message = "L'accesso Microsoft non è valido: ricollega l'account" },
            statusCode: StatusCodes.Status401Unauthorized),
        GraphException g when g.Vietato => Results.Json(new { message = "L'account collegato non ha il permesso per questa operazione" },
            statusCode: StatusCodes.Status403Forbidden),
        GraphException g => Results.Json(new { message = $"Microsoft Graph ha risposto con un errore ({g.Dettagli})" },
            statusCode: StatusCodes.Status502BadGateway),
        TokenException t when t.Transitorio => Results.Json(new { message = "Microsoft non è raggiungibile: riprova tra poco" },
            statusCode: StatusCodes.Status502BadGateway),
        TokenException => Results.Json(new { message = "L'accesso Microsoft non è più valido: ricollega l'account" },
            statusCode: StatusCodes.Status401Unauthorized),
        _ => throw ex,
    };

    private static IResult ErroreConfig =>
        Results.Json(new { message = "La configurazione email Office 365 non è abilitata" }, statusCode: StatusCodes.Status501NotImplemented);

    public static void MapOffice365(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/admin/email").RequireAuthorization(p => p.RequireRole(Ruoli.Admin));
        var u = app.MapGroup("/api/email").RequireAuthorization();

        // ---- Admin: configurazione

        g.MapGet("", async (Office365Store store, AppSettings settings, CancellationToken ct) =>
        {
            var cfg = await store.ConfigAsync(ct);
            // L'URI è quello da registrare nell'app Entra: diverso da quello di SharePoint.
            return Results.Ok(new { cfg.Attiva, cfg.TenantId, cfg.ClientId, cfg.InvioDiretto, segretoImpostato = await store.SegretoImpostatoAsync(ct), redirectUri = RedirectUri(settings) });
        });

        g.MapPut("", async (HttpContext ctx, ConfigOffice365Request r, Office365Store store, Office365Log log, CancellationToken ct) =>
        {
            var cfg = new ConfigOffice365(r.Attiva, r.TenantId?.Trim(), r.ClientId?.Trim(), r.InvioDiretto);
            var err = Office365Store.ValidaConfig(cfg);
            if (err is not null)
            {
                await log.ScriviAsync(Office365Log.Avviso, "office365.config.rifiutata", $"Configurazione Outlook rifiutata: {err}",
                    $"attiva={r.Attiva}; tenantId={cfg.TenantId ?? "-"}; clientId={cfg.ClientId ?? "-"}", ctx: ctx, ct: ct);
                return Results.BadRequest(new { message = err });
            }
            var segretoNuovo = r.Segreto is not null && r.Segreto.Trim().Length > 0;
            if (segretoNuovo)
                await store.SalvaSegretoAsync(r.Segreto, ct);
            if (r.Attiva && !await store.SegretoImpostatoAsync(ct))
            {
                await log.ScriviAsync(Office365Log.Avviso, "office365.config.rifiutata", "Configurazione Outlook rifiutata: segreto client mancante o illeggibile",
                    $"attiva=true; tenantId={cfg.TenantId}; clientId={cfg.ClientId}; segretoInviato={segretoNuovo}", ctx: ctx, ct: ct);
                return Results.BadRequest(new { message = "Inserisci il segreto dell'app Outlook" });
            }
            await store.SalvaConfigAsync(cfg, ct);
            await log.ScriviAsync(Office365Log.Informazione, cfg.Attiva ? "office365.config.abilitata" : "office365.config.disabilitata",
                cfg.Attiva ? "Integrazione Outlook abilitata dall'amministratore" : "Integrazione Outlook disabilitata dall'amministratore",
                $"tenantId={cfg.TenantId ?? "-"}; clientId={cfg.ClientId ?? "-"}; invioDiretto={cfg.InvioDiretto}; segretoAggiornato={segretoNuovo}", ctx: ctx, ct: ct);
            return Results.NoContent();
        });

        // ---- Admin: stato account Office 365 (per SharePoint)

        g.MapGet("/account", async (Office365Store store, CancellationToken ct) =>
        {
            var cfg = await store.ConfigAsync(ct);
            return Results.Ok(new { cfg.Attiva, cfg.TenantId, cfg.ClientId });
        });

        // ---- Utente: avvia «Accedi con Office.com»

        u.MapPost("/accedi", async (
            HttpContext ctx,
            Office365Store store,
            AccessiEmailInCorso accessi,
            AppSettings settings,
            Office365Log log,
            CancellationToken ct) =>
        {
            var cfg = await store.ConfigAsync(ct);
            if (!cfg.Attiva || cfg.TenantId is null || cfg.ClientId is null || !await store.SegretoImpostatoAsync(ct))
            {
                var motivi = await store.DiagnosticaAsync(ctx.User.Id(), ct);
                await log.ScriviAsync(Office365Log.Errore, "office365.accesso.config-non-valida", "Avvio accesso Microsoft impossibile: configurazione incompleta",
                    string.Join("\n", motivi.Where(m => m.Codice.StartsWith("config.")).Select(m => $"[{m.Codice}] {m.Dettagli}")), ctx: ctx, ct: ct);
                return ErroreConfig;
            }

            var (verifier, challenge) = GraphClient.Pkce();
            var state = accessi.Apri(verifier, ctx.User.Id(), cfg.ScopeCollegamento);
            var url = GraphClient.UrlAutorizzazioneMail(
                cfg.TenantId, cfg.ClientId, RedirectUri(settings), state, challenge, cfg.ScopeCollegamento);
            await log.ScriviAsync(Office365Log.Informazione, "office365.accesso.avviato", "Avviato l'accesso Microsoft per le bozze Outlook",
                $"tenantId={cfg.TenantId}; clientId={cfg.ClientId}; redirectUri={RedirectUri(settings)}; scope={cfg.ScopeCollegamento}", ctx: ctx, ct: ct);
            return Results.Ok(new { url });
        });

        // ---- Utente: stato e scollegamento

        u.MapGet("", async (HttpContext ctx, Office365Store store, Office365Log log, CancellationToken ct) =>
        {
            var cfg = await store.ConfigAsync(ct);
            var stato = await store.StatoUtenteAsync(ctx.User.Id(), ct);
            var segretoImpostato = await store.SegretoImpostatoAsync(ct);
            var motivi = await store.DiagnosticaAsync(ctx.User.Id(), ct);
            await log.DiagnosiAsync(ctx.User.Id(), motivi, ctx, ct);
            return Results.Ok(new
            {
                collegato = stato.Collegato,
                login = stato.Login,
                firma = await store.FirmaAsync(ctx.User.Id(), ct),
                emailConfigurata = cfg.Attiva && cfg.TenantId is not null && cfg.ClientId is not null && segretoImpostato,
                abilitata = motivi.Count == 0,
                // L'Admin consente l'invio diretto; serve aver collegato l'account dopo l'abilitazione (Mail.Send).
                invioDiretto = cfg.InvioDiretto,
                motivi,
            });
        });

        u.MapDelete("/account", async (HttpContext ctx, Office365Store store, Office365Log log, CancellationToken ct) =>
        {
            await store.CancellaCredenzialiAsync(ctx.User.Id(), ct);
            await log.ScriviAsync(Office365Log.Informazione, "office365.account.scollegato", "Account Microsoft scollegato dall'utente", ctx: ctx, ct: ct);
            return Results.NoContent();
        });

        // ---- Utente: bozza email

        u.MapPost("/bozza", async (
            HttpContext ctx,
            BozzaOutlookService bozze,
            Office365Log log,
            [FromBody] CreaBozzaRequest r,
            CancellationToken ct) =>
        {
            try
            {
                var bozza = await bozze.CreaAsync(ctx.User.Id(), r, ct);
                await log.ScriviAsync(Office365Log.Informazione, "office365.bozza.creata", "Bozza Outlook creata",
                    $"messageId={bozza.MessageId}; contattoId={r.ContattoId?.ToString() ?? "-"}", ctx: ctx, ct: ct);
                return Results.Ok(new { webUrl = bozza.WebUrl, messageId = bozza.MessageId, qualificaAggiornata = bozza.QualificaAggiornata });
            }
            catch (BozzaOutlookException ex)
            {
                await log.ScriviAsync(ex.Stato >= 500 ? Office365Log.Errore : Office365Log.Avviso, "office365.bozza.fallita",
                    $"Creazione bozza Outlook fallita: {ex.Message}", $"HTTP {ex.Stato}; {ex.Dettagli ?? "-"}; contattoId={r.ContattoId?.ToString() ?? "-"}",
                    ctx: ctx, ct: ct);
                return Results.Json(new { message = ex.Message, dettagli = ex.Dettagli }, statusCode: ex.Stato);
            }
        });

        // ---- Utente: invio diretto

        u.MapPost("/invia", async (
            HttpContext ctx,
            BozzaOutlookService bozze,
            Office365Log log,
            [FromBody] CreaBozzaRequest r,
            CancellationToken ct) =>
        {
            try
            {
                var esito = await bozze.InviaAsync(ctx.User.Id(), r, ct);
                await log.ScriviAsync(Office365Log.Informazione, "office365.invio.riuscito", "Email inviata da Outlook",
                    $"contattoId={r.ContattoId?.ToString() ?? "-"}; qualificaAggiornata={esito.QualificaAggiornata}", ctx: ctx, ct: ct);
                return Results.Ok(new { inviata = true, qualificaAggiornata = esito.QualificaAggiornata });
            }
            catch (BozzaOutlookException ex)
            {
                await log.ScriviAsync(ex.Stato >= 500 ? Office365Log.Errore : Office365Log.Avviso, "office365.invio.fallito",
                    $"Invio email da Outlook fallito: {ex.Message}", $"HTTP {ex.Stato}; {ex.Dettagli ?? "-"}; contattoId={r.ContattoId?.ToString() ?? "-"}",
                    ctx: ctx, ct: ct);
                return Results.Json(new { message = ex.Message, dettagli = ex.Dettagli }, statusCode: ex.Stato);
            }
        });

        // ---- Utente: programma il controllo di consegna su un'email inviata da Outlook

        u.MapPost("/attivita/{id:int}/controlla-consegna", async (
            int id, HttpContext ctx, AppDbContext db, MonitoraggioInviiOutlookService monitoraggio, CancellationToken ct) =>
        {
            var tipoAttivita = await db.OggettiCustom.AsNoTracking()
                .Where(x => x.Codice == "attivita" && x.Attivo).Select(x => (int?)x.Id).FirstOrDefaultAsync(ct);
            if (tipoAttivita is null) return Errore.NotFound();
            var attivita = await db.RecordOggetto.FirstOrDefaultAsync(x => x.OggettoCustomId == tipoAttivita && x.Id == id, ct);
            if (attivita is null) return Errore.NotFound();
            if (attivita.ProprietarioId is { } proprietario && proprietario != ctx.User.Id() && !ctx.User.IsAdmin())
                return Errore.Forbidden("Solo il proprietario dell'attività può controllare la propria casella Outlook");

            var campi = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(attivita.CustomFields) ?? [];
            string? Testo(string chiave) => campi.TryGetValue(chiave, out var valore) && valore.ValueKind == JsonValueKind.String
                ? valore.GetString() : null;
            var stato = Testo("stato");
            if (!string.Equals(Testo("tipo"), "Email", StringComparison.OrdinalIgnoreCase) ||
                stato is not (EmailAttivitaService.StatoInviata or EmailAttivitaService.StatoBozza or EmailAttivitaService.StatoMancataConsegna))
                return Errore.Bad("Il controllo della consegna è disponibile solo per le email inviate, in Outlook o già segnate come mancata consegna");

            var destinatario = KeyNormalizer.Email(Testo("destinatario"));
            if (destinatario is null) return Errore.Bad("L'attività non contiene un indirizzo email valido");
            var contattoId = await db.RelazioniOggetto.AsNoTracking()
                .Where(r => r.SorgenteRecordId == attivita.Id && r.DestinazioneContattoId != null &&
                    db.DefinizioniRelazione.Any(d => d.Id == r.DefinizioneRelazioneId && d.Chiave == "contatto"))
                .Select(r => r.DestinazioneContattoId).FirstOrDefaultAsync(ct);
            if (contattoId is null) return Errore.Bad("Collega l'attività email a un contatto prima di programmare il controllo");

            if (campi.TryGetValue("monitorConsegnaJobId", out var jobIdValue) && jobIdValue.TryGetInt32(out var jobId) && await db.Jobs.AsNoTracking()
                .AnyAsync(j => j.Id == jobId && j.Tipo == OrigineJob.TipoMonitorConsegnaOutlook &&
                    (j.Stato == StatoJob.InCoda || j.Stato == StatoJob.InCorso || j.Stato == StatoJob.InPausa), ct))
                return Errore.Conflict("Il controllo della consegna è già in coda o in esecuzione");

            var inviataIl = stato == EmailAttivitaService.StatoBozza ? DateTime.UtcNow
                : campi.TryGetValue("inviataIl", out var data) && data.TryGetDateTime(out var salvata)
                    ? salvata : attivita.CreatedAt;
            if (stato == EmailAttivitaService.StatoBozza)
            {
                campi["stato"] = JsonSerializer.SerializeToElement(EmailAttivitaService.StatoInviata);
                campi["inviataIl"] = JsonSerializer.SerializeToElement(inviataIl);
                campi["canaleInvio"] = JsonSerializer.SerializeToElement("Outlook");
                attivita.CustomFields = JsonSerializer.Serialize(campi);
                await db.SaveChangesAsync(ct);
            }

            var job = await monitoraggio.AccodaAsync(attivita.ProprietarioId ?? ctx.User.Id(), contattoId,
                destinatario, Testo("oggettoEmail") ?? attivita.Titolo, inviataIl, attivita.Id, ct);
            return Results.Ok(new { jobId = job });
        });

        u.MapPost("/attivita/controlla-consegna-massa", async (
            HttpContext ctx, [FromBody] ProgrammaControlliOutlookRequest r, AppDbContext db, QueryService query,
            MonitoraggioInviiOutlookService monitoraggio, CancellationToken ct) =>
        {
            var tipoAttivita = await db.OggettiCustom.AsNoTracking()
                .Where(x => x.Codice == "attivita" && x.Attivo).Select(x => (int?)x.Id).FirstOrDefaultAsync(ct);
            if (tipoAttivita is null) return Errore.NotFound();
            List<int> ids;
            try
            {
                if (r.Ids is { Count: > 0 })
                    ids = await query.IdsOggettoAsync(tipoAttivita.Value, new EntityQuery { Ids = r.Ids }, ct);
                else if (r.Query is not null)
                    ids = await query.IdsOggettoAsync(tipoAttivita.Value, r.Query, ct);
                else
                    return Errore.Bad("Seleziona le Attività da controllare");
            }
            catch (QueryException ex) { return Errore.Bad(ex.Message); }
            if (ids.Count > 20000) return Errore.Bad("Seleziona al massimo 20.000 Attività per volta");
            if (ids.Count == 0) return Errore.Bad("La selezione non contiene Attività");

            var records = await db.RecordOggetto.Where(x => x.OggettoCustomId == tipoAttivita && ids.Contains(x.Id)).ToListAsync(ct);
            var relazioni = await db.RelazioniOggetto.AsNoTracking().Where(x => x.SorgenteRecordId != null && ids.Contains(x.SorgenteRecordId.Value) &&
                x.DestinazioneContattoId != null && db.DefinizioniRelazione.Any(d => d.Id == x.DefinizioneRelazioneId && d.Chiave == "contatto"))
                .Select(x => new { AttivitaId = x.SorgenteRecordId!.Value, ContattoId = x.DestinazioneContattoId!.Value }).ToListAsync(ct);
            var contatti = relazioni.GroupBy(x => x.AttivitaId).ToDictionary(g => g.Key, g => g.First().ContattoId);
            var emailPerUtente = new Dictionary<string, List<EmailOutlookDaControllare>>(StringComparer.Ordinal);
            var campiBozzeDaAggiornare = new Dictionary<int, string>();
            var bozzeDaConfermare = 0;
            var esclusi = 0;
            var utenteId = ctx.User.Id();
            var admin = ctx.User.IsAdmin();
            foreach (var record in records)
            {
                var campi = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(record.CustomFields) ?? [];
                string? Testo(string chiave) => campi.TryGetValue(chiave, out var valore) && valore.ValueKind == JsonValueKind.String
                    ? valore.GetString() : null;
                var stato = Testo("stato");
                if (!string.Equals(Testo("tipo"), "Email", StringComparison.OrdinalIgnoreCase) ||
                    stato is not (EmailAttivitaService.StatoInviata or EmailAttivitaService.StatoBozza or EmailAttivitaService.StatoMancataConsegna))
                {
                    esclusi++;
                    continue;
                }
                var destinatario = KeyNormalizer.Email(Testo("destinatario"));
                if (destinatario is null || !contatti.TryGetValue(record.Id, out var contattoId) ||
                    record.ProprietarioId is not null && record.ProprietarioId != utenteId && !admin)
                {
                    esclusi++;
                    continue;
                }
                if (stato == EmailAttivitaService.StatoBozza && !r.ConfermaBozzeInviate)
                {
                    bozzeDaConfermare++;
                    esclusi++;
                    continue;
                }
                var inviataIl = stato == EmailAttivitaService.StatoBozza ? DateTime.UtcNow
                    : campi.TryGetValue("inviataIl", out var data) && data.TryGetDateTime(out var salvata)
                        ? salvata : record.CreatedAt;
                if (stato == EmailAttivitaService.StatoBozza)
                {
                    campi["stato"] = JsonSerializer.SerializeToElement(EmailAttivitaService.StatoInviata);
                    campi["inviataIl"] = JsonSerializer.SerializeToElement(inviataIl);
                    campi["canaleInvio"] = JsonSerializer.SerializeToElement("Outlook");
                    campiBozzeDaAggiornare[record.Id] = JsonSerializer.Serialize(campi);
                }
                var proprietario = record.ProprietarioId ?? utenteId;
                if (!emailPerUtente.TryGetValue(proprietario, out var emailUtente))
                    emailPerUtente[proprietario] = emailUtente = [];
                emailUtente.Add(new(contattoId, record.Id, destinatario, Testo("oggettoEmail") ?? record.Titolo, inviataIl));
            }

            var esiti = new List<EsitoAccodamentoControlliOutlook>();
            foreach (var (proprietario, emailUtente) in emailPerUtente)
            {
                foreach (var emailDaControllare in emailUtente.Where(x => campiBozzeDaAggiornare.ContainsKey(x.AttivitaId)))
                    if (await db.RecordOggetto.FirstOrDefaultAsync(x => x.Id == emailDaControllare.AttivitaId, ct) is { } bozza)
                        bozza.CustomFields = campiBozzeDaAggiornare[emailDaControllare.AttivitaId];
                esiti.Add(await monitoraggio.AccodaMassaAsync(proprietario, emailUtente, ct));
            }
            var accodate = esiti.Sum(x => x.Accodate);
            var giaInCorso = esiti.Sum(x => x.GiaInCorso);
            return Results.Ok(new
            {
                jobIds = esiti.Where(x => x.JobId is not null).Select(x => x.JobId).ToArray(),
                accodate,
                giaInCorso,
                escluse = esclusi + giaInCorso,
                bozzeDaConfermare,
            });
        });

        // ---- Utente: firma

        u.MapGet("/firma", async (HttpContext ctx, Office365Store store, CancellationToken ct) =>
        {
            var firma = await store.FirmaAsync(ctx.User.Id(), ct);
            return Results.Ok(new { firma });
        });

        u.MapPut("/firma", async (HttpContext ctx, [FromBody] FirmaRequest r, Office365Store store, CancellationToken ct) =>
        {
            if (r.Firma is not null && r.Firma.Length > LimiteFirma)
                return Results.BadRequest(new { message = $"La firma è troppo lunga (massimo {LimiteFirma} caratteri)" });
            // La firma finisce nell'HTML delle email e nell'editor: via script, gestori on* e javascript:.
            await store.SalvaFirmaAsync(ctx.User.Id(), EmailHtmlNormalizer.Normalize(r.Firma ?? ""), ct);
            return Results.NoContent();
        });

        // ---- Callback Microsoft Entra ID

        app.MapGet(PercorsoCallback, async (
            HttpContext ctx,
            string? code,
            string? state,
            string? error,
            string? error_description,
            Office365Store store,
            GraphClient graph,
            AccessiEmailInCorso accessi,
            AppDbContext db,
            AppSettings settings,
            Office365Log log,
            CancellationToken ct) =>
        {
            static IResult Torna(string query) => Results.Redirect($"/app/impostazioni-utente/office365?{query}");
            // dettagliUrl: solo informazioni sicure da mostrare all'utente (codici Microsoft, request-id); il resto va solo nel log.
            async Task<IResult> Fallisci(string evento, string messaggio, string? dettagli, string livello = Office365Log.Errore, string? dettagliUrl = null)
            {
                await log.ScriviAsync(livello, evento, messaggio, dettagli, ctx: ctx, ct: ct);
                var visibile = dettagliUrl ?? dettagli;
                return Torna("errore=" + Uri.EscapeDataString(visibile is null ? messaggio : $"{messaggio} [{visibile}]"));
            }

            if (!ctx.User.Identity?.IsAuthenticated is true)
            {
                await log.ScriviAsync(Office365Log.Avviso, "office365.callback.non-autenticato",
                    "Callback Microsoft ricevuta senza sessione AntiCRM (cookie di accesso non inviato)",
                    "Verifica SameSite del cookie di autenticazione e che l'host del callback coincida con AppBaseUrl", ctx: ctx, ct: ct);
                return Results.Redirect("/app/sign-in");
            }

            if (string.IsNullOrEmpty(state) || accessi.Chiudi(state) is not { } aperto || aperto.UserId != ctx.User.Id())
                return await Fallisci("office365.callback.stato-non-valido", "La richiesta di accesso è scaduta o non è valida: riprova",
                    $"state {(string.IsNullOrEmpty(state) ? "assente" : "sconosciuto, scaduto o di un altro utente (riavvio dell'API?)")}", Office365Log.Avviso);

            if (!string.IsNullOrEmpty(error))
            {
                // access_denied / consent_required: l'utente ha annullato il consenso o serve l'approvazione dell'amministratore.
                // È un'azione dell'utente, non un guasto: livello Avviso.
                var consenso = error is "access_denied" or "consent_required" or "interaction_required";
                return await Fallisci("office365.callback.rifiutato", $"Microsoft ha rifiutato l'accesso ({error})",
                    $"error={error}; error_description={(string.IsNullOrEmpty(error_description) ? "-" : error_description.Split('\n')[0])}",
                    consenso ? Office365Log.Avviso : Office365Log.Errore);
            }

            if (string.IsNullOrEmpty(code))
                return await Fallisci("office365.callback.senza-codice", "Microsoft non ha restituito il codice di accesso", null);

            var cfg = await store.ConfigAsync(ct);
            if (!cfg.Attiva)
                return await Fallisci("office365.callback.config-disattivata", "La configurazione email non è abilitata", null, Office365Log.Avviso);

            try
            {
                var segreto = await store.SegretoAsync(ct);
                if (segreto is null)
                    return await Fallisci("office365.callback.segreto-mancante", "Il segreto dell'app Outlook non è configurato o non è leggibile",
                        $"Impostazione «{Office365Store.KeySecret}» assente o non decifrabile");
                var t = await graph.ScambiaCodiceMailAsync(
                    cfg.TenantId!, cfg.ClientId!, segreto, code, aperto.Verifier,
                    RedirectUri(settings), ct, aperto.Scope);

                var profilo = await graph.ProfiloAsync(t.AccessToken, ct);
                if (string.IsNullOrWhiteSpace(t.RefreshToken))
                    return await Fallisci("office365.callback.senza-refresh-token", "Microsoft non ha restituito un token di rinnovo: riprova",
                        "Manca lo scope offline_access o il consenso non è stato concesso");
                await store.SalvaCredenzialiAsync(ctx.User.Id(), profilo.Email ?? ctx.User.Id(), t.RefreshToken, ct);

                // Salva anche profilo per mostrarlo nella UI
                var u = await db.Users.FirstOrDefaultAsync(x => x.Id == ctx.User.Id(), ct);
                if (u is not null)
                {
                    u.Office365AccountEmail = profilo.Email;
                    u.Office365AccountNome = profilo.Nome;
                    await db.SaveChangesAsync(ct);
                }

                await log.ScriviAsync(Office365Log.Informazione, "office365.callback.collegato", "Account Microsoft collegato",
                    $"account={profilo.Email ?? "-"}", ctx: ctx, ct: ct);
                return Torna("collegato=1");
            }
            catch (TokenException ex)
            {
                return await Fallisci("office365.callback.token-rifiutato", $"Microsoft non ha accettato l'accesso ({ex.Codice})",
                    $"codice={ex.Codice}; transitorio={ex.Transitorio}; descrizione={(string.IsNullOrEmpty(ex.Message) ? "-" : ex.Message)}");
            }
            catch (GraphException ex)
            {
                return await Fallisci("office365.callback.graph-errore", "Accesso riuscito, ma Microsoft Graph ha risposto con un errore", ex.Dettagli);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return await Fallisci("office365.callback.errore-interno", "Errore interno durante il collegamento dell'account Microsoft", ex.ToString(),
                    dettagliUrl: $"riferimento log: {ctx.TraceIdentifier}");
            }
        });
    }

    public const string ScopeEmail = GraphClient.ScopeMail;
}

public sealed record ConfigOffice365Request(bool Attiva, string? TenantId, string? ClientId, string? Segreto, bool InvioDiretto = false);

/// <summary>Richiesta per creare una bozza email.</summary>
public sealed record CreaBozzaRequest(string A, string Oggetto, string Body,
    int? AziendaId = null, int? ContattoId = null, int? TemplateId = null);

/// <summary>Richiesta per salvare la firma personale.</summary>
public sealed record FirmaRequest(string? Firma);

/// <summary>Selezione della vista Attività e conferma esplicita per includere bozze che l'utente dichiara inviate da Outlook.</summary>
public sealed record ProgrammaControlliOutlookRequest(List<int>? Ids, EntityQuery? Query, bool ConfermaBozzeInviate = false);
