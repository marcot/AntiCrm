using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Infrastructure;
using AntiCrm.Enrichment.LinkedIn;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Arricchimento;

/// <summary>
/// Potenza e prudenza dell'engine dei job (Setup › Arricchimenti). Tutti i valori hanno un predefinito e si leggono a ogni
/// giro del worker: una modifica vale subito, senza riavvio.
/// <para>Workers: elementi elaborati in parallelo in tutto. Smtp, Llm, Web: parallelismo per risorsa. LinkedIn: un item alla
/// volta per account e una richiesta alla volta per cookie; il campo LinkedIn è ignorato, resta solo per
/// compatibilità del contratto. ReferentiPerAzienda: quante persone «Trova referenti» importa al massimo per Azienda.
/// Tentativi: quante volte si prova un elemento che fallisce per un errore temporaneo. AttesaRitentativoSecondi: attesa
/// prima del secondo tentativo (raddoppia a ogni tentativo). ItemBloccatoMinuti: dopo quanto un elemento «in corso» si
/// considera interrotto e viene segnalato.</para>
/// <para>LinkedInGiornaliero, LinkedInRicercheGiornaliere, LinkedInProfiliGiornalieri: budget giornaliero di ciascun account
/// LinkedIn in elementi avviati, ricerche e letture di profili; 0 = nessun tetto per ricerche e profili.
/// Si controllano all'avvio di ogni elemento: quello in corso finisce anche se supera il tetto.</para>
/// <para>LinkedInRicercheOrarie, LinkedInProfiliOrari: tetto per account nell'ora UTC corrente; 0 = nessun tetto.
/// Un tipo che dichiara il costo massimo (<see cref="ICostoLinkedIn"/>) parte solo se il costo entra nel residuo dell'ora.</para>
/// </summary>
public sealed record LimitiRisorse(int Smtp = 4, int LinkedIn = 1, int Llm = 2, int Web = 2, int LinkedInGiornaliero = 100, int Workers = 4,
    int ReferentiPerAzienda = 50, int Tentativi = 3, int AttesaRitentativoSecondi = 30, int ItemBloccatoMinuti = 30,
    int LinkedInRicercheGiornaliere = 100, int LinkedInProfiliGiornalieri = 250, int LinkedInRicercheOrarie = 10, int LinkedInProfiliOrari = 20)
{
    public const int BudgetLinkedInMax = 10_000;

    public const int WorkersMax = 64;
    public const int ParallelismoMax = 64;

    public static readonly LimitiRisorse Predefiniti = new();

    /// <summary>Profili pronti: cambiano solo il parallelismo, il resto resta com'è.</summary>
    public static readonly (string Id, int Workers, int Smtp, int Web, int Llm)[] Profili =
    [
        ("prudente", 2, 2, 1, 1),
        ("standard", 4, 4, 2, 2),
        ("potente", 16, 8, 6, 4),
    ];

    /// <summary>Messaggio del primo valore fuori intervallo, null se tutti validi.</summary>
    public string? Errore() =>
        Workers is < 1 or > WorkersMax ? $"Il numero di workers deve essere compreso tra 1 e {WorkersMax}"
        : Smtp is < 1 or > ParallelismoMax || Web is < 1 or > ParallelismoMax || Llm is < 1 or > ParallelismoMax
            ? $"Le esecuzioni in parallelo per risorsa devono essere fra 1 e {ParallelismoMax}"
        : ReferentiPerAzienda is < 1 or > 200 ? "I referenti per azienda devono essere fra 1 e 200"
        : Tentativi is < 1 or > 10 ? "I tentativi devono essere fra 1 e 10"
        : AttesaRitentativoSecondi is < 1 or > 3600 ? "L'attesa fra i tentativi deve essere fra 1 secondo e 1 ora"
        : ItemBloccatoMinuti is < 5 or > 1440 ? "Il tempo oltre cui un elemento è considerato bloccato deve essere fra 5 minuti e 24 ore"
        : LinkedInRicercheGiornaliere is < 0 or > BudgetLinkedInMax || LinkedInProfiliGiornalieri is < 0 or > BudgetLinkedInMax
            ? $"Le ricerche e i profili LinkedIn al giorno devono essere fra 0 (nessun tetto) e {BudgetLinkedInMax:N0}"
        : LinkedInRicercheOrarie is < 0 or > BudgetLinkedInMax || LinkedInProfiliOrari is < 0 or > BudgetLinkedInMax
            ? $"Le ricerche e i profili LinkedIn all'ora devono essere fra 0 (nessun tetto) e {BudgetLinkedInMax:N0}"
        : null;

    /// <summary>Un valore corrotto o fuori scala non deve fermare il worker né autorizzare un burst illimitato.</summary>
    public LimitiRisorse Limitati() => this with
    {
        Workers = Math.Clamp(Workers, 1, WorkersMax),
        Smtp = Math.Clamp(Smtp, 1, ParallelismoMax),
        Web = Math.Clamp(Web, 1, ParallelismoMax),
        Llm = Math.Clamp(Llm, 1, ParallelismoMax),
        ReferentiPerAzienda = Math.Clamp(ReferentiPerAzienda, 1, 200),
        Tentativi = Math.Clamp(Tentativi, 1, 10),
        AttesaRitentativoSecondi = Math.Clamp(AttesaRitentativoSecondi, 1, 3600),
        ItemBloccatoMinuti = Math.Clamp(ItemBloccatoMinuti, 5, 1440),
        LinkedInRicercheGiornaliere = Math.Clamp(LinkedInRicercheGiornaliere, 0, BudgetLinkedInMax),
        LinkedInProfiliGiornalieri = Math.Clamp(LinkedInProfiliGiornalieri, 0, BudgetLinkedInMax),
        LinkedInRicercheOrarie = Math.Clamp(LinkedInRicercheOrarie, 0, BudgetLinkedInMax),
        LinkedInProfiliOrari = Math.Clamp(LinkedInProfiliOrari, 0, BudgetLinkedInMax),
    };
}

