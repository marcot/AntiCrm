using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using AngleSharp.Html.Parser;
using AntiCrm.Enrichment.Text;

namespace AntiCrm.Enrichment.LinkedIn;

public sealed class Candidate
{
    public required string UniversalName { get; set; }
    public string Name { get; set; } = "";
    public string CompanyId { get; set; } = "";
    public string Website { get; set; } = "";
    public double Confidence { get; set; }
    public List<string> Reasons { get; set; } = [];
    public int Rank { get; set; }
    public Dictionary<string, string> About { get; set; } = [];
    /// <summary>Sede dichiarata nella pagina LinkedIn (Paese ISO, città): servono a scartare le omonime estere.</summary>
    public string Paese { get; set; } = "";
    public string Citta { get; set; } = "";
    /// <summary>Area geografica della sede (sigla di provincia o regione, come la dichiara LinkedIn).</summary>
    public string Provincia { get; set; } = "";
    public string Settore { get; set; } = "";
    public int Dipendenti { get; set; }
    public string LinkedInUrl => CompanyResolver.CanonicalCompanyUrl(UniversalName);
}

/// <summary>Dati dell'organizzazione letti dalla API Voyager (endpoint organization/companies).</summary>
public sealed record DettagliOrganizzazione(string Nome, string UniversalName, string Url, string Paese, string Citta, string Settore, int Dipendenti, string Provincia = "");

public sealed record ResolveResult(string Query, string Status, Candidate? Best = null, IReadOnlyList<Candidate>? Alternates = null, string Error = "");

/// <summary>
/// Porting della SECTION "LinkedIn company resolution" di enrich.py (da linkedin-company-profile-url/resolver.py):
/// stesse soglie, punteggi e normalizzazioni. Ordine: link sul sito → X-ray web → slug → ricerca interna.
/// </summary>
public sealed partial class CompanyResolver(LinkedInSession session)
{
    public const double Confident = 0.80;
    public const double Uncertain = 0.50;
    public const int MaxSearchTerms = 3;
    public const int MaxHydrate = 6;
    public const int MaxSiteSlugs = 3;
    public const int MaxWebSlugs = 3;
    public const int MaxAbout = 3;
    /// <summary>Letture del sito dichiarato dalle pagine candidate (richieste al sito aziendale, non a LinkedIn).</summary>
    public const int MaxControlliSito = 3;
    public const double SiteLinkConfidence = 0.97;
    /// <summary>Tetto di confidenza quando il sito in anagrafica non è confermato: resta sotto la soglia "confident".</summary>
    public const double TettoSitoNonConfermato = 0.79;
    private const string SearchPath = "/search/results/companies/";
    private static readonly string[] AboutFields = ["website", "industry", "companySize", "size", "headquarters", "organizationType", "foundedOn", "specialties"];

    public List<string> Errors { get; } = [];

    // ---- funzioni pure

    public static string CanonicalCompanyUrl(string? universalNameOrUrl)
    {
        var value = (universalNameOrUrl ?? "").Trim();
        if (value.Length == 0) return "";
        var m = CompanyUrlRegex().Match(value);
        var slug = m.Success ? m.Groups[1].Value : value.Trim('/').Split('/')[^1];
        slug = slug.Split('?')[0].Split('#')[0].Trim('/');
        return slug.Length > 0 ? $"{LinkedInSession.Base}/company/{slug}/" : "";
    }

    public static string ExtractUniversalName(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        var m = CompanyUrlRegex().Match(value);
        if (m.Success) return m.Groups[1].Value.Split('?')[0].Trim('/');
        if (value.Contains("://") || value.Contains('/')) return "";
        return value.Trim('/');
    }

    /// <summary>'linkedin', 'domain' o 'name'</summary>
    public static string ClassifyInput(string? query)
    {
        var text = (query ?? "").Trim();
        if (text.Length == 0) return "name";
        if (IsLinkedInJobUrl(text)) return "job";
        if (CompanyUrlRegex().IsMatch(text)) return "linkedin";
        if (text.Contains("://") || DomainLikeRegex().IsMatch(text)) return Domini.Registrabile(text).Length > 0 ? "domain" : "name";
        return "name";
    }

    /// <summary>Vero per un URL di annuncio LinkedIn; l'ID dell'annuncio non è l'ID dell'azienda.</summary>
    public static bool IsLinkedInJobUrl(string? value) =>
        Uri.TryCreate((value ?? "").Trim(), UriKind.Absolute, out var uri)
        && IsLinkedInHost(uri.Host)
        && JobPostingPathRegex().IsMatch(uri.AbsolutePath);

    /// <summary>Estrae un ID aziendale solo se è etichettato come tale nell'URL, senza confonderlo con l'ID job.</summary>
    public static string ExtractCompanyIdFromLinkedInUrl(string? value)
    {
        if (!Uri.TryCreate((value ?? "").Trim(), UriKind.Absolute, out var uri)
            || !IsLinkedInHost(uri.Host)) return "";

        foreach (var part in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = part.Split('=', 2);
            var key = Uri.UnescapeDataString(pair[0].Replace('+', ' '));
            if (!CompanyIdQueryKeyRegex().IsMatch(key) || pair.Length != 2) continue;
            var id = ParseCompanyIdValue(Uri.UnescapeDataString(pair[1].Replace('+', ' ')));
            if (id.Length > 0) return id;
        }

        var urn = CompanyUrnRegex().Match(Uri.UnescapeDataString(uri.AbsoluteUri));
        return urn.Success ? urn.Groups[1].Value : "";
    }

    private static bool IsLinkedInHost(string host) =>
        host.Equals("linkedin.com", StringComparison.OrdinalIgnoreCase)
        || host.EndsWith(".linkedin.com", StringComparison.OrdinalIgnoreCase);

    private static string ParseCompanyIdValue(string value)
    {
        var direct = CompanyIdValueRegex().Match(value.Trim());
        if (direct.Success) return direct.Groups[1].Value;
        var universalName = ExtractUniversalName(value);
        return universalName.Length > 0 && universalName.All(char.IsAsciiDigit) ? universalName : "";
    }

    /// <summary>Parole che qualificano la forma giuridica ma non fanno parte del nome da cercare.</summary>
    private static readonly HashSet<string> QualificheNonCercabili =
        ["semplificata", "semplificato", "unipersonale", "unipersonal", "societa", "soc"];

    /// <summary>Prime parole troppo generiche per identificare da sole un'azienda («Studio Rossi», «Azienda Agricola Verdi»).</summary>
    private static readonly HashSet<string> PrimeParoleGeneriche =
    [
        "studio", "azienda", "agricola", "ditta", "impresa", "officina", "centro", "istituto",
        "associazione", "cooperativa", "fondazione", "gruppo", "il", "la", "lo", "le", "i", "gli", "di", "del", "della",
    ];

