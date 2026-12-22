using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Odoo;

/// <summary>Un campo di res.partner mostrato nella scheda azienda. Resa: <c>testo</c> legge <see cref="Campo"/>;
/// <c>tipoAccount</c> deriva Cliente/Fornitore da customer_rank e supplier_rank.</summary>
public sealed record CampoOdoo(string Etichetta, string Campo, string Resa);

/// <summary>Configurazione di istanza impostata dall'amministratore (tabella Impostazioni, chiave odoo.config).
/// Non contiene segreti: la chiave API è personale di ogni utente.</summary>
/// <summary>Un campo AntiCRM (sorgente) scritto nel campo Odoo (destinazione) di un partner.</summary>
public sealed record MappaCampoOdoo(string Entita, string Sorgente, string Destinazione, string? ValoreFisso = null);

public sealed record ConfigOdoo(string? Url, string? Database, List<CampoOdoo> Campi, bool MostraNellaScheda = true,
    bool ScritturaAbilitata = false, List<MappaCampoOdoo>? Mappature = null)
{
    /// <summary>Calcolato, non dato: nelle risposte dice alla UI se l'integrazione è pronta.</summary>
    public bool Configurata => !string.IsNullOrWhiteSpace(Url) && !string.IsNullOrWhiteSpace(Database);
}

public sealed record StatoUtenteOdoo(string? Login, string? ChiaveMascherata);

/// <summary>Lettura e scrittura della configurazione Odoo e delle credenziali personali.</summary>
public sealed class OdooStore(AppDbContext db, IDataProtectionProvider dp)
{
    public const string KeyConfig = "odoo.config";
    public const string ResaTesto = "testo";
    public const string ResaTipoAccount = "tipoAccount";
    private const int MaxCampi = 10;
    private const int MaxMappature = 20;

    /// <summary>Campi di res.partner che la mappatura non può scrivere: di sistema, o quelli con cui il partner si trova.</summary>
    private static readonly HashSet<string> CampiVietati =
    [
        "id", "create_uid", "write_uid", "create_date", "write_date", "parent_id", "active", "company_id",
        "is_company", "customer_rank", "supplier_rank", "vat", "email",
    ];

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private IDataProtector Protettore(string utenteId) => dp.CreateProtector("anticrm.odoo.apikey", utenteId);

    public static List<CampoOdoo> CampiPredefiniti() =>
    [
        new("Nome", "name", ResaTesto),
        new("Tipo account", "", ResaTipoAccount),
    ];

    public async Task<ConfigOdoo> ConfigAsync(CancellationToken ct)
    {
        var testo = await db.Impostazioni.AsNoTracking().Where(i => i.Chiave == KeyConfig).Select(i => i.Valore).FirstOrDefaultAsync(ct);
        if (string.IsNullOrEmpty(testo)) return new(null, null, CampiPredefiniti());
        try
        {
            var c = JsonSerializer.Deserialize<ConfigOdoo>(testo, Json);
            return c is null ? new(null, null, CampiPredefiniti()) : c with { Campi = c.Campi ?? CampiPredefiniti(), Mappature = c.Mappature ?? [] };
        }
        catch (JsonException) { return new(null, null, CampiPredefiniti()); }
    }

