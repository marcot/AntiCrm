using System.Security.Cryptography;
using System.Text;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Mcp;

/// <summary>Genera e verifica token MCP senza conservare il segreto in chiaro.</summary>
public static class McpTokenService
{
    public const string Schema = "mcp";
    public const string DurataDefault = "settimana";
    public const string Giorno = "giorno";
    public const string Settimana = "settimana";
    public const string Mese = "mese";
    public const string TreMesi = "tre-mesi";
    public const string SeiMesi = "sei-mesi";
    public const string Anno = "anno";
    public const string NessunaScadenza = "nessuna";

    public sealed record Creata(ChiaveMcp Chiave, string Token);

    public static Creata Genera(string nome, string utenteId, bool solaLettura, string durata, string? creataDa, DateTime ora)
    {
        if (!TryCalcolaScadenza(durata, ora, out var scadeIl)) throw new ArgumentException("Durata token MCP non valida", nameof(durata));
        var prefisso = Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant();
        var segreto = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var chiave = new ChiaveMcp
        {
            Nome = nome, UtenteId = utenteId, SolaLettura = solaLettura, Attiva = true,
            Prefisso = prefisso, HashSegreto = Hash(segreto), CreatedAt = ora, CreatedBy = creataDa, ScadeIl = scadeIl,
        };
        return new Creata(chiave, $"{Schema}_{prefisso}_{segreto}");
    }

    /// <summary>Calcola la scadenza di un token MCP a partire dalla durata scelta in amministrazione.</summary>
    public static bool TryCalcolaScadenza(string? durata, DateTime ora, out DateTime? scadeIl)
    {
        switch (durata?.Trim().ToLowerInvariant())
        {
            case Giorno:
                scadeIl = ora.AddDays(1);
                return true;
            case Settimana:
            case null:
            case "":
                scadeIl = ora.AddDays(7);
                return true;
            case Mese:
                scadeIl = ora.AddMonths(1);
                return true;
            case TreMesi:
                scadeIl = ora.AddMonths(3);
                return true;
            case SeiMesi:
                scadeIl = ora.AddMonths(6);
                return true;
            case Anno:
                scadeIl = ora.AddYears(1);
                return true;
            case NessunaScadenza:
                scadeIl = null;
                return true;
            default:
                scadeIl = null;
                return false;
        }
    }

    public static string? DaHeader(string? authorization)
    {
        const string bearer = "Bearer ";
        if (authorization is null || !authorization.StartsWith(bearer, StringComparison.Ordinal)) return null;
        var token = authorization[bearer.Length..].Trim();
        return token.StartsWith(Schema + "_", StringComparison.Ordinal) ? token : null;
    }

    public static async Task<(ChiaveMcp Chiave, AppUser Utente)?> VerificaAsync(AppDbContext db, string token, DateTime ora, CancellationToken ct)
    {
        var parti = token.Split('_', 3);
        if (parti.Length != 3 || parti[0] != Schema) return null;
        var chiave = await db.ChiaviMcp.AsNoTracking().FirstOrDefaultAsync(c => c.Prefisso == parti[1] && c.Attiva
            && (c.ScadeIl == null || c.ScadeIl > ora), ct);
        if (chiave is null) return null;
        byte[] atteso;
        try { atteso = Convert.FromHexString(chiave.HashSegreto); }
        catch (FormatException) { return null; }
        var ricevuto = SHA256.HashData(Encoding.UTF8.GetBytes(parti[2]));
        if (!CryptographicOperations.FixedTimeEquals(atteso, ricevuto)) return null;
        var utente = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == chiave.UtenteId, ct);
        if (utente is null || !utente.Attivo || utente.LockoutEnd is { } fine && fine > ora) return null;
        return (chiave, utente);
    }

    private static string Hash(string segreto) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(segreto))).ToLowerInvariant();
}
