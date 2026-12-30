using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using AntiCrm.Enrichment.LinkedIn;
using AntiCrm.Enrichment.Text;
using AntiCrm.Enrichment.Web;

namespace AntiCrm.Enrichment.Company;

/// <summary>
/// Segnali sulle pagine dei candidati che non riguardano la P.IVA: domini parcheggiati, pagina in
/// italiano, esistenza del dominio nel DNS. Servono a non sprecare letture sui domini indovinati che non esistono
/// e a distinguere un sito aziendale italiano da un omonimo straniero quando la P.IVA non è pubblicata.
/// </summary>
public sealed partial class SiteChecker
{
    private static readonly string[] MarcatoriParcheggio =
    [
        "this domain is for sale", "domain is for sale", "domain may be for sale", "buy this domain",
        "dominio in vendita", "questo dominio è in vendita", "questo dominio e in vendita", "acquista questo dominio",
        "dominio parcheggiato", "parked domain", "domain parking", "domaindirect", "sedoparking", "parkingcrew",
        "hugedomains", "dan.com/buy", "afternic", "bodis.com", "this domain name is parked",
    ];

    /// <summary>
    /// Vero se la pagina è una pagina di parcheggio o di vendita del dominio: dice il nome del dominio ma non
    /// l'azienda, quindi non va letta come un sito (caso reale: <c>microtrade.it</c> rimandava a una landing di
    /// domaindirect.it).
    /// </summary>
    public static bool PaginaParcheggiata(string? html)
    {
        if (string.IsNullOrEmpty(html)) return false;
        var testo = TextUtil.HtmlToText(html).ToLowerInvariant();
        // Una pagina vera ha del contenuto: i marcatori contano solo su pagine corte o in cui spiccano.
        if (testo.Length > 6000) return false;
        var bassa = html.ToLowerInvariant();
        return MarcatoriParcheggio.Any(m => testo.Contains(m, StringComparison.Ordinal) || bassa.Contains(m, StringComparison.Ordinal) && testo.Length < 1500);
    }

    /// <summary>
    /// Il dominio coincide con il marchio: l'etichetta (senza trattini) è il nome cercabile tutto attaccato.
    /// È la sola forma di coincidenza abbastanza forte da proporre un sito senza altra prova che il nome sul sito.
    /// </summary>
    public static bool DominioUgualeAlNome(string? dominio, string? name)
    {
        var core = CompanyResolver.NomeCercabile(name);
        if (core.Length == 0) core = TextUtil.NormalizeCompanyName(name);
        var atteso = core.Replace(" ", "").Replace("-", "");
        var label = Domini.Label(dominio).Replace("-", "");
        return atteso.Length >= MinNameMatchChars && label == atteso;
    }

    // ── marchio, riferimenti indipendenti, sottodomini di servizio, fasce di confidenza ──

    /// <summary>Lunghezza minima del marchio perché valga come nome: sotto, troppi omonimi.</summary>
    public const int MinMarchioChars = 5;

    private static readonly string[] SottodominiDiServizio =
        ["spid", "login", "cie-login", "webmail", "portal", "portale", "app", "mail", "pec", "sso", "auth", "accedi", "area-riservata", "intranet", "extranet", "vpn"];

    private static readonly HashSet<string> Atenei = new(StringComparer.Ordinal)
        { "uniroma1.it", "unibo.it", "unipd.it", "unimi.it", "unito.it", "polimi.it", "unina.it", "unipi.it", "unifi.it", "unipv.it" };

    /// <summary>Hosting gratuito o di sottodomini condivisi: la P.IVA pubblicata lì è dell'ospite, non di un sito aziendale proprio.</summary>
    private static readonly string[] HostingCondiviso =
        ["altervista.org", "zarlasites.com", "wixsite.com", "weebly.com", "blogspot.com", "wordpress.com", "jimdofree.com", "webnode.it", "webnode.com", "000webhostapp.com", "netsons.org", "altervista.com"];

    /// <summary>
    /// Il marchio: le prime parole non generiche della ragione sociale normalizzata (forma giuridica esclusa), almeno
    /// <see cref="MinMarchioChars"/> caratteri. Vuoto se il nome non ha un termine distintivo.
    /// </summary>
    public static string Marchio(string? name)
    {
        var core = TextUtil.NormalizeCompanyName(name);
        var parole = core.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var utili = parole.Where(p => !GenericCompanyNameTokens.Contains(p)).ToList();
        if (utili.Count == 0) return "";
        var primo = utili[0];
        if (primo.Length >= MinMarchioChars) return primo;
        // Marchio di due parole brevi («next stel»): si unisce al secondo se serve a raggiungere la soglia.
        return utili.Count > 1 && (primo + " " + utili[1]).Length >= MinMarchioChars + 1 ? primo + " " + utili[1] : "";
    }