/// <summary>Informazioni non sensibili mostrate nel setup sulla Query Key Spamhaus.</summary>
public sealed record SpamhausInfo(string? Mascherato, bool Configurato, string Origine);

/// <summary>
/// Impostazioni degli arricchimenti salvate nel DB (tabella Impostazioni): soglie, limiti e stato dei problemi
/// LinkedIn. Il cookie `li_at` è un'impostazione personale di ogni utente (Setup › LinkedIn, cifrata con Data
/// Protection) e non ha un fallback condiviso.
/// </summary>
public sealed class ImpostazioniArricchimento(AppDbContext db, IDataProtectionProvider dp, IConfiguration config, AppSettings settings)
{
    private const string KeySoglie = "arricchimento.soglie";
    private const string KeyRuoli = "arricchimento.ruoli-ordine";
    private const string KeyLimiti = "arricchimento.limiti";
    private const string KeyProxyEmail = "arricchimento.email.proxy-pubblici";
    private const string KeyNumeroProxyEmail = "arricchimento.email.numero-proxy";
    private const string KeyMinimoProxySpamhaus = "arricchimento.email.spamhaus.minimo-proxy";
    private const string KeySpamhausProxy = "arricchimento.email.spamhaus";
    private const string KeySpamhausQueryKey = "arricchimento.email.spamhaus.query-key";
    private const string EnvSpamhausQueryKey = "SPAMHAUS_QUERY_KEY";
    private const string KeyEngineAttivo = "arricchimento.engine-attivo";
    private const string KeyIndovinaPrincipale = "arricchimento.principale.indovina-email";
    private const string KeyClassificaTipo = "arricchimento.azienda.classifica-tipo";
    private const string KeyMonitorInvioOutlookMinuti = "arricchimento.email.outlook.monitoraggio-minuti";

    /// <summary>Numero di proxy SOCKS5 da tenere pronti per la verifica email. È anche il traguardo a cui si ferma
    /// la validazione al primo avvio: un valore basso riduce il tempo della prima verifica.</summary>
    public const int NumeroProxyEmailDefault = 20;
    public const int NumeroProxyEmailMax = 200;
    /// <summary>Minimo di proxy puliti richiesto per accettare un pool parziale dopo il filtro Spamhaus.</summary>
    public const int MinimoProxySpamhausDefault = 10;
    public const int MinimoProxySpamhausMax = 200;
    public const int MonitorInvioOutlookMinutiDefault = 60;
    public const int MonitorInvioOutlookMinutiMax = 1440;
    private const string KeyLiAtStato = "linkedin.stato";
    private const string KeyFermoLinkedIn = "linkedin.fermo";

