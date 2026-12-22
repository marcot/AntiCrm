using System.Security.Cryptography;
using System.Text;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Enrichment.Company;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Admin;

/// <summary>Valori mostrati nella pagina Setup › Impostazioni (Modello AI, Ricerca web, Email): segreti mascherati e origine del valore.</summary>
public sealed record ImpostazioniApplicazioneDto(
    string? LlmProvider, string? AnthropicChiave, string? AnthropicModello,
    string? OpenAiChiave, string? OpenAiBaseUrl, string? OpenAiModello,
    string? SearxngUrl, string? ResendChiave, string? Mittente,
    Dictionary<string, string> Origine);

/// <summary>Modifica parziale: null = lascia com'è, stringa vuota = cancella (torna al valore d'ambiente).</summary>
public sealed record SalvaImpostazioniApplicazione(
    string? LlmProvider, string? AnthropicChiave, string? AnthropicModello,
    string? OpenAiChiave, string? OpenAiBaseUrl, string? OpenAiModello,
    string? SearxngUrl, string? ResendChiave, string? Mittente);

/// <summary>
/// Impostazioni dell'applicazione modificabili dall'interfaccia (Setup › Impostazioni (Modello AI, Ricerca web, Email)): modello
/// linguistico, ricerca web ed email. I valori stanno nella tabella Impostazioni (i segreti cifrati con Data
/// Protection) e le variabili d'ambiente restano come ripiego: si parte da lì e la UI li può sostituire.
/// Restano solo nell'ambiente le impostazioni di avvio (percorsi, chiavi di Data Protection, URL pubblico,
/// primo amministratore, dimensione massima dei file di import).
/// </summary>
public sealed class ImpostazioniApplicazione(AppDbContext db, IDataProtectionProvider dp, IConfiguration config)
{
    public const string KeyLlmProvider = "llm.provider";
    public const string KeyAnthropicChiave = "llm.anthropic.chiave";
    public const string KeyAnthropicModello = "llm.anthropic.modello";
    public const string KeyOpenAiChiave = "llm.openai.chiave";
    public const string KeyOpenAiBaseUrl = "llm.openai.baseUrl";
    public const string KeyOpenAiModello = "llm.openai.modello";
    public const string KeySearxng = "ricerca.searxng";
    public const string KeyResend = "postino.resend.chiave";
    public const string KeyMittente = "postino.mittente";

    public const string MittentePredefinito = "anticrm <onboarding@resend.dev>";

    private IDataProtector ProtettoreSegreto(string chiave) => dp.CreateProtector("anticrm.impostazioni", chiave);

    private async Task<string?> LeggiValoreAsync(string chiave, CancellationToken ct) =>
        await db.Impostazioni.AsNoTracking().Where(i => i.Chiave == chiave).Select(i => i.Valore).FirstOrDefaultAsync(ct);

    private async Task ScriviValoreAsync(string chiave, string? valore, CancellationToken ct)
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

    /// <summary>Valore dal DB, altrimenti dalla variabile d'ambiente indicata.</summary>
    private async Task<string?> ValoreAsync(string chiave, string variabileAmbiente, CancellationToken ct)
    {
        if (await LeggiValoreAsync(chiave, ct) is { Length: > 0 } salvato) return salvato;
        return config[variabileAmbiente] is { Length: > 0 } env ? env : null;
    }

    /// <summary>Segreto: nel DB è cifrato, nell'ambiente in chiaro.</summary>
    private async Task<string?> SegretoAsync(string chiave, string variabileAmbiente, CancellationToken ct)
    {
        if (await LeggiValoreAsync(chiave, ct) is { Length: > 0 } cifrato)
        {
            try { return ProtettoreSegreto(chiave).Unprotect(cifrato); }
            catch (CryptographicException) { }
        }
        return config[variabileAmbiente] is { Length: > 0 } env ? env : null;
    }

