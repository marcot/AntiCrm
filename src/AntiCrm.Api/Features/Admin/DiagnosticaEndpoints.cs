using System.Diagnostics;
using System.Text.Json;
using AntiCrm.Api.Features.Arricchimento;
using AntiCrm.Api.Features.SharePoint;
using AntiCrm.Api.Infrastructure;
using AntiCrm.Enrichment.Company;
using AntiCrm.Enrichment.Email;
using AntiCrm.Enrichment.Http;
using AntiCrm.Enrichment.LinkedIn;
using AntiCrm.Enrichment.Web;

namespace AntiCrm.Api.Features.Admin;

/// <summary>
/// Impostazioni › Diagnostica: mostra sempre i dati di connessione in uso e prova su richiesta le integrazioni,
/// con l'esito vero dei servizi esterni.
/// </summary>
public sealed record ProvaRicercaRequest(string? Query);
public sealed record ProvaPaginaRequest(string? RagioneSociale, string? Sito, string? Citta, string? Provincia);
public sealed record ProvaEmailRequest(string? Email);

/// <summary>Limiti della prova manuale SMTP: la diagnostica non deve restare appesa al refresh dei proxy pubblici.</summary>
public sealed class DiagnosticaEmailOptions
{
    public TimeSpan ProxyPreparationWait { get; init; } = TimeSpan.FromSeconds(8);
    public TimeSpan MaxDuration { get; init; } = TimeSpan.FromSeconds(45);
    public TimeSpan BackgroundRefreshTimeout { get; init; } = TimeSpan.FromMinutes(5);
}

public static class DiagnosticaEndpoints
{
    private static readonly Dictionary<string, JsonElement> SchemaProva = new()
    {
        ["type"] = JsonSerializer.SerializeToElement("object"),
        ["properties"] = JsonSerializer.SerializeToElement(new { stato = new { type = "string" } }),
        ["required"] = JsonSerializer.SerializeToElement(new[] { "stato" }),
        ["additionalProperties"] = JsonSerializer.SerializeToElement(false),
    };

