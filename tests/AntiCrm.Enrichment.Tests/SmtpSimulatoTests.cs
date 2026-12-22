using AntiCrm.Enrichment.Email;

namespace AntiCrm.Enrichment.Tests;

/// <summary>Server SMTP simulato: risposte decise da una funzione dell'indirizzo in RCPT TO.</summary>
public sealed class FakeSmtp(Func<string, string, string> rcpt, string banner = "220 mx.test ESMTP", string ehlo = "250-mx.test\r\n250-SIZE 1000\r\n250 DSN") : ISmtpTransport, ISmtpProxyTransport
{
    public Func<string, string, string> Rcpt { get; } = rcpt;
    public string Banner { get; } = banner;
    public string Ehlo { get; } = ehlo;
    public List<string> Comandi { get; } = [];
    public int Connessioni;
    public int ConnessioniProxy;

    public Task<ISmtpConnection> ConnectAsync(string host, int port, TimeSpan timeout, CancellationToken ct)
    {
        Interlocked.Increment(ref Connessioni);
        return Task.FromResult<ISmtpConnection>(new Conn(this, host));
    }

    public Task<ISmtpConnection> ConnectViaProxyAsync(string host, int port, string proxy, TimeSpan timeout, CancellationToken ct)
    {
        Interlocked.Increment(ref ConnessioniProxy);
        return ConnectAsync(host, port, timeout, ct);
    }

    private sealed class Conn(FakeSmtp s, string host) : ISmtpConnection
    {
        private readonly Queue<string?> _risposte = new([s.Banner]);

        public Task SendAsync(string line, CancellationToken ct)
        {
            lock (s.Comandi) s.Comandi.Add($"{host}: {line}");
            if (line.StartsWith("EHLO")) _risposte.Enqueue(s.Ehlo);
            else if (line == "STARTTLS") _risposte.Enqueue("454 TLS not available");
            else if (line.StartsWith("MAIL FROM")) _risposte.Enqueue("250 OK");
            else if (line.StartsWith("RCPT TO:<")) _risposte.Enqueue(s.Rcpt(host, line[9..^1]));
            else if (line == "QUIT") _risposte.Enqueue("221 Bye");
            return Task.CompletedTask;
        }

        public Task<string?> ReadReplyAsync(CancellationToken ct) => Task.FromResult(_risposte.Count > 0 ? _risposte.Dequeue() : null);
        public Task<TlsCertInfo?> StartTlsAsync(string host, CancellationToken ct) => Task.FromResult<TlsCertInfo?>(null);
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

public sealed class FakeMx(Dictionary<string, List<string>> mx) : IMxResolver
{
    public int Chiamate;
    public Task<List<string>> ResolveAsync(string domain, CancellationToken ct)
    {
        Interlocked.Increment(ref Chiamate);
        return Task.FromResult(mx.TryGetValue(domain, out var v) ? v : []);
    }
}

public class SmtpSimulatoTests
{
    private static readonly EmailVerifierOptions Veloce = new() { ConnectGap = TimeSpan.Zero };

    private sealed class ProxyPool : IEmailProxyPool
    {
        public List<string> Quarantinati { get; } = [];
        public Task<IReadOnlyList<string>> PrepareAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<string>>(["socks5://proxy.example:1080"]);
        public string? Acquire(IReadOnlySet<string>? exclude = null) =>
            Quarantinati.Contains("socks5://proxy.example:1080") || exclude?.Contains("socks5://proxy.example:1080") == true
                ? null : "socks5://proxy.example:1080";
        public void Report(string proxy, bool ok) { }
        public void Quarantine(string proxy, string reason) => Quarantinati.Add(proxy);
    }

    [Fact]
    public async Task MailboxEsistente_SafeEConfidenzaAlta()
    {
        var smtp = new FakeSmtp((_, to) => to == "mario.rossi@acme.it" ? "250 2.1.5 OK" : "550 5.1.1 User unknown");
        var v = new EmailVerifier(smtp, new FakeMx(new() { ["acme.it"] = ["mx1.acme.it"] }), Veloce);
        var r = await v.VerifyAsync("mario.rossi@acme.it");
        Assert.True(r.SmtpCheck);
        Assert.False(r.IsCatchall);
        Assert.Equal("safe", r.Esito);
        Assert.Equal(50 + 20 + 10 + 5, r.Confidence); // + DSN
        Assert.DoesNotContain(smtp.Comandi, c => c.Contains("DATA"));
    }