    /// <summary>Il cookie dell'utente è cifrato con uno scopo legato al suo id, oltre a quello dell'applicazione.</summary>
    private IDataProtector ProtettorePer(string utenteId) => dp.CreateProtector("anticrm.linkedin.li_at", utenteId);
    private IDataProtector ProtettoreSegreto(string chiave) => dp.CreateProtector("anticrm.impostazioni.arricchimento", chiave);

    private async Task<string?> LeggiAsync(string k, CancellationToken ct) =>
        await db.Impostazioni.AsNoTracking().Where(i => i.Chiave == k).Select(i => i.Valore).FirstOrDefaultAsync(ct);

    private async Task ScriviAsync(string k, string? v, CancellationToken ct)
    {
        var i = await db.Impostazioni.FindAsync([k], ct);
        if (v is null)
        {
            if (i is not null) db.Impostazioni.Remove(i);
        }
        else if (i is null) db.Impostazioni.Add(new Impostazione { Chiave = k, Valore = v });
        else i.Valore = v;
        await db.SaveChangesAsync(ct);
    }

    private async Task<(string? Valore, bool DaImpostazione, bool Illeggibile)> SegretoDettagliAsync(
        string chiave, string variabileAmbiente, CancellationToken ct)
    {
        if (await LeggiAsync(chiave, ct) is { Length: > 0 } salvato)
        {
            try
            {
                var decifrato = ProtettoreSegreto(chiave).Unprotect(salvato).Trim();
                if (decifrato.Length > 0) return (decifrato, true, false);
            }
            catch (System.Security.Cryptography.CryptographicException)
            {
                return (ValoreDaAmbiente(), false, true);
            }
        }
        return (ValoreDaAmbiente(), false, false);

        string? ValoreDaAmbiente() => config[variabileAmbiente] is { Length: > 0 } env && !string.IsNullOrWhiteSpace(env)
            ? env.Trim() : null;
    }

    private async Task<string?> SegretoAsync(string chiave, string variabileAmbiente, CancellationToken ct) =>
        (await SegretoDettagliAsync(chiave, variabileAmbiente, ct)).Valore;

    public async Task<Dictionary<string, int?>> SoglieAsync(CancellationToken ct)
    {
        var s = new Dictionary<string, int?>(SoglieDefault.Valori);
        if (await LeggiAsync(KeySoglie, ct) is { } json)
            // «Trova referenti» crea i Contatti direttamente: la sua vecchia soglia salvata non vale più.
            foreach (var (k, v) in JsonSerializer.Deserialize<Dictionary<string, int?>>(json) ?? [])
                if (k is not ("azienda.trova-referenti" or TrovaReferentiLeggero.TipoJob)) s[k] = v;
        return s;
    }

    public Task SalvaSoglieAsync(Dictionary<string, int?> soglie, CancellationToken ct) =>
        ScriviAsync(KeySoglie, JsonSerializer.Serialize(soglie.Where(x => x.Value is null or (>= 0 and <= 100)).ToDictionary()), ct);

    /// <summary>
    /// L'ordine delle categorie di ruolo scelto da chi amministra (per «Trova referenti»), come indici; null se non
    /// è mai stato cambiato. I nomi si salvano nel DB (robusti ai riordini del codice); qui si traducono in indici,
    /// ignorando i nomi spariti e accodando in fondo le categorie aggiunte dopo.
    /// </summary>
    public Task<int[]?> OrdineRuoliAsync(CancellationToken ct) => OrdineRuoliAsync(db, ct);

