using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace AntiCrm.Enrichment.Text;

/// <summary>Utility di testo portate da enrich.py (_html_to_text, _strip_tags, normalize_company_name, name_similarity…).</summary>
public static partial class TextUtil
{
    /// <summary>html.unescape</summary>
    public static string Unescape(string? s) => WebUtility.HtmlDecode(s ?? "");

    /// <summary>enrich._strip_tags</summary>
    public static string StripTags(string? fragment)
    {
        var text = ReplaceDelimited(fragment ?? "", '<', '>', " ", allowEmpty: false);
        return SpacesRegex().Replace(Unescape(text), " ").Trim();
    }

    /// <summary>enrich._html_to_text: testo leggibile (via script/style, tag → spazi, a capo sui blocchi).</summary>
    public static string HtmlToText(string? html)
    {
        var text = RemoveRawTextBlocks(html ?? "");
        text = BlockEndRegex().Replace(text, "\n");
        text = ReplaceDelimited(text, '<', '>', " ", allowEmpty: false);
        text = Unescape(text);
        text = HorizontalSpaceRegex().Replace(text, " ");
        return ManyNewlinesRegex().Replace(text, "\n\n").Trim();
    }

    private static readonly string[] RawTextTags = ["script", "style", "noscript", "svg"];

    /// <summary>
    /// Toglie i blocchi script/style/noscript/svg (apertura, contenuto, chiusura) sostituendoli con uno spazio. Stessa
    /// semantica della vecchia regex <c>&lt;(script|style|noscript|svg)[^&gt;]*&gt;.*?&lt;/\1&gt;</c> (nome senza distinzione di
    /// maiuscole, apertura = primo '&gt;' dopo il nome, chiusura = primo "&lt;/nome&gt;" esatto) ma in tempo lineare, senza
    /// backtracking: se dopo un certo punto non c'è una chiusura per un nome (o nessun '&gt;'), non ce n'è nemmeno più avanti,
    /// quindi quella ricerca fallita si fa una volta sola. Un blocco non chiuso resta intatto, come prima: i suoi tag
    /// vengono poi tolti dal passo generico dei tag e il testo che contiene resta.
    /// </summary>
    private static string RemoveRawTextBlocks(string html)
    {
        var span = html.AsSpan();
        StringBuilder? sb = null;
        var copiatoFino = 0;
        var i = 0;
        // Per ogni nome: da quale posizione in poi si sa che non esiste una chiusura.
        var senzaChiusuraDa = new int[RawTextTags.Length];
        Array.Fill(senzaChiusuraDa, int.MaxValue);
        var nextGt = -1; // posizione in cache del prossimo '>' (>= ultimo nameEnd cercato)
        while (i < span.Length)
        {
            var lt = span[i..].IndexOf('<');
            if (lt < 0) break;
            i += lt;
            var nome = -1;
            var dopo = span[(i + 1)..];
            for (var t = 0; t < RawTextTags.Length; t++)
                if (dopo.StartsWith(RawTextTags[t], StringComparison.OrdinalIgnoreCase)) { nome = t; break; }
            if (nome < 0) { i++; continue; }
            var nameEnd = i + 1 + RawTextTags[nome].Length;
            // Il prossimo '>' si cerca solo quando quello in cache è già stato superato: con tanti inizi di tag e un
            // solo '>' in fondo ogni IndexOf riscandirebbe fino alla fine (quadratico).
            if (nextGt < nameEnd)
            {
                var gt = span[nameEnd..].IndexOf('>');
                if (gt < 0) break; // nessun '>' più avanti: nessun tag di apertura può più completarsi
                nextGt = nameEnd + gt;
            }
            var openEnd = nextGt + 1;
            if (openEnd >= senzaChiusuraDa[nome]) { i++; continue; }
            var chiusura = "</" + RawTextTags[nome] + ">";
            var c = span[openEnd..].IndexOf(chiusura, StringComparison.OrdinalIgnoreCase);
            if (c < 0) { senzaChiusuraDa[nome] = openEnd; i++; continue; }
            sb ??= new StringBuilder(html.Length);
            sb.Append(span[copiatoFino..i]).Append(' ');
            i = copiatoFino = openEnd + c + chiusura.Length;
        }
        if (sb is null) return html;
        return sb.Append(span[copiatoFino..]).ToString();
    }

