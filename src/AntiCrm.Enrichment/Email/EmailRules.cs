using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace AntiCrm.Enrichment.Email;

/// <summary>
/// Regole pure della verifica email, portate una per una da verify_email.py (e, dove indicato, da enrich.py).
/// Il comportamento è verificato dai test di parità contro i golden generati dal Python.
/// </summary>
public static partial class EmailRules
{
    /// <summary>verify_email._EMAIL_RE</summary>
    [GeneratedRegex(@"^(?<local>[a-zA-Z0-9._%+-]+)@(?<domain>[a-zA-Z0-9.-]+\.[a-zA-Z]{2,})$")]
    public static partial Regex EmailRegex();

    /// <summary>Formato ASCII valido per un indirizzo che può essere sottoposto a SMTP.</summary>
    public static bool IsValidEmail(string email)
    {
        if (string.IsNullOrEmpty(email) || email.Length > 254 || !EmailRegex().IsMatch(email)) return false;
        var at = email.IndexOf('@');
        if (at is < 1 or > 64 || at != email.LastIndexOf('@') || at == email.Length - 1) return false;

        var local = email[..at];
        var domain = email[(at + 1)..];
        if (local[0] == '.' || local[^1] == '.' || local.Contains("..", StringComparison.Ordinal)) return false;
        if (domain.Length > 253) return false;

        var labels = domain.Split('.');
        if (labels.Length < 2 || labels[^1].Length < 2) return false;
        foreach (var label in labels)
        {
            if (label.Length is < 1 or > 63 || !char.IsAsciiLetterOrDigit(label[0]) || !char.IsAsciiLetterOrDigit(label[^1])) return false;
            if (label.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-')) return false;
        }
        return true;
    }

    /// <summary>verify_email.FREE_EMAIL_DOMAINS</summary>
    public static readonly HashSet<string> FreeEmailDomains =
    [
        "gmail.com", "googlemail.com",
        "yahoo.com", "yahoo.it", "yahoo.co.uk", "yahoo.es", "yahoo.fr",
        "outlook.com", "hotmail.com", "live.com", "msn.com", "icloud.com",
        "mail.com", "protonmail.com", "proton.me",
        "aol.com", "zoho.com", "yandex.com", "gmx.com", "gmx.de", "gmx.net",
        "tutanota.com", "hey.com", "fastmail.com", "pm.me",
        "qq.com", "163.com", "126.com", "sina.com", "sohu.com",
        "mail.ru", "rambler.ru", "inbox.ru",
        "rediffmail.com", "web.de", "arcor.de", "online.de",
        "inbox.lv", "bk.ru",
    ];

    /// <summary>verify_email.DEFAULT_GUESS_PATTERNS</summary>
    public static readonly string[] DefaultGuessPatterns =
    [
        "{fn}.{ln}", "{ln}.{fn}", "{fi}.{ln}", "{ln}.{fi}", "{fi}{ln}", "{fn}{ln}", "{fn}_{ln}",
        "{ln}_{fn}", "{fi}_{ln}", "{fn}-{ln}", "{ln}-{fi}", "{fn}", "{ln}",
    ];

    private static readonly string[] RoleLabels =
    [
        "admin", "administrator", "webmaster", "postmaster",
        "info", "contact", "support", "sales", "billing", "accounting",
        "help", "feedback", "complaints", "abuse", "noreply", "no-reply",
        "hr", "recruitment", "marketing", "media", "press", "pr",
        "legal", "finance", "office", "team", "general", "hello",
        "security", "noc", "hostmaster", "root", "undisclosed-recipients",
    ];

    /// <summary>verify_email._normalize_name: senza accenti, apostrofi, trattini e spazi, minuscolo.</summary>
    public static string NormalizeName(string name)
    {
        var nfkd = name.Normalize(NormalizationForm.FormKD);
        var sb = new StringBuilder(nfkd.Length);
        foreach (var c in nfkd)
            if (CharUnicodeInfo.GetUnicodeCategory(c) is not (UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark))
                sb.Append(c);
        return sb.ToString().ToLowerInvariant().Trim().Replace("'", "").Replace("-", "").Replace(" ", "");
    }

    private static string Format(string pattern, string fn, string ln, string fi) =>
        pattern.Replace("{fn}", fn).Replace("{ln}", ln).Replace("{fi}", fi);

    /// <summary>verify_email._generate_email_variants (pattern configurabili, usato dal guessing di verify_email).</summary>
    public static List<string> GenerateVariants(string firstName, string lastName, string domain, IReadOnlyList<string>? patterns = null)
    {
        if (firstName.Contains('.') || lastName.Contains('.')) return [];
        var fn = NormalizeName(firstName);
        var ln = NormalizeName(lastName);
        var fi = fn.Length > 0 ? fn[..1] : "";
        var seen = new HashSet<string>();
        var unique = new List<string>();
        foreach (var p in patterns is { Count: > 0 } ? patterns : DefaultGuessPatterns)
        {
            var v = Format(p, fn, ln, fi);
            if (v.Length > 0 && seen.Add(v)) unique.Add(v);
        }
        if (fn.Length > 0 && ln.Length > 0)
            foreach (var e in new[] { fn + ln, ln + fn, fi + ln, fi + fn })
                if (e.Length > 0 && seen.Add(e)) unique.Add(e);
        if (fn.Length > 0 && !seen.Contains(fn)) unique.Add(fn);
        if (ln.Length > 0 && !seen.Contains(ln)) unique.Add(ln);
        return unique.Select(v => $"{v}@{domain}").ToList();
    }

    /// <summary>enrich._generate_email_variants: le 14 varianti usate da verify_email_candidates.</summary>
    public static List<string> GenerateCandidates(string firstName, string lastName, string domain)
    {
        if (firstName.Contains('.') || lastName.Contains('.')) return [];
        var fn = NormalizeName(firstName);
        var ln = NormalizeName(lastName);
        var fi = fn.Length > 0 ? fn[..1] : "";
        var patterns = new List<string>();
        if (fn.Length > 0 && ln.Length > 0)
            patterns.AddRange([
                $"{fn}.{ln}", $"{ln}.{fn}", $"{fn}{ln}", $"{ln}{fn}",
                $"{fn}_{ln}", $"{ln}_{fn}", $"{fn}-{ln}", $"{ln}-{fn}",
                $"{fi}.{ln}", $"{ln}.{fi}", $"{fi}{ln}", $"{fi}{fn}",
            ]);
        if (fn.Length > 0) patterns.Add(fn);
        if (ln.Length > 0) patterns.Add(ln);
        var seen = new HashSet<string>();
        return patterns.Where(p => p.Length > 0 && seen.Add(p)).Select(p => $"{p}@{domain}").ToList();
    }

    /// <summary>verify_email.is_role_account</summary>
    public static (bool IsRole, string Label) IsRoleAccount(string email)
    {
        var local = email.Split('@', 2)[0].ToLowerInvariant();
        foreach (var label in RoleLabels)
            if (local == label) return (true, label);
        return (false, "");
    }

    /// <summary>verify_email._classify_smtp_response</summary>
    public static string ClassifySmtpResponse(string? response)
    {
        var resp = (response ?? "").Trim();
        if (resp.Length == 0) return SmtpClass.Unknown;
        var code = resp.Split(' ', 2)[0];
        var upper = resp.ToUpperInvariant();
        if (code.StartsWith('2')) return SmtpClass.Accepted;
        if (code.StartsWith('4')) return SmtpClass.Temporary;
        if (resp.Contains("5.4.1") && upper.Contains("RECIPIENT ADDRESS REJECTED")) return SmtpClass.MailboxNotFound;
        if (resp.Contains("5.7")) return SmtpClass.ClientBlocked;
        if (resp.Contains("5.1.1") || resp.Contains("5.1.10") || resp.Contains("5.1.0")) return SmtpClass.MailboxNotFound;
        if (resp.Contains("5.2.1")) return SmtpClass.ExistsButDisabled;
        string[] blocked = ["BLOCKED", "BLACKLIST", "SPAMHAUS", "REPUTATION", "POLICY", "DENIED", "NOT ALLOWED", "ACCESS DENIED", "GREYLIST"];
        if (blocked.Any(upper.Contains)) return SmtpClass.ClientBlocked;
        string[] notFound =
        [
            "DOES NOT EXIST", "NO SUCH", "USER UNKNOWN", "UNKNOWN RECIPIENT", "INVALID RECIPIENT", "RECIPIENT REJECTED", "NOT FOUND",
            "UNROUTEABLE", "MAILBOX UNAVAILABLE", "NO MAILBOX", "BAD DESTINATION",
        ];
        if (notFound.Any(upper.Contains)) return SmtpClass.MailboxNotFound;
        if (upper.Contains("DISABLED") || upper.Contains("MAILBOX FULL")) return SmtpClass.ExistsButDisabled;
        return SmtpClass.Unknown;
    }

    /// <summary>verify_email._parse_helo_extensions</summary>
    public static HeloAnalysis ParseHeloExtensions(string response)
    {
        var helo = new HeloAnalysis();
        var lines = response.Split("\r\n");
        if (lines.Length > 0) helo.Banner = lines[0].Trim();
        foreach (var raw in lines.Skip(1))
        {
            var line = raw.Trim().ToUpperInvariant();
            if (!line.StartsWith("250") || line == "250") continue;
            var ext = line[3..].Trim();
            helo.ExtensionsCount++;
            if (ext.Contains("DSN")) helo.HasDsn = true;
            if (ext.Contains("AUTH")) helo.HasAuth = true;
            if (ext.Contains("SIZE")) helo.HasSize = true;
            if (ext.Contains("BDAT")) helo.HasBdat = true;
        }
        return helo;
    }

    public static bool TlsAvailable(string ehlo) => ehlo.ToUpperInvariant().Contains("STARTTLS");

    /// <summary>verify_email._tls_helo_impact</summary>
    public static (int Points, List<string> Warnings) TlsHeloImpact(TlsCertInfo? tls, HeloAnalysis? helo)
    {
        var points = 0;
        var warnings = new List<string>();
        if (tls is not null)
        {
            if (tls.IsWildcard && tls.Cn.Length > 0)
                warnings.Add($"Cert wildcard ({tls.Cn}) → dominio probabilmente catch-all");
            if (tls.IsSelfSigned)
            {
                warnings.Add("Cert auto-firmato → server probabilmente mal configurato");
                points -= 5;
            }
        }
        if (helo is not null)
        {
            if (helo.HasDsn) points += 5;
            if (helo.HasAuth && !helo.HasDsn)
            {
                points -= 5;
                warnings.Add("AUTH ma no DSN → server probabilmente nasconde esistenza mailbox");
            }
            if (helo.HasBdat) points += 3;
        }
        return (points, warnings);
    }

    /// <summary>verify_email._compute_confidence</summary>
    public static int ComputeConfidence(EmailResult r)
    {
        if (!r.ValidFormat) return 0;
        if (!r.DomainValid) return 10;
        var score = 50;
        if (r.SmtpCheck) score += 20;
        else if (r.SmtpClassName == SmtpClass.ClientBlocked) { }
        else if (r.SmtpClassName == SmtpClass.Temporary) score -= 5;
        else if (r.SmtpClassName == SmtpClass.ExistsButDisabled) score += 5;
        else score -= 20;
        if (r.MxRecords.Count > 0) score += 10;
        if (r.TlsInfo is not null || r.HeloInfo is not null) score += TlsHeloImpact(r.TlsInfo, r.HeloInfo).Points;
        if (r.IsDisposable) score -= 30;
        if (r.IsFree) score -= 20;
        if (r.IsRole) score -= 15;
        if (r.IsCatchall)
        {
            score += 10;
            if (r.IsRole) score -= 10;
        }
        if (r.GuessedEmail is not null) score += 5;
        return Math.Clamp(score, 0, 100);
    }

    /// <summary>verify_email._build_warnings</summary>
    public static List<string> BuildWarnings(EmailResult r)
    {
        var w = new List<string>();
        if (r.SmtpClassName == SmtpClass.ClientBlocked)
            w.Add("IP client su blacklist (Spamhaus/policy) — SMTP non conclusivo, l'indirizzo potrebbe esistere");
        if (r.SmtpClassName == SmtpClass.Temporary)
            w.Add("risposta SMTP temporanea (greylisting/overload) — non conclusivo");
        if (r.SmtpClassName == SmtpClass.ExistsButDisabled)
            w.Add("mailbox disabilitata o piena — l'indirizzo esiste ma non è attivo");
        if (r.IsDisposable) w.Add("dominio disposable — indirizzo monouso");
        if (r.IsRole) w.Add($"account di ruolo ({r.RoleLabel}) — non personale");
        if (r.IsFree) w.Add("provider gratuito — verifica SMTP meno affidabile");
        if (r.IsCatchall)
        {
            w.Add("catch-all rilevato — il dominio accetta tutti i destinatari");
            if (!r.SmtpCheck) w.Add("SMTP ha rifiutato ma il dominio è catch-all: impossibile distinguere mailbox");
        }
        if (r.ValidFormat && r.DomainValid && r.SmtpCheck && r.IsCatchall)
            w.Add("accettato ma dominio catch-all: verificare manualmente");
        return w;
    }

    /// <summary>verify_email._extract_names_from_display</summary>
    public static (string First, string Last) ExtractNamesFromDisplay(string display)
    {
        var name = display.Trim();
        if (name.Length == 0) return ("", "");
        if (name.Contains(','))
        {
            var p = name.Split(',', 2).Select(x => x.Trim()).ToArray();
            return (p[1], p[0]);
        }
        var parts = name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return parts.Length switch
        {
            1 => (parts[0], ""),
            2 => (parts[0], parts[1]),
            _ => (parts[0], parts[^1]),
        };
    }

    /// <summary>verify_email._extract_names_from_email</summary>
    public static (string First, string Last) ExtractNamesFromEmail(string email)
    {
        var local = email.Split('@', 2)[0];
        foreach (var sep in new[] { '.', '_', '-' })
        {
            if (!local.Contains(sep)) continue;
            var parts = Regex.Split(local, Regex.Escape(sep.ToString()) + "+").Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
            if (parts.Count >= 2) return (parts[0], parts[^1]);
        }
        return ("", "");
    }

    /// <summary>verify_email._get_domain_guess_patterns</summary>
    public static string[] DomainGuessPatterns(string domain)
    {
        string[] italy = ["{fn}.{ln}", "{fi}.{ln}", "{fn}_{ln}", "{fi}_{ln}", "{fn}{ln}", "{ln}.{fn}", "{fn}-{ln}", "{ln}.{fi}"];
        string[] ms365 = ["{fn}.{ln}", "{fi}{ln}", "{fn}", "{ln}"];
        string[] gws = ["{fn}.{ln}", "{fn}{ln}", "{fi}{ln}"];
        if (domain.EndsWith(".it")) return italy;
        if (new[] { "microsoft", "office365", "outlook" }.Any(domain.Contains)) return ms365;
        if (new[] { "google", "workspace" }.Any(domain.Contains)) return gws;
        return italy;
    }

    /// <summary>email.utils.parseaddr ridotto: "Nome Cognome &lt;indirizzo&gt;" oppure indirizzo semplice.</summary>
    public static (string Display, string Address) ParseAddress(string raw)
    {
        var s = raw.Trim();
        var lt = s.LastIndexOf('<');
        var gt = s.LastIndexOf('>');
        if (lt >= 0 && gt > lt)
            return (s[..lt].Trim().Trim('"').Trim(), s[(lt + 1)..gt].Trim());
        return ("", s);
    }
}
