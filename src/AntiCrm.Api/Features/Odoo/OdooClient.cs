using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Xml;
using AntiCrm.Api.Domain;
using Microsoft.Extensions.Caching.Memory;

namespace AntiCrm.Api.Features.Odoo;

public static class StatoOdoo
{
    public const string NonConfigurato = "nonConfigurato";
    /// <summary>L'amministratore ha nascosto la sezione nella scheda azienda: Odoo non viene interrogato.</summary>
    public const string Disattivato = "disattivato";
    public const string SenzaChiave = "senzaChiave";
    public const string SenzaPiva = "senzaPiva";
    public const string SenzaEmail = "senzaEmail";
    public const string Ok = "ok";
    public const string NonTrovato = "nonTrovato";
    public const string NonAutorizzato = "nonAutorizzato";
    public const string NonRaggiungibile = "nonRaggiungibile";
}

public sealed record RigaOdoo(string Etichetta, string? Valore);

/// <summary>Esito della ricerca per Partita IVA. Non contiene mai la chiave API.</summary>
public sealed record RisultatoOdoo(string Stato, string? Messaggio = null, IReadOnlyList<RigaOdoo>? Righe = null, string? Link = null, int Altri = 0, bool Scrivibile = false);

public sealed record ProvaOdoo(bool Ok, string Messaggio, long Millisecondi);

/// <summary>
/// Interroga Odoo via XML-RPC con le credenziali personali dell'utente. Le chiamate passano dal cache in
/// memoria, così riaprire la scheda non ribatte su Odoo. La ricerca avviene solo quando la scheda azienda la chiede,
/// dopo il primo render (endpoint separato): non rallenta la pagina.
/// </summary>
public sealed partial class OdooClient(IHttpClientFactory http, OdooStore store, IMemoryCache cache, ILogger<OdooClient> log)
{
    private static readonly TimeSpan TtlEsito = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan TtlGuasto = TimeSpan.FromSeconds(30);
    private static readonly string[] CampiFissi = ["id", "name", "vat", "email", "write_date", "is_company", "parent_id", "customer_rank", "supplier_rank"];

    public Task<RisultatoOdoo> CercaAziendaAsync(string utenteId, string partitaIva, CancellationToken ct) =>
        CercaAsync(utenteId, ChiaveCacheAzienda(utenteId, partitaIva), cfg => RicercaAzienda(cfg, partitaIva), ct);

    public static string ChiaveCacheAzienda(string utenteId, string partitaIva) => $"odoo:{utenteId}:{partitaIva}";

    public static string ChiaveCachePersona(string utenteId, string email) => $"odoo:persona:{utenteId}:{email.ToLowerInvariant()}";

    /// <summary>Persona (res.partner che non è un'azienda) con questa email, per la scheda contatto. L'email è già normalizzata.</summary>
    public Task<RisultatoOdoo> CercaPersonaAsync(string utenteId, string email, CancellationToken ct) =>
        CercaAsync(utenteId, ChiaveCachePersona(utenteId, email), _ => RicercaPersona(email), ct);

    private async Task<RisultatoOdoo> CercaAsync(string utenteId, string chiaveCache, Func<ConfigOdoo, Ricerca> costruisci, CancellationToken ct)
    {
        var cfg = await store.ConfigAsync(ct);
        if (!cfg.Configurata) return new(StatoOdoo.NonConfigurato);
        if (!cfg.MostraNellaScheda) return new(StatoOdoo.Disattivato);
        var cred = await store.CredenzialiAsync(utenteId, ct);
        if (cred is null) return new(StatoOdoo.SenzaChiave);

        if (cache.TryGetValue(chiaveCache, out RisultatoOdoo? trovato) && trovato is not null) return trovato;

        var esito = await EseguiRicercaAsync(cfg, cred.Value, costruisci(cfg), ct);
        if (esito.Stato is StatoOdoo.Ok or StatoOdoo.NonTrovato) cache.Set(chiaveCache, esito, TtlEsito);
        else if (esito.Stato == StatoOdoo.NonRaggiungibile) cache.Set(chiaveCache, esito, TtlGuasto);
        return esito;
    }

    /// <summary>Come cercare un partner in Odoo: il dominio per il ilike, il criterio con cui scartare i falsi positivi,
    /// l'ordine per scegliere la scheda da mostrare, e i campi da restituire.</summary>
    private sealed record Ricerca(
        object[] Dominio,
        Func<Dictionary<string, object?>, bool> Corrisponde,
        Func<Dictionary<string, object?>, int> Ordine,
        IReadOnlyList<CampoOdoo> Righe);

