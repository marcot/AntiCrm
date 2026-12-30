namespace AntiCrm.Api.Infrastructure;

/// <summary>Configurazione letta solo da variabili d'ambiente (vedi .env.example).</summary>
public sealed class AppSettings
{
    public string DbPath { get; init; } = "data/anticrm.db";
    public string DataProtectionPath { get; init; } = "data/keys";
    /// <summary>Segreto (base64, almeno 32 byte) per l'hash della lista di esclusione. Se assente, una chiave locale in DataProtectionPath.</summary>
    public string? BlackListKey { get; init; }
    public string AppBaseUrl { get; init; } = "http://localhost:5173";
    public string? ResendApiKey { get; init; }
    public string MailFrom { get; init; } = "anticrm <onboarding@resend.dev>";
    public string? AdminEmail { get; init; }
    /// <summary>ANTICRM_SEED_DEMO=true: crea dati fittizi di prova se il database non ha Aziende.</summary>
    public bool SeedDemo { get; init; }
    public string? AdminPassword { get; init; }
    public int ImportMaxMb { get; init; } = 25;
    public string UploadPath { get; init; } = "data/uploads";
    public bool WorkerEnabled { get; init; } = true;
    /// <summary>Iscrizioni alla beta all'ora per partizione di indirizzo (vedi BetaLimite: l'indirizzo non è affidabile dietro il proxy).</summary>
    public int BetaRateLimit { get; init; } = 20;
    /// <summary>Iscrizioni vere (non tentativi) alla beta all'ora in tutto il sito.</summary>
    public int BetaRateGlobale { get; init; } = 300;
    /// <summary>Email agli Admin all'ora per le nuove iscrizioni.</summary>
    public int BetaEmailAdminOra { get; init; } = 10;
    /// <summary>Righe massime nell'elenco della beta: oltre, le iscrizioni si chiudono.</summary>
    public int BetaMassimo { get; init; } = 50000;
    public int LoginRateLimit { get; init; } = 10;
    /// <summary>Richieste al minuto per utente autenticato (per IP se anonimo): limitatore globale, 429 oltre.</summary>
    public int ApiRateLimit { get; init; } = 120;
    /// <summary>Host esterni da cui l'app può caricare immagini (CSP img-src), es. il dominio dei loghi nei modelli email.</summary>
    public IReadOnlyList<string> CspHostImmagini { get; init; } = [];

    public static AppSettings FromConfiguration(IConfiguration config, string baseDir)
    {
        string? Env(string k) => config[k] is { Length: > 0 } v ? v : null;
        string PathOf(string? v, string def)
        {
            var p = v ?? def;
            return Path.IsPathRooted(p) ? p : Path.GetFullPath(Path.Combine(baseDir, p));
        }
        return new AppSettings
        {
            DbPath = PathOf(Env("ANTICRM_DB_PATH"), "data/anticrm.db"),
            DataProtectionPath = PathOf(Env("ANTICRM_DATA_PROTECTION_PATH"), "data/keys"),
            BlackListKey = Env("ANTICRM_BLACKLIST_KEY"),
            UploadPath = PathOf(Env("ANTICRM_UPLOAD_PATH"), "data/uploads"),
            AppBaseUrl = (Env("APP_BASE_URL") ?? "http://localhost:5173").TrimEnd('/'),
            ResendApiKey = Env("RESEND_API_KEY"),
            MailFrom = Env("MAIL_FROM") ?? "anticrm <onboarding@resend.dev>",
            AdminEmail = Env("ADMIN_EMAIL"),
            SeedDemo = Env("ANTICRM_SEED_DEMO") is "true" or "1",
            AdminPassword = Env("ADMIN_PASSWORD"),
            ImportMaxMb = int.TryParse(Env("ANTICRM_IMPORT_MAX_MB"), out var mb) ? mb : 25,
            WorkerEnabled = Env("ANTICRM_WORKER_ENABLED") is not ("false" or "0"),
            LoginRateLimit = int.TryParse(Env("ANTICRM_LOGIN_RATE_LIMIT"), out var rl) ? rl : 10,
            ApiRateLimit = int.TryParse(Env("ANTICRM_API_RATE_LIMIT"), out var al) ? al : 120,
            BetaRateLimit = int.TryParse(Env("ANTICRM_BETA_RATE_LIMIT"), out var br) ? br : 20,
            BetaRateGlobale = int.TryParse(Env("ANTICRM_BETA_RATE_GLOBALE"), out var bg) ? bg : 300,
            BetaEmailAdminOra = int.TryParse(Env("ANTICRM_BETA_EMAIL_ORA"), out var be) ? be : 10,
            BetaMassimo = int.TryParse(Env("ANTICRM_BETA_MASSIMO"), out var bm) ? bm : 50000,
            CspHostImmagini = SicurezzaHeaders.HostImmagini(Env("ANTICRM_CSP_IMG_HOSTS")),
        };
    }
}