    /// <summary>Vero se nel DB c'è un segreto che non si decifra più (chiavi di Data Protection cambiate).</summary>
    private async Task<bool> IlleggibileAsync(string chiave, CancellationToken ct)
    {
        if (await LeggiValoreAsync(chiave, ct) is not { Length: > 0 } cifrato) return false;
        try { ProtettoreSegreto(chiave).Unprotect(cifrato); return false; }
        catch (CryptographicException) { return true; }
    }

    public const string PaginaModello = "Setup › Impostazioni › Modello AI";

    /// <summary>
    /// Perché non c'è un modello utilizzabile: chiave salvata ma illeggibile, provider senza la sua chiave,
    /// provider sconosciuto o nessuna chiave. Serve a non dire «non configurato» a chi l'ha configurato.
    /// </summary>
    public async Task<string> MotivoModelloAssenteAsync(CancellationToken ct)
    {
        var cfg = await ConfigLlmAsync(ct);
        var provider = cfg.Provider?.Trim().ToLowerInvariant();
        foreach (var (chiave, nome, valore) in new[] { (KeyAnthropicChiave, "Anthropic", cfg.AnthropicApiKey), (KeyOpenAiChiave, "OpenAI", cfg.OpenAiApiKey) })
            if (valore is null && await IlleggibileAsync(chiave, ct) && (provider is null || provider == nome.ToLowerInvariant()))
                return $"La chiave {nome} salvata non si può più leggere (chiavi di cifratura cambiate, per esempio dopo un ripristino): reinseriscila in {PaginaModello}";
        if (provider is { Length: > 0 } and not ("anthropic" or "openai"))
            return $"Provider del modello non riconosciuto ({cfg.Provider}): scegline uno in {PaginaModello}";
        if (provider == "anthropic" && cfg.OpenAiApiKey is not null)
            return $"Il provider scelto è Anthropic ma c'è solo la chiave OpenAI: inserisci la chiave Anthropic o scegli «Automatico» in {PaginaModello}";
        if (provider == "openai" && cfg.AnthropicApiKey is not null)
            return $"Il provider scelto è OpenAI ma c'è solo la chiave Anthropic: inserisci la chiave OpenAI o scegli «Automatico» in {PaginaModello}";
        return $"Nessun modello linguistico configurato: inserisci una chiave in {PaginaModello}";
    }

    /// <summary>Vero se il valore in uso è ancora quello della variabile d'ambiente.</summary>
    private async Task<bool> DaAmbienteAsync(string chiave, string variabileAmbiente, CancellationToken ct) =>
        await LeggiValoreAsync(chiave, ct) is not { Length: > 0 } && config[variabileAmbiente] is { Length: > 0 };

    // ---- Lettura per i consumatori

    /// <summary>La configurazione del modello linguistico: DB se c'è, altrimenti variabili d'ambiente.</summary>
    public async Task<ModelloLlmConfig> ConfigLlmAsync(CancellationToken ct) => new(
        Provider: await ValoreAsync(KeyLlmProvider, "LLM_PROVIDER", ct),
        AnthropicApiKey: await SegretoAsync(KeyAnthropicChiave, "ANTHROPIC_API_KEY", ct),
        AnthropicModel: await ValoreAsync(KeyAnthropicModello, "ANTHROPIC_MODEL", ct),
        OpenAiApiKey: await SegretoAsync(KeyOpenAiChiave, "OPENAI_API_KEY", ct),
        OpenAiBaseUrl: await ValoreAsync(KeyOpenAiBaseUrl, "OPENAI_BASE_URL", ct),
        OpenAiModel: await ValoreAsync(KeyOpenAiModello, "OPENAI_MODEL", ct));

    /// <summary>URL dell'istanza SearXNG per la ricerca web (facoltativo).</summary>
    public Task<string?> SearxngAsync(CancellationToken ct) => ValoreAsync(KeySearxng, "SEARXNG_URL", ct);

    /// <summary>Chiave Resend per l'invio delle email: senza chiave le email finiscono nel log.</summary>
    public Task<string?> ResendChiaveAsync(CancellationToken ct) => SegretoAsync(KeyResend, "RESEND_API_KEY", ct);

    public async Task<string> MittenteAsync(CancellationToken ct) =>
        await ValoreAsync(KeyMittente, "MAIL_FROM", ct) ?? MittentePredefinito;