    /// <summary>Come <see cref="OrdineRuoliAsync(CancellationToken)"/>, per chi ha solo il DbContext (catalogo, schede).</summary>
    public static async Task<int[]?> OrdineRuoliAsync(AppDbContext db, CancellationToken ct)
    {
        if (await db.Impostazioni.AsNoTracking().Where(i => i.Chiave == KeyRuoli).Select(i => i.Valore).FirstOrDefaultAsync(ct) is not { } json)
            return null;
        List<string> nomi;
        try { nomi = JsonSerializer.Deserialize<List<string>>(json) ?? []; }
        catch (JsonException) { return null; }
        var perNome = People.CategorieRuoliDescrizioni.Select((c, i) => (c.Nome, i)).ToDictionary(x => x.Nome, x => x.i);
        var indici = nomi.Where(perNome.ContainsKey).Select(n => perNome[n]).Distinct().ToList();
        if (indici.Count == 0) return null;
        for (var i = 0; i < People.CategorieRuoliDescrizioni.Length; i++)
            if (!indici.Contains(i)) indici.Add(i);
        return [.. indici];
    }

    public Task SalvaOrdineRuoliAsync(IEnumerable<string> nomi, CancellationToken ct) =>
        ScriviAsync(KeyRuoli, JsonSerializer.Serialize(nomi.ToList()), ct);

    /// <summary>Il tetto giornaliero di richieste LinkedIn di partenza: la variabile d'ambiente, altrimenti 100.</summary>
    public int LinkedInGiornalieroPredefinito() => int.TryParse(config["LINKEDIN_DAILY_LIMIT"], out var l) ? l : 100;

    public async Task<LimitiRisorse> LimitiAsync(CancellationToken ct)
    {
        var limiti = await LeggiAsync(KeyLimiti, ct) is { } json
            ? JsonSerializer.Deserialize<LimitiRisorse>(json) ?? new()
            : new LimitiRisorse(LinkedInGiornaliero: LinkedInGiornalieroPredefinito());
        return limiti.Limitati();
    }

    public Task SalvaLimitiAsync(LimitiRisorse l, CancellationToken ct) => ScriviAsync(KeyLimiti, JsonSerializer.Serialize(l), ct);

    /// <summary>
    /// «Indovina email» automatico sul Contatto principale senza email. Attivo per impostazione predefinita: si disattiva
    /// salvando «false», e la riga viene rimossa quando torna attivo.
    /// </summary>
    public static async Task<bool> IndovinaEmailPrincipaleAttivoAsync(AppDbContext db, CancellationToken ct) =>
        await db.Impostazioni.AsNoTracking().Where(i => i.Chiave == KeyIndovinaPrincipale).Select(i => i.Valore).FirstOrDefaultAsync(ct) is not "false";

    public Task<bool> IndovinaEmailPrincipaleAttivoAsync(CancellationToken ct) => IndovinaEmailPrincipaleAttivoAsync(db, ct);

    public Task SalvaIndovinaEmailPrincipaleAsync(bool attivo, CancellationToken ct) =>
        ScriviAsync(KeyIndovinaPrincipale, attivo ? null : "false", ct);

    /// <summary>
    /// «Classifica tipo azienda» automatico a ogni salvataggio di un'Azienda senza Tipo. Attivo per impostazione
    /// predefinita: si disattiva salvando «false», e la riga viene rimossa quando torna attivo.
    /// </summary>
    public static async Task<bool> ClassificaTipoAutomaticoAttivoAsync(AppDbContext db, CancellationToken ct) =>
        await db.Impostazioni.AsNoTracking().Where(i => i.Chiave == KeyClassificaTipo).Select(i => i.Valore).FirstOrDefaultAsync(ct) is not "false";

    public Task<bool> ClassificaTipoAutomaticoAttivoAsync(CancellationToken ct) => ClassificaTipoAutomaticoAttivoAsync(db, ct);

    public Task SalvaClassificaTipoAutomaticoAsync(bool attivo, CancellationToken ct) =>
        ScriviAsync(KeyClassificaTipo, attivo ? null : "false", ct);

    /// <summary>Durata massima del monitoraggio degli NDR Outlook, in minuti; default un'ora.</summary>
    public async Task<int> MonitorInvioOutlookMinutiAsync(CancellationToken ct) =>
        await LeggiAsync(KeyMonitorInvioOutlookMinuti, ct) is { } v && int.TryParse(v, out var n)
            ? Math.Clamp(n, 1, MonitorInvioOutlookMinutiMax) : MonitorInvioOutlookMinutiDefault;