    private static Ricerca RicercaAzienda(ConfigOdoo cfg, string partitaIva) => new(
        [new object[] { "vat", "ilike", partitaIva }],
        // Il ilike trova anche le P.IVA con altre cifre: il confronto è sulla forma normalizzata (prefisso IT, zeri).
        d => KeyNormalizer.PartitaIva(d.GetValueOrDefault("vat") as string) == partitaIva,
        // Tra più società con la stessa P.IVA si prende quella senza genitore.
        d => d.GetValueOrDefault("is_company") is true && !HaGenitore(d) ? 0 : 1,
        cfg.Campi);

    private static Ricerca RicercaPersona(string email) => new(
        [new object[] { "email", "=ilike", email }, new object[] { "is_company", "=", false }],
        d => d.GetValueOrDefault("email") is string e && string.Equals(e, email, StringComparison.OrdinalIgnoreCase),
        _ => 0,
        CampiPersona);

    /// <summary>Campi fissi della persona nella scheda contatto. Non sono configurabili: la scheda contatto è una sola.</summary>
    public static readonly IReadOnlyList<CampoOdoo> CampiPersona =
    [
        new("Nome", "name", OdooStore.ResaTesto),
        new("Email", "email", OdooStore.ResaTesto),
        new("Telefono", "phone", OdooStore.ResaTesto),
        new("Ruolo", "function", OdooStore.ResaTesto),
        new("Azienda", "parent_id", OdooStore.ResaTesto),
        new("Tipo account", "", OdooStore.ResaTipoAccount),
    ];

