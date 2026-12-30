using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Entita;

/// <summary>
/// Categoria di ruolo generale dei Contatti (CEO, CFO, Vendite, IT…), derivata dal Ruolo testuale. È una
/// derivazione in sola lettura: si calcola quando cambia il Ruolo e all'avvio se cambiano le regole nel codice.
/// Non è la categoria dei Ruoli cercati (<see cref="Arricchimento.RuoliCercati"/>), che guida «Trova referenti».
/// La categoria è la prima, in ordine di tabella, con un titolo che corrisponde: l'ordine conta.
/// </summary>
public static class CategorieRuolo
{
    private const string KeyImpronta = "ruoli.categorie.versione";

    private static readonly (string Nome, string[] Pattern)[] Tabella =
    [
        ("CEO", [
            @"\bCEO\b", @"chief\s+executive", @"amministratore\s+(?:delegato|unico)", @"^amministratore$", @"co-?founder",
            @"\bfounder\b", @"fondatore", @"co-?fondatore", @"(?<!product\s)\bowner\b", @"\btitolare\b", @"proprietari[oa]",
            @"imprenditore", @"managing\s+(?:director|partner)", @"general\s+manager", @"direttore\s+generale",
            @"(?<!vice\s)(?<!vice-)\bpresident(?:e)?\b",
        ]),
        ("CFO", [@"\bCFO\b", @"chief\s+financial", @"direttore\s+(?:finanziario|amministrativo)", @"finance\s+director", @"head\s+of\s+finance"]),
        ("COO", [@"\bCOO\b", @"chief\s+operating", @"direttore\s+operativo", @"operations\s+director", @"head\s+of\s+operations"]),
        ("CTO", [@"\bCTO\b", @"chief\s+technology", @"direttore\s+tecnico", @"head\s+of\s+(?:engineering|technology)", @"technical\s+director", @"VP\s+(?:of\s+)?engineering"]),
        ("CIO", [@"\bCIO\b", @"chief\s+information", @"direttore\s+(?:sistemi\s+informativi|IT)", @"head\s+of\s+IT", @"\bIT\s+director"]),
        ("CMO", [@"\bCMO\b", @"chief\s+marketing", @"direttore\s+marketing", @"head\s+of\s+marketing", @"marketing\s+director"]),
        ("CSO/CRO", [
            @"\bCSO\b", @"\bCRO\b", @"\bCCO\b", @"chief\s+(?:sales|revenue|commercial)", @"direttore\s+(?:commerciale|vendite)",
            @"sales\s+director", @"head\s+of\s+sales", @"\bVP\s+sales\b", @"commercial\s+director",
        ]),
        ("HR", [@"\bHR\b", @"risorse\s+umane", @"human\s+resources", @"talent", @"recruit", @"selezione\s+del\s+personale"]),
        ("Legale", [@"\blegal\b", @"legale", @"avvocat", @"\blawyer\b", @"\bcounsel\b", @"\bDPO\b"]),
        ("Marketing", [@"marketing", @"comunicazione", @"communication", @"\bbrand\b", @"\bSEO\b", @"social\s+media", @"content", @"\bPR\b", @"pubblicit"]),
        ("Vendite", [
            @"\bsales\b", @"vendit", @"commerciale", @"business\s+develop", @"biz\s*dev", @"\baccount\b", @"\bpartner\b",
            @"\bSDR\b", @"\bBDR\b", @"area\s+manager", @"agente", @"customer\s+success", @"channel",
        ]),
        ("Finance", [@"financ", @"finanz", @"controller", @"contabil", @"accounting", @"accountant", @"amministrativ", @"tesorer", @"ragionier", @"commercialista"]),
        ("Operations", [
            @"operations?", @"operativ", @"produzione", @"production", @"logistic", @"supply\s+chain", @"procurement", @"acquisti",
            @"purchas", @"magazzin", @"qualit", @"manutenzion", @"stabilimento", @"project\s+manager", @"program\s+manager", @"\bPMO\b", @"delivery",
        ]),
        ("IT", [
            @"\bIT\b", @"informatic", @"software", @"developer", @"sviluppator", @"programmat", @"engineer", @"devops", @"sistemista",
            @"system\s+admin", @"network", @"\bdata\s+(?:scientist|analyst|engineer)", @"\bweb\b", @"full[\s-]*stack", @"front[\s-]*end",
            @"back[\s-]*end", @"\bERP\b", @"cyber", @"security", @"architect", @"\bSAP\b", @"applicativ", @"digital", @"\bAI\b", @"cloud",
            @"database", @"\bQA\b", @"\bUX\b", @"\bUI\b", @"designer", @"help\s*desk", @"support", @"supporto", @"technical", @"tecnic",
            @"scrum", @"\bDBA\b",
        ]),
        ("Consulenza e analisi", [@"consult", @"consulen", @"analy", @"analista", @"advisor", @"\bspecialist\b", @"innovation"]),
        ("Impiegati e staff", [
            @"impiegat", @"operai", @"operatore", @"studente", @"stagista", @"\bintern\b", @"apprendista", @"segretari", @"assistente",
            @"customer\s+care", @"back\s*office", @"receptionist",
        ]),
    ];

