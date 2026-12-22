using System.Security.Cryptography;
using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.SharePoint;

/// <summary>Configurazione di istanza impostata dall'amministratore (chiave email.office365).
/// Non contiene segreti: il token è personale di ogni utente.</summary>
/// <param name="InvioDiretto">Consente di inviare le email direttamente: il collegamento chiede anche Mail.Send.</param>
public sealed record ConfigOffice365(bool Attiva, string? TenantId, string? ClientId, bool InvioDiretto = false)
{
    /// <summary>Scope da chiedere quando l'utente collega l'account.</summary>
    public string ScopeCollegamento => InvioDiretto ? GraphClient.ScopeMailInvio : GraphClient.ScopeMail;
}

/// <summary>Stato dell'account Office 365 di un utente.</summary>
public sealed record StatoUtenteOffice365(string? Login, bool Collegato, string? AccountEmail, string? AccountNome);

/// <summary>Lettura e scrittura della configurazione Office 365 e delle credenziali personali per la bozza email.</summary>
public sealed class Office365Store(AppDbContext db, IDataProtectionProvider dp)
{
    public const string KeyConfig = "email.office365";
    public const string KeySecret = "email.office365.client-secret";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private IDataProtector Protettore(string utenteId) => dp.CreateProtector("anticrm.office365.token", utenteId);
    private IDataProtector ProtettoreSegreto() => dp.CreateProtector("anticrm.office365.client-secret");

    public async Task<ConfigOffice365> ConfigAsync(CancellationToken ct)
    {
        var testo = await db.Impostazioni.AsNoTracking().Where(i => i.Chiave == KeyConfig).Select(i => i.Valore).FirstOrDefaultAsync(ct);
        if (string.IsNullOrEmpty(testo)) return new(false, null, null);
        try { return JsonSerializer.Deserialize<ConfigOffice365>(testo, Json) ?? new(false, null, null); }
        catch (JsonException) { return new(false, null, null); }
    }

    public Task SalvaConfigAsync(ConfigOffice365 c, CancellationToken ct)
    {
        var valore = JsonSerializer.Serialize(c, Json);
        var i = db.Impostazioni.FirstOrDefault(x => x.Chiave == KeyConfig);
        if (i is null) db.Impostazioni.Add(new Impostazione { Chiave = KeyConfig, Valore = valore });
        else i.Valore = valore;
        return db.SaveChangesAsync(ct);
    }

    /// <summary>Segreto client dell'app Entra dedicata a Outlook, cifrato separatamente dai token utente.</summary>
    public async Task<string?> SegretoAsync(CancellationToken ct)
    {
        var valore = await db.Impostazioni.AsNoTracking().Where(i => i.Chiave == KeySecret).Select(i => i.Valore).FirstOrDefaultAsync(ct);
        if (valore is not { Length: > 0 }) return null;
        try { return ProtettoreSegreto().Unprotect(valore); }
        catch (CryptographicException) { return null; }
    }

    public async Task<bool> SegretoImpostatoAsync(CancellationToken ct) => await SegretoAsync(ct) is not null;

    /// <summary>
    /// Elenca perché le bozze Outlook non sono utilizzabili per l'utente (vuoto = tutto a posto).
    /// Distingue «mancante» da «presente ma non decifrabile» (tipico quando cambiano le chiavi Data Protection).
    /// </summary>
    public async Task<IReadOnlyList<MotivoOffice365>> DiagnosticaAsync(string utenteId, CancellationToken ct)
    {
        var motivi = new List<MotivoOffice365>();
        var cfg = await ConfigAsync(ct);
        if (!cfg.Attiva)
            motivi.Add(new("config.non-attiva", "Le bozze Outlook non sono attivate dall'amministratore",
                $"Impostazione «{KeyConfig}» con attiva=false (Setup › Outlook / Office 365)"));
        if (string.IsNullOrWhiteSpace(cfg.TenantId))
            motivi.Add(new("config.tenant-mancante", "Tenant ID non configurato", $"Impostazione «{KeyConfig}»: tenantId vuoto"));
        if (string.IsNullOrWhiteSpace(cfg.ClientId))
            motivi.Add(new("config.client-mancante", "Client ID non configurato", $"Impostazione «{KeyConfig}»: clientId vuoto"));

        var cifrato = await db.Impostazioni.AsNoTracking().Where(i => i.Chiave == KeySecret).Select(i => i.Valore).FirstOrDefaultAsync(ct);
        if (cifrato is not { Length: > 0 })
            motivi.Add(new("config.segreto-mancante", "Segreto client dell'app Outlook non impostato",
                $"Impostazione «{KeySecret}» assente o vuota"));
        else
        {
            try { ProtettoreSegreto().Unprotect(cifrato); }
            catch (CryptographicException ex)
            {
                motivi.Add(new("config.segreto-illeggibile", "Il segreto client salvato non è leggibile: reinseriscilo nel Setup",
                    $"{ex.GetType().Name}: {ex.Message} (le chiavi Data Protection sono cambiate o non sono persistite?)"));
            }
        }

        var u = await db.Users.AsNoTracking().Where(x => x.Id == utenteId)
            .Select(x => new { x.Office365TokenProtetto, x.Office365Login, x.Office365AccountEmail }).FirstOrDefaultAsync(ct);
        if (u is null)
            motivi.Add(new("utente.non-trovato", "Utente non trovato", $"Nessun utente con id «{utenteId}»"));
        else if (u.Office365TokenProtetto is not { Length: > 0 })
            motivi.Add(new("utente.non-collegato", "Non hai ancora collegato il tuo account Microsoft",
                "Nessun refresh token salvato per l'utente (Impostazioni utente › Office 365 › Accedi con Office.com)"));
        else
        {
            try { Protettore(utenteId).Unprotect(u.Office365TokenProtetto); }
            catch (CryptographicException ex)
            {
                motivi.Add(new("utente.token-illeggibile", "Il token Microsoft salvato non è più leggibile: ricollega l'account",
                    $"{ex.GetType().Name}: {ex.Message} (le chiavi Data Protection sono cambiate o non sono persistite?)"));
            }
        }
        return motivi;
    }