    /// <summary>
    /// Sostituisce ogni sequenza <c>open[^close]*close</c> (con <paramref name="allowEmpty"/> false: <c>+</c>, almeno un
    /// carattere in mezzo) come <c>&lt;[^&gt;]+&gt;</c> e <c>\([^)]*\)</c>, ma in tempo lineare: se dopo un 'open' non c'è
    /// nessun 'close', non ce n'è più per i successivi.
    /// </summary>
    private static string ReplaceDelimited(string text, char open, char close, string replacement, bool allowEmpty)
    {
        var span = text.AsSpan();
        if (span.IndexOf(open) < 0) return text;
        var sb = new StringBuilder(text.Length);
        var i = 0;
        var copiatoFino = 0;
        while (true)
        {
            var o = span[i..].IndexOf(open);
            if (o < 0) break;
            o += i;
            var c = span[(o + 1)..].IndexOf(close);
            if (c < 0) break;
            c += o + 1;
            if (c == o + 1 && !allowEmpty) { i = o + 1; continue; } // "<>": senza caratteri in mezzo non c'è match da qui
            sb.Append(span[copiatoFino..o]).Append(replacement);
            i = copiatoFino = c + 1;
        }
        return sb.Append(span[copiatoFino..]).ToString();
    }

    private static readonly HashSet<string> LegalSuffixes =
    [
        "srl", "srls", "spa", "sas", "snc", "sc", "scarl", "sapa",
        "gmbh", "mbh", "ag", "kg", "ug", "bv", "nv", "ab", "as", "oy",
        "ltd", "limited", "plc", "llp", "inc", "incorporated", "llc",
        "corp", "corporation", "co", "company", "group", "holding", "holdings",
        "sa", "sarl", "sl", "sau", "lda", "aps",
    ];

    /// <summary>enrich.normalize_company_name: minuscolo, senza accenti, punteggiatura e forma giuridica.</summary>
    public static string NormalizeCompanyName(string? name)
    {
        if (string.IsNullOrEmpty(name)) return "";
        var text = SenzaCombinanti(name.Normalize(NormalizationForm.FormKD)).ToLowerInvariant();
        text = DottedAbbrevRegex().Replace(text, "");
        text = ReplaceDelimited(text, '(', ')', " ", allowEmpty: true);
        text = NonAlnumRegex().Replace(text, " ");
        return string.Join(' ', text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => !LegalSuffixes.Contains(w)));
    }

    public static string SenzaCombinanti(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s)
            if (CharUnicodeInfo.GetUnicodeCategory(c) is not (UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark))
                sb.Append(c);
        return sb.ToString();
    }

    /// <summary>enrich.name_similarity: media di difflib ratio e sovrapposizione delle parole.</summary>
    public static double NameSimilarity(string? left, string? right)
    {
        if (string.IsNullOrEmpty(left) || string.IsNullOrEmpty(right)) return 0.0;
        var sequence = SequenceMatcher.Ratio(left, right);
        var l = left.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        var r = right.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        var union = l.Union(r).Count();
        var overlap = union == 0 ? 0 : (double)l.Intersect(r).Count() / union;
        return 0.5 * sequence + 0.5 * overlap;
    }

    [GeneratedRegex(@"\s+")] private static partial Regex SpacesRegex();
    [GeneratedRegex(@"<br\s*/?>|</(p|div|li|h[1-6]|tr)>", RegexOptions.IgnoreCase)] private static partial Regex BlockEndRegex();
    [GeneratedRegex(@"[ \t\r\f\v]+")] private static partial Regex HorizontalSpaceRegex();
    [GeneratedRegex(@"\n\s*\n\s*\n+")] private static partial Regex ManyNewlinesRegex();
    // Python: (?<=\b\w)\. — un punto preceduto da una "parola" di un solo carattere
    [GeneratedRegex(@"(?<=\b\w)\.")] private static partial Regex DottedAbbrevRegex();
    [GeneratedRegex("[^a-z0-9]+")] private static partial Regex NonAlnumRegex();
}

/// <summary>
/// Porting fedele di difflib.SequenceMatcher(None, a, b).ratio() (Ratcliff/Obershelp, con l'euristica autojunk
/// per sequenze b di almeno 200 caratteri).
/// </summary>
public static class SequenceMatcher
{
    public static double Ratio(string a, string b)
    {
        var total = a.Length + b.Length;
        if (total == 0) return 1.0;
        var matches = MatchingBlocks(a, b).Sum(m => m.Size);
        return 2.0 * matches / total;
    }

    private readonly record struct Match(int A, int B, int Size);

