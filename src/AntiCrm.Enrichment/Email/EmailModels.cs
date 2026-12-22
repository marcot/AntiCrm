namespace AntiCrm.Enrichment.Email;

// Porting di verify-email/verify_email.py (commit 4c2bb94): stessi nomi di campo, in PascalCase.

public sealed record GuessResult(string Email, bool Accepted, string? Status);

public sealed class TlsCertInfo
{
    public string Cn { get; set; } = "";
    public bool IsWildcard { get; set; }
    public bool IsSelfSigned { get; set; }
    public string Issuer { get; set; } = "";
    public bool HasSan { get; set; }
    public List<string> SanDomains { get; set; } = [];
    public string ServerIp { get; set; } = "";
}

public sealed class HeloAnalysis
{
    public bool HasDsn { get; set; }
    public bool HasAuth { get; set; }
    public bool HasSize { get; set; }
    public bool HasBdat { get; set; }
    public int ExtensionsCount { get; set; }
    public string Banner { get; set; } = "";
}

public sealed record SmtpBanner(string Host, int Port, string BannerText, bool TlsUsed);

/// <summary>Una sessione SMTP eseguita durante una verifica, inclusa la rotta diretta o il proxy usato.</summary>
public sealed record EmailVerificationAttempt(
    string Email,
    string Host,
    int Port,
    string? Proxy,
    bool TlsRequested,
    bool TlsUsed,
    bool Accepted,
    string? Status,
    string Class,
    string Banner);

/// <summary>Traccia opzionale delle sessioni SMTP: usata dalla Diagnostica, non salvata nei job ordinari.</summary>
public sealed class EmailVerificationTrace
{
    private readonly object _gate = new();
    private readonly List<EmailVerificationAttempt> _attempts = [];

    public IReadOnlyList<EmailVerificationAttempt> Attempts
    {
        get
        {
            lock (_gate) return [.. _attempts];
        }
    }

    internal void Add(string email, string host, int port, string? proxy, bool tlsRequested, bool tlsUsed,
        bool accepted, string? status, string @class, string banner)
    {
        lock (_gate) _attempts.Add(new(email, host, port, proxy, tlsRequested, tlsUsed, accepted, status, @class, banner));
    }
}

/// <summary>Classi di risposta a RCPT TO (verify_email._classify_smtp_response).</summary>
public static class SmtpClass
{
    public const string Accepted = "accepted";
    public const string MailboxNotFound = "mailbox_not_found";
    public const string ExistsButDisabled = "exists_but_disabled";
    public const string ClientBlocked = "client_blocked";
    public const string Temporary = "temporary";
    public const string Unknown = "unknown";
}

public sealed class EmailResult
{
    public required string Email { get; init; }
    public required string Display { get; init; }
    public bool ValidFormat { get; set; }
    public bool DomainValid { get; set; }
    public List<string> MxRecords { get; set; } = [];
    public bool SmtpCheck { get; set; }
    public string? SmtpStatus { get; set; }
    public string SmtpClassName { get; set; } = SmtpClass.Unknown;
    public bool Skipped { get; set; }
    public string SkipReason { get; set; } = "";
    public TlsCertInfo? TlsInfo { get; set; }
    public HeloAnalysis? HeloInfo { get; set; }
    public List<SmtpBanner> Banners { get; set; } = [];
    public bool IsFree { get; set; }
    public bool IsDisposable { get; set; }
    public bool IsRole { get; set; }
    public string RoleLabel { get; set; } = "";
    public bool IsCatchall { get; set; }
    public List<GuessResult> Guessing { get; set; } = [];
    public string? GuessedEmail { get; set; }
    public int Confidence { get; set; }
    public List<string> Warnings { get; set; } = [];
    public string Error { get; set; } = "";

    public bool Success => !Skipped && ValidFormat && DomainValid && SmtpCheck;

    /// <summary>Esito sintetico per il CRM: safe / risky / catch-all / invalid / unknown.</summary>
    public string Esito => this switch
    {
        { Skipped: true } => "unknown",
        { ValidFormat: false } or { DomainValid: false } => "invalid",
        { IsCatchall: true } => "catch-all",
        { SmtpCheck: true, IsDisposable: false, IsRole: false } => "safe",
        { SmtpCheck: true } => "risky",
        { SmtpClassName: SmtpClass.MailboxNotFound } => "invalid",
        { SmtpClassName: SmtpClass.ExistsButDisabled } => "risky",
        _ => "unknown",
    };
}

/// <summary>Esito di <c>verify_email_candidates</c> (enrich.py): tutte le varianti con punteggio.</summary>
public sealed record EmailCandidate(string Email, int Confidence, bool SmtpAccepted, bool Skipped, bool IsCatchall, bool IsRole,
    IReadOnlyList<string> Warnings);

public sealed record EmailCandidates(string Domain, int Tested, bool CatchAll, string BestEmail, int BestConfidence,
    IReadOnlyList<EmailCandidate> Candidates, string? Error = null);

public sealed class MxLookupFailedException(string message) : Exception(message);
