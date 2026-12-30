using System.Text.RegularExpressions;
using AntiCrm.Enrichment.Text;
using AntiCrm.Enrichment.Web;

namespace AntiCrm.Enrichment.LinkedIn;

/// <summary>
/// Ricerca web dei profili LinkedIn ("X-ray"): interroga i motori (SearXNG, poi i ripieghi HTML) con
/// <c>site:linkedin.com/in</c> invece della ricerca persone di LinkedIn. Non usa il cookie: le ricerche Voyager sono le
/// richieste che LinkedIn conta di più (limite d'uso commerciale) e quelle che fanno scattare prima i blocchi.
/// L'indice dei motori non è in tempo reale: un profilo trovato così va trattato come un candidato, non come una
/// conferma dell'impiego attuale.
/// </summary>
public static partial class RicercaWebProfili
{
    /// <summary>Esegue una ricerca web e ne restituisce i risultati. Astrae <see cref="WebSearch"/> per i test.</summary>
    public delegate Task<IReadOnlyList<RisultatoRicerca>> Cerca(string query, CancellationToken ct);

    /// <summary>
    /// Punteggio massimo di un candidato trovato sul web: il titolo indicizzato può essere vecchio di mesi, quindi un
    /// risultato web non vale mai quanto un dipendente attuale secondo LinkedIn (100).
    /// </summary>
    public const int PunteggioMassimo = 85;

    /// <summary>Adattatore da <see cref="WebSearch"/>: i primi <paramref name="max"/> risultati, vuoto se il motore fallisce.</summary>
    public static Cerca Da(WebSearch search, int max = 10) =>
        async (query, ct) => (await search.SearchAsync(query, max, ct)).Results;

    /// <summary>
    /// Un risultato di ricerca → persona, se l'URL è un profilo LinkedIn (<c>*.linkedin.com/in/…</c>). Il titolo dei
    /// motori ha la forma «Nome Cognome - Ruolo - Azienda | LinkedIn»: il primo pezzo è il nome, il resto è il ruolo.
    /// Lo snippet in italiano o inglese riporta spesso «Esperienza: Azienda · …», che si aggiunge come prova.
    /// </summary>
    public static (PersonEntry Persona, string Esperienza)? Persona(RisultatoRicerca r)
    {
        if (!Uri.TryCreate((r.Url ?? "").Trim(), UriKind.Absolute, out var u)) return null;
        if (!(u.Host.Equals("linkedin.com", StringComparison.OrdinalIgnoreCase) || u.Host.EndsWith(".linkedin.com", StringComparison.OrdinalIgnoreCase)))
            return null;
        if (PersonFinder.ProfileIdDaUrl(u.AbsoluteUri) is not { Length: > 0 }) return null;
        var titolo = SuffissoLinkedInRegex().Replace(TextUtil.Unescape(r.Title ?? "").Trim(), "");
        var parti = SeparatoreRegex().Split(titolo).Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
        if (parti.Count == 0) return null;
        var nome = parti[0];
        // Un titolo senza nome di persona (pagina di ricerca o di directory finita nell'indice) non è un candidato.
        if (nome.Length < 3 || nome.Contains("LinkedIn", StringComparison.OrdinalIgnoreCase)) return null;
        var ruolo = string.Join(" - ", parti.Skip(1));
        var esperienza = EsperienzaRegex().Match(TextUtil.Unescape(r.Snippet ?? "")) is { Success: true } m ? m.Groups[1].Value.Trim() : "";
        return (new PersonEntry { Name = nome, Role = ruolo, LinkedInUrl = PersonFinder.NormalizzaUrlProfilo(u.AbsoluteUri), DalWeb = true }, esperienza);
    }

    /// <summary>Le persone nei risultati, una per profilo, nell'ordine dei motori.</summary>
    public static List<(PersonEntry Persona, string Esperienza)> Persone(IEnumerable<RisultatoRicerca> risultati)
    {
        var visti = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var persone = new List<(PersonEntry, string)>();
        foreach (var r in risultati)
            if (Persona(r) is { } p && visti.Add(p.Persona.LinkedInUrl)) persone.Add(p);
        return persone;
    }

    /// <summary>
    /// Vero se il titolo o l'esperienza dello snippet citano l'azienda (nome normalizzato senza forma giuridica, almeno
    /// 3 caratteri, come <see cref="PersonFinder.Valuta"/>).
    /// </summary>
    public static bool CitaAzienda((PersonEntry Persona, string Esperienza) p, string ragioneSociale)
    {
        var core = TextUtil.NormalizeCompanyName(ragioneSociale);
        if (core.Length < 3) return false;
        return TextUtil.NormalizeCompanyName(p.Persona.Role).Contains(core) || TextUtil.NormalizeCompanyName(p.Esperienza).Contains(core);
    }

    private static readonly HashSet<string> MarchiGenerici =
        ["service", "services", "solution", "solutions", "consulting", "technology", "technologies", "digital", "italia", "italy"];

    /// <summary>
    /// Controllo più permissivo riservato alla scoperta di candidati che verranno comunque verificati sul profilo. Oltre
    /// alla ragione sociale completa accetta il primo termine distintivo come marchio breve: «Quadrata» può così essere
    /// collegata a «Quadrata Service Group», senza usare questa prova debole per confermare direttamente l'impiego.
    /// </summary>
    public static bool CitaAziendaPerScoperta((PersonEntry Persona, string Esperienza) p, string ragioneSociale)
    {
        var core = TextUtil.NormalizeCompanyName(ragioneSociale);
        var parole = core.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        // Un marchio di una sola parola («Proteam») è contenuto nei nomi di molte altre aziende («ProTeam Cleaning», «Proteam
        // Trading»): la semplice inclusione non basta, il nome dell'azienda dev'essere esattamente quello.
        if (parole.Length == 1) return core.Length >= 3 && CitaMarchioUnico($"{p.Persona.Role} / {p.Esperienza}", core);
        if (CitaAzienda(p, ragioneSociale)) return true;
        if (parole.Length < 2 || parole[0].Length < 4 || MarchiGenerici.Contains(parole[0])) return false;
        var testo = TextUtil.NormalizeCompanyName($"{p.Persona.Role} {p.Esperienza}");
        return testo.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains(parole[0], StringComparer.Ordinal);
    }