    [Fact]
    public async Task ProxyAbilitato_UsaIlTrasportoSocks5()
    {
        var smtp = new FakeSmtp((_, _) => "250 2.1.5 OK");
        var v = new EmailVerifier(smtp, new FakeMx(new() { ["acme.it"] = ["mx1.acme.it"] }), Veloce, new ProxyPool());
        var r = await v.VerifyAsync("mario.rossi@acme.it", detectCatchall: false, usePublicProxies: true);
        Assert.True(r.SmtpCheck);
        Assert.Equal(1, smtp.ConnessioniProxy);
    }

    [Fact]
    public async Task MailboxInesistente_GuessingTrovaLaVariante()
    {
        var smtp = new FakeSmtp((_, to) => to == "m.rossi@acme.it" ? "250 OK" : "550 5.1.1 User unknown");
        var v = new EmailVerifier(smtp, new FakeMx(new() { ["acme.it"] = ["mx1.acme.it"] }), Veloce);
        var r = await v.VerifyAsync("mario.rossi@acme.it");
        Assert.Equal("m.rossi@acme.it", r.GuessedEmail);
        Assert.True(r.SmtpCheck);
        Assert.Equal(SmtpClass.Accepted, r.SmtpClassName);
    }

    [Fact]
    public async Task CatchAll_RilevatoESenzaGuessing()
    {
        var smtp = new FakeSmtp((_, _) => "250 OK");
        var v = new EmailVerifier(smtp, new FakeMx(new() { ["acme.it"] = ["mx1.acme.it", "mx2.acme.it"] }), Veloce);
        var r = await v.VerifyAsync("chiunque@acme.it");
        Assert.True(r.IsCatchall);
        Assert.Equal("catch-all", r.Esito);
        Assert.Contains("accettato ma dominio catch-all: verificare manualmente", r.Warnings);
    }

    [Fact]
    public async Task IpBloccato_NonConclusivo()
    {
        var smtp = new FakeSmtp((_, _) => "554 5.7.1 Client host blocked using Spamhaus");
        var v = new EmailVerifier(smtp, new FakeMx(new() { ["acme.it"] = ["mx1.acme.it"] }), Veloce);
        var r = await v.VerifyAsync("mario.rossi@acme.it");
        Assert.Equal(SmtpClass.ClientBlocked, r.SmtpClassName);
        Assert.Empty(r.Guessing);
        Assert.Equal("unknown", r.Esito);
    }

    [Fact]
    public async Task ProxyBloccatoDaSpamhaus_VieneMessoInQuarantena()
    {
        var smtp = new FakeSmtp((_, _) => "554 5.7.1 Client host blocked using Spamhaus");
        var pool = new ProxyPool();
        var v = new EmailVerifier(smtp, new FakeMx(new() { ["acme.it"] = ["mx1.acme.it"] }), Veloce, pool);

        var r = await v.VerifyAsync("mario.rossi@acme.it", detectCatchall: false, usePublicProxies: true);

        Assert.Equal(SmtpClass.ClientBlocked, r.SmtpClassName);
        Assert.Contains("socks5://proxy.example:1080", pool.Quarantinati);
    }

    [Fact]
    public async Task Banner421_ClassificatoComeBlocco()
    {
        var smtp = new FakeSmtp((_, _) => "550 rejected", banner: "421 Too many connections");
        var v = new EmailVerifier(smtp, new FakeMx(new() { ["acme.it"] = ["mx1.acme.it"] }), Veloce);
        var r = await v.VerifyAsync("a.b@acme.it", detectCatchall: false);
        Assert.Equal(SmtpClass.ClientBlocked, r.SmtpClassName);
    }

    [Fact]
    public async Task Webmail_Saltata_E_DominioSenzaMx()
    {
        var v = new EmailVerifier(new FakeSmtp((_, _) => "250 OK"), new FakeMx([]), Veloce);
        var r = await v.VerifyAsync("mario@gmail.com");
        Assert.True(r.Skipped);
        r = await v.VerifyAsync("mario@nessunmx.it");
        Assert.False(r.DomainValid);
        Assert.Equal(0, r.Confidence); // come in Python: uscita anticipata prima del calcolo
        r = await v.VerifyAsync("non è un'email");
        Assert.False(r.ValidFormat);
    }

    [Fact]
    public async Task Candidati_MxECatchAllUnaVoltaPerDominio()
    {
        var smtp = new FakeSmtp((_, to) => to == "a.degaspari@18months.it" ? "250 OK" : "550 5.1.1 User unknown");
        var mx = new FakeMx(new() { ["18months.it"] = ["mx.18months.it"] });
        var v = new EmailVerifier(smtp, mx, Veloce);
        var r = await v.VerifyCandidatesAsync("Alberto", "De Gaspari", "https://www.18months.it/chi-siamo");
        Assert.Equal("18months.it", r.Domain);
        Assert.Equal(1, mx.Chiamate);
        Assert.False(r.CatchAll);
        Assert.Equal("a.degaspari@18months.it", r.BestEmail);
        Assert.Equal(14, r.Tested);
        // 10 sonde catch-all (5 × 1 MX… qui 1 MX: 5) + 14 indirizzi × (TLS + no TLS al più)
        Assert.True(smtp.Connessioni <= 5 + 14 * 2, $"{smtp.Connessioni} sessioni");
    }