    /// <summary>Verifica login e chiave con authenticate. Usata alla registrazione delle credenziali e per «Prova connessione».</summary>
    public async Task<ProvaOdoo> VerificaAsync(ConfigOdoo cfg, string login, string chiave, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var uid = await AutenticaAsync(cfg, login, chiave, ct);
            return uid is null
                ? new(false, "Login o chiave Odoo non validi", sw.ElapsedMilliseconds)
                : new(true, "Connessione riuscita", sw.ElapsedMilliseconds);
        }
        catch (OdooFaultException ex)
        {
            return new(false, ex.Message, sw.ElapsedMilliseconds);
        }
        catch (Exception ex) when (EccezioneDiRete(ex))
        {
            if (ct.IsCancellationRequested) throw;
            log.LogWarning("Odoo non raggiungibile durante la verifica: {Tipo}", ex.GetType().Name);
            return new(false, "Odoo non raggiungibile o risposta non valida", sw.ElapsedMilliseconds);
        }
    }

    /// <summary>Toglie dalla cache la ricerca dell'utente, così la scheda mostra il partner aggiornato dopo una scrittura.</summary>
    public void InvalidaCache(string utenteId, ContestoScrittura ctx)
    {
        cache.Remove(ctx.Entita == SorgentiOdoo.Azienda
            ? ChiaveCacheAzienda(utenteId, ctx.Chiave)
            : ChiaveCachePersona(utenteId, ctx.Chiave));
        // La scrittura dell'azienda può creare o aggiornare il Contatto principale: anche la sua scheda va riletta.
        if (ctx.ContattoPrincipale?.Email?.Trim() is { Length: > 0 } email)
            cache.Remove(ChiaveCachePersona(utenteId, email));
    }

    /// <summary>«Prova connessione» per l'utente corrente, con le sue credenziali personali.</summary>
    public async Task<ProvaOdoo> ProvaAsync(string utenteId, CancellationToken ct)
    {
        var cfg = await store.ConfigAsync(ct);
        if (!cfg.Configurata) return new(false, "Imposta prima l'indirizzo e il database di Odoo", 0);
        var cred = await store.CredenzialiAsync(utenteId, ct);
        if (cred is null) return new(false, "Inserisci il tuo login e la tua chiave API nelle impostazioni personali", 0);
        return await VerificaAsync(cfg, cred.Value.Login, cred.Value.Chiave, ct);
    }

    private async Task<RisultatoOdoo> EseguiRicercaAsync(ConfigOdoo cfg, (string Login, string Chiave) cred, Ricerca ricerca, CancellationToken ct)
    {
        try
        {
            var uid = await AutenticaAsync(cfg, cred.Login, cred.Chiave, ct);
            if (uid is null) return new(StatoOdoo.NonAutorizzato, "Login o chiave Odoo non validi");

            var opzioni = new Dictionary<string, object?>
            {
                ["fields"] = CampiDaLeggere(ricerca.Righe),
                ["limit"] = 20,
                ["context"] = new Dictionary<string, object?> { ["active_test"] = true },
            };
            var risposta = await ChiamaAsync(cfg.Url!, "object", "execute_kw",
                [cfg.Database!, uid.Value, cred.Chiave, "res.partner", "search_read", new object[] { ricerca.Dominio }, opzioni], ct);

            var corrispondenze = (risposta as List<object?> ?? new List<object?>())
                .OfType<Dictionary<string, object?>>()
                .Where(ricerca.Corrisponde)
                .OrderBy(ricerca.Ordine)
                .ToList();
            if (corrispondenze.Count == 0) return new(StatoOdoo.NonTrovato);

            var partner = corrispondenze[0];
            var id = partner.GetValueOrDefault("id") is int i ? i : 0;
            var righe = ricerca.Righe.Select(c => new RigaOdoo(c.Etichetta, Valore(c, partner))).ToList();
            return new(StatoOdoo.Ok, null, righe, $"{cfg.Url!.TrimEnd('/')}/web#id={id}&model=res.partner&view_type=form", corrispondenze.Count - 1);
        }
        catch (OdooFaultException ex)
        {
            // Un fault di accesso (utente senza diritti sul modello) è «non autorizzato»; il resto è un problema dell'istanza.
            var accesso = ex.Message.Contains("AccessError", StringComparison.OrdinalIgnoreCase)
                || ex.Message.Contains("access", StringComparison.OrdinalIgnoreCase);
            return new(accesso ? StatoOdoo.NonAutorizzato : StatoOdoo.NonRaggiungibile, ex.Message);
        }
        catch (Exception ex) when (EccezioneDiRete(ex))
        {
            if (ct.IsCancellationRequested) throw;
            log.LogWarning("Ricerca Odoo fallita: {Tipo}", ex.GetType().Name);
            return new(StatoOdoo.NonRaggiungibile, "Odoo non raggiungibile o risposta non valida");
        }
    }

    /// <summary>Restituisce l'uid, o null se Odoo rifiuta login e chiave. Un fault lancia OdooFaultException.</summary>
    private async Task<int?> AutenticaAsync(ConfigOdoo cfg, string login, string chiave, CancellationToken ct)
    {
        var uid = await ChiamaAsync(cfg.Url!, "common", "authenticate",
            [cfg.Database!, login, chiave, new Dictionary<string, object?>()], ct);
        return uid is int id && id > 0 ? id : null;
    }

    private async Task<object?> ChiamaAsync(string url, string servizio, string metodo, IEnumerable<object> parametri, CancellationToken ct)
    {
        using var corpo = new StringContent(XmlRpc.Richiesta(metodo, parametri), Encoding.UTF8, "text/xml");
        using var risposta = await http.CreateClient("odoo").PostAsync($"{url.TrimEnd('/')}/xmlrpc/2/{servizio}", corpo, ct);
        var testo = await risposta.Content.ReadAsStringAsync(ct);
        // Odoo risponde con un fault XML anche con stato HTTP di errore: il fault si legge, il resto è rete.
        if (!risposta.IsSuccessStatusCode && !testo.Contains("<fault>", StringComparison.Ordinal))
            throw new HttpRequestException($"HTTP {(int)risposta.StatusCode}");
        return XmlRpc.Leggi(testo);
    }

    private static string[] CampiDaLeggere(IEnumerable<CampoOdoo> righe) =>
        CampiFissi.Concat(righe.Where(c => c.Resa == OdooStore.ResaTesto && !string.IsNullOrWhiteSpace(c.Campo))
            .Select(c => c.Campo)).Distinct().ToArray();

    private static bool HaGenitore(Dictionary<string, object?> partner) => partner.GetValueOrDefault("parent_id") is List<object?>;

    private static string? Valore(CampoOdoo campo, Dictionary<string, object?> partner)
    {
        if (campo.Resa == OdooStore.ResaTipoAccount)
        {
            var cliente = partner.GetValueOrDefault("customer_rank") is int c && c > 0;
            var fornitore = partner.GetValueOrDefault("supplier_rank") is int f && f > 0;
            return cliente && fornitore ? "Cliente e fornitore" : cliente ? "Cliente" : fornitore ? "Fornitore" : "Nessuno";
        }
        return ValoreTesto(partner.GetValueOrDefault(campo.Campo));
    }

    /// <summary>Odoo restituisce i campi vuoti come false e i many2one come [id, nome].</summary>
    private static string? ValoreTesto(object? v) => v switch
    {
        string s when s.Length > 0 => s,
        int i => i.ToString(CultureInfo.InvariantCulture),
        double d => d.ToString(CultureInfo.InvariantCulture),
        List<object?> { Count: 2 } l when l[1] is string nome => nome,
        _ => null,
    };

    private static bool EccezioneDiRete(Exception ex) =>
        ex is HttpRequestException or TaskCanceledException or XmlException or FormatException or InvalidCastException or IOException;
}