    /// <summary>
    /// Il nome da cercare di solito è la prima parola della ragione sociale («ROSSI MARIO COSTRUZIONI S.R.L.» → «rossi»),
    /// già senza forma giuridica né «società». Se la prima parola è generica («Studio», «Azienda») si tiene anche la
    /// successiva; con una sola parola o un'iniziale isolata resta il nome intero.
    /// </summary>
    public static string NomePrimaParola(string? name)
    {
        var cercabile = NomeCercabile(name);
        var parole = cercabile.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parole.Length <= 1) return cercabile;
        var prese = 1;
        while (prese < parole.Length && (parole[prese - 1].Length < 3 || PrimeParoleGeneriche.Contains(parole[prese - 1]))) prese++;
        var primo = string.Join(' ', parole.Take(prese));
        return primo.Length >= 3 ? primo : cercabile;
    }


    /// <summary>Nome normalizzato senza le qualifiche che nessuno scrive nella ragione sociale LinkedIn
    /// (es. "THINK ACADEMY S.R.L. SEMPLIFICATA" → "think academy"): usato per ricerca e slug, non per il punteggio.</summary>
    public static string NomeCercabile(string? name)
    {
        var normalizzato = TextUtil.NormalizeCompanyName(name);
        var pulito = string.Join(' ', normalizzato.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => !QualificheNonCercabili.Contains(w)));
        return pulito.Length > 0 ? pulito : normalizzato;
    }

    public static List<string> SlugCandidates(string? query, int limit = 3)
    {
        var label = Domini.Label(query);
        if (label.Length == 0) label = NomeCercabile(query).Replace(" ", "-");
        if (label.Length == 0) return [];
        var guesses = new List<string> { label };
        if (label.Contains('-')) guesses.Add(label.Replace("-", ""));
        guesses.AddRange([$"{label}-srl", $"{label}-spa"]);
        return guesses.Where(g => g.Length > 0).Distinct().Take(limit).ToList();
    }

    public static List<string> SearchTerms(string query, string mode, string nameHint = "")
    {
        var terms = new List<string>();
        if (mode == "domain")
        {
            var label = Domini.Label(query);
            if (label.Length > 0)
            {
                terms.Add(label);
                var spaced = label.Replace("-", " ");
                if (spaced != label) terms.Add(spaced);
            }
        }
        foreach (var source in new[] { nameHint, mode != "domain" ? query : "" })
        {
            var n = NomeCercabile(source);
            if (n.Length > 0) terms.Add(n);
        }
        return terms.Distinct().ToList();
    }

    /// <summary>enrich.score_candidate: il dominio vale più del nome.</summary>
    public static double ScoreCandidate(Candidate c, string query, string mode, string expectedName = "", string? paeseAtteso = null)
    {
        var reasons = new List<string>();
        var score = 0.0;
        var target = expectedName.Length > 0 ? expectedName : mode == "name" ? query : Domini.Label(query).Replace("-", " ");
        var ratio = TextUtil.NameSimilarity(TextUtil.NormalizeCompanyName(target), TextUtil.NormalizeCompanyName(c.Name));
        var nameAgrees = ratio >= 0.8;
        var queryDomain = mode == "domain" ? Domini.Registrabile(query) : "";
        var candDomain = Domini.Registrabile(c.Website);
        var matched = "";
        if (queryDomain.Length > 0 && candDomain.Length > 0)
        {
            if (queryDomain == candDomain) matched = "exact";
            else if (queryDomain.Split('.')[0] == candDomain.Split('.')[0]) matched = "partial";
        }
        if (matched == "exact")
        {
            score = 0.95;
            reasons.Add("domain_exact");
            if (nameAgrees) reasons.Add("name_agrees");
        }
        else if (matched == "partial")
        {
            score = nameAgrees ? 0.90 : 0.65;
            reasons.Add("domain_partial");
            if (nameAgrees) reasons.Add("name_agrees");
        }
        else if (ratio > 0)
        {
            score = 0.4 + 0.5 * ratio;
            reasons.Add($"name_similarity={RoundPython(ratio, 2).ToString("0.00", CultureInfo.InvariantCulture)}");
        }
        if (c.Rank == 0 && score > 0)
        {
            score += 0.03;
            reasons.Add("top_hit");
        }
        // Sede in un altro Paese: per un'azienda italiana un'omonima estera non è la stessa azienda.
        if (paeseAtteso is { Length: > 0 } atteso && c.Paese.Length > 0 && !string.Equals(c.Paese, atteso, StringComparison.OrdinalIgnoreCase))
        {
            score = Math.Min(score, 0.30);
            reasons.Add($"paese_diverso={c.Paese}");
        }
        c.Confidence = Math.Min(RoundPython(score, 4), 0.99);
        c.Reasons = reasons;
        return c.Confidence;
    }

    /// <summary>
    /// round() di Python: arrotonda il valore binario esatto (0.43125000000000002 → 0.4313), non il decimale apparente.
    /// La rappresentazione a 17 cifre conserva quell'eccesso; poi l'arrotondamento al pari vale solo per i veri pareggi.
    /// </summary>
    public static double RoundPython(double value, int digits) =>
        (double)Math.Round(decimal.Parse(value.ToString("G17", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture),
            digits, MidpointRounding.ToEven);

    public static string StatusFor(double confidence) => confidence >= Confident ? "confident" : confidence >= Uncertain ? "uncertain" : "not_found";

    // ---- corroborazione (oltre il porting di enrich.py)
    //
    // enrich.py lascia a un modello linguistico la decisione finale: un match «uncertain» senza prova di dominio viene
    // trattato come non confermato («prosegui senza LinkedIn»). Qui non c'è quel passaggio, quindi la stessa disciplina
    // sta nel codice: una pagina si propone solo se qualcosa, oltre al nome, la lega all'azienda (dominio, sede), e le
    // contraddizioni evidenti (forma giuridica estera, sede o sito dichiarato diversi) la scartano.

    /// <summary>Quello che il CRM sa dell'azienda e che LinkedIn può confermare o smentire.</summary>
    public sealed record ContestoAzienda(string? Citta = null, string? Provincia = null, IReadOnlyList<string>? DominiNoti = null);

    /// <summary>Esiti della verifica del sito dichiarato dalla pagina (<c>ConfermaSito</c>).</summary>
    public const string SitoPaginaConfermato = "match", SitoPaginaAltraAzienda = "mismatch", SitoPaginaNomeESede = "nome_e_sede";

    /// <summary>Forme giuridiche che un'azienda italiana non ha: una pagina che le porta nel nome è un'altra società.</summary>
    [GeneratedRegex(@"(?<![\w])(llc|l\.l\.c\.?|ltd\.?|limited|inc\.?|incorporated|gmbh|ltda|s\.?r\.?o\.?|pty|pvt|plc|corp\.?|corporation|b\.?v\.?|a/s|oy|kft|s\.?a\.? de c\.?v\.?|co\., ?ltd)(?![\w])", RegexOptions.IgnoreCase)]
    private static partial Regex FormaEsteraRegex();

    private static readonly Dictionary<string, string> CittaEsonimi = new()
    {
        ["milan"] = "milano", ["rome"] = "roma", ["turin"] = "torino", ["naples"] = "napoli", ["florence"] = "firenze",
        ["venice"] = "venezia", ["genoa"] = "genova", ["padua"] = "padova", ["mantua"] = "mantova", ["syracuse"] = "siracusa",
        ["leghorn"] = "livorno", ["bozen"] = "bolzano", ["bolzano bozen"] = "bolzano", ["reggio emilia"] = "reggio emilia",
    };

    private static readonly HashSet<string> CittaParoleVuote = ["di", "del", "della", "dei", "in", "nel", "nell", "sul", "sulla", "d", "da", "la", "il", "lo", "le", "al", "a"];

    /// <summary>Parole significative della città: senza accenti, parentesi (sigla di provincia) e particelle; esonimi inglesi tradotti.</summary>
    public static string[] ParoleCitta(string? citta)
    {
        var t = TextUtil.SenzaCombinanti((citta ?? "").Normalize(System.Text.NormalizationForm.FormD)).ToLowerInvariant();
        t = Regex.Replace(t, @"\([^)]*\)", " ");
        t = Regex.Replace(t, @"[^a-z0-9]+", " ").Trim();
        if (CittaEsonimi.TryGetValue(t, out var it)) t = it;
        return t.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => !CittaParoleVuote.Contains(w)).ToArray();
    }

    /// <summary>Stessa città (parole uguali, o una contenuta nell'altra: «Reggio Emilia» / «Reggio nell'Emilia»).</summary>
    public static bool StessaCitta(string? a, string? b)
    {
        var x = ParoleCitta(a);
        var y = ParoleCitta(b);
        if (x.Length == 0 || y.Length == 0) return false;
        var comuni = x.Intersect(y).Count();
        return comuni == Math.Min(x.Length, y.Length) && comuni > 0;
    }

    /// <summary>Nome distintivo: più parole significative (non una sigla o una parola comune da sola).</summary>
    private static bool NomeDistintivo(string nome)
    {
        var parole = nome.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return (parole.Length >= 2 && nome.Length >= 9) || (parole.Length == 1 && nome.Length >= 9);
    }

    /// <summary>
    /// Alza o abbassa la confidenza di un candidato già valutato da <see cref="ScoreCandidate"/> in base a ciò che lo lega
    /// (o lo allontana) dall'azienda. Non tocca le pagine linkate dal sito né quelle col dominio esatto, salvo il Paese.
    /// </summary>
    public static void Corrobora(Candidate c, string mode, string query, string nameHint, string? paeseAtteso, ContestoAzienda? ctx, string? esitoSitoPagina = null)
    {
        var motivi = c.Reasons;
        var haDominio = motivi.Any(r => r is "domain_exact" or "linked_from_website");
        var partial = motivi.Contains("domain_partial");
        var atteso = string.IsNullOrEmpty(nameHint) ? (mode == "name" ? query : Domini.Label(query).Replace("-", " ")) : nameHint;
        var nomeAtteso = NomeCercabile(atteso);
        var rapporto = RapportoNomi(nomeAtteso, TextUtil.NormalizeCompanyName(c.Name));
        var paeseKo = motivi.Any(r => r.StartsWith("paese_diverso"));
        double Tetto(double massimo, string motivo)
        {
            motivi.Add(motivo);
            return c.Confidence = Math.Min(c.Confidence, massimo);
        }

        // Una società con forma giuridica estera nel nome non è la nostra srl/spa, qualunque sia la somiglianza.
        if (!haDominio && FormaEsteraRegex().Match(c.Name) is { Success: true } estera
            && !FormaEsteraRegex().IsMatch(atteso))
        {
            Tetto(0.30, $"forma_estera={estera.Value.ToLowerInvariant()}");
            return;
        }
        if (paeseKo) return;

        // Il sito che la pagina dichiara è stato letto: la P.IVA dell'azienda ci compare (la pagina è sua) oppure ne
        // compare un'altra (la pagina è di un'altra società). È la prova che nel benchmark dà il modello con
        // check_partita_iva; vale anche quando il sito in anagrafica è sbagliato o manca.
        if (esitoSitoPagina == SitoPaginaConfermato && rapporto >= 0.6)
        {
            motivi.Add("sito_pagina_conferma_piva");
            c.Confidence = Math.Max(c.Confidence, 0.93);
            return;
        }
        if (esitoSitoPagina == SitoPaginaAltraAzienda)
        {
            Tetto(0.20, "sito_pagina_altra_piva");
            return;
        }
        // Il sito dichiarato dalla pagina è un dominio che l'azienda già usa (sito in anagrafica, email dei contatti).
        var dominioPaginaNoto = Domini.Registrabile(c.Website);
        if (!haDominio && dominioPaginaNoto.Length > 0 && ctx?.DominiNoti is { } noti
            && noti.Any(d => Domini.Registrabile(d) == dominioPaginaNoto))
        {
            motivi.Add("dominio_noto");
            c.Confidence = Math.Max(c.Confidence, 0.90);
            return;
        }
        if (mode == "domain" && !haDominio && !partial && !motivi.Contains("no_domain_evidence")) motivi.Add("no_domain_evidence");

        var sedeOk = ctx is { } k && c.Citta.Length > 0 && StessaCitta(k.Citta, c.Citta);
        var provinciaOk = !sedeOk && ctx is { Provincia.Length: > 0 } kp && c.Provincia.Length == 2
            && string.Equals(kp.Provincia, c.Provincia, StringComparison.OrdinalIgnoreCase);
        var sedeKo = !sedeOk && !provinciaOk && ctx is { } kc && (c.Citta.Length > 0 || c.Provincia.Length == 2)
            && (kc.Citta?.Length > 0 || kc.Provincia?.Length > 0)
            && !(c.Citta.Length > 0 && StessaCitta(kc.Citta, c.Citta))
            && !(c.Provincia.Length == 2 && string.Equals(kc.Provincia, c.Provincia, StringComparison.OrdinalIgnoreCase));

        // Sito dichiarato su LinkedIn diverso da quello dell'azienda: stessa etichetta o una contenuta nell'altra = stesso brand.
        var dominioAtteso = mode == "domain" ? Domini.Registrabile(query) : "";
        var dominioPagina = Domini.Registrabile(c.Website);
        var sitoDiverso = dominioAtteso.Length > 0 && dominioPagina.Length > 0 && dominioAtteso != dominioPagina
            && !EtichetteAffini(dominioAtteso.Split('.')[0], dominioPagina.Split('.')[0]);
        if (sitoDiverso && !haDominio)
        {
            // Un'azienda può avere più domini: se nome e città coincidono il sito diverso non basta a scartare la pagina,
            // ma la tiene sotto la proposta «sede coincide».
            if (sedeOk && rapporto >= 0.8)
            {
                motivi.Add("sito_dichiarato_diverso");
                motivi.Add("sede_coincide");
                c.Confidence = Math.Min(Math.Max(c.Confidence, 0.65), 0.70);
                return;
            }
            Tetto(0.40, "sito_dichiarato_diverso");
            return;
        }
        if (sitoDiverso && motivi.Contains("linked_from_website") && rapporto < 0.6)
        {
            // Il sito linka una pagina che non porta il nome dell'azienda né il suo dominio: capogruppo, agenzia, cliente.
            Tetto(0.70, "pagina_linkata_di_altra_azienda");
            return;
        }
        if (haDominio) return;

        if (esitoSitoPagina == SitoPaginaNomeESede && rapporto >= 0.8 && !sedeKo)
        {
            motivi.Add("sito_pagina_nome_e_sede");
            c.Confidence = Math.Min(Math.Max(c.Confidence, 0.72), 0.78);
            return;
        }
        if (partial)
        {
            // Stessa etichetta con un'altra estensione (sistel.it / sistel.com.br): valida solo se anche la sede torna.
            if (sedeKo) Tetto(0.40, "sede_diversa");
            else if (!sedeOk && !provinciaOk && rapporto < 0.8) Tetto(0.45, "nome_diverso");
            else if (sedeOk || provinciaOk) motivi.Add(sedeOk ? "sede_coincide" : "provincia_coincide");
            return;
        }

        // Solo il nome: serve almeno che coincida, e che qualcosa d'altro lo sostenga.
        if (rapporto < 0.8)
        {
            Tetto(0.45, "nome_diverso");
            return;
        }
        if (sedeKo)
        {
            Tetto(0.30, "sede_diversa");
            return;
        }
        if (sedeOk)
        {
            motivi.Add("sede_coincide");
            c.Confidence = Math.Max(c.Confidence, 0.70);
            c.Confidence = Math.Min(c.Confidence, 0.78);
            return;
        }
        if (provinciaOk)
        {
            motivi.Add("provincia_coincide");
            c.Confidence = Math.Min(Math.Max(c.Confidence, 0.65), 0.72);
            return;
        }
        // Nessuna sede da confrontare: un nome lungo e specifico si può proporre da rivedere, una parola comune no.
        if (NomeDistintivo(nomeAtteso)) Tetto(0.60, "solo_nome_distintivo");
        else Tetto(0.45, "solo_nome_generico");
    }

    /// <summary>Parole che una pagina aggiunge al nome senza cambiare azienda («Paprika Software Italia», «Rossi Group»).</summary>
    private static readonly HashSet<string> ParoleAggiuntiveNeutre = ["italia", "italy", "group", "gruppo", "holding", "europe", "international"];

    /// <summary>Somiglianza dei nomi normalizzati; un nome contenuto nell'altro con in più sole parole neutre vale come uguale.</summary>
    private static double RapportoNomi(string atteso, string pagina)
    {
        var rapporto = TextUtil.NameSimilarity(TextUtil.NormalizeCompanyName(atteso), pagina);
        var x = pagina.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        var y = TextUtil.NormalizeCompanyName(atteso).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        if (x.Count == 0 || y.Count == 0) return rapporto;
        var (piccolo, grande) = x.Count <= y.Count ? (x, y) : (y, x);
        if (piccolo.IsSubsetOf(grande) && grande.Except(piccolo).All(ParoleAggiuntiveNeutre.Contains)) return Math.Max(rapporto, 0.85);
        return rapporto;
    }

    /// <summary>Etichette di dominio dello stesso brand: uguali o una contenuta nell'altra (almeno 4 caratteri).</summary>
    private static bool EtichetteAffini(string a, string b)
    {
        a = a.Replace("-", "");
        b = b.Replace("-", "");
        if (a == b) return true;
        var (corta, lunga) = a.Length <= b.Length ? (a, b) : (b, a);
        return corta.Length >= 4 && lunga.Contains(corta, StringComparison.Ordinal);
    }

    public static Dictionary<string, string> ParseAboutFields(string html)
    {
        var about = new Dictionary<string, string>();
        foreach (var name in AboutFields)
        {
            var m = Regex.Match(html, $"data-test-id=\"about-us__{name}\".*?<dd[^>]*>(.*?)</dd>", RegexOptions.Singleline);
            if (!m.Success) continue;
            var value = ExternalLinkRegex().Replace(TextUtil.StripTags(m.Groups[1].Value), "").Trim();
            if (value.Length > 0) about[name] = value;
        }

        // Il layout LinkedIn corrente non usa più data-test-id: mostra coppie etichetta/valore
        // (es. "Website" seguito da un link) con classi generate. Il testo dell'etichetta è
        // stabile e il valore visibile del link contiene l'URL reale, mentre href passa da
        // linkedin.com/safety/go.
        if (!about.ContainsKey("website") && html.Length > 0)
        {
            var doc = new HtmlParser().ParseDocument(html);
            var label = doc.QuerySelectorAll("p,dt").FirstOrDefault(x =>
                x.TextContent.Trim().Equals("Website", StringComparison.OrdinalIgnoreCase));
            var scope = label?.ParentElement;
            for (var livello = 0; scope is not null && livello < 4; livello++, scope = scope.ParentElement)
            {
                var link = scope.QuerySelector("a[href]");
                if (link is null) continue;
                var value = ExternalLinkRegex().Replace(link.TextContent, "").Trim();
                if (Domini.Registrabile(value).Length > 0 && !value.Contains("linkedin.com", StringComparison.OrdinalIgnoreCase))
                {
                    about["website"] = value;
                    break;
                }
            }
        }
        return about;
    }

    public static Candidate? ParseCompanyPage(string? html, string universalName)
    {
        if (string.IsNullOrEmpty(html)) return null;
        var name = "";
        var h = H1Regex().Match(html);
        if (h.Success) name = TextUtil.StripTags(h.Groups[1].Value);
        if (name.Length == 0)
        {
            var t = TitleRegex().Match(html);
            if (t.Success) name = TextUtil.StripTags(t.Groups[1].Value).Split('|')[0].Trim();
        }
        if (name.Length == 0) return null;
        var about = ParseAboutFields(html);
        var website = about.GetValueOrDefault("website", "");
        if (website.Contains("linkedin.com")) website = "";
        var urn = OrgUrnRegex().Match(html);
        return new Candidate { UniversalName = universalName, Name = name, CompanyId = urn.Success ? urn.Groups[1].Value : "", Website = website, About = about };
    }

    public static List<Candidate> ParseSearchHtml(string? html, int limit = 5)
    {
        var hits = new List<Candidate>();
        var seen = new HashSet<string>();
        foreach (Match m in SearchHitRegex().Matches(html ?? ""))
        {
            var name = TextUtil.Unescape(m.Groups[2].Value).Trim();
            var slug = m.Groups[1].Value.Trim('/');
            if (name.Length == 0 || slug.Length == 0 || !seen.Add(slug)) continue;
            hits.Add(new Candidate { UniversalName = slug, Name = name, Rank = hits.Count });
            if (hits.Count >= limit) break;
        }
        return hits;
    }

    private static IEnumerable<JsonElement> WalkCompanyEntities(JsonElement e)
    {
        if (e.ValueKind == JsonValueKind.Object)
        {
            if (e.TryGetProperty("entityUrn", out var u) && u.ValueKind == JsonValueKind.String && u.GetString()!.StartsWith("urn:li:fsd_company:"))
                yield return e;
            foreach (var p in e.EnumerateObject())
                foreach (var x in WalkCompanyEntities(p.Value)) yield return x;
        }
        else if (e.ValueKind == JsonValueKind.Array)
            foreach (var v in e.EnumerateArray())
                foreach (var x in WalkCompanyEntities(v)) yield return x;
    }

    private static string Str(JsonElement o, string prop) =>
        o.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    /// <summary>enrich.parse_company_shell: entità urn:li:fsd_company nei blocchi &lt;code&gt; della pagina.</summary>
    public static Candidate? ParseCompanyShell(string? html, string universalName)
    {
        if (string.IsNullOrEmpty(html) || (!html.Contains(universalName) && !html.Contains("fsd_company"))) return null;
        var entities = new List<(string Name, string Website, string Cid)>();
        foreach (Match m in CodeRegex().Matches(html))
        {
            var text = TextUtil.Unescape(m.Groups[1].Value);
            if (!text.Contains("fsd_company")) continue;
            JsonDocument doc;
            try { doc = JsonDocument.Parse(text); }
            catch (JsonException) { continue; }
            using (doc)
                foreach (var e in WalkCompanyEntities(doc.RootElement))
                {
                    var name = e.TryGetProperty("name", out var n)
                        ? n.ValueKind == JsonValueKind.Object ? Str(n, "text") : n.ValueKind == JsonValueKind.String ? n.GetString() ?? "" : ""
                        : "";
                    name = name.Trim();
                    var website = Str(e, "websiteUrl");
                    if (website.Length == 0) website = Str(e, "website");
                    website = website.Trim();
                    var cid = Str(e, "entityUrn").Split(':')[^1];
                    if (name.Length > 0 || website.Length > 0) entities.Add((name, website, cid));
                }
        }
        if (entities.Count == 0) return null;
        var picked = entities.FirstOrDefault(x => x.Name.Length > 0 && x.Website.Length > 0);
        if (picked == default) picked = entities.FirstOrDefault(x => x.Name.Length > 0);
        if (picked == default) picked = entities.First(x => x.Website.Length > 0);
        return new Candidate { UniversalName = universalName, Name = picked.Name, Website = picked.Website, CompanyId = picked.Cid };
    }

    // ---- richieste

    /// <summary>enrich._resolve_company: (id numerico, nome) dalla API Voyager MiniCompany.</summary>
    public async Task<(string Id, string Name)> ResolveCompanyIdAsync(string universalName, CancellationToken ct)
    {
        using var data = await session.GetJsonAsync(
            "/voyager/api/voyagerOrganizationDashCompanies?decorationId=com.linkedin.voyager.dash.deco.organization.MiniCompany-10&q=universalName&universalName="
            + Uri.EscapeDataString(universalName), ct);
        var raw = data.RootElement.GetRawText();
        var m = FsdCompanyIdRegex().Match(raw);
        if (!m.Success) throw new LinkedInException($"no LinkedIn company ID for {universalName}");
        var wanted = $"urn:li:fsd_company:{m.Groups[1].Value}";
        // Come per la ricerca persone, la risposta a volte incapsula le entità in `included` e a volte le porta
        // in cima in `elements`: il nome si cerca in tutte e due.
        var name = "";
        foreach (var chiave in new[] { "included", "elements" })
        {
            if (!data.RootElement.TryGetProperty(chiave, out var array) || array.ValueKind != JsonValueKind.Array) continue;
            foreach (var e in array.EnumerateArray())
                if (Str(e, "entityUrn") == wanted && Str(e, "name").Trim() is { Length: > 0 } trovato)
                {
                    name = trovato;
                    break;
                }
            if (name.Length > 0) break;
        }
        return (m.Groups[1].Value, name);
    }

    /// <summary>Il sito dichiarato nel tab «Informazioni» (about) della pagina aziendale: è la conferma del dominio.</summary>
    public async Task<string> WebsiteDaAboutAsync(string slug, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(slug)) return "";
        string html;
        try { html = await session.GetHtmlAsync($"/company/{slug}/about/", allow404: true, ct); }
        catch (LinkedInException ex) when (ex is not (LinkedInAuthException or LinkedInBlockedException)) { return ""; }
        var sito = ParseAboutFields(html).GetValueOrDefault("website", "");
        if (sito.Length == 0) sito = WebsiteDaJson(html, slug);
        return sito.Contains("linkedin.com") ? "" : sito;
    }

    /// <summary>
    /// Il sito dai blocchi &lt;code&gt; JSON della pagina: il tab «Informazioni» arriva dal server senza le etichette
    /// (le disegna il browser), ma l'entità aziendale porta <c>websiteUrl</c> oppure, in alcune pagine, solo il <c>callToAction</c> «Visit website». Si prende solo quella dello slug richiesto.
    /// </summary>
    public static string WebsiteDaJson(string html, string slug)
    {
        if (string.IsNullOrEmpty(html)) return "";
        foreach (Match m in CodeRegex().Matches(html))
        {
            var text = TextUtil.Unescape(m.Groups[1].Value);
            if (!text.Contains("fsd_company")) continue;
            JsonDocument doc;
            try { doc = JsonDocument.Parse(text); }
            catch (JsonException) { continue; }
            using (doc)
                foreach (var e in WalkCompanyEntities(doc.RootElement))
                {
                    if (!Str(e, "universalName").Equals(slug, StringComparison.OrdinalIgnoreCase)) continue;
                    var website = Str(e, "websiteUrl").Trim();
                    if (website.Length == 0) website = Str(e, "website").Trim();
                    // Alcune pagine non hanno websiteUrl: il sito è solo nel pulsante «Visit website» (callToAction VIEW_WEBSITE).
                    if (website.Length == 0 && e.TryGetProperty("callToAction", out var cta) && cta.ValueKind == JsonValueKind.Object
                        && Str(cta, "type") == "VIEW_WEBSITE")
                        website = Str(cta, "url").Trim();
                    if (website.Length > 0 && !website.Contains("linkedin.com", StringComparison.OrdinalIgnoreCase)) return website;
                }
        }
        return "";
    }

    /// <summary>Legge l'organizzazione dalla risposta di organization/companies (elements[0]).</summary>
    public static DettagliOrganizzazione? ParseOrganizzazione(JsonElement root)
    {
        var el = root;
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("elements", out var arr) && arr.ValueKind == JsonValueKind.Array && arr.GetArrayLength() > 0)
            el = arr[0];
        if (el.ValueKind != JsonValueKind.Object) return null;
        var nome = Str(el, "name");
        var slug = Str(el, "universalName");
        if (nome.Length == 0 && slug.Length == 0) return null;
        var paese = "";
        var citta = "";
        var provincia = "";
        if (el.TryGetProperty("headquarter", out var hq) && hq.ValueKind == JsonValueKind.Object)
        {
            paese = Str(hq, "country");
            citta = Str(hq, "city");
            provincia = Str(hq, "geographicArea");
        }
        var settore = Str(el, "industries");
        if (settore.Length == 0 && el.TryGetProperty("companyIndustries", out var industrie) && industrie.ValueKind == JsonValueKind.Array)
            settore = industrie.EnumerateArray()
                .Select(x => Str(x, "localizedName") is { Length: > 0 } locale ? locale : Str(x, "name"))
                .FirstOrDefault(x => x.Length > 0) ?? "";
        var dipendenti = el.TryGetProperty("staffCount", out var sc) && sc.ValueKind == JsonValueKind.Number ? sc.GetInt32() : 0;
        return new DettagliOrganizzazione(nome, slug, Str(el, "url"), paese, citta, settore, dipendenti, provincia);
    }

    /// <summary>I dettagli dell'organizzazione (sede, settore, dipendenti) dalla API Voyager.</summary>
    public async Task<DettagliOrganizzazione?> DettagliAsync(string slug, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(slug)) return null;
        try
        {
            using var doc = await session.GetJsonAsync(
                $"/voyager/api/organization/companies?q=universalName&universalName={Uri.EscapeDataString(slug)}", ct);
            return ParseOrganizzazione(doc.RootElement);
        }
        catch (LinkedInException ex) when (ex is not (LinkedInAuthException or LinkedInBlockedException)) { return null; }
    }

    /// <summary>Il Paese atteso per i candidati: le anagrafiche del CRM sono italiane (P.IVA, città o provincia).</summary>
    public static string? PaeseAtteso(string? partitaIva = null, string? citta = null, string? provincia = null) =>
        (partitaIva is { Length: > 0 } || citta is { Length: > 0 } || provincia is { Length: > 0 }) ? "IT" : null;

    /// <summary>enrich.fetch_company_by_slug</summary>
    public async Task<Candidate?> FetchCompanyBySlugAsync(string? universalName, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(universalName)) return null;
        string html;
        try { html = await session.GetHtmlAsync($"/company/{universalName}/", allow404: true, ct); }
        catch (LinkedInException ex) when (ex is not (LinkedInAuthException or LinkedInBlockedException)) { return null; }
        var c = ParseCompanyShell(html, universalName);
        if (c is null || c.Name.Length == 0 || c.Name == "LinkedIn")
        {
            try
            {
                var (cid, name) = await ResolveCompanyIdAsync(universalName, ct);
                c ??= new Candidate { UniversalName = universalName };
                if (cid.Length > 0 && c.CompanyId.Length == 0) c.CompanyId = cid;
                if (name.Length > 0 && (c.Name.Length == 0 || c.Name == "LinkedIn")) c.Name = name;
            }
            catch (LinkedInException ex) when (ex is not (LinkedInAuthException or LinkedInBlockedException)) { return c; }
        }
        return c.Name.Length == 0 && c.Website.Length == 0 ? null : c;
    }

    public async Task<List<Candidate>> SearchCompaniesAsync(string query, int limit = 5, CancellationToken ct = default)
    {
        if (session.SearchDisabled)
        {
            Errors.Add($"{SearchPath}: skipped, unavailable for this session");
            return [];
        }
        string html;
        try { html = await session.GetHtmlAsync($"{SearchPath}?keywords={Uri.EscapeDataString(query)}", ct: ct); }
        catch (LinkedInException ex) when (ex is not LinkedInBlockedException)
        {
            Errors.Add($"{SearchPath}: {ex.Message}");
            session.RegistraErroreRicerca();
            return [];
        }
        session.RegistraRicercaRiuscita();
        return ParseSearchHtml(html, limit);
    }

    private async Task<Candidate?> ResolveFromSiteAsync(List<string> slugs, string query, string nameHint, string? paeseAtteso, CancellationToken ct)
    {
        var hits = new List<Candidate>();
        foreach (var slug in slugs.Take(MaxSiteSlugs))
        {
            var hit = await FetchCompanyBySlugAsync(slug, ct);
            if (hit is null) continue;
            hit.Confidence = SiteLinkConfidence;
            hit.Reasons = ["linked_from_website"];
            // Il footer può linkare la capogruppo estera (es. la casa madre americana): la sede la smaschera.
            if (paeseAtteso is { Length: > 0 } && await DettagliAsync(slug, ct) is { } dettagli)
            {
                hit.Paese = dettagli.Paese;
                hit.Citta = dettagli.Citta;
                hit.Provincia = dettagli.Provincia;
                hit.Settore = dettagli.Settore;
                hit.Dipendenti = dettagli.Dipendenti;
                if (dettagli.Paese.Length > 0 && !string.Equals(dettagli.Paese, paeseAtteso, StringComparison.OrdinalIgnoreCase))
                    continue;
            }
            var hd = Domini.Registrabile(hit.Website);
            if (hd.Length > 0 && hd == Domini.Registrabile(query)) hit.Reasons.Add("domain_exact");
            hits.Add(hit);
            if (hit.Reasons.Contains("domain_exact")) break;
        }
        if (hits.Count == 0) return null;
        var expected = nameHint.Length > 0 ? nameHint : query;
        // sort(reverse=True) su (domain_exact, similarità): stabile, a parità resta l'ordine della pagina
        return hits.Select((h, i) => (h, i))
            .OrderByDescending(x => x.h.Reasons.Contains("domain_exact"))
            .ThenByDescending(x => TextUtil.NameSimilarity(x.h.Name, expected))
            .ThenBy(x => x.i).First().h;
    }

    /// <summary>enrich.resolve_company. <paramref name="siteSlugs"/>: link già letti dalla homepage (SiteChecker);
    /// <paramref name="webSearch"/>: sorgente di slug dalla ricerca web (SiteChecker.LinkedInSlugsOnWebAsync),
    /// interrogata prima dei tentativi di slug e della ricerca interna su LinkedIn per ridurre le richieste tracciate.</summary>
    public async Task<ResolveResult> ResolveAsync(string? query, string nameHint, IReadOnlyList<string>? siteSlugs,
        Func<CancellationToken, Task<IReadOnlyList<string>>>? webSearch = null, double? tettoConfidenza = null, string? paeseAtteso = null,
        int maxAlternates = 3, CancellationToken ct = default, ContestoAzienda? contesto = null,
        Func<string, CancellationToken, Task<string>>? confermaSito = null)
    {
        query = (query ?? "").Trim();
        if (query.Length == 0) return new ResolveResult(query, "not_found", Error: "empty query");
        var mode = ClassifyInput(query);

        // Il tetto serve quando il sito in anagrafica non è confermato: la confidenza non supera "confident" e la
        // pagina resta una proposta da rivedere invece di attaccarsi in automatico.
        ResolveResult ConTetto(ResolveResult r)
        {
            if (tettoConfidenza is not { } tetto) return r;
            // La P.IVA letta sul sito della pagina non dipende dal sito in anagrafica: il tetto non si applica.
            if (r.Best?.Reasons.Contains("sito_pagina_conferma_piva") == true) return r;
            if (r.Best is { } b && b.Confidence > tetto) b.Confidence = tetto;
            if (r.Alternates is { } alternative)
                foreach (var c in alternative)
                    if (c.Confidence > tetto) c.Confidence = tetto;
            return r.Best is null ? r : r with { Status = StatusFor(r.Best.Confidence) };
        }

        try
        {
            if (mode == "job")
            {
                var companyId = ExtractCompanyIdFromLinkedInUrl(query);
                var fromJob = companyId.Length > 0 ? await FetchCompanyBySlugAsync(companyId, ct) : null;
                if (fromJob is { Name.Length: > 0 })
                {
                    fromJob.Rank = 0;
                    ScoreCandidate(fromJob, nameHint, "name", nameHint, paeseAtteso);
                    fromJob.Reasons.Insert(0, "job_post_company_reference");
                    if (fromJob.Confidence >= Uncertain)
                        return ConTetto(new ResolveResult(query, StatusFor(fromJob.Confidence), fromJob));
                }

                query = nameHint.Trim();
                if (query.Length == 0) return new ResolveResult(query, "not_found", Error: "job URL contains no explicit company ID");
                mode = ClassifyInput(query);
            }

            if (mode == "linkedin")
            {
                var slug = ExtractUniversalName(query);
                var c = await FetchCompanyBySlugAsync(slug, ct);
                if (c is null) return new ResolveResult(query, "not_found", Error: $"unknown company page: {slug}");
                c.Confidence = 1.0;
                c.Reasons = ["verified_input_url"];
                return new ResolveResult(query, "confident", c);
            }

            var candidates = new List<Candidate>();
            if (siteSlugs is { Count: > 0 })
                if (await ResolveFromSiteAsync([.. siteSlugs], query, nameHint, paeseAtteso, ct) is { } fromSite)
                    return ConTetto(new ResolveResult(query, "confident", fromSite));

            bool DominioEsatto(Candidate c) => Domini.Registrabile(c.Website) is { Length: > 0 } d && d == Domini.Registrabile(query);

            var daRicercaWeb = new HashSet<string>();
            var valutati = new HashSet<Candidate>();
            var idratati = 0;
            var consulteAbout = 0;
            var valutaBloccata = false;
            var controlliSito = 0;

            void Aggiungi(Candidate hit)
            {
                hit.Rank = candidates.Count;
                candidates.Add(hit);
            }

            // Legge sito, sede e settore dei candidati non ancora valutati e ne calcola la confidenza.
            // Il numero di richieste è limitato (MaxHydrate in totale); si ferma al primo dominio esatto.
            async Task ValutaNuoviAsync()
            {
                foreach (var c in candidates.ToList())
                {
                    if (valutaBloccata || valutati.Contains(c)) continue;
                    if (idratati >= MaxHydrate) break;
                    idratati++;
                    valutati.Add(c);
                    if (c.Website.Length == 0 && c.UniversalName.Length > 0 && await FetchCompanyBySlugAsync(c.UniversalName, ct) is { } h)
                    {
                        c.Website = h.Website;
                        if (c.Name.Length == 0) c.Name = h.Name;
                        if (c.CompanyId.Length == 0) c.CompanyId = h.CompanyId;
                        if (c.About.Count == 0) c.About = h.About;
                    }
                    // Tab «Informazioni» (About): il sito dichiarato della pagina è la conferma che la pagina è quella giusta.
                    if (c.Website.Length == 0 && c.UniversalName.Length > 0 && mode == "domain" && consulteAbout < MaxAbout)
                    {
                        consulteAbout++;
                        c.Website = await WebsiteDaAboutAsync(c.UniversalName, ct);
                    }
                    // Sede e settore dalla API Voyager: servono a scartare le omonime estere e a confermare la città.
                    if (c.Paese.Length == 0 && c.UniversalName.Length > 0 && await DettagliAsync(c.UniversalName, ct) is { } dettagli)
                    {
                        c.Paese = dettagli.Paese;
                        c.Citta = dettagli.Citta;
                        c.Provincia = dettagli.Provincia;
                        c.Settore = dettagli.Settore;
                        c.Dipendenti = dettagli.Dipendenti;
                        if (c.Name.Length == 0) c.Name = dettagli.Nome;
                    }
                    ScoreCandidate(c, query, mode, nameHint, paeseAtteso);
                    // Un nome che coincide e un sito dichiarato non ancora collegato all'azienda: si legge quel sito.
                    string? esitoSito = null;
                    if (confermaSito is not null && controlliSito < MaxControlliSito && c.Website.Length > 0
                        && !c.Reasons.Any(r => r is "domain_exact" || r.StartsWith("paese_diverso"))
                        && TextUtil.NameSimilarity(NomeCercabile(nameHint.Length > 0 ? nameHint : query), TextUtil.NormalizeCompanyName(c.Name)) >= 0.6)
                    {
                        controlliSito++;
                        esitoSito = await confermaSito(c.Website, ct);
                    }
                    Corrobora(c, mode, query, nameHint, paeseAtteso, contesto, esitoSito);
                    if (c.Reasons.Contains("domain_exact")) valutaBloccata = true;
                }
            }

            bool CredibileAlmeno(double soglia) => candidates.Any(c => valutati.Contains(c) && c.Confidence >= soglia);

            // 1. Ricerca web X-ray prima di interrogare LinkedIn: così spesso bastano una ricerca web e la lettura
            // della sola pagina aziendale candidata, senza la ricerca LinkedIn interna.
            if (webSearch is not null)
                foreach (var slug in ((await webSearch(ct)) ?? []).Take(MaxWebSlugs))
                {
                    var pulito = (slug ?? "").Trim().Trim('/');
                    if (pulito.Length == 0 || candidates.Any(c => string.Equals(c.UniversalName, pulito, StringComparison.OrdinalIgnoreCase))) continue;
                    var hit = await FetchCompanyBySlugAsync(pulito, ct);
                    if (hit is null) continue;
                    Aggiungi(hit);
                    daRicercaWeb.Add(hit.UniversalName);
                    if (mode == "domain" && DominioEsatto(hit)) break;
                }
            await ValutaNuoviAsync();

            // 2. Solo se la ricerca web non ha dato una pagina credibile: slug stimati e ricerca interna di LinkedIn.
            // (Prima bastava che il web restituisse una pagina qualsiasi per saltare questi passi: se era un'omonima
            // sbagliata, quella giusta non veniva nemmeno cercata.)
            if (!CredibileAlmeno(Uncertain))
            {
                var guesses = SlugCandidates(query, 2);
                if (nameHint.Length > 0) guesses.AddRange(SlugCandidates(nameHint, 2).Where(g => !guesses.Contains(g)));
                foreach (var slug in guesses)
                {
                    if (candidates.Any(c => string.Equals(c.UniversalName, slug, StringComparison.OrdinalIgnoreCase))) continue;
                    var hit = await FetchCompanyBySlugAsync(slug, ct);
                    if (hit is null) continue;
                    Aggiungi(hit);
                    if (mode == "domain" && DominioEsatto(hit)) break;
                }
                if (!candidates.Any(DominioEsatto))
                    foreach (var term in SearchTerms(query, mode, nameHint).Take(MaxSearchTerms))
                        foreach (var hit in await SearchCompaniesAsync(term, ct: ct))
                        {
                            if (candidates.Any(c => c.UniversalName == hit.UniversalName)) continue;
                            Aggiungi(hit);
                        }
                await ValutaNuoviAsync();
            }

            if (candidates.Count == 0)
                return new ResolveResult(query, Errors.Count > 0 ? "search_unavailable" : "not_found",
                    Error: string.Join("; ", Errors) is { Length: > 300 } e ? e[..300] : string.Join("; ", Errors));

            foreach (var c in candidates.Where(c => c.Reasons.Count == 0))
            {
                ScoreCandidate(c, query, mode, nameHint, paeseAtteso);
                Corrobora(c, mode, query, nameHint, paeseAtteso, contesto);
            }
            foreach (var c in candidates.Where(c => daRicercaWeb.Contains(c.UniversalName))) c.Reasons.Add("web_search_hit");
            candidates = candidates.Where(c => c.UniversalName.Length > 0)
                .Select((c, i) => (c, i)).OrderByDescending(x => x.c.Confidence).ThenBy(x => x.i).Select(x => x.c).ToList();
            if (candidates.Count == 0) return new ResolveResult(query, "not_found");
            var best = candidates[0];
            if (mode == "domain" && best.Confidence >= Confident && !best.Reasons.Any(r => r is "domain_exact" or "domain_partial"))
            {
                best.Confidence = Math.Min(best.Confidence, Uncertain);
                if (!best.Reasons.Contains("no_domain_evidence")) best.Reasons.Add("no_domain_evidence");
            }
            return ConTetto(new ResolveResult(query, StatusFor(best.Confidence), best.Confidence >= Uncertain ? best : null,
                candidates.Skip(1).Take(maxAlternates).ToList()));
        }
        catch (LinkedInException ex) when (ex is not (LinkedInAuthException or LinkedInBlockedException))
        {
            return new ResolveResult(query, "error", Error: ex.Message);
        }
    }

    [GeneratedRegex(@"linkedin\.com/(?:[a-z]{2,3}/)?company/([^/?#]+)", RegexOptions.IgnoreCase)] public static partial Regex CompanyUrlRegex();
    [GeneratedRegex(@"^/(?:[a-z]{2,3}/)?jobs/view(?:/|$)", RegexOptions.IgnoreCase)] private static partial Regex JobPostingPathRegex();
    [GeneratedRegex(@"^(?:companyId|company_id|currentCompanyId|organizationId|f_C)$", RegexOptions.IgnoreCase)] private static partial Regex CompanyIdQueryKeyRegex();
    [GeneratedRegex(@"^(?:urn:li:(?:fsd_company|fs_normalized_company|company):)?(\d+)$", RegexOptions.IgnoreCase)] private static partial Regex CompanyIdValueRegex();
    [GeneratedRegex(@"urn:li:(?:fsd_company|fs_normalized_company|company):(\d+)", RegexOptions.IgnoreCase)] private static partial Regex CompanyUrnRegex();
    [GeneratedRegex(@"^[\w.-]+\.[a-z]{2,}(/|$)", RegexOptions.IgnoreCase)] private static partial Regex DomainLikeRegex();
    [GeneratedRegex(@"urn(?::|%3A)li(?::|%3A)organization(?::|%3A)(\d+)", RegexOptions.IgnoreCase)] private static partial Regex OrgUrnRegex();
    [GeneratedRegex("href=\"https://[a-z.]*linkedin\\.com/company/([^\"/?#]+)/?\"[^>]*>([^<>{}]{1,80})</a>", RegexOptions.IgnoreCase)] private static partial Regex SearchHitRegex();
    [GeneratedRegex(@"\s*External link for .*$")] private static partial Regex ExternalLinkRegex();
    [GeneratedRegex(@"<h1[^>]*>\s*(.*?)\s*</h1>", RegexOptions.Singleline)] private static partial Regex H1Regex();
    [GeneratedRegex(@"<title>\s*(.*?)\s*</title>", RegexOptions.Singleline)] private static partial Regex TitleRegex();
    [GeneratedRegex(@"<code[^>]*>(.*?)</code>", RegexOptions.Singleline)] private static partial Regex CodeRegex();
    [GeneratedRegex(@"urn:li:fsd_company:(\d+)")] private static partial Regex FsdCompanyIdRegex();
}