    public Task SalvaMonitorInvioOutlookMinutiAsync(int minuti, CancellationToken ct) =>
        ScriviAsync(KeyMonitorInvioOutlookMinuti, Math.Clamp(minuti, 1, MonitorInvioOutlookMinutiMax).ToString(), ct);

    /// <summary>Se usa la rotazione di proxy pubblici SOCKS5 per la verifica SMTP (disattivata per impostazione predefinita).</summary>
    public async Task<bool> ProxyEmailPubbliciAsync(CancellationToken ct) =>
        await LeggiAsync(KeyProxyEmail, ct) is { } valore && bool.TryParse(valore, out var attivo) && attivo;

    public Task SalvaProxyEmailPubbliciAsync(bool attivo, CancellationToken ct) =>
        ScriviAsync(KeyProxyEmail, attivo ? "true" : null, ct);

    /// <summary>Quanti proxy tenere pronti per la verifica email. Default al primo setup (nessun valore salvato).</summary>
    public async Task<int> NumeroProxyEmailAsync(CancellationToken ct) =>
        await LeggiAsync(KeyNumeroProxyEmail, ct) is { } v && int.TryParse(v, out var n)
            ? Math.Clamp(n, 1, NumeroProxyEmailMax) : NumeroProxyEmailDefault;

    public Task SalvaNumeroProxyEmailAsync(int n, CancellationToken ct) =>
        ScriviAsync(KeyNumeroProxyEmail, Math.Clamp(n, 1, NumeroProxyEmailMax).ToString(), ct);

    /// <summary>Minimo di proxy puliti richiesto dopo Spamhaus; mantiene il comportamento precedente se non salvato.</summary>
    public async Task<int> MinimoProxySpamhausAsync(CancellationToken ct) =>
        await LeggiAsync(KeyMinimoProxySpamhaus, ct) is { } v && int.TryParse(v, out var n)
            ? Math.Clamp(n, 1, MinimoProxySpamhausMax) : MinimoProxySpamhausDefault;

    public Task SalvaMinimoProxySpamhausAsync(int n, CancellationToken ct) =>
        ScriviAsync(KeyMinimoProxySpamhaus, Math.Clamp(n, 1, MinimoProxySpamhausMax).ToString(), ct);

    /// <summary>Query key Spamhaus: DB cifrato, con <c>SPAMHAUS_QUERY_KEY</c> come ripiego.</summary>
    public Task<string?> SpamhausQueryKeyAsync(CancellationToken ct) =>
        SegretoAsync(KeySpamhausQueryKey, EnvSpamhausQueryKey, ct);

    /// <summary>Il filtro Spamhaus è usabile solo se l'Admin lo ha attivato e la query key esiste.</summary>
    public async Task<bool> VerificaProxySpamhausAsync(CancellationToken ct) =>
        await LeggiAsync(KeySpamhausProxy, ct) is "true" && await SpamhausQueryKeyAsync(ct) is { Length: > 0 };

    public async Task<SpamhausInfo> SpamhausInfoAsync(CancellationToken ct)
    {
        var dettagli = await SegretoDettagliAsync(KeySpamhausQueryKey, EnvSpamhausQueryKey, ct);
        var origine = dettagli.Valore is null
            ? dettagli.Illeggibile ? "illeggibile" : "assente"
            : dettagli.DaImpostazione ? "impostazione" : "ambiente";
        return new SpamhausInfo(dettagli.Valore is null ? null : MascheraSegreto(dettagli.Valore),
            dettagli.Valore is not null, origine);
    }

    /// <summary>Null = lascia invariato; una stringa vuota cancella l'impostazione salvata.</summary>
    public Task SalvaSpamhausQueryKeyAsync(string? valore, CancellationToken ct) =>
        ScriviAsync(KeySpamhausQueryKey,
            string.IsNullOrWhiteSpace(valore) ? null : ProtettoreSegreto(KeySpamhausQueryKey).Protect(valore.Trim()), ct);

