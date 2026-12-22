namespace AntiCrm.Enrichment.Email;

public sealed class EmailVerifierOptions
{
    public TimeSpan SmtpTimeout { get; set; } = TimeSpan.FromSeconds(10);
    /// <summary>Pausa prima di ogni connessione SMTP (verify_email.CONNECT_GAP), contro greylisting e anti-abuso.</summary>
    public TimeSpan ConnectGap { get; set; } = TimeSpan.FromMilliseconds(300);
    public int CatchAllSamples { get; set; } = 5;
    /// <summary>FQDN usato per EHLO (deve essere fully-qualified).</summary>
    public string EhloHostname { get; set; } = "verify-email.local";
    /// <summary>
    /// Verifiche in parallelo nella verifica in blocco delle varianti. Con 6 (valore di enrich.py) un item apriva fino a 6
    /// connessioni SMTP insieme, e con 4 item SMTP in parallelo si arrivava a 24 dallo stesso IP: 3 riduce il rischio di blocco.
    /// </summary>
    public int CandidateParallelism { get; set; } = 3;
    /// <summary>Per quanto tempo si riusa l'esito catch-all di un dominio (salvato solo se conclusivo).</summary>
    public TimeSpan CatchAllCacheTtl { get; set; } = TimeSpan.FromHours(24);
    /// <summary>enrich.CATCHALL_CONFIDENCE_CAP</summary>
    public int CatchAllConfidenceCap { get; set; } = 60;
}