    public async Task SalvaSegretoAsync(string? segreto, CancellationToken ct)
    {
        var i = await db.Impostazioni.FindAsync([KeySecret], ct);
        if (string.IsNullOrWhiteSpace(segreto))
        {
            if (i is not null) db.Impostazioni.Remove(i);
        }
        else
        {
            var valore = ProtettoreSegreto().Protect(segreto.Trim());
            if (i is null) db.Impostazioni.Add(new Impostazione { Chiave = KeySecret, Valore = valore });
            else i.Valore = valore;
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Stato utente: login, se ha un token e nome/email dell'account collegato.</summary>
    public async Task<StatoUtenteOffice365> StatoUtenteAsync(string utenteId, CancellationToken ct)
    {
        var token = await TokenAsync(utenteId, ct);
        var u = await db.Users.AsNoTracking().Where(x => x.Id == utenteId)
            .Select(x => new { Login = x.Office365Login ?? "", x.Office365TokenProtetto, x.Office365AccountEmail, x.Office365AccountNome })
            .FirstOrDefaultAsync(ct);
        if (u is null) return new(null, false, null, null);
        return new(u.Login, token is not null, u.Office365AccountEmail, u.Office365AccountNome);
    }

    /// <summary>Refresh token in chiaro, da usare solo lato server. Null se manca o non si decifra.</summary>
    public async Task<string?> TokenAsync(string utenteId, CancellationToken ct)
    {
        var u = await db.Users.AsNoTracking().Where(x => x.Id == utenteId)
            .Select(x => x.Office365TokenProtetto).FirstOrDefaultAsync(ct);
        if (u is not { Length: > 0 }) return null;
        try { return Protettore(utenteId).Unprotect(u); }
        catch (CryptographicException) { return null; }
    }

    public async Task SalvaCredenzialiAsync(string utenteId, string login, string refreshToken, CancellationToken ct)
    {
        var u = await db.Users.FindAsync([utenteId], ct) ?? throw new InvalidOperationException("Utente non trovato");
        u.Office365Login = login;
        u.Office365TokenProtetto = Protettore(utenteId).Protect(refreshToken);
        await db.SaveChangesAsync(ct);
    }

    public async Task CancellaCredenzialiAsync(string utenteId, CancellationToken ct)
    {
        var u = await db.Users.FindAsync([utenteId], ct) ?? throw new InvalidOperationException("Utente non trovato");
        u.Office365Login = null;
        u.Office365TokenProtetto = null;
        await db.SaveChangesAsync(ct);
    }

    public async Task SalvaFirmaAsync(string utenteId, string firma, CancellationToken ct)
    {
        var u = await db.Users.FindAsync([utenteId], ct) ?? throw new InvalidOperationException("Utente non trovato");
        u.Office365Firma = string.IsNullOrWhiteSpace(firma) ? null : firma;
        await db.SaveChangesAsync(ct);
    }

    public async Task<string?> FirmaAsync(string utenteId, CancellationToken ct)
    {
        var u = await db.Users.AsNoTracking().Where(x => x.Id == utenteId)
            .Select(x => x.Office365Firma).FirstOrDefaultAsync(ct);
        return u;
    }

    /// <summary>Verifica che Tenant ID e Client ID siano validi quando vengono impostati.</summary>
    public static string? ValidaConfig(ConfigOffice365 c)
    {
        if (c.Attiva)
        {
            if (string.IsNullOrWhiteSpace(c.TenantId)) return "Il Tenant ID è obbligatorio";
            if (c.TenantId.Contains('/') || c.TenantId.Contains(' ')) return "Il Tenant ID non è valido";
            if (string.IsNullOrWhiteSpace(c.ClientId)) return "Il Client ID è obbligatorio";
            if (!Guid.TryParse(c.ClientId, out _)) return "Il Client ID deve essere un GUID";
        }
        return null;
    }
}
