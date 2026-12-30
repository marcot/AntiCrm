using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using AntiCrm.Enrichment.Company;
using AntiCrm.Enrichment.Http;
using AntiCrm.Enrichment.Text;

namespace AntiCrm.Enrichment.Reportaziende;

/// <summary>Carica legale di un'Azienda sulla scheda reportaziende.it (campo «carica» del blocco CEO e soci).</summary>
public sealed record CaricaLegale(string Nome, string Carica);

/// <summary>Dati letti da una scheda sbloccata: siti dichiarati nella sezione «web» e cariche legali, in ordine di rilevanza.</summary>
public sealed record DatiSchedaReportaziende(IReadOnlyList<string> SitiCandidati, IReadOnlyList<CaricaLegale> Cariche);

/// <summary>Parsing della scheda reportaziende.it. Lo markup è del sito, non controllato da noi: la lettura è best-effort.</summary>
public static class SchedaReportaziende
{
    /// <summary>Marcatore stabile del JSON incorporato nello script con le cariche (non il suffisso numerico della variabile).</summary>
    private const string MarkerCariche = "\"tipo\":\"contattiCeoSociEsponenti\"";
    private const string MarkerSezioneWeb = "id=\"web\"";

    /// <summary>Priorità delle cariche legali. Una carica fuori elenco viene dopo le tre, nell'ordine della pagina.</summary>
    private static readonly string[] OrdineCariche = ["amministratore unico", "amministratore delegato", "presidente"];

    private static readonly Regex HrefHttp = new("href=\"(https?://[^\"]+)\"", RegexOptions.Compiled);
    private static readonly Regex Spazi = new(@"\s+", RegexOptions.Compiled);

    /// <summary>
    /// Scheda sbloccata: <c>id="web"</c> contiene i link dei siti, il blocco JSON le cariche. Una scheda chiusa
    /// (solo abbonati) non ha né l'uno né l'altro: il risultato è vuoto.
    /// </summary>
    public static DatiSchedaReportaziende Parse(string html)
    {
        var siti = new List<string>();
        var inizioWeb = html.IndexOf(MarkerSezioneWeb, StringComparison.Ordinal);
        if (inizioWeb != -1)
        {
            var dopoMarker = inizioWeb + MarkerSezioneWeb.Length;
            var prossimoId = html.IndexOf("id=\"", dopoMarker, StringComparison.Ordinal);
            var finestra = prossimoId != -1 ? html[inizioWeb..prossimoId] : html[inizioWeb..Math.Min(html.Length, inizioWeb + 3000)];
            foreach (Match m in HrefHttp.Matches(finestra))
            {
                var url = WebUtility.HtmlDecode(m.Groups[1].Value);
                var dominio = Domini.Registrabile(url);
                if (dominio.Length == 0 || SiteChecker.NotACompanySite.Contains(dominio) || dominio.Contains("reportaziende", StringComparison.Ordinal)) continue;
                if (!siti.Contains(url, StringComparer.OrdinalIgnoreCase)) siti.Add(url);
            }
        }

        var cariche = new List<CaricaLegale>();
        var marker = html.IndexOf(MarkerCariche, StringComparison.Ordinal);
        if (marker != -1)
        {
            var graffa = html.LastIndexOf('{', marker);
            var blocco = graffa != -1 ? EstraiJsonBilanciato(html, graffa) : null;
            if (blocco is not null)
            {
                try
                {
                    using var doc = JsonDocument.Parse(blocco);
                    if (doc.RootElement.TryGetProperty("contenuto", out var contenuto) && contenuto.ValueKind == JsonValueKind.Object
                        && contenuto.TryGetProperty("ceo", out var ceo) && ceo.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var e in ceo.EnumerateArray())
                        {
                            var nome = Testo(e, "nome");
                            if (nome.Length > 0) cariche.Add(new CaricaLegale(nome, Testo(e, "carica")));
                        }
                    }
                }
                catch (JsonException)
                {
                    // Blocco non valido: nessuna carica, il sito resta utilizzabile.
                }
            }
        }

        return new DatiSchedaReportaziende(siti, cariche.OrderBy(c => PrioritaCarica(c.Carica)).ToList());
    }

    /// <summary>Priorità della carica legale (0 = più importante). Le cariche fuori elenco vengono per ultime.</summary>
    public static int PrioritaCarica(string? carica)
    {
        var norma = Spazi.Replace((carica ?? "").Trim().ToLowerInvariant(), " ");
        for (var i = 0; i < OrdineCariche.Length; i++)
            if (norma.StartsWith(OrdineCariche[i], StringComparison.Ordinal)) return i;
        return OrdineCariche.Length;
    }

    /// <summary>
    /// Il referente da proporre come Contatto: prima la carica nei Ruoli cercati con priorità migliore
    /// (<paramref name="prioritaRuoloCercato"/>, 1 = più importante, null = fuori), poi la carica legale più alta,
    /// poi l'ordine della scheda. Null se la scheda non ha cariche.
    /// </summary>
    public static CaricaLegale? Referente(IEnumerable<CaricaLegale> cariche, Func<CaricaLegale, int?> prioritaRuoloCercato) =>
        cariche.Select((c, i) => (c, i, p: prioritaRuoloCercato(c)))
            .OrderBy(x => x.p ?? int.MaxValue)
            .ThenBy(x => PrioritaCarica(x.c.Carica))
            .ThenBy(x => x.i)
            .Select(x => (CaricaLegale?)x.c)
            .FirstOrDefault();

    private static string Testo(JsonElement e, string proprieta) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(proprieta, out var v) && v.ValueKind == JsonValueKind.String
            ? (v.GetString() ?? "").Trim()
            : "";

    /// <summary>Da <c>text[start] == '{'</c> fino alla graffa di chiusura corrispondente, rispettando le stringhe.</summary>
    private static string? EstraiJsonBilanciato(string text, int start)
    {
        var profondita = 0;
        var inStringa = false;
        var escape = false;
        for (var i = start; i < text.Length; i++)
        {
            var ch = text[i];
            if (inStringa)
            {
                if (escape) escape = false;
                else if (ch == '\\') escape = true;
                else if (ch == '"') inStringa = false;
                continue;
            }
            if (ch == '"') inStringa = true;
            else if (ch == '{') profondita++;
            else if (ch == '}' && --profondita == 0) return text[start..(i + 1)];
        }
        return null;
    }
}