    private const string Altro = "Altro";

    private static readonly (string Nome, Regex[] Regex)[] Compilate = Tabella
        .Select(c => (c.Nome, c.Pattern.Select(p => new Regex(p, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)).ToArray()))
        .ToArray();

    // Pulizia del testo: emoji, sigle con i puntini («C.E.O.»), e tutto ciò che segue il nome dell'azienda.
    private static readonly Regex Emoji = new(@"[\uD800-\uDFFF☀-➿️‍]");
    private static readonly Regex Sigla = new(@"\b([A-Z])\.([A-Z])\.(?:([A-Z])\.?)?");
    private static readonly Regex Azienda = new(@"\s+(?:presso|at|@|chez|en)\s+|\s+\|\s+|\s+[·•]\s+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Rumore = new(@"^(?:[\W_]*|connections?|people highlights|followers?)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Nomi delle categorie di ruolo, nell'ordine della tabella, più «Altro».</summary>
    public static IReadOnlyList<string> Nomi { get; } = [.. Tabella.Select(c => c.Nome), Altro];

    /// <summary>
    /// Categoria generale del Ruolo, o null se il Ruolo è vuoto o solo rumore (es. «Connections»). Un ruolo presente
    /// ma non riconosciuto va in «Altro».
    /// </summary>
    public static string? Di(string? ruolo)
    {
        var testo = Pulisci(ruolo);
        if (testo is null) return null;
        foreach (var (nome, regex) in Compilate)
            if (regex.Any(r => r.IsMatch(testo))) return nome;
        return Altro;
    }

    /// <summary>Impronta di nomi e regole: cambia solo quando cambiano nel codice.</summary>
    public static string Impronta { get; } = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n",
        Tabella.Select(c => c.Nome + "=" + string.Join("|", c.Pattern))))))[..16];

    private static string? Pulisci(string? ruolo)
    {
        if (string.IsNullOrWhiteSpace(ruolo)) return null;
        var testo = Emoji.Replace(ruolo, "");
        testo = Sigla.Replace(testo, m => string.Concat(m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value));
        testo = Azienda.Split(testo.Trim())[0].Trim(' ', '-', '–', '—', ',', ';', ':');
        return testo.Length == 0 || Rumore.IsMatch(testo) ? null : testo;
    }

    /// <summary>
    /// All'avvio: ricalcola la Categoria di ruolo dei Contatti esistenti se le regole nel codice sono cambiate
    /// dall'ultima volta (o non è mai stato fatto). È una derivazione del Ruolo: si scrive senza Storico.
    /// </summary>
    public static async Task ClassificaContattiAsync(AppDbContext db, ILogger log, CancellationToken ct)
    {
        var salvata = await db.Impostazioni.AsNoTracking().Where(i => i.Chiave == KeyImpronta).Select(i => i.Valore).FirstOrDefaultAsync(ct);
        if (salvata == Impronta) return;
        var ruoli = await db.Contatti.AsNoTracking().Select(c => new { c.Id, c.Ruolo, c.CategoriaRuolo }).ToListAsync(ct);
        var cambiati = 0;
        foreach (var gruppo in ruoli.Select(c => (c.Id, Nuova: Di(c.Ruolo), c.CategoriaRuolo))
                     .Where(c => c.Nuova != c.CategoriaRuolo).GroupBy(c => c.Nuova))
            foreach (var lotto in gruppo.Select(c => c.Id).Chunk(500))
                cambiati += await db.Contatti.Where(c => lotto.Contains(c.Id))
                    .ExecuteUpdateAsync(u => u.SetProperty(c => c.CategoriaRuolo, gruppo.Key), ct);
        var i = await db.Impostazioni.FindAsync([KeyImpronta], ct);
        if (i is null) db.Impostazioni.Add(new Impostazione { Chiave = KeyImpronta, Valore = Impronta });
        else i.Valore = Impronta;
        await db.SaveChangesAsync(ct);
        log.LogInformation("Categorie di ruolo ricalcolate: {N} contatti aggiornati su {Totale}", cambiati, ruoli.Count);
    }
}
