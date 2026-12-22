using System.Text.Json;
using System.Text.RegularExpressions;
using AntiCrm.Enrichment.Text;

namespace AntiCrm.Enrichment.LinkedIn;

public sealed class PersonEntry
{
    public required string Name { get; set; }
    public string Role { get; set; } = "";
    public required string LinkedInUrl { get; set; }
    public string? Location { get; set; }
    /// <summary>
    /// Trovata con la ricerca web e non da LinkedIn: il titolo indicizzato può essere vecchio o di un'omonima,
    /// quindi chi la importa deve prima confermarne l'impiego sul profilo.
    /// </summary>
    public bool DalWeb { get; init; }
    /// <summary>
    /// Ruolo suggerito dalla query che ha trovato la persona quando l'headline non espone il ruolo reale (per esempio
    /// «Quadrata» per un profilo trovato cercando "Chief Executive Officer"). Serve solo a non perdere il candidato e
    /// a ordinarlo prima del limite: prima dell'importazione il profilo deve confermare il ruolo.
    /// </summary>
    public string? RoleHint { get; set; }
    /// <summary>La persona proviene da una ricerca esplicita dei vertici e deve restare dentro il limite.</summary>
    public bool DaRicercaVertice { get; set; }
    public int? RolePriority => People.MatchTargetRole(Role) ?? People.MatchTargetRole(RoleHint);
}

/// <summary>
/// Porting della SECTION "LinkedIn people" di enrich.py (ranking dei ruoli da linkedin-company-scraper/roles.json:
/// l'ORDINE delle categorie è il ranking dei contatti e non va cambiato).
/// </summary>
public sealed partial class People(LinkedInSession session, CompanyResolver resolver)
{
    /// <summary>Indice stabile della categoria «CEO, fondatore, proprietario».</summary>
    public const int CategoriaVertice = 8;

    public static readonly (string Name, string[] Patterns)[] RoleCategories =
    [
        ("Partnership / Alliance",
        [
            @"(?:Head\s+of\s+)?(?:Responsible|Responsabile|Manager|Lead|Direttore|Chief|Officer|VP)[\s-]*(?:Partnership|Partnerships|Alliances|Allianze)",
            @"(?:Partnership|Partnerships|Alliance|Alliances)\s+(?:Manager|Director|Lead|Head|Officer|VP|Responsabile|Direttore|Chief)",
            @"Head\s+of\s+(?:Partnership|Alliances?)",
            @"(?:Global|International|Strategic)\s+(?:Partnership|Alliance)",
        ]),
        ("Head of Partnerships / Alliances",
        [
            @"Head\s+of\s+(?:Partnership|Alliances?)",
            @"(?:Global|International|Strategic)\s+(?:Partnership|Alliance)",
        ]),
        ("Partner", [@"\bPartner\b(?!\s+Account\s+Manager)"]),
        ("Business Development",
        [
            @"(?:Head\s+of\s+)?(?:Business\s+Development|Biz\s+Dev)",
            @"(?:Responsabile|Direttore|Manager|Lead|Chief|Officer|VP)\s+?Sviluppo\s+Business",
            @"(?:Responsabile|Direttore|Manager)\s+Sviluppo\s+Business",
            @"Business\s+Development\s+(?:Manager|Director|Lead|VP|Head|Chief|Officer|Responsabile|Direttore)",
            @"(?:VP|Vice\s+President)\s+Business\s+Development",
            @"VP\s+?Dev\s+Business",
        ]),
        ("Sales leadership - Italian",
        [
            @"Responsabile\s+Vendite",
            @"Direttore\s+Commerciale",
            @"(?:Direttore|Responsabile|Manager)\s+Commerciale",
            @"(?:Direttore|Responsabile|Manager)\s+Vendite",
        ]),
        ("Sales leadership - English",
        [
            @"Sales\s+Director",
            @"Sales\s+Manager",
            @"Commercial\s+Director",
            @"VP\s+Sales",
            @"(?:Head|Director)\s+of\s+Sales",
            @"(?:Sales|Commerciale|Vendite)\s+(?:Director|Manager|Head|Lead|VP|Chief|Officer)",
            @"(?:Sales|Commerciale|Vendite)\s+(?:Director|Manager|Head|Lead|VP|Chief|Officer|Responsabile|Direttore)",
        ]),
        ("CSO / Chief Sales Officer",
        [
            @"Chief\s+Sales\s+Officer", @"\bCSO\b", @"Chief\s+Commercial\s+Officer", @"Sales\s+Officer", @"\bSDR\b", @"\bBDR\b",
        ]),
        ("Senior Commercial / Growth", [@"(?:VP|Vice\s+President|Direttore|Head\s+of)\s+(?:Revenue|Growth|Strategy|Commercial)"]),
        ("CEO / Owner / Founder",
        [
            @"Chief\s+Executive\s+Officer", @"\bCEO\b", @"\bCo-?Founder\b", @"\bFounder\b", @"\bProprietari[oa]\b", @"\b(?:Owner|Titolare)\b",
            @"\bManaging\s+Director\b", @"Direttore\s+Generale", @"\bPresident\b",
            // Cariche legali italiane: l'amministratore delegato o unico è il CEO della scheda reportaziende.it.
            @"Amministratore\s+(?:Unico|Delegato)",
        ]),
        ("CTO / Tech leadership",
        [
            @"Chief\s+Technology\s+Officer", @"\bCTO\b", @"Chief\s+Information\s+Officer", @"\bCIO\b", @"VP\s+Engineering",
            @"(?:Head|Director)\s+of\s+Engineering",
        ]),
    ];

