using System.Security.Cryptography;
using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.SharePoint;

public enum StatoPubblicazione { NonConfigurata, Ok, Avviso, Errore, DaRicollegare }

/// <summary>Configurazione della pubblicazione (nessun segreto): app, destinazione, frequenza.</summary>
public sealed class ConfigSharePoint
{
    public string? TenantId { get; set; }
    public string? ClientId { get; set; }
    public DateTime? SegretoScade { get; set; }
    public string? SiteId { get; set; }
    public string? SiteNome { get; set; }
    public string? DriveId { get; set; }
    public string? DriveNome { get; set; }
    public string? CartellaId { get; set; }
    public string? CartellaPercorso { get; set; }
    public string? FileId { get; set; }
    public string? FileNome { get; set; }
    public string? FileUrl { get; set; }
    public int FrequenzaMinuti { get; set; } = 15;
    public bool Attiva { get; set; }
    public List<string> ColonneEscluse { get; set; } = [];

    public bool AppConfigurata => !string.IsNullOrWhiteSpace(TenantId) && !string.IsNullOrWhiteSpace(ClientId);
    public bool Destinazione => !string.IsNullOrEmpty(DriveId) && !string.IsNullOrEmpty(FileId);
}

/// <summary>Accesso Microsoft dell'utente collegato. Cifrato nel database: non si mostra e non si registra mai.</summary>
public sealed class TokenSharePoint
{
    public string AccessToken { get; set; } = "";
    public string RefreshToken { get; set; } = "";
    public DateTime ScadeIl { get; set; }
    public string? AccountEmail { get; set; }
    public string? AccountNome { get; set; }
}

/// <summary>Stato della pubblicazione: da qui si decidono banner, email e avvisi agli utenti.</summary>
public sealed class StatoSharePoint
{
    public StatoPubblicazione Stato { get; set; } = StatoPubblicazione.NonConfigurata;
    /// <summary>Motivo in italiano e senza dettagli tecnici: lo vedono anche gli utenti non amministratori.</summary>
    public string? Motivo { get; set; }
    public string? Azione { get; set; }
    public DateTime? AnomaliaDal { get; set; }
    public DateTime? UltimoTentativo { get; set; }
    public DateTime? UltimoSuccesso { get; set; }
    /// <summary>Ultima volta che si è verificato che il foglio corrisponde ai dati (pubblicazione riuscita o dati invariati).</summary>
    public DateTime? UltimoControllo { get; set; }
    public DateTime? ProssimoTentativo { get; set; }
    public int Tentativi { get; set; }
    public string? Impronta { get; set; }
    public string? ETag { get; set; }
    public int Righe { get; set; }
    public long DurataMs { get; set; }
    public string? UltimoEvento { get; set; }
    public DateTime? UltimoEventoIl { get; set; }
    public int Ripetizioni { get; set; }
    public DateTime? EmailAdminIl { get; set; }
    public DateTime? EmailPromemoriaIl { get; set; }
    public bool InRitardoSegnalato { get; set; }
    public DateTime? SegretoAvvisoIl { get; set; }
}

/// <summary>Lettura e scrittura di configurazione, stato, token e segreto nella tabella Impostazioni.</summary>
public sealed class SharePointStore(AppDbContext db, IDataProtectionProvider dp)
{
    public const string KeyConfig = "sharepoint.config";
    public const string KeyStato = "sharepoint.stato";
    public const string KeyToken = "sharepoint.token";
    public const string KeySegreto = "sharepoint.segreto";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private IDataProtector Protettore(string chiave) => dp.CreateProtector("anticrm.impostazioni", chiave);

    private async Task<string?> LeggiAsync(string chiave, CancellationToken ct) =>
        await db.Impostazioni.AsNoTracking().Where(i => i.Chiave == chiave).Select(i => i.Valore).FirstOrDefaultAsync(ct);

    private async Task ScriviAsync(string chiave, string? valore, CancellationToken ct)
    {
        var i = await db.Impostazioni.FindAsync([chiave], ct);
        if (valore is null)
        {
            if (i is not null) db.Impostazioni.Remove(i);
        }
        else if (i is null) db.Impostazioni.Add(new Impostazione { Chiave = chiave, Valore = valore });
        else i.Valore = valore;
        await db.SaveChangesAsync(ct);
    }

    private async Task<T> LeggiJsonAsync<T>(string chiave, CancellationToken ct) where T : new()
    {
        var s = await LeggiAsync(chiave, ct);
        if (string.IsNullOrEmpty(s)) return new T();
        try { return JsonSerializer.Deserialize<T>(s, Json) ?? new T(); } catch (JsonException) { return new T(); }
    }

    public Task<ConfigSharePoint> ConfigAsync(CancellationToken ct) => LeggiJsonAsync<ConfigSharePoint>(KeyConfig, ct);
    public Task SalvaConfigAsync(ConfigSharePoint c, CancellationToken ct) => ScriviAsync(KeyConfig, JsonSerializer.Serialize(c, Json), ct);
    public Task<StatoSharePoint> StatoAsync(CancellationToken ct) => LeggiJsonAsync<StatoSharePoint>(KeyStato, ct);
    public Task SalvaStatoAsync(StatoSharePoint s, CancellationToken ct) => ScriviAsync(KeyStato, JsonSerializer.Serialize(s, Json), ct);

    public async Task<TokenSharePoint?> TokenAsync(CancellationToken ct)
    {
        if (await LeggiAsync(KeyToken, ct) is not { Length: > 0 } cifrato) return null;
        try { return JsonSerializer.Deserialize<TokenSharePoint>(Protettore(KeyToken).Unprotect(cifrato), Json); }
        catch (Exception ex) when (ex is CryptographicException or JsonException) { return null; }
    }

    public Task SalvaTokenAsync(TokenSharePoint? t, CancellationToken ct) =>
        ScriviAsync(KeyToken, t is null ? null : Protettore(KeyToken).Protect(JsonSerializer.Serialize(t, Json)), ct);

    public async Task<string?> SegretoAsync(CancellationToken ct)
    {
        if (await LeggiAsync(KeySegreto, ct) is not { Length: > 0 } cifrato) return null;
        try { return Protettore(KeySegreto).Unprotect(cifrato); } catch (CryptographicException) { return null; }
    }

    public Task SalvaSegretoAsync(string? segreto, CancellationToken ct) =>
        ScriviAsync(KeySegreto, string.IsNullOrEmpty(segreto) ? null : Protettore(KeySegreto).Protect(segreto), ct);

    public async Task<bool> SegretoImpostatoAsync(CancellationToken ct) => await LeggiAsync(KeySegreto, ct) is { Length: > 0 };
}