public enum StatoLetturaReportaziende
{
    Ok,
    NonAutenticato,
    /// <summary>Errore di trasporto o risposta non valida: colpa del proxy o della rete.</summary>
    NonRaggiungibile,
    /// <summary>Il sito ha rifiutato l'IP (403/429/503): il proxy va messo in quarantena.</summary>
    Bloccato,
    Paywall,
    /// <summary>Nessun proxy disponibile nel pool.</summary>
    NessunProxy,
}

/// <summary>Esito di una lettura: lo stato e, se la pagina è arrivata, il suo HTML.</summary>
public sealed record LetturaReportaziende(StatoLetturaReportaziende Stato, string Html);

/// <summary>
/// Accesso autenticato a reportaziende.it per leggere le schede. Il login avviene una volta e i cookie restano
/// nella sessione; ogni richiesta passa dal <see cref="IWebFetcher"/> passato al costruttore (in produzione un
/// <see cref="CurlWebFetcher"/> con il proxy configurato). Se una scheda appare chiusa con una sessione valida, si
/// riaccede una volta sola.
/// </summary>
public sealed class SessioneReportaziende(IWebFetcher http, string utente, string password) : IDisposable
{
    private const string LoginUrl = "https://ecommerce2.reportaziende.it/login3/verificaUtente.php";
    private static readonly TimeSpan Attesa = TimeSpan.FromSeconds(15);

    private readonly SemaphoreSlim _lock = new(1, 1);
    private bool _autenticata;

    public async Task<LetturaReportaziende> LeggiAsync(string url, CancellationToken ct)
    {
        try { return await LeggiCoreAsync(url, ct); }
        catch (IpBloccatoException) { return new(StatoLetturaReportaziende.Bloccato, ""); }
    }

    private static bool IpBloccato(int status) => status is 403 or 429 or 503;

    private sealed class IpBloccatoException : Exception;

    private async Task<LetturaReportaziende> LeggiCoreAsync(string url, CancellationToken ct)
    {
        var accesso = await AccediAsync(rifai: false, ct);
        if (accesso != StatoLetturaReportaziende.Ok) return new(accesso, "");

        var html = await PaginaAsync(url, ct);
        if (html is null) return new(StatoLetturaReportaziende.NonRaggiungibile, "");
        if (Sbloccata(html)) return new(StatoLetturaReportaziende.Ok, html);

        // Sessione valida ma scheda chiusa: può essere scaduta. Si riaccede una volta, poi si conclude.
        accesso = await AccediAsync(rifai: true, ct);
        if (accesso != StatoLetturaReportaziende.Ok) return new(accesso, "");
        html = await PaginaAsync(url, ct);
        if (html is null) return new(StatoLetturaReportaziende.NonRaggiungibile, "");
        return Sbloccata(html) ? new(StatoLetturaReportaziende.Ok, html) : new(StatoLetturaReportaziende.Paywall, html);
    }

    /// <summary>Scheda sbloccata: il blocco «web» o quello delle cariche è presente.</summary>
    private static bool Sbloccata(string html) => html.Contains("id=\"web\"", StringComparison.Ordinal)
        || html.Contains("\"tipo\":\"contattiCeoSociEsponenti\"", StringComparison.Ordinal);

    private async Task<StatoLetturaReportaziende> AccediAsync(bool rifai, CancellationToken ct)
    {
        await _lock.WaitAsync(ct);
        try
        {
            if (_autenticata && !rifai) return StatoLetturaReportaziende.Ok;
            _autenticata = false;
            HttpRisposta risposta;
            try
            {
                risposta = await http.PostFormAsync(LoginUrl, new Dictionary<string, string>
                {
                    ["username"] = utente,
                    ["password"] = password,
                    ["rememberme"] = "1",
                    ["pagina"] = "",
                }, Attesa, ct);
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                return StatoLetturaReportaziende.NonRaggiungibile;
            }
            if (IpBloccato(risposta.Status)) return StatoLetturaReportaziende.Bloccato;
            if (risposta.Status != 200) return StatoLetturaReportaziende.NonAutenticato;
            _autenticata = SuccessoLogin(risposta.Body);
            return _autenticata ? StatoLetturaReportaziende.Ok : StatoLetturaReportaziende.NonAutenticato;
        }
        finally { _lock.Release(); }
    }

    private async Task<string?> PaginaAsync(string url, CancellationToken ct)
    {
        try
        {
            var r = await http.GetAsync(url, null, Attesa, false, ct);
            if (IpBloccato(r.Status)) throw new IpBloccatoException();
            return r.Status == 200 ? r.Body : null;
        }
        catch (Exception ex) when (ex is not IpBloccatoException && !ct.IsCancellationRequested)
        {
            return null;
        }
    }

    private static bool SuccessoLogin(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.TryGetProperty("success", out var s) && s.ValueKind == JsonValueKind.True;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public void Dispose()
    {
        _lock.Dispose();
        (http as IDisposable)?.Dispose();
    }
}
