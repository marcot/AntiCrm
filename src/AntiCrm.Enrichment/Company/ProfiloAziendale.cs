using System.Text;
using System.Text.Json;
using AntiCrm.Enrichment.Text;
using AntiCrm.Enrichment.Web;

namespace AntiCrm.Enrichment.Company;

public sealed record ProfiloAziendaleRisultato(
    string? DescrizioneServizi,
    string? CompetenzeDataDatabase,
    string? PartnershipTecnologiche,
    string? AppartenenzaGruppo,
    string? Note,
    List<string> Fonti,
    string? SitoUfficiale = null);

public sealed class ProfiloAziendaleOptions
{
    public int MaxPagine { get; set; } = 4;
    public int MaxCaratteriPagina { get; set; } = 6000;
}

/// <summary>
/// azienda.profilo: descrizione dei servizi, competenze data/database, partnership, gruppo e sito ufficiale, ricavati
/// dal sito dell'azienda e da una ricerca web. Riprende il passo 3 del prompt originale di arricchimento, ma come
/// singola chiamata con output strutturato: le pagine le legge il CRM, il modello sintetizza solo ciò che è scritto.
/// Il provider del modello (Claude o endpoint compatibile OpenAI) è scelto all'avvio dalla configurazione.
/// </summary>
public sealed class ProfiloAziendale(SiteChecker site, WebSearch search, ProfiloAziendaleOptions? options = null)
{
    private readonly ProfiloAziendaleOptions _o = options ?? new ProfiloAziendaleOptions();

    private const string Sistema = """
        Sei un ricercatore B2B specializzato in prospecting commerciale e partnership tecnologiche.
        Ricevi il testo di alcune pagine del sito di UNA azienda e alcuni risultati di ricerca web, e compili cinque campi.

        - descrizione_servizi: sintesi concisa (al massimo 600 caratteri) di prodotti, servizi e settori serviti.
        - competenze_data_e_database: solo competenze effettivamente documentate su database e DBA, SQL Server, Oracle,
          PostgreSQL, MySQL, Business Intelligence, Data Warehouse, ETL, Microsoft Dynamics 365, Microsoft, SAP,
          Salesforce, Databricks.
        - partnership_tecnologiche: solo partnership esplicitamente dichiarate dall'azienda. Se il sito ha una pagina
          dedicata ai partner (per esempio /partners, «Diventa partner», «Programma partner», rivenditori), significa che
          l'azienda ha un processo strutturato per il rapporto con i partner: scrivilo all'inizio del campo, con l'URL della
          pagina (es. "Processo strutturato per i partner: pagina dedicata https://…/partners."), poi le partnership dichiarate.
          La riga «Pagina partner sul sito» del materiale indica la pagina trovata; senza una pagina partner non dedurre un
          processo strutturato.
        - appartenenza_gruppo: solo se l'appartenenza a un gruppo è dichiarata o supportata da fonti affidabili.
        - sito_ufficiale: l'URL della homepage del sito ufficiale dell'azienda, solo se compare nel materiale e appartiene
          chiaramente a questa azienda: per esempio il dominio che le pagine del sito indicano come nuovo indirizzo, o il
          risultato di ricerca che è il sito dell'azienda. Mai portali, elenchi di aziende, social network, marketplace o siti
          di terzi. Se è il sito già indicato ripetilo; se non è accertato lascialo a null.

        Regole:
        - Usa solo le informazioni presenti nel materiale fornito. Non inventare nomi, partner, gruppi o dati.
        - Se un dato non è accertato lascia il campo a null: non scrivere "nessuna", "non trovato" o simili.
        - I campi contengono solo il dato accertato, mai il racconto di come lo hai cercato. Dubbi, conflitti tra fonti
          e osservazioni vanno nel campo note.
        - Se i risultati di ricerca riguardano chiaramente un'altra azienda con nome simile, ignorali.
        - fonti: gli URL del materiale da cui hai preso le informazioni.
        - Scrivi in italiano.
        """;

    private static readonly Dictionary<string, JsonElement> Schema = new()
    {
        ["type"] = JsonSerializer.SerializeToElement("object"),
        ["properties"] = JsonSerializer.SerializeToElement(new
        {
            descrizione_servizi = new { type = new[] { "string", "null" } },
            competenze_data_e_database = new { type = new[] { "string", "null" } },
            partnership_tecnologiche = new { type = new[] { "string", "null" } },
            appartenenza_gruppo = new { type = new[] { "string", "null" } },
            sito_ufficiale = new { type = new[] { "string", "null" } },
            note = new { type = new[] { "string", "null" } },
            fonti = new { type = "array", items = new { type = "string" } },
        }),
        ["required"] = JsonSerializer.SerializeToElement(new[]
            { "descrizione_servizi", "competenze_data_e_database", "partnership_tecnologiche", "appartenenza_gruppo", "sito_ufficiale", "note", "fonti" }),
        ["additionalProperties"] = JsonSerializer.SerializeToElement(false),
    };