    /// <summary>Il marchio compare nel titolo o nel testo della pagina (come parola intera): «title», «text» o «».</summary>
    public static string MarchioOnPage(string? name, string? html)
    {
        var marchio = Marchio(name);
        if (marchio.Length == 0 || string.IsNullOrEmpty(html)) return "";
        // Se il marchio coincide con tutto il nome, NameOnPage ha già deciso.
        if (marchio == TextUtil.NormalizeCompanyName(name)) return "";
        bool Contiene(string testo) => (" " + TextUtil.NormalizeCompanyName(testo) + " ").Contains(" " + marchio + " ", StringComparison.Ordinal);
        if (Contiene(string.Join(" ", PageTitles(html)))) return "title";
        return Contiene(TextUtil.HtmlToText(html)) ? "text" : "";
    }

    /// <summary>Segnale geografico italiano: dominio .it o prefisso +39 sulla pagina. La lingua della pagina non conta.</summary>
    public static bool SegnaleGeograficoIt(string? url, string? html)
    {
        var host = Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : (url ?? "");
        if (host.EndsWith(".it", StringComparison.OrdinalIgnoreCase)) return true;
        if (string.IsNullOrEmpty(html)) return false;
        var testo = TextUtil.HtmlToText(html);
        return testo.Contains("+39", StringComparison.Ordinal) || testo.Contains("0039", StringComparison.Ordinal);
    }

    /// <summary>Punti di confidenza tolti a un sito la cui homepage non è in italiano (letta presentandosi come un browser italiano).</summary>
    public const int PenalitaLinguaNonItaliana = 25;

    /// <summary>Soglia sotto cui il candidato è scartato dal job «Trova e verifica sito».</summary>
    public const int ConfidenzaMinima = 50;

    /// <summary>Header di un browser con la lingua italiana: i siti multilingua rispondono nella versione italiana.</summary>
    public static readonly IReadOnlyDictionary<string, string> HeaderBrowserItaliano =
        new Dictionary<string, string> { ["Accept-Language"] = "it-IT,it;q=0.9,en;q=0.5" };

    private static readonly HashSet<string> ParoleItaliane = new(StringComparer.Ordinal)
        { "il", "lo", "la", "gli", "le", "di", "del", "della", "dei", "delle", "che", "per", "con", "una", "un", "sono", "nostra", "nostro", "azienda", "chi", "siamo", "contatti", "servizi", "prodotti", "scopri", "tutti", "come", "anche", "più", "nel", "nella", "alla", "dal", "dalla" };
    private static readonly HashSet<string> ParoleNonItaliane = new(StringComparer.Ordinal)
        { "the", "and", "of", "to", "with", "for", "our", "we", "is", "are", "your", "you", "about", "contact", "services", "products", "der", "die", "und", "das", "nicht", "mit", "les", "des", "est", "pour", "nous", "vous", "el", "los", "las", "una", "con" };

    /// <summary>
    /// Vero se la homepage è in italiano. Conta prima l'attributo <c>lang</c> di &lt;html&gt;; senza, si confrontano le parole
    /// comuni italiane con quelle di inglese, tedesco, francese e spagnolo. Null se la pagina non permette di decidere.
    /// </summary>
    public static bool? PaginaInItaliano(string? html)
    {
        if (string.IsNullOrWhiteSpace(html)) return null;
        var lang = Regex.Match(html, "<html[^>]*\\blang\\s*=\\s*[\"']?([a-zA-Z]{2})", RegexOptions.IgnoreCase);
        if (lang.Success) return lang.Groups[1].Value.Equals("it", StringComparison.OrdinalIgnoreCase);
        var parole = Regex.Matches(TextUtil.HtmlToText(html).ToLowerInvariant(), "[a-zàèéìòùü]+").Select(m => m.Value).Take(800).ToList();
        if (parole.Count < 30) return null;
        var it = parole.Count(ParoleItaliane.Contains);
        var altre = parole.Count(w => ParoleNonItaliane.Contains(w) && w is not ("una" or "con"));
        return it >= altre;
    }

    /// <summary>Il candidato è un sottodominio di servizio (spid., login., webmail., …): la P.IVA lì non identifica il sito aziendale.</summary>
    public static bool SottodominioDiServizio(string? url)
    {
        var host = (Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : (url ?? "")).ToLowerInvariant();
        var primo = host.Split('.')[0];
        return host.Count(c => c == '.') >= 2 && SottodominiDiServizio.Contains(primo);
    }