    // ---- Lettura e scrittura per la pagina

    public async Task<ImpostazioniApplicazioneDto> LeggiAsync(CancellationToken ct)
    {
        var origine = new Dictionary<string, string>();
        async Task<(string? Mascherato, string? Valore)> Segreto(string chiave, string variabile)
        {
            var valore = await SegretoAsync(chiave, variabile, ct);
            origine[chiave] = valore is null ? await IlleggibileAsync(chiave, ct) ? "illeggibile" : "assente"
                : await DaAmbienteAsync(chiave, variabile, ct) ? "ambiente" : "impostazione";
            return (valore is null ? null : Maschera(valore), valore);
        }
        async Task<string?> Valore(string chiave, string variabile)
        {
            var valore = await ValoreAsync(chiave, variabile, ct);
            origine[chiave] = valore is null ? "assente" : await DaAmbienteAsync(chiave, variabile, ct) ? "ambiente" : "impostazione";
            return valore;
        }

        var (anthropicChiave, _) = await Segreto(KeyAnthropicChiave, "ANTHROPIC_API_KEY");
        var (openAiChiave, _) = await Segreto(KeyOpenAiChiave, "OPENAI_API_KEY");
        var (resendChiave, _) = await Segreto(KeyResend, "RESEND_API_KEY");

        return new ImpostazioniApplicazioneDto(
            await Valore(KeyLlmProvider, "LLM_PROVIDER"),
            anthropicChiave,
            await Valore(KeyAnthropicModello, "ANTHROPIC_MODEL"),
            openAiChiave,
            await Valore(KeyOpenAiBaseUrl, "OPENAI_BASE_URL"),
            await Valore(KeyOpenAiModello, "OPENAI_MODEL"),
            await Valore(KeySearxng, "SEARXNG_URL"),
            resendChiave,
            await Valore(KeyMittente, "MAIL_FROM"),
            origine);
    }

    /// <summary>Mostra solo le ultime cifre di un segreto (mai il valore intero).</summary>
    public static string Maschera(string valore) => $"…{valore[^Math.Min(6, valore.Length)..]}";

    public async Task SalvaAsync(SalvaImpostazioniApplicazione r, CancellationToken ct)
    {
        async Task Valore(string chiave, string? nuovo)
        {
            if (nuovo is null) return;
            await ScriviValoreAsync(chiave, nuovo.Trim().Length == 0 ? null : nuovo.Trim(), ct);
        }

        await Valore(KeyLlmProvider, r.LlmProvider);
        await Valore(KeyAnthropicModello, r.AnthropicModello);
        await Valore(KeyOpenAiBaseUrl, r.OpenAiBaseUrl);
        await Valore(KeyOpenAiModello, r.OpenAiModello);
        await Valore(KeySearxng, r.SearxngUrl);
        await Valore(KeyMittente, r.Mittente);
        if (r.AnthropicChiave is not null) await SalvaSegretoAsync(KeyAnthropicChiave, r.AnthropicChiave, ct);
        if (r.OpenAiChiave is not null) await SalvaSegretoAsync(KeyOpenAiChiave, r.OpenAiChiave, ct);
        if (r.ResendChiave is not null) await SalvaSegretoAsync(KeyResend, r.ResendChiave, ct);
    }

    private Task SalvaSegretoAsync(string chiave, string? valore, CancellationToken ct) =>
        ScriviValoreAsync(chiave, string.IsNullOrWhiteSpace(valore) ? null : ProtettoreSegreto(chiave).Protect(valore.Trim()), ct);

    /// <summary>Impronta della configurazione: cambia quando cambia qualcosa (per la cache del modello).</summary>
    public static string Impronta(ModelloLlmConfig c)
    {
        var testo = string.Join('|', c.Provider ?? "", c.AnthropicApiKey ?? "", c.AnthropicModel ?? "",
            c.OpenAiApiKey ?? "", c.OpenAiBaseUrl ?? "", c.OpenAiModel ?? "");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(testo)));
    }
}