    public async Task SalvaConfigAsync(ConfigOdoo c, CancellationToken ct)
    {
        var valore = JsonSerializer.Serialize(c, Json);
        var i = await db.Impostazioni.FindAsync([KeyConfig], ct);
        if (i is null) db.Impostazioni.Add(new Impostazione { Chiave = KeyConfig, Valore = valore });
        else i.Valore = valore;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Login e chiave dell'utente, con la chiave già mascherata per la UI.</summary>
    public async Task<StatoUtenteOdoo> StatoUtenteAsync(string utenteId, CancellationToken ct)
    {
        var credenziali = await CredenzialiAsync(utenteId, ct);
        var login = await db.Users.AsNoTracking().Where(u => u.Id == utenteId).Select(u => u.OdooLogin).FirstOrDefaultAsync(ct);
        return new(login, credenziali is null ? null : Maschera(credenziali.Value.Chiave));
    }

    /// <summary>Credenziali personali in chiaro, da usare solo lato server per la chiamata a Odoo. Null se mancano o non si decifrano.</summary>
    public async Task<(string Login, string Chiave)?> CredenzialiAsync(string utenteId, CancellationToken ct)
    {
        var u = await db.Users.AsNoTracking().Where(x => x.Id == utenteId)
            .Select(x => new { x.OdooLogin, x.OdooChiaveProtetta }).FirstOrDefaultAsync(ct);
        if (u?.OdooLogin is not { Length: > 0 } login || u.OdooChiaveProtetta is not { Length: > 0 } protetta) return null;
        try { return (login, Protettore(utenteId).Unprotect(protetta)); }
        catch (CryptographicException) { return null; }
    }

    public async Task SalvaCredenzialiAsync(string utenteId, string login, string chiave, CancellationToken ct)
    {
        var u = await db.Users.FindAsync([utenteId], ct) ?? throw new InvalidOperationException("Utente non trovato");
        u.OdooLogin = login;
        u.OdooChiaveProtetta = Protettore(utenteId).Protect(chiave);
        await db.SaveChangesAsync(ct);
    }

    public async Task CancellaCredenzialiAsync(string utenteId, CancellationToken ct)
    {
        var u = await db.Users.FindAsync([utenteId], ct) ?? throw new InvalidOperationException("Utente non trovato");
        u.OdooLogin = null;
        u.OdooChiaveProtetta = null;
        await db.SaveChangesAsync(ct);
    }

    public static string Maschera(string valore) => $"…{valore[^Math.Min(6, valore.Length)..]}";

    /// <summary>Messaggio del primo problema della configurazione, null se valida.</summary>
    public static string? ValidaConfig(ConfigOdoo c)
    {
        if (!string.IsNullOrWhiteSpace(c.Url) && !UrlValido(c.Url.Trim())) return "L'indirizzo di Odoo deve iniziare con http:// o https:// e non può contenere credenziali";
        if (!string.IsNullOrWhiteSpace(c.Database) && !System.Text.RegularExpressions.Regex.IsMatch(c.Database.Trim(), "^[A-Za-z0-9_.-]{1,100}$"))
            return "Il nome del database Odoo contiene caratteri non validi";
        if (c.Campi.Count > MaxCampi) return $"Al massimo {MaxCampi} campi";
        var mappature = c.Mappature ?? [];
        if (mappature.Count > MaxMappature) return $"Al massimo {MaxMappature} campi di scrittura";
        var viste = new HashSet<string>();
        foreach (var m in mappature)
        {
            if (m.Entita is not (SorgentiOdoo.Azienda or SorgentiOdoo.Contatto)) return "L'entità della scrittura verso Odoo non è valida";
            var fisso = string.IsNullOrEmpty(m.Sorgente);
            if (!fisso && !SorgentiOdoo.Esiste(m.Entita, m.Sorgente)) return $"Il campo AntiCRM «{m.Sorgente}» non si può scrivere verso Odoo";
            if (fisso && m.ValoreFisso is null) return "Una mappatura a valore fisso deve avere il valore impostato";
            if (!System.Text.RegularExpressions.Regex.IsMatch(m.Destinazione ?? "", "^[a-z][a-z0-9_]{0,63}$"))
                return $"Il nome del campo Odoo «{m.Destinazione}» non è valido";
            if (CampiVietati.Contains(m.Destinazione!))
                return $"Il campo Odoo «{m.Destinazione}» non si può scrivere: serve a trovare il partner o è di sistema";
            // Il comment dell'azienda è riservato alle note di AntiCRM (Note, Descrizione servizi, Competenze).
            if (m.Entita == SorgentiOdoo.Azienda && m.Destinazione == "comment")
                return "Per le aziende il campo Odoo «comment» è riservato alle note di AntiCRM: non si può mappare";
            if (!viste.Add($"{m.Entita}|{m.Destinazione}")) return $"Il campo Odoo «{m.Destinazione}» è scritto due volte";
        }
        foreach (var campo in c.Campi)
        {
            if (string.IsNullOrWhiteSpace(campo.Etichetta) || campo.Etichetta.Length > 60) return "Ogni campo deve avere un'etichetta di al massimo 60 caratteri";
            if (campo.Resa == ResaTipoAccount) continue;
            if (campo.Resa != ResaTesto) return "La resa del campo non è valida";
            if (!System.Text.RegularExpressions.Regex.IsMatch(campo.Campo ?? "", "^[a-z][a-z0-9_]{0,63}$"))
                return $"Il nome del campo Odoo «{campo.Campo}» non è valido";
        }
        return null;
    }

    /// <summary>Solo http/https, senza credenziali nell'URL e senza l'indirizzo di link-local (metadati cloud).
    /// Gli indirizzi privati restano consentiti: le istanze self-hosted spesso sono in rete interna.</summary>
    private static bool UrlValido(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return false;
        if (!string.IsNullOrEmpty(uri.UserInfo)) return false;
        if (IPAddress.TryParse(uri.Host, out var ip) && IsLinkLocal(ip)) return false;
        return true;
    }

    private static bool IsLinkLocal(IPAddress ip) => OdooConnessione.NonConsentito(ip);
}