    /// <summary>Sito di un ente pubblico, di un'università o di un hosting condiviso: pubblica P.IVA di fornitori o ospiti.</summary>
    public static bool SitoIstituzionaleOCondiviso(string? url)
    {
        var host = (Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : (url ?? "")).ToLowerInvariant();
        if (HostingCondiviso.Any(h => host == h || host.EndsWith("." + h, StringComparison.Ordinal))) return true;
        if (host.EndsWith(".gov.it", StringComparison.Ordinal) || host.EndsWith(".edu.it", StringComparison.Ordinal)) return true;
        var parti = host.Split('.');
        // Etichette tipiche di enti pubblici (comune.x.it, www.regione.x.it) e domini di atenei.
        var etichettaPa = parti.Length >= 3 && parti[..^2].Any(e => e is "comune" or "regione" or "provincia" or "asl" or "ausl" or "unione" or "istituto" or "scuola");
        var ateneo = parti.Length >= 2 && Atenei.Contains(string.Join('.', parti[^2..]));
        return etichettaPa || ateneo;
    }

    /// <summary>Confidenza di un sito che pubblica la P.IVA esatta: 100, ma da confermare se è di servizio o istituzionale/condiviso.</summary>
    public static int ConfidenzaConferma(string? url) =>
        SottodominioDiServizio(url) ? 70 : SitoIstituzionaleOCondiviso(url) ? 60 : 100;

    /// <summary>Riferimenti indipendenti trovati: nome (non solo dal dominio), città, telefono, LinkedIn linkato dal sito.</summary>
    public static int Riferimenti(EsitoSito e) =>
        (e.NameStatus == "present" && !e.NameFoundOn.Contains("(domain", StringComparison.Ordinal) ? 1 : 0)
        + (e.LocalitaStatus == "present" ? 1 : 0) + (e.TelefonoStatus == "present" ? 1 : 0) + (e.LinkedInSulSito ? 1 : 0);

    /// <summary>
    /// Confidenza di un sito senza P.IVA ma con riferimenti: base 75 (80 se dichiarato da LinkedIn), 78 con tre
    /// riferimenti, 85 con quattro; senza segnale geografico 40; col solo marchio al massimo 70. Mai 100: serve sempre
    /// una conferma.
    /// </summary>
    public static int ConfidenzaIndizi(EsitoSito e, int @base)
    {
        var n = Riferimenti(e);
        var c = n >= 4 ? 85 : n == 3 ? 78 : @base;
        if (!e.SegnaleGeografico) c = Math.Min(c, 40);
        if (e.NomeDaMarchio) c = Math.Min(c, 70);
        return Math.Min(c, 85);
    }

    /// <summary>Nome e città coincidono ma la P.IVA è un'altra: 60, ridotta a 35 senza segnale geografico.</summary>
    public static int ConfidenzaPivaDiversa(EsitoSito e)
    {
        var c = e.SegnaleGeografico ? 60 : 35;
        return e.NomeDaMarchio ? Math.Min(c, 55) : c;
    }

    /// <summary>Dominio uguale al nome, nome nel titolo, né P.IVA né sede: 50 con un indizio di luogo, 25 senza.</summary>
    public static int ConfidenzaSoloNome(EsitoSito e, string url) =>
        e.SegnaleGeografico || e.LocalitaStatus == "present" ? 50 : 25;
}

/// <summary>Esistenza di un dominio nel DNS: serve a non leggere (e attendere) i domini indovinati che non esistono.</summary>
public static class DnsDominio
{
    private static readonly ConcurrentDictionary<string, bool> Inesistenti = new(StringComparer.OrdinalIgnoreCase);
    private const int MaxVoci = 10_000;

    /// <summary>
    /// Falso solo se il DNS risponde che il nome non esiste. Con un timeout o un errore transitorio si risponde
    /// «esiste»: nel dubbio il dominio si legge, non si scarta.
    /// </summary>
    public static async Task<bool> EsisteAsync(string url, CancellationToken ct)
    {
        var host = Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : url;
        if (host.Length == 0) return true;
        if (Inesistenti.ContainsKey(host)) return false;
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(3));
            var indirizzi = await Dns.GetHostAddressesAsync(host, cts.Token);
            return indirizzi.Length > 0;
        }
        catch (SocketException ex) when (ex.SocketErrorCode is SocketError.HostNotFound or SocketError.NoData)
        {
            if (Inesistenti.Count > MaxVoci) Inesistenti.Clear();
            Inesistenti[host] = true;
            return false;
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return true;
        }
    }
}