/// <summary>
/// Porting di verify_email.verify_email (verify-email@4c2bb94) con i parametri per dominio aggiunti da enrich.py
/// (mx, isCatchall, guessVariants) e di Toolbox.verify_email_candidates. Non invia mai email: si ferma a RCPT TO.
/// I proxy pubblici sono opt-in e vengono usati solo quando il trasporto supporta SOCKS5.
/// </summary>
public sealed class EmailVerifier(ISmtpTransport transport, IMxResolver mxResolver, EmailVerifierOptions? options = null,
    IEmailProxyPool? proxyPool = null)
{
    private readonly EmailVerifierOptions _o = options ?? new EmailVerifierOptions();
    private readonly IEmailProxyPool? _proxyPool = proxyPool;

    public sealed record SessionResult(bool Accepted, string? Status, TlsCertInfo? Tls, HeloAnalysis? Helo, SmtpBanner Banner, string Class);

    /// <summary>verify_email._smtp_full_session: banner → EHLO → [STARTTLS → EHLO] → MAIL FROM:&lt;&gt; → RCPT TO → QUIT.</summary>
    public async Task<SessionResult> SmtpFullSessionAsync(string email, string mxHost, bool doTls, int port = 25,
        CancellationToken ct = default, string? proxy = null, EmailVerificationTrace? trace = null)
    {
        TlsCertInfo? tls = null;
        HeloAnalysis? helo = null;
        var bannerText = "";
        var connected = false;
        try
        {
            if (_o.ConnectGap > TimeSpan.Zero) await Task.Delay(_o.ConnectGap, ct);
            await using var conn = proxy is not null && transport is ISmtpProxyTransport proxyTransport
                ? await proxyTransport.ConnectViaProxyAsync(mxHost, port, proxy, _o.SmtpTimeout, ct)
                : await transport.ConnectAsync(mxHost, port, _o.SmtpTimeout, ct);
            connected = true;

            var bannerReply = await conn.ReadReplyAsync(ct);
            bannerText = bannerReply?.Trim() ?? "";
            var bannerBlocked = bannerText.StartsWith("421");

            await conn.SendAsync($"EHLO {_o.EhloHostname}", ct);
            var ehlo = await conn.ReadReplyAsync(ct) ?? "250 OK";
            helo = EmailRules.ParseHeloExtensions(ehlo + "\r\n");

            if (doTls && EmailRules.TlsAvailable(ehlo))
            {
                await conn.SendAsync("STARTTLS", ct);
                try
                {
                    var tlsResp = await conn.ReadReplyAsync(ct) ?? "";
                    if (tlsResp.Contains("220"))
                    {
                        tls = await conn.StartTlsAsync(mxHost, ct);
                        try
                        {
                            await conn.SendAsync($"EHLO {_o.EhloHostname}", ct);
                            var nuovo = await conn.ReadReplyAsync(ct);
                            if (nuovo is not null) helo = EmailRules.ParseHeloExtensions(nuovo + "\r\n");
                        }
                        catch (Exception ex) when (ex is IOException or System.Security.Authentication.AuthenticationException) { }
                    }
                }
                catch (Exception ex) when (ex is IOException or System.Security.Authentication.AuthenticationException)
                {
                    tls = null;
                    throw; // la connessione non è più utilizzabile: come in Python finisce nell'eccezione esterna
                }
            }

            await conn.SendAsync("MAIL FROM:<>", ct);
            await conn.ReadReplyAsync(ct);

            await conn.SendAsync($"RCPT TO:<{email}>", ct);
            var rcpt = await conn.ReadReplyAsync(ct) ?? "421 4.4.2 Timeout — server non ha risposto";
            var code = rcpt.Split(' ', 2)[0];
            var accepted = code.StartsWith('2');
            var cls = EmailRules.ClassifySmtpResponse(rcpt);
            if (!accepted && bannerBlocked) cls = SmtpClass.ClientBlocked;

            try
            {
                await conn.SendAsync("QUIT", ct);
                await conn.ReadReplyAsync(ct);
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException) { }

            trace?.Add(email, mxHost, port, proxy, doTls, tls is not null, accepted, rcpt.Trim(), cls, bannerText);
            if (proxy is not null)
            {
                if (IsSpamhausBlock(rcpt) || IsSpamhausBlock(bannerText))
                    _proxyPool?.Quarantine(proxy, "spamhaus");
                else
                    _proxyPool?.Report(proxy, true);
            }
            return new SessionResult(accepted, rcpt.Trim(), tls, helo, new SmtpBanner(mxHost, port, bannerText, tls is not null), cls);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            if (proxy is not null) _proxyPool?.Report(proxy, connected);
            var msg = ex is TimeoutException or OperationCanceledException ? "timed out" : ex.Message;
            var cls = EmailRules.ClassifySmtpResponse(msg);
            trace?.Add(email, mxHost, port, proxy, doTls, false, false, msg, cls, bannerText);
            return new SessionResult(false, msg, null, null, new SmtpBanner(mxHost, port, bannerText, false), cls);
        }
    }

    private static bool IsSpamhausBlock(string? response) =>
        response?.Contains("spamhaus", StringComparison.OrdinalIgnoreCase) == true;

    private static int Priority(SessionResult? r)
    {
        if (r is null) return 0;
        var b = r.Class switch
        {
            SmtpClass.ClientBlocked => 6,
            SmtpClass.MailboxNotFound => 5,
            SmtpClass.ExistsButDisabled => 4,
            SmtpClass.Temporary => 3,
            SmtpClass.Unknown => 1,
            _ => 0,
        };
        return b * 10 + (r.Tls is not null ? 1 : 0) + (r.Helo is not null ? 1 : 0);
    }

    /// <summary>verify_email._smtp_session_fallback con rotazione SOCKS5 opzionale.</summary>
    public async Task<(SessionResult Best, List<SmtpBanner> Banners)> SessionFallbackAsync(string email,
        IReadOnlyList<string> mxHosts, CancellationToken ct, bool usePublicProxies = false, EmailVerificationTrace? trace = null)
    {
        SessionResult? best = null;
        var banners = new List<SmtpBanner>();
        if (usePublicProxies && _proxyPool is not null) await _proxyPool.PrepareAsync(ct);
        var tried = new HashSet<string>(StringComparer.Ordinal);

        // Host che hanno già dato una risposta autorevole con TLS: la variante senza TLS verrebbe a
        // ripetere la stessa domanda (stesso server, stessa risposta RCPT), quindi si salta.
        var autorevoli = new HashSet<string>(StringComparer.Ordinal);
        foreach (var withTls in new[] { true, false })
            foreach (var host in mxHosts)
            {
                if (!withTls && autorevoli.Contains(host)) continue;
                var proxy = AcquireProxy(usePublicProxies, tried);
                var r = await SmtpFullSessionAsync(email, host, withTls, 25, ct, proxy, trace);
                banners.Add(r.Banner);
                if (r.Accepted) return (r with { Class = SmtpClass.Accepted }, banners);
                if (Priority(r) > Priority(best)) best = r;
                // Rifiuto definitivo della casella: gli altri MX danno la stessa risposta, inutile continuare.
                if (r.Class is SmtpClass.MailboxNotFound or SmtpClass.ExistsButDisabled)
                    return (best!, banners);
                if (withTls && r.Class is not (SmtpClass.Temporary or SmtpClass.Unknown)) autorevoli.Add(host);
            }

        // Come verify_email.py: su blocco, timeout o errore di rete si cambia IP e si riprova;
        // un rifiuto definitivo della mailbox non richiede altri tentativi.
        if (usePublicProxies && _proxyPool is not null && best is not null &&
            best.Class is not (SmtpClass.MailboxNotFound or SmtpClass.ExistsButDisabled))
        {
            for (var attempt = 0; attempt < 3; attempt++)
            {
                var proxy = AcquireProxy(true, tried);
                if (proxy is null) break;
                foreach (var host in mxHosts.Take(2))
                    foreach (var withTls in new[] { true, false })
                    {
                        var r = await SmtpFullSessionAsync(email, host, withTls, 25, ct, proxy, trace);
                        banners.Add(r.Banner);
                        if (r.Accepted)
                        {
                            _proxyPool.Report(proxy, true);
                            return (r with { Class = SmtpClass.Accepted }, banners);
                        }
                        if (Priority(r) > Priority(best)) best = r;
                        if (r.Class is SmtpClass.MailboxNotFound or SmtpClass.ExistsButDisabled)
                        {
                            _proxyPool.Report(proxy, true);
                            return (best, banners);
                        }
                    }
                _proxyPool.Report(proxy, false);
            }
        }
        return (best ?? new SessionResult(false, null, null, null, new SmtpBanner("", 25, "", false), SmtpClass.Unknown), banners);
    }

    /// <summary>verify_email._detect_catchall: indirizzi casuali sui primi 2 MX, catch-all se accettati oltre il 60%.</summary>
    public async Task<bool> DetectCatchallAsync(string domain, IReadOnlyList<string> mx, CancellationToken ct, bool usePublicProxies = false,
        EmailVerificationTrace? trace = null)
    {
        if (mx.Count == 0) return false;
        // Il catch-all dipende dal dominio, non dal contatto: si riusa l'esito per il TTL configurato.
        var chiave = domain.ToLowerInvariant();
        if (_catchAll.TryGetValue(chiave, out var cache) && cache.Scadenza > DateTimeOffset.UtcNow) return cache.CatchAll;
        if (usePublicProxies && _proxyPool is not null) await _proxyPool.PrepareAsync(ct);
        string[] suffixes = ["xjk2m", "a8nqp", "z7wrt", "k3bvl", "f9mxq", "p2nrs", "t5hyw", "d6cgl", "m4euj", "v8xzk"];
        var sessioni = new List<SessionResult>();
        var tried = new HashSet<string>(StringComparer.Ordinal);
        foreach (var host in mx.Take(2))
            foreach (var sfx in suffixes.Take(_o.CatchAllSamples))
            {
                var proxy = AcquireProxy(usePublicProxies, tried);
                sessioni.Add(await SmtpFullSessionAsync($"test_{sfx}@{domain}", host, false, 25, ct, proxy, trace));
            }
        var catchAll = sessioni.Count > 0 && (double)sessioni.Count(s => s.Accepted) / sessioni.Count > 0.6;
        // Si memorizza solo un esito conclusivo: un IP bloccato o un server irraggiungibile non deve diventare
        // per 24 ore un falso «non catch-all».
        if (sessioni.Any(s => s.Accepted || s.Class is SmtpClass.MailboxNotFound or SmtpClass.ExistsButDisabled))
            _catchAll[chiave] = (catchAll, DateTimeOffset.UtcNow + _o.CatchAllCacheTtl);
        return catchAll;
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (bool CatchAll, DateTimeOffset Scadenza)> _catchAll = new(StringComparer.Ordinal);

    private string? AcquireProxy(bool enabled, HashSet<string> tried)
    {
        if (!enabled || _proxyPool is null) return null;
        var proxy = _proxyPool.Acquire(tried);
        if (proxy is not null) tried.Add(proxy);
        return proxy;
    }

    public Task<List<string>> ResolveMxAsync(string domain, CancellationToken ct) => mxResolver.ResolveAsync(domain, ct);

    /// <summary>verify_email.verify_email, con i parametri per dominio di enrich.py.</summary>
    public async Task<EmailResult> VerifyAsync(string email, bool skipWebmail = true, IReadOnlyList<string>? mx = null, bool? isCatchall = null,
        bool guessVariants = true, IReadOnlyList<string>? customPatterns = null, bool detectCatchall = true,
        CancellationToken ct = default, bool usePublicProxies = false, EmailVerificationTrace? trace = null)
    {
        var (display, rawAddr) = EmailRules.ParseAddress(email);
        var addr = rawAddr.ToLowerInvariant();
        var domain = addr.Contains('@') ? addr[(addr.LastIndexOf('@') + 1)..] : addr;
        var r = new EmailResult { Email = addr, Display = display.Length > 0 ? display : addr };

        if (skipWebmail && EmailRules.FreeEmailDomains.Contains(domain))
        {
            r.Skipped = true;
            r.SkipReason = "dominio webmail gratuito (falsa positiva su RCPT TO)";
            return r;
        }

        r.ValidFormat = EmailRules.IsValidEmail(addr);
        if (!r.ValidFormat)
        {
            r.Error = "formato email non valido";
            return r;
        }

        List<string> mxHosts;
        try
        {
            mxHosts = mx is null ? await mxResolver.ResolveAsync(domain, ct) : [.. mx];
        }
        catch (MxLookupFailedException ex)
        {
            r.Error = ex.Message;
            r.Warnings.Add("risoluzione MX temporaneamente non riuscita — riprovare");
            return r;
        }
        r.MxRecords = mxHosts;
        r.DomainValid = mxHosts.Count > 0;
        if (!r.DomainValid)
        {
            r.Error = "nessun record MX trovato per il dominio";
            return r;
        }

        var (best, banners) = await SessionFallbackAsync(addr, mxHosts, ct, usePublicProxies, trace);
        r.SmtpCheck = best.Accepted;
        r.SmtpStatus = best.Status;
        r.SmtpClassName = best.Class;
        r.TlsInfo = best.Tls;
        r.HeloInfo = best.Helo;
        r.Banners = banners;

        if (isCatchall is { } c) r.IsCatchall = c;
        else if (detectCatchall) r.IsCatchall = await DetectCatchallAsync(domain, mxHosts, ct, usePublicProxies, trace);

        r.IsFree = EmailRules.FreeEmailDomains.Contains(domain);
        r.IsDisposable = DisposableDomains.IsDisposable(domain);
        (r.IsRole, r.RoleLabel) = EmailRules.IsRoleAccount(addr);

        var (fn, ln) = display.Length > 0 ? EmailRules.ExtractNamesFromDisplay(display) : ("", "");
        if (fn.Length == 0 && ln.Length == 0) (fn, ln) = EmailRules.ExtractNamesFromEmail(addr);

        if (guessVariants && !best.Accepted && fn.Length > 0 && ln.Length > 0 && !fn.Contains('.') && !ln.Contains('.')
            && !r.IsCatchall && r.SmtpClassName != SmtpClass.ClientBlocked)
        {
            var patterns = customPatterns is { Count: > 0 } ? customPatterns : EmailRules.DomainGuessPatterns(domain);
            foreach (var variant in EmailRules.GenerateVariants(fn, ln, domain, patterns).Where(EmailRules.IsValidEmail))
            {
                if (variant == addr) continue;
                var proxy = AcquireProxy(usePublicProxies, []);
                var g = await SmtpFullSessionAsync(variant, mxHosts[0], false, 25, ct, proxy, trace);
                r.Guessing.Add(new GuessResult(variant, g.Accepted, g.Status));
                if (g.Accepted)
                {
                    r.GuessedEmail = variant;
                    r.SmtpCheck = true;
                    r.SmtpStatus = g.Status;
                    r.SmtpClassName = SmtpClass.Accepted;
                    break;
                }
                if (g.Class == SmtpClass.ClientBlocked)
                {
                    r.Warnings.Add("guessing interrotto: IP client bloccato dal server");
                    break;
                }
            }
        }

        r.Confidence = EmailRules.ComputeConfidence(r);
        r.Warnings = EmailRules.BuildWarnings(r);
        return r;
    }

    /// <summary>
    /// enrich.Toolbox.verify_email_candidates: tutte le varianti di una persona su un dominio. MX e catch-all una sola
    /// volta per dominio; con catch-all si verifica solo la variante canonica e si limita la confidenza.
    /// </summary>
    public async Task<EmailCandidates> VerifyCandidatesAsync(string firstName, string lastName, string domain,
        IReadOnlyList<string>? extra = null, CancellationToken ct = default, bool usePublicProxies = false, EmailVerificationTrace? trace = null)
    {
        domain = (domain ?? "").Trim().ToLowerInvariant();
        if (domain.Contains("://") || domain.Contains('/')) domain = HostDi(domain);
        if (domain.Length == 0) return new EmailCandidates("", 0, false, "", 0, [], "no usable domain");

        var addresses = EmailRules.GenerateCandidates(firstName ?? "", lastName ?? "", domain)
            .Where(EmailRules.IsValidEmail).ToList();
        foreach (var a in extra ?? [])
        {
            var x = (a ?? "").Trim().ToLowerInvariant();
            if (EmailRules.IsValidEmail(x) && !addresses.Contains(x)) addresses.Add(x);
        }
        if (addresses.Count == 0)
        {
            var errore = (firstName ?? "").Contains('.') || (lastName ?? "").Contains('.')
                ? "nome o cognome contiene un punto"
                : "nessuna proposta email valida";
            return new EmailCandidates(domain, 0, false, "", 0, [], errore);
        }

        List<string> mx;
        try { mx = await mxResolver.ResolveAsync(domain, ct); }
        catch (MxLookupFailedException) { mx = []; }
        var catchall = await DetectCatchallAsync(domain, mx, ct, usePublicProxies, trace);

        List<EmailCandidate> candidates;
        if (catchall)
        {
            var probe = await VerifyAsync(addresses[0], mx: mx, isCatchall: true, guessVariants: false, ct: ct,
                usePublicProxies: usePublicProxies, trace: trace);
            var baseConf = Math.Min(probe.Confidence, _o.CatchAllConfidenceCap);
            const string warning = "catch-all: SMTP acceptance does not prove the address exists";
            candidates = addresses.Select(a => new EmailCandidate(a, baseConf, probe.SmtpCheck, probe.Skipped, true, probe.IsRole,
                [.. probe.Warnings, warning])).ToList();
        }
        else
        {
            var results = new EmailResult[addresses.Count];
            await Parallel.ForEachAsync(Enumerable.Range(0, addresses.Count),
                new ParallelOptions { MaxDegreeOfParallelism = _o.CandidateParallelism, CancellationToken = ct },
                async (i, token) => results[i] = await VerifyAsync(addresses[i], mx: mx, isCatchall: false, guessVariants: false,
                    ct: token, usePublicProxies: usePublicProxies, trace: trace));
            candidates = results.Select(x => new EmailCandidate(x.Email, x.Confidence, x.SmtpCheck, x.Skipped, x.IsCatchall, x.IsRole, x.Warnings))
                .ToList();
        }

        // Ordinamento stabile per confidenza decrescente, come sorted(..., reverse=True) in Python.
        candidates = candidates.Select((c, i) => (c, i)).OrderByDescending(x => x.c.Confidence).ThenBy(x => x.i).Select(x => x.c).ToList();
        var best = candidates.FirstOrDefault();
        return new EmailCandidates(domain, candidates.Count, catchall, best is { Confidence: > 0 } ? best.Email : "", best?.Confidence ?? 0, candidates);
    }

    /// <summary>Host di un URL senza www. (enrich usa tldextract per il dominio registrabile; qui basta l'host).</summary>
    public static string HostDi(string urlOrDomain)
    {
        var s = urlOrDomain.Trim().ToLowerInvariant();
        var i = s.IndexOf("://", StringComparison.Ordinal);
        if (i >= 0) s = s[(i + 3)..];
        s = s.Split('/', '?', '#')[0].Split(':')[0];
        return s.StartsWith("www.") ? s[4..] : s;
    }
}