    /// <summary>
    /// Pagine del sito (homepage + pagina partner, pagine "chi siamo", servizi…) come testo, e la pagina dedicata ai partner
    /// se il sito ne ha una. La pagina partner si legge per prima: è il segnale di un processo strutturato verso i partner.
    /// </summary>
    private async Task<(List<(string Url, string Testo)> Pagine, string? PaginaPartner)> PagineAsync(string sito, CancellationToken ct)
    {
        var notes = new List<string>();
        var (home, html, _) = await site.FetchHomepageAsync(sito, notes, ct);
        if (html.Length == 0) return ([], null);
        var pagine = new List<(string, string)> { (home, TextUtil.HtmlToText(html)) };
        var paginaPartner = PaginaPartner(home, html);
        var extra = (paginaPartner is null ? [] : new[] { paginaPartner })
            .Concat(SiteChecker.ContactUrls(home, html))
            .Concat(InterneConParole(home, html, ["servizi", "services", "soluzioni", "solutions", "prodotti", "products", "partner"]))
            .Distinct().Take(_o.MaxPagine - 1);
        foreach (var u in extra)
        {
            var p = await site.SiteGetAsync(u, notes, ct);
            if (p.Length > 0) pagine.Add((u, TextUtil.HtmlToText(p)));
            // Un link che non risponde non prova che la pagina esista.
            else if (u == paginaPartner) paginaPartner = null;
        }
        return (pagine, paginaPartner);
    }

    /// <summary>Parole del percorso che indicano una pagina rivolta ai partner (/partners, /diventa-partner, /rivenditori…).</summary>
    private static readonly string[] ParolePartner = ["partner", "rivenditor", "reseller", "dealer"];

    /// <summary>
    /// Primo link interno il cui percorso indica una pagina dedicata ai partner. Si guarda solo il percorso (non il dominio né
    /// la query), e si preferisce il percorso più corto: /partners prima di /partners/microsoft-gold.
    /// </summary>
    public static string? PaginaPartner(string baseUrl, string html)
    {
        var dominio = Domini.Registrabile(baseUrl);
        return System.Text.RegularExpressions.Regex.Matches(html, "href\\s*=\\s*[\"']([^\"']+)[\"']")
            .Select(m => Uri.TryCreate(new Uri(baseUrl), TextUtil.Unescape(m.Groups[1].Value), out var u) ? u : null)
            .Where(u => u is not null && u.Scheme is "http" or "https" && Domini.Registrabile(u.ToString()) == dominio &&
                ParolePartner.Any(p => u.AbsolutePath.Contains(p, StringComparison.OrdinalIgnoreCase)))
            .Select(u => new UriBuilder(u!) { Query = "", Fragment = "" }.Uri.ToString())
            .OrderBy(u => new Uri(u).AbsolutePath.Length)
            .FirstOrDefault();
    }

    private static IEnumerable<string> InterneConParole(string baseUrl, string html, string[] parole)
    {
        var dominio = Domini.Registrabile(baseUrl);
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(html, "href\\s*=\\s*[\"']([^\"']+)[\"']"))
        {
            if (!Uri.TryCreate(new Uri(baseUrl), TextUtil.Unescape(m.Groups[1].Value), out var u)) continue;
            var s = u.ToString();
            if (Domini.Registrabile(s) == dominio && parole.Any(p => s.Contains(p, StringComparison.OrdinalIgnoreCase))) yield return s;
        }
    }

    public async Task<ProfiloAziendaleRisultato> GeneraAsync(IModelloLlm modello, string ragioneSociale, string? citta, string? sito, CancellationToken ct)
    {
        var (pagine, paginaPartner) = string.IsNullOrWhiteSpace(sito) ? ([], null) : await PagineAsync(sito, ct);
        var ricerca = await search.SearchAsync($"{TextUtil.NormalizeCompanyName(ragioneSociale)} {citta}".Trim(), 8, ct);
        if (pagine.Count == 0 && ricerca.Results.Count == 0)
            return new ProfiloAziendaleRisultato(null, null, null, null, "Né il sito né la ricerca web hanno restituito materiale", []);

        var sb = new StringBuilder();
        sb.AppendLine($"Azienda: {ragioneSociale}{(string.IsNullOrWhiteSpace(citta) ? "" : $" ({citta})")}");
        sb.AppendLine($"Sito: {(string.IsNullOrWhiteSpace(sito) ? "non noto" : sito)}");
        if (pagine.Count > 0) sb.AppendLine($"Pagina partner sul sito: {paginaPartner ?? "nessuna trovata"}");
        foreach (var (url, testo) in pagine)
        {
            sb.AppendLine($"\n<pagina url=\"{url}\">");
            sb.AppendLine(testo.Length > _o.MaxCaratteriPagina ? testo[.._o.MaxCaratteriPagina] : testo);
            sb.AppendLine("</pagina>");
        }
        if (ricerca.Results.Count > 0)
        {
            sb.AppendLine("\n<risultati_ricerca>");
            foreach (var r in ricerca.Results) sb.AppendLine($"- {r.Title} | {r.Url} | {r.Snippet}");
            sb.AppendLine("</risultati_ricerca>");
        }

        var json = await modello.CompletaJsonAsync(Sistema, sb.ToString(), Schema, ct);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        string? S(string k) => root.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String && v.GetString()!.Trim().Length > 0 ? v.GetString()!.Trim() : null;
        var fonti = root.TryGetProperty("fonti", out var f) && f.ValueKind == JsonValueKind.Array
            ? f.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToList() : [];
        return new ProfiloAziendaleRisultato(S("descrizione_servizi"), S("competenze_data_e_database"), S("partnership_tecnologiche"),
            S("appartenenza_gruppo"), S("note"), fonti, S("sito_ufficiale"));
    }
}