    [Fact]
    public async Task Candidati_ConCatchAll_ConfidenzaLimitata()
    {
        var smtp = new FakeSmtp((_, _) => "250 OK");
        var v = new EmailVerifier(smtp, new FakeMx(new() { ["acme.it"] = ["mx.acme.it"] }), Veloce);
        var r = await v.VerifyCandidatesAsync("Mario", "Rossi", "acme.it");
        Assert.True(r.CatchAll);
        Assert.All(r.Candidates, c => Assert.True(c.Confidence <= 60));
        Assert.All(r.Candidates, c => Assert.Contains("catch-all: SMTP acceptance does not prove the address exists", c.Warnings));
    }

    [Fact]
    public async Task NomeConPunto_NonGeneraProposteENonInterrogaSmtp()
    {
        var smtp = new FakeSmtp((_, _) => "250 OK");
        var mx = new FakeMx(new() { ["acme.it"] = ["mx.acme.it"] });
        var v = new EmailVerifier(smtp, mx, Veloce);

        var r = await v.VerifyCandidatesAsync("Mario.", "Rossi", "acme.it");

        Assert.Equal(0, r.Tested);
        Assert.Equal("nome o cognome contiene un punto", r.Error);
        Assert.Equal(0, mx.Chiamate);
        Assert.Equal(0, smtp.Connessioni);
    }

    [Fact]
    public async Task PropostaNonValida_VieneScartataPrimaDiSmtp()
    {
        var smtp = new FakeSmtp((_, to) => to == "ok@acme.it" ? "250 OK" : "550 5.1.1 User unknown");
        var v = new EmailVerifier(smtp, new FakeMx(new() { ["acme.it"] = ["mx.acme.it"] }), Veloce);

        var r = await v.VerifyCandidatesAsync("Mario", "Rossi", "acme.it",
            extra: ["bad..address@acme.it", "ok@acme.it"]);

        Assert.DoesNotContain(r.Candidates, c => c.Email == "bad..address@acme.it");
        Assert.DoesNotContain(smtp.Comandi, c => c.Contains("bad..address@acme.it", StringComparison.Ordinal));
        Assert.Contains(r.Candidates, c => c.Email == "ok@acme.it" && c.SmtpAccepted);
    }

    [Fact]
    public async Task MailboxInesistente_NonProvaAltriMxNeTls()
    {
        var smtp = new FakeSmtp((_, _) => "550 5.1.1 User unknown");
        var v = new EmailVerifier(smtp, new FakeMx([]), Veloce);
        var r = await v.VerifyAsync("nessuno@acme.it", mx: ["mx1.acme.it", "mx2.acme.it"], detectCatchall: false, guessVariants: false);
        Assert.Equal(SmtpClass.MailboxNotFound, r.SmtpClassName);
        // Una sola sessione: il rifiuto definitivo di mx1 non va ripetuto su mx2 né senza TLS.
        Assert.Equal(1, smtp.Connessioni);
    }

    [Fact]
    public async Task IpBloccato_NonRipeteLaVarianteSenzaTls()
    {
        var smtp = new FakeSmtp((_, _) => "554 5.7.1 Client host blocked using Spamhaus");
        var v = new EmailVerifier(smtp, new FakeMx([]), Veloce);
        var r = await v.VerifyAsync("mario.rossi@acme.it", mx: ["mx1.acme.it"], detectCatchall: false, guessVariants: false);
        Assert.Equal(SmtpClass.ClientBlocked, r.SmtpClassName);
        Assert.Equal(1, smtp.Connessioni);
    }

    [Fact]
    public async Task CatchAll_SondeUnaSolaVoltaPerDominio()
    {
        var smtp = new FakeSmtp((_, _) => "550 5.1.1 User unknown");
        var v = new EmailVerifier(smtp, new FakeMx(new() { ["acme.it"] = ["mx.acme.it"] }), Veloce);
        await v.VerifyCandidatesAsync("Mario", "Rossi", "acme.it");
        var primo = smtp.Connessioni;
        await v.VerifyCandidatesAsync("Luca", "Bianchi", "acme.it");
        var secondo = smtp.Connessioni - primo;
        // La prima chiamata fa 5 sonde catch-all più le varianti; la seconda riusa l'esito del dominio.
        Assert.Equal(primo - 5, secondo);
    }
}