    private static readonly Regex[] TargetRolePatterns = RoleCategories
        .SelectMany(c => c.Patterns).Select(p => new Regex(p, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)).ToArray();

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Regex[]> PatternsPerOrdine = new();

    /// <summary>
    /// I pattern compilati nell'ordine di categorie richiesto (null o vuoto = ordine di codice): l'ordine delle
    /// categorie è il ranking dei contatti, quindi cambiarlo cambia le priorità. In cache per ordine.
    /// </summary>
    public static Regex[] PatternsInOrdine(IReadOnlyList<int>? ordine = null)
    {
        if (ordine is null || ordine.Count == 0) return TargetRolePatterns;
        return PatternsPerOrdine.GetOrAdd(string.Join(',', ordine), _ =>
            // Le categorie non elencate (o con indici ignoti) restano in coda, nell'ordine di codice.
            OrdineCompleto(ordine).SelectMany(i => RoleCategories[i].Patterns)
                .Select(p => new Regex(p, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)).ToArray());
    }

    /// <summary>
    /// Descrizioni leggibili delle categorie di ruolo cercate, nello stesso ordine di <see cref="RoleCategories"/>
    /// (l'ordine è il ranking di «Trova referenti»). Sono l'elenco mostrato nella pagina «Ruoli cercati»: se si
    /// cambiano i pattern di una categoria va aggiornata anche la sua riga qui.
    /// </summary>
    public static readonly (string Nome, string[] Esempi)[] CategorieRuoliDescrizioni =
    [
        ("Partnership e alleanze", ["Head of Partnership", "Partnership Manager", "Alliances Director", "Responsabile Partnership"]),
        ("Head of Partnership / Alliances", ["Head of Partnerships", "Head of Alliances"]),
        ("Partner", ["Partner"]),
        ("Business development", ["Business Development Manager", "Head of Business Development", "Responsabile Sviluppo Business"]),
        ("Direzione commerciale (ruoli italiani)", ["Direttore Commerciale", "Responsabile Vendite", "Manager Commerciale"]),
        ("Direzione commerciale (ruoli inglesi)", ["Sales Director", "Sales Manager", "Commercial Director", "VP Sales"]),
        ("Ufficio vendite (CSO, SDR, BDR)", ["Chief Sales Officer", "Chief Commercial Officer", "SDR", "BDR"]),
        ("Ruoli commerciali senior e growth", ["VP Revenue", "Head of Growth", "Direttore Strategia"]),
        ("CEO, fondatore, proprietario", ["CEO", "Founder", "Proprietario", "Owner", "Titolare", "Managing Director", "Direttore Generale"]),
        ("Direzione tecnica", ["CTO", "CIO", "VP Engineering", "Head of Engineering"]),
    ];

    public static readonly string[] ExcludedRoles = ["Sales Representative", "Project Manager", "Account Manager", "Partner Account Manager"];

    private static readonly Regex[] NoisePatterns =
    [
        new(@"^[·•]?\s*(?:1st|2nd|3rd)\b", RegexOptions.IgnoreCase),
        new(@"\d(?:st|nd|rd)\+?\s+degree connection", RegexOptions.IgnoreCase),
        new(@"^\d[\d.,]*\s*(?:followers|connections|follower|collegamenti)", RegexOptions.IgnoreCase),
        new(@"^\S{1,12}/\S{1,12}$"),
        new(@"^(?:message|connect|follow|following|messaggio|collegati|segui|show all|mostra tutt\w*|visit my website|invia messaggio)\b", RegexOptions.IgnoreCase),
        EtichettaInterfacciaRegex(),
    ];

    /// <summary>
    /// Vero se il testo è un'etichetta dell'interfaccia di LinkedIn e non il nome di una persona: nelle schede della pagina
    /// Persone «How you are connected» e «Connections» precedono il nome, e prenderle per nome e ruolo crea contatti
    /// «How you are connected» con ruolo «Connections».
    /// </summary>
    public static bool EtichettaInterfaccia(string? testo) =>
        testo is not null && EtichettaInterfacciaRegex().IsMatch(WsRegex().Replace(testo, " ").Trim());