    private static List<Match> MatchingBlocks(string a, string b)
    {
        // __chain_b
        var b2j = new Dictionary<char, List<int>>();
        for (var i = 0; i < b.Length; i++)
        {
            if (!b2j.TryGetValue(b[i], out var l)) b2j[b[i]] = l = [];
            l.Add(i);
        }
        var n = b.Length;
        if (n >= 200)
        {
            var ntest = n / 100 + 1;
            foreach (var k in b2j.Where(kv => kv.Value.Count > ntest).Select(kv => kv.Key).ToList()) b2j.Remove(k);
        }

        Match Longest(int alo, int ahi, int blo, int bhi)
        {
            int besti = alo, bestj = blo, bestsize = 0;
            var j2len = new Dictionary<int, int>();
            for (var i = alo; i < ahi; i++)
            {
                var newj2len = new Dictionary<int, int>();
                if (b2j.TryGetValue(a[i], out var js))
                    foreach (var j in js)
                    {
                        if (j < blo) continue;
                        if (j >= bhi) break;
                        var k = newj2len[j] = j2len.GetValueOrDefault(j - 1, 0) + 1;
                        if (k > bestsize) { besti = i - k + 1; bestj = j - k + 1; bestsize = k; }
                    }
                j2len = newj2len;
            }
            // Estensione con elementi "popolari" (rimossi da b2j ma non junk): isbjunk è sempre falso senza isjunk.
            while (besti > alo && bestj > blo && a[besti - 1] == b[bestj - 1]) { besti--; bestj--; bestsize++; }
            while (besti + bestsize < ahi && bestj + bestsize < bhi && a[besti + bestsize] == b[bestj + bestsize]) bestsize++;
            return new Match(besti, bestj, bestsize);
        }

        var queue = new Stack<(int, int, int, int)>();
        queue.Push((0, a.Length, 0, b.Length));
        var blocks = new List<Match>();
        while (queue.Count > 0)
        {
            var (alo, ahi, blo, bhi) = queue.Pop();
            var x = Longest(alo, ahi, blo, bhi);
            if (x.Size > 0)
            {
                blocks.Add(x);
                if (alo < x.A && blo < x.B) queue.Push((alo, x.A, blo, x.B));
                if (x.A + x.Size < ahi && x.B + x.Size < bhi) queue.Push((x.A + x.Size, ahi, x.B + x.Size, bhi));
            }
        }
        blocks.Sort((p, q) => p.A != q.A ? p.A.CompareTo(q.A) : p.B.CompareTo(q.B));
        return blocks;
    }
}

/// <summary>
/// Dominio registrabile (eTLD+1) di un URL, dominio o email: enrich.registrable_domain usa tldextract;
/// qui una tabella dei suffissi multi-livello più comuni basta per siti italiani ed europei.
/// </summary>
public static class Domini
{
    private static readonly HashSet<string> SuffissiDoppi =
    [
        "co.uk", "org.uk", "ac.uk", "gov.uk", "ltd.uk", "plc.uk", "me.uk", "com.au", "net.au", "org.au", "co.nz", "co.za", "com.br",
        "com.ar", "com.mx", "co.jp", "co.kr", "com.cn", "com.hk", "com.sg", "com.tr", "co.in", "co.il", "com.pl", "com.es", "com.pt",
        "gov.it", "edu.it", "com.ua", "com.ru", "co.at", "or.at", "co.it",
    ];

    /// <summary>Host dell'URL, senza porta né credenziali; "" se non c'è.</summary>
    public static string Host(string? value)
    {
        var v = (value ?? "").Trim();
        if (v.Length == 0) return "";
        if (v.Contains('@') && !v.Contains("://")) v = v[(v.LastIndexOf('@') + 1)..];
        if (!v.Contains("://")) v = "http://" + v;
        var rest = v[(v.IndexOf("://", StringComparison.Ordinal) + 3)..];
        var host = rest.Split('/', '?', '#')[0];
        host = host[(host.LastIndexOf('@') + 1)..].Split(':')[0];
        return host.ToLowerInvariant().TrimEnd('.');
    }

    public static string Registrabile(string? value)
    {
        var host = Host(value);
        if (host.Length == 0 || !host.Contains('.') || host.All(c => char.IsAsciiDigit(c) || c == '.')) return "";
        var parts = host.Split('.');
        if (parts.Any(p => p.Length == 0)) return "";
        var last2 = string.Join('.', parts[^2..]);
        if (parts.Length >= 3 && SuffissiDoppi.Contains(last2)) return string.Join('.', parts[^3..]);
        if (SuffissiDoppi.Contains(last2)) return "";
        if (parts[^1].Length < 2 || !parts[^1].All(char.IsAsciiLetter)) return "";
        return last2;
    }

    /// <summary>enrich.domain_label: la parte prima del suffisso ("acme" per "www.acme.it").</summary>
    public static string Label(string? value)
    {
        var d = Registrabile(value);
        return d.Length == 0 ? "" : d.Split('.')[0];
    }
}
