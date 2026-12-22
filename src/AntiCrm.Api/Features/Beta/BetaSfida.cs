using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;

namespace AntiCrm.Api.Features.Beta;

public sealed record SfidaBeta(string Token, string Domanda);

public enum EsitoSfida { Valida, Scaduta, TroppoPresto, Errata, GiaUsata }

/// <summary>
/// Controllo anti-bot minimale e senza servizi esterni: una domanda di calcolo scritta a parole, firmata e cifrata dal
/// server, che scade e si usa una volta sola. Non ferma un attaccante determinato: toglie di mezzo i moduli compilati alla cieca.
/// Si accompagna al campo trappola, al tempo minimo e al limite di richieste per indirizzo.
/// </summary>
public sealed class BetaSfida(IDataProtectionProvider dp)
{
    public static readonly TimeSpan Durata = TimeSpan.FromMinutes(20);
    public static readonly TimeSpan TempoMinimo = TimeSpan.FromSeconds(3);

    private static readonly string[] Parole = ["zero", "uno", "due", "tre", "quattro", "cinque", "sei", "sette", "otto", "nove", "dieci"];
    private readonly ITimeLimitedDataProtector _protettore = dp.CreateProtector("anticrm.beta.sfida").ToTimeLimitedDataProtector();
    private readonly ConcurrentDictionary<string, DateTime> _usate = new();

    /// <summary>L'orologio: i test lo spostano.</summary>
    public Func<DateTime> Adesso { get; set; } = () => DateTime.UtcNow;

    private sealed record Contenuto(int Risposta, DateTime Creata, string Nonce);

    public SfidaBeta Nuova()
    {
        var a = RandomNumberGenerator.GetInt32(2, 10);
        var b = RandomNumberGenerator.GetInt32(2, 10);
        var nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(8));
        var token = _protettore.Protect(JsonSerializer.Serialize(new Contenuto(a + b, Adesso(), nonce)), Durata);
        return new(token, $"Quanto fa {Parole[a]} più {Parole[b]}? (in cifre)");
    }

    public EsitoSfida Verifica(string? token, string? risposta)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 2048) return EsitoSfida.Scaduta;
        Contenuto? c;
        try { c = JsonSerializer.Deserialize<Contenuto>(_protettore.Unprotect(token, out var scadenza)); if (scadenza < DateTimeOffset.UtcNow.AddYears(-1)) return EsitoSfida.Scaduta; }
        catch (Exception ex) when (ex is CryptographicException or JsonException) { return EsitoSfida.Scaduta; }
        if (c is null) return EsitoSfida.Scaduta;
        var ora = Adesso();
        if (ora - c.Creata > Durata) return EsitoSfida.Scaduta;
        if (ora - c.Creata < TempoMinimo) return EsitoSfida.TroppoPresto;
        // Ogni domanda vale per un solo tentativo, giusto o sbagliato: su uno stesso token non si possono provare tutte le risposte.
        foreach (var vecchia in _usate.Where(x => ora - x.Value > Durata).Select(x => x.Key).ToList()) _usate.TryRemove(vecchia, out _);
        if (!_usate.TryAdd(c.Nonce, ora)) return EsitoSfida.GiaUsata;
        return int.TryParse(risposta?.Trim(), out var n) && n == c.Risposta ? EsitoSfida.Valida : EsitoSfida.Errata;
    }
}