    private static readonly char[] SeparatoriSegmento = ['-', '–', '—', '|', '/', '·', '•', '@', ',', ';', '(', ')'];

    /// <summary>
    /// Vero se in un segmento del testo (diviso da trattini, barre, «@», virgole…) il marchio compare come nome completo
    /// dell'azienda: dopo di lui non segue nessun'altra parola, salvo i termini generici di <see cref="MarchiGenerici"/>. «Owner
    /// of ProTeam Cleaning inc» e «Proteam Trading Ltd» non citano «Proteam»; «Sales Manager @ Proteam» sì. Un nome
    /// troncato («Proteam I…») nel dubbio non conta: la persona resta fuori invece di entrare per omonimia.
    /// </summary>
    private static bool CitaMarchioUnico(string testo, string marchio)
    {
        foreach (var segmento in testo.Split(SeparatoriSegmento))
        {
            var parole = TextUtil.NormalizeCompanyName(segmento).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i < parole.Length; i++)
                if (parole[i] == marchio && (i == parole.Length - 1 || MarchiGenerici.Contains(parole[i + 1]))) return true;
        }
        return false;
    }

    /// <summary>
    /// Candidati per «Cerca su LinkedIn»: stesso punteggio di <see cref="PersonFinder.Valuta"/> (nome 60%, azienda 40%),
    /// con l'esperienza dello snippet come prova dell'azienda e il tetto di <see cref="PunteggioMassimo"/>.
    /// </summary>
    public static List<CandidatoPersona> Candidati(IEnumerable<RisultatoRicerca> risultati, string nome, string ragioneSociale)
    {
        var candidati = new List<CandidatoPersona>();
        foreach (var p in Persone(risultati))
        {
            // Per il punteggio il ruolo include l'esperienza dello snippet; la persona proposta conserva il ruolo del titolo.
            var perPunteggio = new PersonEntry { Name = p.Persona.Name, Role = $"{p.Persona.Role} {p.Esperienza}".Trim(), LinkedInUrl = p.Persona.LinkedInUrl };
            var v = PersonFinder.Valuta(perPunteggio, nome, ragioneSociale, false);
            var motivi = new List<string>(v.Motivi) { "trovato con la ricerca web (indice non in tempo reale)" };
            candidati.Add(new CandidatoPersona(p.Persona, Math.Min(v.Punteggio, PunteggioMassimo), motivi));
        }
        return candidati.OrderByDescending(c => c.Punteggio).ToList();
    }

    /// <summary>Le formulazioni per una persona: nome e azienda tra virgolette, poi l'azienda senza virgolette.</summary>
    public static List<string> QueryPersona(string nome, string ragioneSociale)
    {
        var n = (nome ?? "").Trim().Replace("\"", "");
        var core = TextUtil.NormalizeCompanyName(ragioneSociale);
        var cercabile = CompanyResolver.NomeCercabile((ragioneSociale ?? "").Trim()).Replace("\"", "");
        var query = new List<string>();
        if (n.Length == 0) return query;
        if (cercabile.Length > 0) query.Add($"site:linkedin.com/in \"{n}\" \"{cercabile}\"");
        if (core.Length > 0) query.Add($"site:linkedin.com/in \"{n}\" {core}");
        if (query.Count == 0) query.Add($"site:linkedin.com/in \"{n}\"");
        return query.Distinct().ToList();
    }

    /// <summary>
    /// La formulazione per i ruoli di vertice di un'azienda in «Trova referenti»: l'equivalente web delle ricerche Voyager
    /// mirate (<see cref="People.RuoliVerticeKeywords"/>).
    /// </summary>
    public static string QueryVertice(string nomeAzienda)
    {
        var n = CompanyResolver.NomeCercabile((nomeAzienda ?? "").Trim()).Replace("\"", "");
        return $"site:linkedin.com/in \"{n}\" (CEO OR \"Chief Executive Officer\" OR Founder OR Titolare OR Amministratore OR Presidente OR \"Managing Director\" OR \"Direttore Generale\")";
    }

    /// <summary>
    /// La formulazione per i Ruoli cercati di un'azienda in «Trova referenti Light»: i termini delle
    /// categorie più importanti in OR. Senza termini resta la sola azienda.
    /// </summary>
    public static string QueryRuoli(string nomeAzienda, IReadOnlyList<string> termini)
    {
        var n = CompanyResolver.NomeCercabile((nomeAzienda ?? "").Trim()).Replace("\"", "");
        return termini.Count == 0
            ? $"site:linkedin.com/in \"{n}\""
            : $"site:linkedin.com/in \"{n}\" ({string.Join(" OR ", termini)})";
    }

    [GeneratedRegex(@"\s*[|\-–—]\s*LinkedIn\s*$", RegexOptions.IgnoreCase)] private static partial Regex SuffissoLinkedInRegex();
    [GeneratedRegex(@"\s+[-–—|]\s+")] private static partial Regex SeparatoreRegex();
    [GeneratedRegex(@"(?:Esperienza|Experience)\s*:\s*([^·|]+)", RegexOptions.IgnoreCase)] private static partial Regex EsperienzaRegex();
}