    public async Task SalvaVerificaProxySpamhausAsync(bool attivo, CancellationToken ct) =>
        await ScriviAsync(KeySpamhausProxy,
            attivo && (await SpamhausQueryKeyAsync(ct) is { Length: > 0 }) ? "true" : null, ct);

    private static string MascheraSegreto(string valore) => $"…{valore[^Math.Min(6, valore.Length)..]}";

    /// <summary>
    /// Se l'engine dei job è attivo. La variabile d'ambiente resta il valore iniziale; un valore salvato dall'Admin
    /// permette di fermare o avviare il worker senza riavviare l'API.
    /// </summary>
    public async Task<bool> EngineAttivoAsync(CancellationToken ct) =>
        await LeggiAsync(KeyEngineAttivo, ct) is { } valore && bool.TryParse(valore, out var attivo)
            ? attivo
            : settings.WorkerEnabled;

    public Task SalvaEngineAttivoAsync(bool attivo, CancellationToken ct) =>
        ScriviAsync(KeyEngineAttivo, attivo ? "true" : "false", ct);

    /// <summary>Il cookie personale dell'utente; non esiste un cookie condiviso.</summary>
    public Task<string?> CookieLinkedInAsync(string? utenteId, CancellationToken ct) =>
        utenteId is { Length: > 0 } id ? CookieProprioAsync(id, ct) : Task.FromResult<string?>(null);

    public const string PaginaLinkedIn = "Setup › LinkedIn";

    /// <summary>
    /// Perché manca un cookie utilizzabile, o null se c'è. Un cookie salvato che non si decifra più (chiavi di
    /// Data Protection cambiate, per esempio dopo un ripristino da un'altra installazione) non è «mancante»:
    /// va detto, altrimenti l'utente vede «impostalo» su un valore che crede già impostato.
    /// </summary>
    public async Task<string?> MotivoCookieMancanteAsync(string? utenteId, CancellationToken ct)
    {
        if (await CookieLinkedInAsync(utenteId, ct) is not null) return null;
        var proprioSalvato = utenteId is { Length: > 0 } id &&
            await db.Users.AsNoTracking().AnyAsync(u => u.Id == id && u.LinkedinCookieProtetto != null, ct);
        if (proprioSalvato)
            return $"Il tuo cookie LinkedIn salvato non si può più leggere (chiavi di cifratura cambiate, per esempio dopo un ripristino): reinseriscilo in {PaginaLinkedIn}";
        return $"Manca il tuo cookie LinkedIn (li_at): impostalo in {PaginaLinkedIn}. Il cookie è personale: ogni utente imposta il proprio";
    }

    /// <summary>Cookie cifrato dell'utente, se l'ha impostato in Setup › LinkedIn.</summary>
    public async Task<string?> CookieProprioAsync(string utenteId, CancellationToken ct)
    {
        var protetto = await db.Users.AsNoTracking().Where(u => u.Id == utenteId).Select(u => u.LinkedinCookieProtetto)
            .FirstOrDefaultAsync(ct);
        if (protetto is null) return null;
        try { return ProtettorePer(utenteId).Unprotect(protetto); }
        catch (System.Security.Cryptography.CryptographicException) { return null; }
    }

    public async Task SalvaCookieUtenteAsync(string utenteId, string? valore, CancellationToken ct)
    {
        var u = await db.Users.FindAsync([utenteId], ct) ?? throw new InvalidOperationException("Utente inesistente");
        u.LinkedinCookieProtetto = string.IsNullOrWhiteSpace(valore) ? null : ProtettorePer(utenteId).Protect(valore.Trim());
        u.LiAtAggiornatoIl = u.LinkedinCookieProtetto is null ? null : DateTime.UtcNow;
        u.LiAtScadeIl = null;
        await db.SaveChangesAsync(ct);
        // Un cookie nuovo è una sessione nuova: il problema precedente non c'entra più.
        await SegnalaLinkedInAsync(utenteId, null, ct);
    }