    public const int PeopleSearchCount = 10;
    public static readonly TimeSpan PeopleReadBudget = TimeSpan.FromSeconds(240);

    private static readonly Regex[][] PatternsPerCategoria = RoleCategories
        .Select(c => c.Patterns.Select(p => new Regex(p, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)).ToArray()).ToArray();

    /// <summary>
    /// Categoria del ruolo: indice in <see cref="RoleCategories"/> (e in <see cref="CategorieRuoliDescrizioni"/>)
    /// della prima categoria, in ordine di codice, con un pattern che corrisponde; null se nessuna. Non dipende
    /// dall'ordine scelto nei Ruoli cercati, che decide solo la priorità fra le categorie.
    /// </summary>
    public static int? CategoriaDi(string? title)
    {
        if (string.IsNullOrWhiteSpace(title)) return null;
        for (var i = 0; i < PatternsPerCategoria.Length; i++)
            if (PatternsPerCategoria[i].Any(r => r.IsMatch(title))) return i;
        return null;
    }

    /// <summary>Impronta di categorie e pattern: cambia solo quando cambiano nel codice.</summary>
    public static string ImprontaCategorie { get; } = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
        System.Text.Encoding.UTF8.GetBytes(string.Join("\n", CategorieRuoliDescrizioni.Select((c, i) =>
            c.Nome + "=" + string.Join("|", RoleCategories[i].Patterns))))))[..16];

    /// <summary>Indice di priorità del ruolo (0 = più importante) o null.</summary>
    public static int? MatchTargetRole(string? title, Regex[]? patterns = null)
    {
        if (string.IsNullOrWhiteSpace(title)) return null;
        var lista = patterns ?? TargetRolePatterns;
        for (var i = 0; i < lista.Length; i++)
            if (lista[i].IsMatch(title)) return i;
        return null;
    }

    /// <summary>
    /// enrich.sort_key: prima chi arriva dalla ricerca esplicita dei vertici (deve sopravvivere al limite), poi gli
    /// altri ruoli target per priorità e infine gli altri; a parità, per nome. Un suggerimento di ruolo vale solo per
    /// l'ordinamento: chi importa la persona deve verificarlo sul profilo.
    /// </summary>
    public static List<PersonEntry> Ordina(IEnumerable<PersonEntry> people, Regex[]? patterns = null) =>
        people.Select((p, i) => (p, i, Priorita: MatchTargetRole(p.Role, patterns) ?? MatchTargetRole(p.RoleHint, patterns)))
            .OrderBy(x => x.p.DaRicercaVertice ? 0 : x.Priorita is not null ? 1 : 2)
            .ThenBy(x => x.Priorita ?? int.MaxValue)
            .ThenBy(x => x.p.Name.ToLowerInvariant(), StringComparer.Ordinal)
            .ThenBy(x => x.i)
            .Select(x => x.p).ToList();

    /// <summary>
    /// Le persone con un ruolo di una delle categorie cercate, con la priorità calcolata nell'ordine richiesto
    /// (null = ordine di codice). È quello che usa «Trova referenti» per proporre i referenti giusti.
    /// </summary>
    public static List<(PersonEntry Persona, int Priorita)> ConPriorita(IEnumerable<PersonEntry> people, IReadOnlyList<int>? ordine = null)
    {
        var patterns = PatternsInOrdine(ordine);
        return people
            .Select(p => (Persona: p, Priorita: MatchTargetRole(p.Role, patterns)))
            .Where(x => x.Priorita is not null)
            .OrderBy(x => x.Priorita!.Value)
            .ThenBy(x => x.Persona.Name.ToLowerInvariant(), StringComparer.Ordinal)
            .Select(x => (x.Persona, x.Priorita!.Value)).ToList();
    }

    public static string NormalizeProfileUrl(string? url)
    {
        if (string.IsNullOrEmpty(url)) return url ?? "";
        var q = url.IndexOf('?');
        var (b, rest) = q >= 0 ? (url[..q], url[q..]) : (url, "");
        if (!b.EndsWith('/')) b += "/";
        return b + rest;
    }

    public static (string Name, string Headline) PickNameAndHeadline(IEnumerable<string> lines)
    {
        var cleaned = lines.Select(l => WsRegex().Replace(l, " ").Trim()).Where(l => l.Length > 0).ToList();
        // Il nome è la prima riga che non è rumore dell'interfaccia (grado di collegamento, pulsanti, «How you are connected»).
        var inizio = cleaned.FindIndex(l => l.Length <= 200 && !NoisePatterns.Any(p => p.IsMatch(l)));
        if (inizio < 0) return ("", "");
        var name = cleaned[inizio];
        foreach (var line in cleaned.Skip(inizio + 1))
        {
            if (line == name || line.Length > 200) continue;
            if (NoisePatterns.Any(p => p.IsMatch(line))) continue;
            return (name, line);
        }
        return (name, "");
    }

    public static List<PersonEntry> ParseEmployeesSection(string? html)
    {
        var section = EmployeesSectionRegex().Match(html ?? "");
        if (!section.Success) return [];
        var people = new List<PersonEntry>();
        var seen = new HashSet<string>();
        foreach (Match m in EmployeeLiRegex().Matches(section.Value))
        {
            var name = TextUtil.StripTags(m.Groups[2].Value);
            var url = NormalizeProfileUrl(m.Groups[1].Value);
            if (name.Length == 0 || !seen.Add(url)) continue;
            people.Add(new PersonEntry { Name = name, LinkedInUrl = url });
        }
        return people;
    }

    public static List<PersonEntry> ParsePeoplePage(string? html)
    {
        var people = new List<PersonEntry>();
        var seen = new HashSet<string>();
        foreach (var chunk in LiOpenRegex().Split(html ?? "").Skip(1))
        {
            var href = ProfileHrefRegex().Match(chunk);
            if (!href.Success) continue;
            var url = NormalizeProfileUrl(href.Groups[1].Value);
            if (seen.Contains(url)) continue;
            var lines = TagSplitRegex().Split(chunk).Select(TextUtil.StripTags).Where(x => x.Length > 0);
            var (name, role) = PickNameAndHeadline(lines);
            if (name.Length == 0) continue;
            seen.Add(url);
            people.Add(new PersonEntry { Name = name, Role = role, LinkedInUrl = url });
        }
        return people;
    }

    /// <summary>enrich.parse_profile_headline: og:title "Nome - Headline | LinkedIn".</summary>
    public static (string Name, string Headline) ParseProfileHeadline(string? html)
    {
        var og = OgTitleRegex().Match(html ?? "");
        if (og.Success)
        {
            var title = LinkedInSuffixRegex().Replace(TextUtil.Unescape(og.Groups[1].Value), "").Trim();
            var i = title.IndexOf(" - ", StringComparison.Ordinal);
            var (name, headline) = i >= 0 ? (title[..i], title[(i + 3)..]) : (title, "");
            if (name.Length > 0) return (name.Trim(), headline.Trim());
        }
        var h = H1Regex().Match(html ?? "");
        var n = h.Success ? TextUtil.StripTags(h.Groups[1].Value) : "";
        var m = TopCardHeadlineRegex().Match(html ?? "");
        return (n, m.Success ? TextUtil.StripTags(m.Groups[1].Value) : "");
    }

    private static string Str(JsonElement o, string prop) =>
        o.ValueKind == JsonValueKind.Object && o.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static JsonElement Obj(JsonElement o, string prop) =>
        o.ValueKind == JsonValueKind.Object && o.TryGetProperty(prop, out var v) ? v : default;

    /// <summary>
    /// enrich.parse_people_search: risposta Voyager search/dash/clusters → persone (nome, headline, URL).
    /// LinkedIn ha due forme per questa risposta: quella vettorizzata incapsula gli elementi in `data` e li
    /// riferisce per URN a `included`, quella nuova li porta in cima alla risposta e inline in
    /// `itemUnion.entityResult`. Vanno lette entrambe.
    /// </summary>
    public static List<PersonEntry> ParsePeopleSearch(JsonElement data)
    {
        var included = new Dictionary<string, JsonElement>();
        if (Obj(data, "included") is { ValueKind: JsonValueKind.Array } inc)
            foreach (var x in inc.EnumerateArray())
                if (Str(x, "entityUrn") is { Length: > 0 } urn) included[urn] = x;
        var people = new List<PersonEntry>();
        var seen = new HashSet<string>();
        if (ElementsOf(data) is not { ValueKind: JsonValueKind.Array } elements) return people;
        foreach (var element in elements.EnumerateArray())
        {
            if (Obj(element, "items") is not { ValueKind: JsonValueKind.Array } items) continue;
            foreach (var item in items.EnumerateArray())
            {
                // Nella forma vettorizzata `*entityResult` è l'URN del payload in `included`; in quella nuova
                // `entityResult` è il payload stesso.
                var union = Obj(item, "itemUnion");
                var view = Str(union, "*entityResult") is { Length: > 0 } reference && included.TryGetValue(reference, out var daIncluded)
                    ? daIncluded
                    : Obj(union, "entityResult");
                if (view.ValueKind != JsonValueKind.Object) continue;
                var url = Str(view, "navigationUrl");
                // L'URL del profilo può mancare nell'entità inline: resta quello della navigazione.
                if (url.Length == 0) url = Str(Obj(view, "navigationContext"), "url");
                url = url.Split('?')[0].Split('#')[0];
                if (!url.Contains("/in/")) continue;
                url = NormalizeProfileUrl(url);
                if (seen.Contains(url)) continue;
                var name = Str(Obj(view, "title"), "text").Trim();
                if (name.Length == 0 || EtichettaInterfaccia(name)) continue;
                var role = Str(Obj(view, "primarySubtitle"), "text").Trim();
                var location = Str(Obj(view, "secondarySubtitle"), "text").Trim();
                seen.Add(url);
                people.Add(new PersonEntry { Name = name, Role = role, LinkedInUrl = url, Location = location.Length > 0 ? location : null });
            }
        }
        return people;
    }

    /// <summary>Gli elementi della ricerca: in cima alla risposta o dentro `data`, secondo la forma.</summary>
    private static JsonElement ElementsOf(JsonElement data)
    {
        var dentroData = Obj(Obj(data, "data"), "elements");
        return dentroData.ValueKind == JsonValueKind.Array ? dentroData : Obj(data, "elements");
    }

    /// <summary>Il totale dei risultati: in cima alla risposta o dentro `data.paging`, secondo la forma.</summary>
    private static int PagingTotal(JsonElement data)
    {
        var paging = Obj(Obj(data, "data"), "paging");
        if (paging.ValueKind != JsonValueKind.Object) paging = Obj(data, "paging");
        return Obj(paging, "total") is { ValueKind: JsonValueKind.Number } t ? t.GetInt32() : 0;
    }

    public static string PeopleSearchUrl(string? companyId, int start, string? keywords = null)
    {
        var qp = companyId is { Length: > 0 } ? $"currentCompany:List({companyId})," : "";
        var kw = keywords is { Length: > 0 } ? $"keywords:{Uri.EscapeDataString(keywords)}," : "";
        return $"{LinkedInSession.Base}/voyager/api/search/dash/clusters?"
            + "decorationId=com.linkedin.voyager.dash.deco.search.SearchClusterCollection-165"
            + "&origin=COMPANY_PAGE_CANNED_SEARCH&q=all"
            + $"&query=({kw}flagshipSearchIntent:SEARCH_SRP,"
            + $"queryParameters:({qp}resultType:List(PEOPLE)),includeFiltersInResponse:false)"
            + $"&count={PeopleSearchCount}&start={start}";
    }

    /// <summary>
    /// Termini massimi in una ricerca persone di LinkedIn: con 7 o più termini (6 o più OR) Voyager risponde HTTP 413
    /// senza risultati (verificato il 2026-11-06 su search/dash/clusters, indipendente dalla lunghezza dei termini).
    /// </summary>
    public const int TerminiMassimiRicerca = 6;

    /// <summary>
    /// Ricerche mirate ai ruoli di vertice (operatore OR di LinkedIn), ognuna entro <see cref="TerminiMassimiRicerca"/>.
    /// La ricerca generica restituisce le persone per pertinenza: in un'azienda con molti profili il CEO può restare
    /// oltre il limite e non essere mai letto.
    /// </summary>
    public static readonly string[] RuoliVerticeKeywords =
    [
        "CEO OR \"Chief Executive Officer\" OR Founder OR Owner OR Titolare",
        "Presidente OR Amministratore OR \"Managing Director\" OR \"Direttore Generale\"",
    ];

    /// <summary>
    /// Parole chiave brevi per cercare ogni categoria di <see cref="RoleCategories"/> (stesso indice), usate da «Trova
    /// referenti (leggero)» nella ricerca web e nella ricerca LinkedIn mirata. Sono volutamente larghe: i
    /// risultati si filtrano poi con i pattern della categoria. Una frase tra virgolette è un solo termine.
    /// </summary>
    public static readonly string[][] TerminiCategorie =
    [
        ["Partnership", "Alliances"],
        ["Partnership", "Alliances"],
        ["Partner"],
        ["\"Business Development\""],
        ["Commerciale", "Vendite"],
        ["Sales"],
        ["CSO", "\"Chief Sales Officer\""],
        ["Growth", "Revenue"],
        ["CEO", "Founder", "Titolare", "\"Amministratore Delegato\"", "\"Chief Executive Officer\""],
        ["CTO", "CIO"],
    ];

    /// <summary>
    /// I termini delle categorie nell'ordine dei Ruoli cercati (null o vuoto = ordine di codice), senza doppioni, fino a
    /// <paramref name="massimo"/>: le categorie più importanti entrano per prime.
    /// </summary>
    public static List<string> TerminiInOrdine(IReadOnlyList<int>? ordine, int massimo)
    {
        var termini = new List<string>();
        foreach (var i in OrdineCompleto(ordine))
            foreach (var t in TerminiCategorie[i])
            {
                if (termini.Count >= massimo) return termini;
                if (!termini.Contains(t, StringComparer.OrdinalIgnoreCase)) termini.Add(t);
            }
        return termini;
    }

    /// <summary>
    /// Termini della ricerca mirata di «Trova referenti Light»: riserva sempre spazio a CEO e alla forma estesa
    /// "Chief Executive Officer", poi completa con le categorie nell'ordine scelto. Il caso reale che motiva la
    /// riserva ha l'headline con il solo marchio e il titolo esteso visibile esclusivamente nelle esperienze.
    /// </summary>
    public static List<string> TerminiConVerticeInOrdine(IReadOnlyList<int>? ordine, int massimo)
    {
        var termini = new List<string>();
        foreach (var t in new[] { "CEO", "\"Chief Executive Officer\"" }.Concat(TerminiInOrdine(ordine, massimo)))
        {
            if (termini.Count >= massimo) break;
            if (!termini.Contains(t, StringComparer.OrdinalIgnoreCase)) termini.Add(t);
        }
        return termini;
    }

    /// <summary>
    /// Gli indici di tutte le categorie nell'ordine richiesto: quelle non elencate (o con indici ignoti) restano in coda,
    /// nell'ordine di codice, come in <see cref="PatternsInOrdine"/>.
    /// </summary>
    public static List<int> OrdineCompleto(IReadOnlyList<int>? ordine)
    {
        var indici = (ordine ?? []).Where(i => i >= 0 && i < RoleCategories.Length).Distinct().ToList();
        for (var i = 0; i < RoleCategories.Length; i++)
            if (!indici.Contains(i)) indici.Add(i);
        return indici;
    }

    /// <summary>
    /// Una pagina (10 persone) della ricerca persone fra i dipendenti attuali, con o senza parole chiave. È l'unità di costo
    /// di «Trova referenti Light»: una chiamata, una ricerca contata nel budget.
    /// </summary>
    public async Task<List<PersonEntry>> CercaPaginaAsync(string companyId, string? keywords, CancellationToken ct)
    {
        using var data = await session.GetJsonAsync(PeopleSearchUrl(companyId, 0, keywords), ct);
        return ParsePeopleSearch(data.RootElement);
    }

    /// <summary>Numero di termini di una ricerca con OR (una frase tra virgolette è un termine).</summary>
    public static int TerminiRicerca(string keywords) =>
        keywords.Split(" OR ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Length;

    /// <summary>
    /// enrich.search_company_people: persone dell'azienda via ricerca Voyager. Prima le ricerche mirate ai ruoli di vertice
    /// (una pagina ciascuna): chi le fa è in testa, quindi rientra nel limite. Poi la ricerca generica fino a <paramref name="maxPeople"/>.
    /// Gli errori delle ricerche mirate non fermano la generica ma finiscono in <paramref name="avvisi"/>.
    /// (persone, nome azienda)
    /// </summary>
    public async Task<(List<PersonEntry> People, string CompanyName)> SearchCompanyPeopleAsync(string universalName, int maxPeople,
        DateTime? deadline, CancellationToken ct, List<string>? avvisi = null, RicercaWebProfili.Cerca? ricercaWeb = null)
    {
        var (companyId, companyName) = await resolver.ResolveCompanyIdAsync(universalName, ct);
        var people = new List<PersonEntry>();
        var seen = new HashSet<string>();

        // I ruoli di vertice si cercano prima sul web, senza cookie. I profili trovati così non sono conferme:
        // l'indice può mostrare un ex dipendente oggi dirigente altrove, quindi non può più sopprimere le ricerche Voyager
        // mirate. Chi usa il risultato legge comunque il profilo prima di importare una persona nuova.
        if (ricercaWeb is not null && companyName.Trim().Length > 0)
            await VerticeDalWebAsync(ricercaWeb, companyName, people, seen, avvisi, ct);

        // La ricerca mirata è un di più: un suo errore (non di blocco o autenticazione) non toglie la generica.
        foreach (var keywords in RuoliVerticeKeywords)
        {
            try
            {
                using var mirata = await session.GetJsonAsync(PeopleSearchUrl(companyId, 0, keywords), ct);
                foreach (var p in ParsePeopleSearch(mirata.RootElement))
                {
                    // La query indica un possibile ruolo di vertice anche quando la scheda di ricerca espone come
                    // headline soltanto il marchio. Il profilo verrà poi letto prima dell'importazione.
                    if (!RuoloVerticeRegex().IsMatch(p.Role)) p.RoleHint ??= "Chief Executive Officer";
                    p.DaRicercaVertice = true;
                    if (seen.Add(p.LinkedInUrl)) people.Add(p);
                }
            }
            catch (LinkedInException ex) when (ex is not (LinkedInAuthException or LinkedInBlockedException))
            {
                avvisi?.Add($"Ricerca dei ruoli di vertice ({keywords}) non riuscita per {universalName}: {ex.Message}");
            }
        }

        var start = 0;
        while (start < maxPeople + PeopleSearchCount)
        {
            if (deadline is { } d && DateTime.UtcNow > d) break;
            using var data = await session.GetJsonAsync(PeopleSearchUrl(companyId, start), ct);
            foreach (var p in ParsePeopleSearch(data.RootElement))
                if (seen.Add(p.LinkedInUrl)) people.Add(p);
            var total = PagingTotal(data.RootElement);
            start += PeopleSearchCount;
            if (total > 0 && start >= total) break;
            if (people.Count >= maxPeople) break;
        }
        return (people, companyName);
    }

    /// <summary>
    /// Persone dalla query web dei vertici. Un ruolo esplicito vale come indicazione della scheda; un'headline con il
    /// solo marchio resta comunque candidata con un suggerimento da verificare sul profilo. La ricerca web non sopprime
    /// più le ricerche LinkedIn mirate, perché un titolo indicizzato può appartenere a un ex dipendente.
    /// </summary>
    private static async Task VerticeDalWebAsync(RicercaWebProfili.Cerca ricercaWeb, string companyName, List<PersonEntry> people,
        HashSet<string> seen, List<string>? avvisi, CancellationToken ct)
    {
        IReadOnlyList<Web.RisultatoRicerca> risultati;
        try { risultati = await ricercaWeb(RicercaWebProfili.QueryVertice(companyName), ct); }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            avvisi?.Add($"Ricerca web dei ruoli di vertice di {companyName} non riuscita, si usa LinkedIn: {ex.Message}");
            return;
        }
        foreach (var p in RicercaWebProfili.Persone(risultati))
        {
            if (!RicercaWebProfili.CitaAziendaPerScoperta(p, companyName)) continue;
            var ruoloEsplicito = RuoloVerticeRegex().IsMatch(p.Persona.Role);
            if (!ruoloEsplicito) p.Persona.RoleHint = "Chief Executive Officer";
            p.Persona.DaRicercaVertice = true;
            if (seen.Add(p.Persona.LinkedInUrl)) people.Add(p.Persona);
        }
    }

    /// <summary>Esito della lettura: <see cref="Avvisi"/> sono gli errori tollerati (si è passati a un'alternativa) da registrare.</summary>
    public sealed record EsitoPersone(string CompanyName, List<PersonEntry> People, string Source, List<PersonEntry> AllPeople, List<string> Avvisi);

    /// <summary>enrich.fetch_company_people: ricerca Voyager → scheda /people/ → blocco dipendenti della pagina, con budget.</summary>
    public async Task<EsitoPersone> FetchCompanyPeopleAsync(string universalName, int maxPeople, int enrichRoles = 8, int enoughTargets = 3,
        CancellationToken ct = default, RicercaWebProfili.Cerca? ricercaWeb = null)
    {
        var companyName = "";
        var people = new List<PersonEntry>();
        var source = "";
        var avvisi = new List<string>();
        var budgetEnd = DateTime.UtcNow + PeopleReadBudget;
        bool OutOfBudget() => DateTime.UtcNow > budgetEnd;

        try
        {
            for (var attempt = 0; attempt < 2; attempt++)
            {
                try
                {
                    (people, var searchName) = await SearchCompanyPeopleAsync(universalName, maxPeople, budgetEnd, ct, avvisi, ricercaWeb);
                    if (people.Count > 0)
                    {
                        source = "people_search";
                        companyName = searchName;
                    }
                    break;
                }
                catch (LinkedInException ex) when (ex.InnerException is HttpRequestException or TimeoutException or IOException && attempt == 0)
                {
                    avvisi.Add($"Ricerca persone di {universalName} non riuscita, nuovo tentativo: {ex.Message}");
                }
            }
        }
        catch (LinkedInException ex)
        {
            // Come in enrich.py: blocco, auth o pagina mancante sulla ricerca non fanno fallire l'azienda,
            // si passa alle alternative sotto.
            avvisi.Add($"Ricerca persone di {universalName} non riuscita, si passa alla scheda Persone: {ex.Message}");
        }

        if (people.Count == 0 && !OutOfBudget())
            try
            {
                people = ParsePeoplePage(await session.GetHtmlAsync($"/company/{universalName}/people/", allow404: true, ct));
                if (people.Count > 0) source = "people_tab";
            }
            catch (LinkedInBlockedException ex) { avvisi.Add($"Scheda Persone di {universalName} bloccata: {ex.Message}"); }
            // Come per la ricerca: una scheda Persone illeggibile (es. redirect non risolto) non fa fallire l'azienda,
            // si passa al blocco dipendenti della pagina aziendale. Solo il cookie rifiutato ferma tutto.
            catch (LinkedInException ex) when (ex is not LinkedInAuthException)
            {
                avvisi.Add($"Scheda Persone di {universalName} non leggibile, si passa alla pagina aziendale: {ex.Message}");
            }

        if (people.Count == 0 && !OutOfBudget())
        {
            // Ultima alternativa: se anche la pagina aziendale è illeggibile (es. redirect non risolto) l'azienda finisce
            // senza persone, con l'avviso, invece di far fallire il job. Blocco e cookie rifiutato fermano comunque tutto.
            try
            {
                var page = await session.GetHtmlAsync($"/company/{universalName}/", allow404: true, ct);
                companyName = CompanyResolver.ParseCompanyPage(page, universalName)?.Name ?? "";
                people = ParseEmployeesSection(page);
                if (people.Count > 0) source = "company_page";
            }
            catch (LinkedInException ex) when (ex is not (LinkedInAuthException or LinkedInBlockedException))
            {
                avvisi.Add($"Pagina aziendale di {universalName} non leggibile: {ex.Message}");
            }
        }

        var missing = people.Where(p => p.Role.Length == 0).Take(enrichRoles).ToList();
        var targets = people.Count(p => p.Role.Length > 0 && MatchTargetRole(p.Role) is not null);
        foreach (var person in missing)
        {
            if (targets >= enoughTargets || OutOfBudget()) break;
            string profile;
            try { profile = await session.GetHtmlAsync(person.LinkedInUrl, allow404: true, ct); }
            catch (LinkedInBlockedException ex) { avvisi.Add($"Lettura dei ruoli interrotta da un blocco: {ex.Message}"); break; }
            catch (LinkedInException ex) when (ex is not LinkedInAuthException)
            {
                avvisi.Add($"Profilo {person.LinkedInUrl} non leggibile: {ex.Message}");
                continue;
            }
            var (name, headline) = ParseProfileHeadline(profile);
            if (headline.Length > 0)
            {
                person.Role = headline;
                if (MatchTargetRole(headline) is not null) targets++;
            }
            if (name.Length > 0 && !EtichettaInterfaccia(name) && (person.Name.Length == 0 || person.Name.EndsWith('.'))) person.Name = name;
        }
        var ordinate = Ordina(people);
        return new EsitoPersone(companyName, ordinate.Take(maxPeople).ToList(), source, ordinate, avvisi);
    }

    [GeneratedRegex(@"\s+")] private static partial Regex WsRegex();
    [GeneratedRegex(@"\b(?:CEO|Chief\s+Executive\s+Officer|Founder|Co-?Founder|Fondat(?:ore|rice)|Owner|Proprietari[oa]|Titolare|President[ei]?|Amministrat(?:ore|rice)|Managing\s+Director|Direttore\s+Generale|General\s+Manager)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RuoloVerticeRegex();
    [GeneratedRegex(@"^(?:(?:see\s+)?how\s+you(?:'re|’re|\s+are)\s+connected|(?:\d+\s+)?(?:mutual\s+)?connections?|(?:guarda\s+)?come\s+(?:sei|siete)\s+collegat[oi]|(?:\d+\s+)?collegament[oi](?:\s+in\s+comune)?)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex EtichettaInterfacciaRegex();
    [GeneratedRegex("data-test-id=\"employees-at\".*?</section>", RegexOptions.Singleline | RegexOptions.IgnoreCase)] private static partial Regex EmployeesSectionRegex();
    [GeneratedRegex("href=\"(https://[a-z.]*linkedin\\.com/in/[^\"?#]+)[^\"]*\".*?base-main-card__title[^>]*>\\s*(.*?)\\s*<", RegexOptions.Singleline | RegexOptions.IgnoreCase)] private static partial Regex EmployeeLiRegex();
    [GeneratedRegex("href=\"(https://[a-z.]*linkedin\\.com/in/[^\"?#]+)[^\"]*\"", RegexOptions.IgnoreCase)] private static partial Regex ProfileHrefRegex();
    [GeneratedRegex(@"<li\b[^>]*>", RegexOptions.IgnoreCase)] private static partial Regex LiOpenRegex();
    [GeneratedRegex(@"<[^>]+>")] private static partial Regex TagSplitRegex();
    [GeneratedRegex("<meta property=\"og:title\" content=\"([^\"]+)\"")] private static partial Regex OgTitleRegex();
    [GeneratedRegex(@"\s*\|\s*LinkedIn\s*$")] private static partial Regex LinkedInSuffixRegex();
    [GeneratedRegex(@"<h1[^>]*>\s*(.*?)\s*</h1>", RegexOptions.Singleline)] private static partial Regex H1Regex();
    [GeneratedRegex(@"top-card-layout__headline[^>]*>\s*(.*?)\s*<", RegexOptions.Singleline)] private static partial Regex TopCardHeadlineRegex();
}