    public static void MapDiagnostica(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/diagnostica").RequireAuthorization();

        api.MapGet("", async (HttpContext ctx, ImpostazioniArricchimento arricchimento, ImpostazioniApplicazione impostazioni,
            ModelloLlmFornitore fornitore, SharePointStore sharePoint, PubblicazioneSharePoint pubblicazione, SorveglianzaEngine engine,
            IEmailProxyPool proxyPool, EmailVerifierOptions emailOptions, DiagnosticaEmailOptions diagnosticaEmail, CancellationToken ct) =>
        {
            object? sp = null;
            if (ctx.User.IsAdmin())
            {
                var cfg = await sharePoint.ConfigAsync(ct);
                var st = await sharePoint.StatoAsync(ct);
                var token = await sharePoint.TokenAsync(ct);
                sp = new
                {
                    configurato = cfg.AppConfigurata && cfg.Destinazione && token is not null,
                    attiva = cfg.Attiva,
                    stato = st.Stato.ToString(), st.Motivo, st.Azione, st.UltimoSuccesso, st.UltimoControllo, st.ProssimoTentativo,
                    account = token?.AccountEmail, file = cfg.FileNome, cfg.FileUrl, cfg.SegretoScade,
                    inRitardo = PubblicazioneSharePoint.InRitardo(cfg, st, pubblicazione.Adesso()),
                };
            }
            var motore = ctx.User.IsAdmin() ? await engine.RiepilogoAsync(DateTime.UtcNow, ct) : null;
            var (cookie, origine) = await arricchimento.CookieUtenteAsync(ctx.User.Id(), ct);
            var modello = await fornitore.ModelloAsync(ct);
            var searxng = await impostazioni.SearxngAsync(ct);
            var email = await EmailDtoAsync(arricchimento, proxyPool, emailOptions, diagnosticaEmail, ct);
            return Results.Ok(new
            {
                sharepoint = sp,
                engine = motore,
                ricerca = new
                {
                    searxng,
                    motori = searxng is null ? new[] { "DuckDuckGo", "Bing" } : new[] { "SearXNG", "DuckDuckGo", "Bing" },
                },
                email,
                linkedin = new
                {
                    configurato = cookie is not null,
                    cookie,
                    origine,
                    problema = await arricchimento.StatoLinkedInAsync(ctx.User.Id(), ct),
                    motivo = cookie is null ? await arricchimento.MotivoCookieMancanteAsync(ctx.User.Id(), ct) : null,
                },
                llm = new
                {
                    configurato = modello is not null,
                    provider = modello?.Provider,
                    modello = modello?.Modello,
                    endpoint = modello?.Endpoint,
                    nome = modello?.Nome,
                    motivo = modello is null ? await impostazioni.MotivoModelloAssenteAsync(ct) : null,
                },
            });
        });

        // Endpoint separato: la scheda email deve mostrare le impostazioni anche se una delle altre prove
        // diagnostiche non è disponibile.
        api.MapGet("/email", async (ImpostazioniArricchimento arricchimento, IEmailProxyPool proxyPool,
            EmailVerifierOptions emailOptions, DiagnosticaEmailOptions diagnosticaEmail, CancellationToken ct) =>
            Results.Ok(await EmailDtoAsync(arricchimento, proxyPool, emailOptions, diagnosticaEmail, ct)));

        // Esegue una verifica SMTP reale fino a RCPT TO (non invia mai il messaggio) e mostra le sessioni,
        // inclusi i proxy SOCKS5 scelti e le statistiche dell'ultimo controllo Spamhaus.
        api.MapPost("/email", async (ProvaEmailRequest req, HttpContext ctx, EmailVerifier verifier, DiagnosticaEmailOptions diagnosticaEmail,
            ImpostazioniArricchimento arricchimento, IEmailProxyPool proxyPool, RegistroLogSistema registro,
            ILoggerFactory loggerFactory, CancellationToken ct) =>
        {
            var email = (req.Email ?? "").Trim();
            if (email.Length == 0) return Errore.Bad("Inserisci un indirizzo email");
            if (email.Length > 320) return Errore.Bad("L'indirizzo email è troppo lungo");

            var inizio = Stopwatch.GetTimestamp();
            var logger = loggerFactory.CreateLogger("Diagnostica.Email");
            var proxyAttivi = await arricchimento.ProxyEmailPubbliciAsync(ct);
            var numeroProxy = await arricchimento.NumeroProxyEmailAsync(ct);
            var spamhausInfo = await arricchimento.SpamhausInfoAsync(ct);
            var spamhausAttivo = await arricchimento.VerificaProxySpamhausAsync(ct);
            var traccia = new EmailVerificationTrace();
            IReadOnlyList<string> pronti = [];
            var preparazione = proxyAttivi ? "in corso" : "non richiesta";
            var fallbackDiretto = !proxyAttivi;

            using var durata = CancellationTokenSource.CreateLinkedTokenSource(ct);
            durata.CancelAfter(diagnosticaEmail.MaxDuration);
            var probeCt = durata.Token;

            async Task<IResult> ErroreAsync(string messaggio, ProxyRefreshStats? stats = null, bool timedOut = false)
            {
                var nota = fallbackDiretto && proxyAttivi ? "fallback su connessione diretta" : null;
                await ScriviLogEmailAsync(ctx, registro, logger, email, null, messaggio, proxyAttivi,
                    numeroProxy, spamhausInfo, spamhausAttivo, proxyPool, traccia, stats, ct, nota);
                return Results.Ok(new
                {
                    ok = false,
                    timedOut,
                    messaggio,
                    email,
                    proxy = ProxyDto(proxyAttivi, numeroProxy, pronti, spamhausInfo, spamhausAttivo,
                        PoolSnapshot(proxyPool), stats, preparazione, fallbackDiretto),
                    tentativi = traccia.Attempts,
                    millisecondi = Millisecondi(inizio),
                });
            }

            if (proxyAttivi)
            {
                // La prima preparazione può verificare centinaia di candidati e interrogare Spamhaus.
                // Non teniamo aperta la richiesta HTTP: dopo il limite si prova comunque la connessione
                // diretta e si espone esplicitamente il fallback nella risposta.
                var refreshTimeout = new CancellationTokenSource(diagnosticaEmail.BackgroundRefreshTimeout);
                var refresh = proxyPool.PrepareAsync(refreshTimeout.Token);
                try
                {
                    pronti = await refresh.WaitAsync(diagnosticaEmail.ProxyPreparationWait, ct);
                    refreshTimeout.Dispose();
                    preparazione = pronti.Count == 0 ? "completata-vuota" : "completata";
                    fallbackDiretto = pronti.Count == 0;
                }
                catch (TimeoutException)
                {
                    preparazione = "timeout";
                    fallbackDiretto = true;
                    _ = OsservaRefreshAsync(refresh, refreshTimeout, logger);
                }
                catch (ProxyPoolValidationException ex)
                {
                    refreshTimeout.Dispose();
                    preparazione = "fallita";
                    return await ErroreAsync(ex.Message, ex.Stats);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    refreshTimeout.Dispose();
                    preparazione = "timeout";
                    fallbackDiretto = true;
                    return await ErroreAsync("Il refresh del pool proxy è scaduto prima di poter iniziare la verifica.", timedOut: true);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    _ = OsservaRefreshAsync(refresh, refreshTimeout, logger);
                    throw;
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    refreshTimeout.Dispose();
                    preparazione = "fallita";
                    return await ErroreAsync(ex.Message);
                }
            }

            var usaProxy = proxyAttivi && !fallbackDiretto;
            try
            {
                // La diagnostica è una sonda rapida: catch-all e guessing appartengono ai job completi
                // e moltiplicherebbero le sessioni SMTP fino a superare il timeout del reverse proxy.
                var risultato = await verifier.VerifyAsync(email, detectCatchall: false, guessVariants: false,
                    ct: probeCt, usePublicProxies: usaProxy, trace: traccia);
                var snapshot = PoolSnapshot(proxyPool);
                var notaProxy = fallbackDiretto && proxyAttivi
                    ? "connessione diretta: refresh proxy non pronto"
                    : null;
                await ScriviLogEmailAsync(ctx, registro, logger, email, risultato, null, proxyAttivi,
                    numeroProxy, spamhausInfo, spamhausAttivo, proxyPool, traccia, null, ct, notaProxy);
                return Results.Ok(new
                {
                    ok = true,
                    timedOut = false,
                    messaggio = $"{risultato.Esito} · confidenza {risultato.Confidence}/100{(notaProxy is null ? "" : $" · {notaProxy}")}",
                    email = risultato.Email,
                    esito = risultato.Esito,
                    valida = risultato.Success,
                    confidenza = risultato.Confidence,
                    validFormat = risultato.ValidFormat,
                    domainValid = risultato.DomainValid,
                    mxRecords = risultato.MxRecords,
                    smtpCheck = risultato.SmtpCheck,
                    smtpStatus = risultato.SmtpStatus,
                    smtpClassName = risultato.SmtpClassName,
                    isCatchall = risultato.IsCatchall,
                    guessedEmail = risultato.GuessedEmail,
                    skipped = risultato.Skipped,
                    skipReason = risultato.SkipReason,
                    error = risultato.Error,
                    warnings = risultato.Warnings,
                    proxy = ProxyDto(proxyAttivi, numeroProxy, pronti, spamhausInfo, spamhausAttivo, snapshot,
                        null, preparazione, fallbackDiretto),
                    tentativi = traccia.Attempts,
                    millisecondi = Millisecondi(inizio),
                });
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                return await ErroreAsync(
                    $"La verifica email ha superato il limite di {diagnosticaEmail.MaxDuration.TotalSeconds:0} secondi. " +
                    "Controlla il refresh del pool proxy o riprova con i proxy disattivati.", timedOut: true);
            }
            catch (ProxyPoolValidationException ex)
            {
                preparazione = "fallita";
                return await ErroreAsync(ex.Message, ex.Stats);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                return await ErroreAsync(ex.Message);
            }
        });

        // Prova il cookie leggendo una pagina LinkedIn di controllo.
        api.MapPost("/linkedin", async (HttpContext ctx, LinkedInServizio li, ImpostazioniArricchimento arricchimento, CancellationToken ct) =>
        {
            var inizio = Stopwatch.GetTimestamp();
            try
            {
                var sessione = await li.SessioneAsync(ctx.User.Id(), arricchimento, ct);
                var messaggio = await LinkedInServizio.EseguiAsync(() => sessione.ProvaAsync(ct));
                await arricchimento.SegnalaLinkedInAsync(ctx.User.Id(), null, ct);
                return Results.Ok(new { ok = true, messaggio, millisecondi = Millisecondi(inizio) });
            }
            catch (ArricchimentoException ex)
            {
                await arricchimento.SegnalaLinkedInAsync(ctx.User.Id(), ex.Message, ct);
                return Results.Ok(new { ok = false, messaggio = ex.Message, millisecondi = Millisecondi(inizio) });
            }
        });

        // Prova la ricerca web (SearXNG → DuckDuckGo → Bing) e dice quale motore ha risposto.
        api.MapPost("/ricerca", async (ProvaRicercaRequest req, WebSearch ricerca, CancellationToken ct) =>
        {
            var query = string.IsNullOrWhiteSpace(req.Query) ? "site:linkedin.com/company paprika-software" : req.Query.Trim();
            var inizio = Stopwatch.GetTimestamp();
            var esito = await ricerca.SearchAsync(query, 5, ct);
            var risultati = esito.Results.Select(r => new { r.Title, r.Url }).ToList();
            // Con «site:» la ricerca tiene solo i risultati di quel sito: se i motori rispondono ma con pagine di altri
            // siti l'operatore viene ignorato, e gli arricchimenti che cercano le pagine LinkedIn non troveranno nulla.
            var siti = WebSearch.FiltriSite(query);
            var sitoIgnorato = risultati.Count == 0 && siti.Count > 0 && (esito.Error ?? "").Contains("site: ignorato");
            return Results.Ok(new
            {
                ok = risultati.Count > 0,
                query,
                motore = esito.Motore,
                risultati,
                messaggio = risultati.Count > 0
                    ? $"{risultati.Count} risultati da {esito.Motore}"
                    : sitoIgnorato
                        ? $"Nessun risultato su {string.Join(", ", siti.Select(s => s.Host + s.Path))}: i motori rispondono ma ignorano l'operatore site:, "
                          + $"quindi gli arricchimenti non troveranno pagine LinkedIn dalla ricerca web. Dettaglio: {esito.Error}"
                        : $"Nessun risultato{(esito.Error is { Length: > 0 } ? $": {esito.Error}" : "")}",
                millisecondi = Millisecondi(inizio),
            });
        });

        // Prova la ricerca della pagina LinkedIn aziendale: stessa sequenza dell'arricchimento
        // (link sul sito → X-ray web → slug → ricerca interna → sede), su una ragione sociale scritta a mano.
        api.MapPost("/linkedin-pagina", async (ProvaPaginaRequest req, HttpContext ctx, LinkedInServizio li, IWebFetcher http, WebSearch ricerca,
            ImpostazioniArricchimento arricchimento, CancellationToken ct) =>
        {
            var ragione = (req.RagioneSociale ?? "").Trim();
            if (ragione.Length == 0) return Errore.Bad("Serve la ragione sociale");
            var sito = (req.Sito ?? "").Trim();
            var citta = (req.Citta ?? "").Trim();
            var inizio = Stopwatch.GetTimestamp();
            try
            {
                var sessione = await li.SessioneAsync(ctx.User.Id(), arricchimento, ct);
                var checker = new SiteChecker(http, ricerca);
                var sitoLinkedIn = CompanyResolver.IsLinkedInJobUrl(sito) || CompanyResolver.CompanyUrlRegex().IsMatch(sito);
                var (slugs, siteStatus, _) = sitoLinkedIn
                    ? (new List<string>(), "skipped_linkedin_url", new List<string>())
                    : await checker.LinkedInSlugsOnSiteAsync(sito.Length > 0 ? sito : ragione, ct);
                var (webSlugs, webStatus, webNote) = await checker.LinkedInSlugsOnWebAsync(ragione, citta, sito, ct);
                var resolver = new CompanyResolver(sessione);
                var paeseAtteso = CompanyResolver.PaeseAtteso(null, citta, req.Provincia);
                var r = await LinkedInServizio.EseguiAsync(() => resolver.ResolveAsync(sito.Length > 0 ? sito : ragione, ragione, slugs,
                    _ => Task.FromResult<IReadOnlyList<string>>(webSlugs), null, paeseAtteso, ct: ct,
                    contesto: new CompanyResolver.ContestoAzienda(citta, req.Provincia)));
                await arricchimento.SegnalaLinkedInAsync(ctx.User.Id(), null, ct);
                return Results.Ok(new
                {
                    ok = true,
                    millisecondi = Millisecondi(inizio),
                    status = r.Status,
                    errore = r.Error,
                    paeseAtteso,
                    siteStatus,
                    webStatus,
                    webSlugs,
                    formulazioni = webNote,
                    best = r.Best is null ? null : new
                    {
                        nome = r.Best.Name,
                        url = r.Best.LinkedInUrl,
                        sede = string.Join(", ", new[] { r.Best.Citta, r.Best.Paese }.Where(x => x.Length > 0)),
                        settore = r.Best.Settore,
                        dipendenti = r.Best.Dipendenti,
                        confidenza = Math.Round(r.Best.Confidence * 100),
                        motivi = r.Best.Reasons,
                    },
                    alternative = (r.Alternates ?? []).Select(a => new
                    {
                        nome = a.Name,
                        url = a.LinkedInUrl,
                        sede = string.Join(", ", new[] { a.Citta, a.Paese }.Where(x => x.Length > 0)),
                        confidenza = Math.Round(a.Confidence * 100),
                        motivi = a.Reasons,
                    }),
                });
            }
            catch (ArricchimentoException ex)
            {
                await arricchimento.SegnalaLinkedInAsync(ctx.User.Id(), ex.Message, ct);
                return Results.Ok(new { ok = false, messaggio = ex.Message, millisecondi = Millisecondi(inizio) });
            }
        });

        // Prova il modello con una richiesta minima.
        api.MapPost("/llm", async (ModelloLlmFornitore fornitore, ImpostazioniApplicazione imp, CancellationToken ct) =>
        {
            var modello = await fornitore.ModelloAsync(ct);
            if (modello is null)
                return Results.Ok(new { ok = false, messaggio = await imp.MotivoModelloAssenteAsync(ct), millisecondi = 0L });
            var inizio = Stopwatch.GetTimestamp();
            try
            {
                var risposta = await modello.CompletaJsonAsync("Rispondi soltanto con {\"stato\":\"ok\"}.", "Prova di connessione.", SchemaProva, ct);
                return Results.Ok(new { ok = true, messaggio = $"Risposta: {risposta}", modello = modello.Nome, millisecondi = Millisecondi(inizio) });
            }
            catch (ModelloTransitorioException ex)
            {
                return Results.Ok(new { ok = false, messaggio = $"Errore temporaneo dal provider: {ex.Message}", modello = modello.Nome, millisecondi = Millisecondi(inizio) });
            }
            catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or JsonException)
            {
                return Results.Ok(new { ok = false, messaggio = ex.Message, modello = modello.Nome, millisecondi = Millisecondi(inizio) });
            }
        });
    }

    private static ProxyPoolDiagnostics? PoolSnapshot(IEmailProxyPool pool) =>
        pool is IEmailProxyPoolDiagnostics diagnostica ? diagnostica.Diagnostics() : null;

    private static async Task<object> EmailDtoAsync(ImpostazioniArricchimento arricchimento, IEmailProxyPool proxyPool,
        EmailVerifierOptions emailOptions, DiagnosticaEmailOptions diagnosticaEmail, CancellationToken ct)
    {
        var proxyEmailPubblici = await arricchimento.ProxyEmailPubbliciAsync(ct);
        var numeroProxyEmail = await arricchimento.NumeroProxyEmailAsync(ct);
        var spamhausInfo = await arricchimento.SpamhausInfoAsync(ct);
        var spamhausAttivo = await arricchimento.VerificaProxySpamhausAsync(ct);
        var pool = PoolSnapshot(proxyPool);
        return new
        {
            proxyPubblici = proxyEmailPubblici,
            numeroProxy = numeroProxyEmail,
            smtpTimeoutSecondi = (int)Math.Ceiling(emailOptions.SmtpTimeout.TotalSeconds),
            diagnosticaTimeoutSecondi = (int)Math.Ceiling(diagnosticaEmail.MaxDuration.TotalSeconds),
            preparazioneProxySecondi = (int)Math.Ceiling(diagnosticaEmail.ProxyPreparationWait.TotalSeconds),
            spamhaus = SpamhausDto(spamhausInfo, spamhausAttivo, pool?.LastRefreshStats, pool?.LastRefresh),
            pool = PoolDto(pool),
        };
    }

    private static async Task OsservaRefreshAsync(Task<IReadOnlyList<string>> refresh, CancellationTokenSource timeout,
        ILogger logger)
    {
        try { await refresh; }
        catch (OperationCanceledException) { }
        catch (Exception ex) { logger.LogWarning(ex, "Refresh proxy terminato dopo il timeout della diagnostica"); }
        finally { timeout.Dispose(); }
    }

    private static object? PoolDto(ProxyPoolDiagnostics? pool) => pool is null ? null : new
    {
        caricato = pool.Loaded,
        pronti = pool.Ready,
        spamhausValidati = pool.SpamhausValidated,
        ultimoTentativo = pool.LastRefreshAttempt,
        ultimoRefresh = pool.LastRefresh,
        refresh = RefreshDto(pool.LastRefreshStats),
    };

    private static object SpamhausDto(SpamhausInfo info, bool attivo, ProxyRefreshStats? stats, DateTimeOffset? ultimoRefresh) => new
    {
        configurato = info.Configurato,
        attivo,
        stato = attivo ? "attivo" : info.Configurato ? "configurato ma disattivato" : "non configurato",
        origine = info.Origine,
        controllati = stats?.SpamhausChecked ?? 0,
        listati = stats?.SpamhausBlocked ?? 0,
        ultimoRefresh,
    };

    private static object ProxyDto(bool attivi, int richiesti, IReadOnlyCollection<string> preparati,
        SpamhausInfo spamhausInfo, bool spamhausAttivo, ProxyPoolDiagnostics? pool,
        ProxyRefreshStats? refreshOverride = null, string? preparazione = null, bool fallbackDiretto = false)
    {
        var stats = refreshOverride ?? pool?.LastRefreshStats;
        return new
        {
            abilitati = attivi,
            richiesti,
            pronti = pool?.Ready ?? preparati.Count,
            preparazione,
            fallbackDiretto,
            spamhaus = new
            {
                configurato = spamhausInfo.Configurato,
                attivo = spamhausAttivo,
                utilizzato = attivi && !fallbackDiretto && spamhausAttivo && stats?.SpamhausEnabled == true,
                controllati = stats?.SpamhausChecked ?? 0,
                listati = stats?.SpamhausBlocked ?? 0,
            },
            refresh = RefreshDto(stats),
        };
    }

    private static object? RefreshDto(ProxyRefreshStats? stats) => stats is null ? null : new
    {
        pronti = stats.Ready,
        candidati = stats.Candidates,
        scartati = stats.Discarded,
        spamhausControllati = stats.SpamhausChecked,
        spamhausListati = stats.SpamhausBlocked,
        spamhausAttivo = stats.SpamhausEnabled,
        millisecondi = (long)stats.Duration.TotalMilliseconds,
        errore = stats.Error,
        imbuto = stats.Funnel?.ToString(),
    };

    private static async Task ScriviLogEmailAsync(HttpContext ctx, RegistroLogSistema registro,
        ILogger logger, string email, EmailResult? risultato, string? errore, bool proxyAttivi, int numeroProxy,
        SpamhausInfo spamhausInfo, bool spamhausAttivo, IEmailProxyPool proxyPool, EmailVerificationTrace traccia,
        ProxyRefreshStats? refreshOverride, CancellationToken ct, string? nota = null)
    {
        var pool = PoolSnapshot(proxyPool);
        var stats = refreshOverride ?? pool?.LastRefreshStats;
        var indirizzo = risultato?.Email ?? email;
        var mascherato = MascheraEmail(indirizzo);
        var viaProxy = traccia.Attempts.Count(x => x.Proxy is not null);
        var spamhausControllati = stats?.SpamhausChecked ?? 0;
        var spamhausListati = stats?.SpamhausBlocked ?? 0;
        var dettagli = JsonSerializer.Serialize(new
        {
            email = mascherato,
            errore,
            nota,
            proxyPubblici = proxyAttivi,
            numeroProxy,
            proxyPronti = pool?.Ready ?? 0,
            spamhaus = new
            {
                configurato = spamhausInfo.Configurato,
                attivo = spamhausAttivo,
                controllati = spamhausControllati,
                listati = spamhausListati,
            },
            tentativi = traccia.Attempts.Select(x => new
            {
                email = MascheraEmail(x.Email),
                x.Host,
                x.Port,
                x.Proxy,
                x.TlsRequested,
                x.TlsUsed,
                x.Accepted,
                x.Status,
                classe = x.Class,
                x.Banner,
            }),
        });
        var livello = errore is not null ? "Errore" : risultato?.Esito is "safe" or "risky" ? "Informazione" : "Avviso";
        var esito = risultato?.Esito ?? "blocco";
        var messaggio = errore is not null
            ? $"Prova email {mascherato}: {errore}"
            : $"Prova email {mascherato}: {esito} · {risultato!.Confidence}/100; {traccia.Attempts.Count} sessioni SMTP ({viaProxy} via proxy); "
              + $"Spamhaus {(spamhausAttivo ? $"attivo ({spamhausControllati} controllati, {spamhausListati} listati)" : "non attivo")}"
              + (nota is null ? "" : $"; {nota}");
        var (indirizzoIp, provenienzaIp) = RegistroLogSistema.Origine(ctx);
        try
        {
            await registro.ScriviAsync(new NuovoLogSistema(
                DateTime.UtcNow, livello, "verifica-email.diagnostica", "Verifica email", messaggio, dettagli,
                UtenteId: ctx.User.Id(), UtenteEmail: ctx.User.Identity?.Name,
                IndirizzoIp: indirizzoIp, ProvenienzaIp: provenienzaIp,
                Metodo: ctx.Request.Method, Percorso: ctx.Request.Path.Value, TraceId: ctx.TraceIdentifier), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Impossibile registrare la prova diagnostica della verifica email");
        }
    }

    private static string MascheraEmail(string valore)
    {
        var at = valore.LastIndexOf('@');
        if (at <= 0) return valore.Length == 0 ? "***" : $"{valore[0]}***";
        return $"{valore[0]}***{valore[at..]}";
    }

    private static long Millisecondi(long inizio) => (long)Stopwatch.GetElapsedTime(inizio).TotalMilliseconds;
}