    /// <summary>
    /// Salva il li_at ruotato da LinkedIn, solo se è valido (non vuoto, non «delete me», diverso dal precedente) e se
    /// il cookie salvato è ancora quello con cui la sessione è partita: se nel frattempo l'utente ne ha incollato un altro, vince
    /// l'utente. Torna vero se ha scritto. Il valore non va mai nei log.
    /// </summary>
    public async Task<bool> SalvaCookieRuotatoAsync(string utenteId, string precedente, string? nuovo, DateTime? scadeIl, CancellationToken ct)
    {
        nuovo = nuovo?.Trim().Trim('"');
        if (string.IsNullOrEmpty(nuovo) || nuovo.Equals("delete me", StringComparison.OrdinalIgnoreCase) || nuovo == precedente) return false;
        var u = await db.Users.FindAsync([utenteId], ct);
        if (u is null) return false;
        // Mai il valore in cache del contesto: se l'utente ha incollato un cookie nel frattempo, si confronta con quello vero.
        await db.Entry(u).ReloadAsync(ct);
        if (u.LinkedinCookieProtetto is null) return false;
        string salvato;
        try { salvato = ProtettorePer(utenteId).Unprotect(u.LinkedinCookieProtetto); }
        catch (System.Security.Cryptography.CryptographicException) { return false; }
        if (salvato != precedente) return false;
        u.LinkedinCookieProtetto = ProtettorePer(utenteId).Protect(nuovo);
        u.LiAtAggiornatoIl = DateTime.UtcNow;
        u.LiAtScadeIl = scadeIl;
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>Cookie personale mostrabile in UI: le ultime cifre, senza esporre il valore completo.</summary>
    public async Task<(string? Mascherato, string? Origine)> CookieUtenteAsync(string? utenteId, CancellationToken ct)
    {
        if (utenteId is { Length: > 0 } id && await CookieProprioAsync(id, ct) is { } proprio)
            return (Maschera(proprio), "proprio");
        return (null, null);
    }

    public static string Maschera(string cookie) => $"…{cookie[^Math.Min(6, cookie.Length)..]}";

    /// <summary>Ultimo problema noto della sessione LinkedIn dell'utente (es. cookie scaduto).</summary>
    public Task<string?> StatoLinkedInAsync(string? utenteId, CancellationToken ct) =>
        utenteId is { Length: > 0 } id ? LeggiAsync($"{KeyLiAtStato}:{id}", ct) : Task.FromResult<string?>(null);

    public Task SegnalaLinkedInAsync(string? utenteId, string? problema, CancellationToken ct) =>
        utenteId is { Length: > 0 } id ? ScriviAsync($"{KeyLiAtStato}:{id}", problema, ct) : Task.CompletedTask;

    /// <summary>La pausa graduata dopo l'ultimo blocco LinkedIn dell'utente, anche se già finita; null se mai bloccato.</summary>
    public async Task<FermoLinkedIn.Stato?> FermoLinkedInAsync(string? utenteId, CancellationToken ct) =>
        utenteId is { Length: > 0 } id ? FermoLinkedIn.Leggi(await LeggiAsync($"{KeyFermoLinkedIn}:{id}", ct)) : null;

    /// <summary>Registra un nuovo blocco LinkedIn dell'utente e restituisce la pausa che ne segue.</summary>
    public async Task<FermoLinkedIn.Stato?> RegistraBloccoLinkedInAsync(string? utenteId, string? dettaglio, CancellationToken ct)
    {
        if (utenteId is not { Length: > 0 } id) return null;
        var stato = FermoLinkedIn.DopoBlocco(await FermoLinkedInAsync(id, ct), DateTime.UtcNow, dettaglio is { Length: > 500 } ? dettaglio[..500] : dettaglio);
        await ScriviAsync($"{KeyFermoLinkedIn}:{id}", FermoLinkedIn.Serializza(stato), ct);
        return stato;
    }

    /// <summary>Il motivo di pausa se l'utente è in una pausa graduata ancora in corso, altrimenti null.</summary>
    public async Task<string?> MotivoFermoLinkedInAsync(string? utenteId, CancellationToken ct) =>
        await FermoLinkedInAsync(utenteId, ct) is { } f && f.Attivo(DateTime.UtcNow) ? FermoLinkedIn.Motivo(f) : null;
}
