using System.Security.Cryptography;
using System.Text;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.ChiaviApi;

/// <summary>
/// Formato del token: <c>ak_&lt;prefisso&gt;_&lt;segreto&gt;</c>. Il prefisso (8 caratteri esadecimali) trova la chiave;
/// il segreto (32 byte casuali in base64url) si confronta con l'hash SHA-256 salvato. Il token completo si mostra una sola volta.
/// </summary>
public static class ChiaveApiService
{
    public const string Schema = "ak";

    public sealed record Creata(ChiaveApi Chiave, string Token);

    public static Creata Genera(string nome, string utenteId, bool soloLettura, string? creataDa, DateTime ora)
    {
        var prefisso = Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant();
        var segreto = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var chiave = new ChiaveApi
        {
            Nome = nome, UtenteId = utenteId, SolaLettura = soloLettura, Attiva = true,
            Prefisso = prefisso, HashSegreto = HashSegreto(segreto), CreatedAt = ora, CreatedBy = creataDa,
        };
        return new Creata(chiave, $"{Schema}_{prefisso}_{segreto}");
    }

    /// <summary>Estrae il token da un header <c>Authorization: Bearer …</c>, se ha il formato di una chiave.</summary>
    public static string? DaHeader(string? authorization)
    {
        const string bearer = "Bearer ";
        if (authorization is null || !authorization.StartsWith(bearer, StringComparison.Ordinal)) return null;
        var token = authorization[bearer.Length..].Trim();
        return token.StartsWith(Schema + "_", StringComparison.Ordinal) ? token : null;
    }

    /// <summary>Chiave e utente validi per il token, o null (chiave inesistente, disattivata, segreto errato, utente disattivato o bloccato).</summary>
    public static async Task<(ChiaveApi Chiave, AppUser Utente)?> VerificaAsync(AppDbContext db, string token, DateTime ora, CancellationToken ct)
    {
        var parti = token.Split('_', 3);
        if (parti.Length != 3 || parti[0] != Schema) return null;
        var chiave = await db.ChiaviApi.AsNoTracking().FirstOrDefaultAsync(c => c.Prefisso == parti[1] && c.Attiva, ct);
        if (chiave is null) return null;
        var atteso = Convert.FromHexString(chiave.HashSegreto);
        var ricevuto = SHA256.HashData(Encoding.UTF8.GetBytes(parti[2]));
        if (!CryptographicOperations.FixedTimeEquals(atteso, ricevuto)) return null;
        var utente = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == chiave.UtenteId, ct);
        if (utente is null || !utente.Attivo || utente.LockoutEnd is { } fine && fine > ora) return null;
        return (chiave, utente);
    }

    private static string HashSegreto(string segreto) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(segreto))).ToLowerInvariant();
}
