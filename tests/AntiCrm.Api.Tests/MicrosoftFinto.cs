using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

/// <summary>
/// Microsoft Entra ID e Microsoft Graph simulati: un solo sito, una sola libreria, cartelle e file in memoria,
/// token d'accesso che si possono revocare e guasti da iniettare. Non è Microsoft: verifica il nostro comportamento,
/// non quello di Graph (le prove reali restano da fare).
/// </summary>
public sealed partial class MicrosoftFinto : HttpMessageHandler
{
    public const string SiteId = "contoso.sharepoint.com,s1,s2";
    public const string DriveId = "drv1";

    public sealed class Voce(string id, string nome, string? parent, bool cartella, byte[] dati)
    {
        public string Id { get; } = id;
        public string Nome { get; set; } = nome;
        public string? Parent { get; } = parent;
        public bool Cartella { get; } = cartella;
        public byte[] Dati { get; set; } = dati;
        public int Versione { get; set; } = 1;
        public string ETag => $"\"{Id},{Versione}\"";
        public string ModificatoDa { get; set; } = "Account Servizio";
    }

    private readonly object _lock = new();
    private readonly Dictionary<string, Voce> _voci = [];
    private int _prossimo = 1;
    private int _token;
    private int _bozza;

    public ConcurrentQueue<string> Richieste { get; } = new();
    /// <summary>Corpi ricevuti da <c>POST /me/sendMail</c>.</summary>
    public ConcurrentQueue<JsonElement> Inviate { get; } = new();
    public HashSet<string> TokenValidi { get; } = [];
    public string RefreshValido { get; private set; } = "RT-0";
    public bool RifiutaRinnovo { get; set; }
    /// <summary>L'utente non ha concesso Mail.Send: un rinnovo che lo chiede fallisce con consenso mancante.</summary>
    public bool NegaMailSend { get; set; }
    public bool EntraNonRaggiungibile { get; set; }
    /// <summary>Se restituisce una risposta, quella sostituisce l'elaborazione normale (guasti iniettati).</summary>
    public Func<HttpRequestMessage, HttpResponseMessage?>? Intercetta { get; set; }

    public int RichiesteGraph => Richieste.Count(r => r.StartsWith("GRAPH "));
    public int Scritture => Richieste.Count(r => r.StartsWith("GRAPH PUT ") && r.EndsWith("/content"));

    public void Azzera()
    {
        lock (_lock)
        {
            _voci.Clear(); _prossimo = 1; _token = 0; _bozza = 0; TokenValidi.Clear(); RefreshValido = "RT-0";
            RifiutaRinnovo = false; NegaMailSend = false; EntraNonRaggiungibile = false; Intercetta = null;
            Richieste.Clear(); Inviate.Clear();
        }
    }

    public Voce? Trova(string nome) { lock (_lock) return _voci.Values.FirstOrDefault(v => v.Nome == nome); }
    public Voce? PerId(string id) { lock (_lock) return _voci.GetValueOrDefault(id); }

    public Voce Aggiungi(string nome, byte[] dati, string? parent = null)
    {
        lock (_lock)
        {
            var v = new Voce($"item{_prossimo++}", nome, parent, false, dati);
            _voci[v.Id] = v;
            return v;
        }
    }

    /// <summary>Cambia il file «da fuori» (un utente lo modifica in SharePoint): ETag diverso.</summary>
    public void ModificaEsterna(string id, byte[]? dati = null)
    {
        lock (_lock)
        {
            var v = _voci[id];
            if (dati is not null) v.Dati = dati;
            v.Versione++;
            v.ModificatoDa = "Mario Rossi";
        }
    }

    /// <summary>Fa rifiutare ogni token d'accesso già emesso (sessione revocata): Graph risponde 401.</summary>
    public void RevocaTokenAccesso() { lock (_lock) TokenValidi.Clear(); }

    private static HttpResponseMessage Json(HttpStatusCode stato, object corpo, Action<HttpResponseMessage>? extra = null)
    {
        var r = new HttpResponseMessage(stato) { Content = JsonContent.Create(corpo) };
        r.Headers.TryAddWithoutValidation("request-id", Guid.NewGuid().ToString());
        extra?.Invoke(r);
        return r;
    }

    public static HttpResponseMessage ErroreGraph(HttpStatusCode stato, string codice, string messaggio, TimeSpan? riprova = null) =>
        Json(stato, new { error = new { code = codice, message = messaggio } }, r => { if (riprova is { } t) r.Headers.RetryAfter = new(t); });

    private object Dto(Voce v) => new
    {
        id = v.Id, name = v.Nome, eTag = v.ETag, size = v.Dati.Length, webUrl = $"https://contoso.sharepoint.com/sites/Vendite/{Uri.EscapeDataString(v.Nome)}",
        folder = v.Cartella ? new { childCount = 0 } : null,
        lastModifiedBy = new { user = new { displayName = v.ModificatoDa } },
    };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        var url = req.RequestUri!;
        if (url.Host == "login.microsoftonline.com")
        {
            Richieste.Enqueue($"ENTRA {req.Method} {url.AbsolutePath}");
            return await Entra(req, ct);
        }
        Richieste.Enqueue($"GRAPH {req.Method} {Uri.UnescapeDataString(url.AbsolutePath)}");
        if (Intercetta?.Invoke(req) is { } guasto) return guasto;
        var auth = req.Headers.Authorization?.Parameter;
        bool valido; lock (_lock) valido = auth is not null && TokenValidi.Contains(auth);
        if (!valido) return ErroreGraph(HttpStatusCode.Unauthorized, "InvalidAuthenticationToken", "Access token is empty or invalid");
        return await Graph(req, ct);
    }

    private async Task<HttpResponseMessage> Entra(HttpRequestMessage req, CancellationToken ct)
    {
        if (EntraNonRaggiungibile) return Json(HttpStatusCode.ServiceUnavailable, new { error = "temporarily_unavailable", error_description = "Servizio non disponibile" });
        var form = (await req.Content!.ReadAsStringAsync(ct)).Split('&').Select(p => p.Split('=', 2))
            .ToDictionary(p => Uri.UnescapeDataString(p[0]), p => Uri.UnescapeDataString(p.ElementAtOrDefault(1) ?? "").Replace('+', ' '));
        if (form.GetValueOrDefault("client_secret") != "SECRET-VALUE")
            return Json(HttpStatusCode.Unauthorized, new { error = "invalid_client", error_description = "AADSTS7000215: Invalid client secret provided.\r\nTrace ID: x" });
        var grant = form.GetValueOrDefault("grant_type");
        if (grant == "authorization_code")
        {
            if (form.GetValueOrDefault("code") != "CODE-OK" || string.IsNullOrEmpty(form.GetValueOrDefault("code_verifier")))
                return Json(HttpStatusCode.BadRequest, new { error = "invalid_grant", error_description = "AADSTS70000: codice non valido" });
        }
        else if (grant == "refresh_token")
        {
            if (RifiutaRinnovo || form.GetValueOrDefault("refresh_token") != RefreshValido)
                return Json(HttpStatusCode.BadRequest, new { error = "invalid_grant", error_description = "AADSTS700082: The refresh token has expired due to inactivity." });
            if (NegaMailSend && form.GetValueOrDefault("scope", "").Contains("Mail.Send"))
                return Json(HttpStatusCode.BadRequest, new { error = "invalid_grant", error_description = "AADSTS65001: The user or administrator has not consented to use the application." });
        }
        else return Json(HttpStatusCode.BadRequest, new { error = "unsupported_grant_type" });
        string accesso, refresh;
        lock (_lock)
        {
            accesso = $"AT-{++_token}"; TokenValidi.Add(accesso);
            refresh = RefreshValido = $"RT-{_token}";
        }
        return Json(HttpStatusCode.OK, new { access_token = accesso, refresh_token = refresh, expires_in = 3600, token_type = "Bearer" });
    }

    [GeneratedRegex(@"^/v1\.0/(?<p>.+)$")] private static partial Regex Prefisso();
    [GeneratedRegex(@"^drives/(?<d>[^/]+)/(?:root|items/(?<i>[^/]+))/children$")] private static partial Regex Figli();
    [GeneratedRegex(@"^drives/(?<d>[^/]+)/items/(?<i>[^/]+)$")] private static partial Regex Elemento();
    [GeneratedRegex(@"^drives/(?<d>[^/]+)/items/(?<i>[^/]+)/content$")] private static partial Regex Contenuto();
    [GeneratedRegex(@"^drives/(?<d>[^/]+)/(?:root|items/(?<i>[^/]+)):/(?<n>.+):/content$")] private static partial Regex Nuovo();

    private async Task<HttpResponseMessage> Graph(HttpRequestMessage req, CancellationToken ct)
    {
        var percorso = Prefisso().Match(Uri.UnescapeDataString(req.RequestUri!.AbsolutePath)) is { Success: true } m ? m.Groups["p"].Value : "";
        var get = req.Method == HttpMethod.Get;
        if (get && percorso == "me") return Json(HttpStatusCode.OK, new { displayName = "Account Servizio", mail = "anticrm@azienda.test", userPrincipalName = "anticrm@azienda.test" });
        if (!get && req.Method == HttpMethod.Post && percorso == "me/mailFolders/drafts/messages")
        {
            // Come Graph: il messaggio sta nella radice del corpo (nessun wrapper «message»).
            var radice = JsonDocument.Parse(await req.Content!.ReadAsStringAsync(ct)).RootElement;
            if (radice.TryGetProperty("message", out _) || !radice.TryGetProperty("subject", out _) ||
                !radice.TryGetProperty("body", out _) || !radice.TryGetProperty("toRecipients", out _))
                return ErroreGraph(HttpStatusCode.BadRequest, "UnableToDeserializePostBody", "were unable to deserialize ");
        }
        if (!get && req.Method == HttpMethod.Post && percorso == "me/sendMail")
        {
            // Come Graph: sendMail vuole il wrapper «message» e risponde 202 senza corpo.
            var radice = JsonDocument.Parse(await req.Content!.ReadAsStringAsync(ct)).RootElement;
            if (!radice.TryGetProperty("message", out var msg) || !msg.TryGetProperty("subject", out _) ||
                !msg.TryGetProperty("body", out _) || !msg.TryGetProperty("toRecipients", out _))
                return ErroreGraph(HttpStatusCode.BadRequest, "ErrorInvalidRequest", "Missing message");
            Inviate.Enqueue(radice.Clone());
            return new HttpResponseMessage(HttpStatusCode.Accepted);
        }
        if (!get && req.Method == HttpMethod.Post && percorso == "me/mailFolders/drafts/messages")
            return Json(HttpStatusCode.Created, new { id = $"draft-message-{++_bozza}", webLink = $"https://outlook.office.com/mail/draft-{_bozza}" });
        if (get && percorso == "sites")
            return Json(HttpStatusCode.OK, new { value = new[] { new { id = SiteId, displayName = "Vendite", name = "Vendite", webUrl = "https://contoso.sharepoint.com/sites/Vendite" } } });
        if (get && percorso == $"sites/{SiteId}/drives")
            return Json(HttpStatusCode.OK, new { value = new[] { new { id = DriveId, name = "Documenti", webUrl = "https://contoso.sharepoint.com/sites/Vendite/Documenti" } } });
        if (Figli().Match(percorso) is { Success: true } f)
        {
            var parent = f.Groups["i"].Success ? f.Groups["i"].Value : null;
            var corpo = get ? null : await req.Content!.ReadAsStringAsync(ct);
            lock (_lock)
            {
                if (get) return Json(HttpStatusCode.OK, new { value = _voci.Values.Where(v => v.Parent == parent).Select(Dto).ToArray() });
                var nome = JsonDocument.Parse(corpo!).RootElement.GetProperty("name").GetString()!;
                if (_voci.Values.Any(v => v.Parent == parent && v.Nome == nome)) return ErroreGraph(HttpStatusCode.Conflict, "nameAlreadyExists", "Esiste già");
                var cartella = new Voce($"item{_prossimo++}", nome, parent, true, []);
                _voci[cartella.Id] = cartella;
                return Json(HttpStatusCode.Created, Dto(cartella));
            }
        }
        if (Contenuto().Match(percorso) is { Success: true } c)
        {
            var id = c.Groups["i"].Value;
            if (get)
            {
                lock (_lock)
                    return _voci.GetValueOrDefault(id) is { } v ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(v.Dati) } : ErroreGraph(HttpStatusCode.NotFound, "itemNotFound", "Non trovato");
            }
            var dati = await req.Content!.ReadAsByteArrayAsync(ct);
            lock (_lock)
            {
                if (_voci.GetValueOrDefault(id) is not { } v) return ErroreGraph(HttpStatusCode.NotFound, "itemNotFound", "Il file non esiste più");
                v.Dati = dati; v.Versione++; v.ModificatoDa = "Account Servizio";
                return Json(HttpStatusCode.OK, Dto(v));
            }
        }
        if (Nuovo().Match(percorso) is { Success: true } n && req.Method == HttpMethod.Put)
        {
            var parent = n.Groups["i"].Success ? n.Groups["i"].Value : null;
            var dati = await req.Content!.ReadAsByteArrayAsync(ct);
            lock (_lock)
            {
                var nome = n.Groups["n"].Value;
                if (_voci.Values.Any(v => v.Parent == parent && string.Equals(v.Nome, nome, StringComparison.OrdinalIgnoreCase)))
                    return ErroreGraph(HttpStatusCode.Conflict, "nameAlreadyExists", "Esiste già");
                var nuovo = new Voce($"item{_prossimo++}", nome, parent, false, dati);
                _voci[nuovo.Id] = nuovo;
                return Json(HttpStatusCode.Created, Dto(nuovo));
            }
        }
        if (get && Elemento().Match(percorso) is { Success: true } e)
        {
            lock (_lock)
                return _voci.GetValueOrDefault(e.Groups["i"].Value) is { } v ? Json(HttpStatusCode.OK, Dto(v)) : ErroreGraph(HttpStatusCode.NotFound, "itemNotFound", "Il file non esiste più");
        }
        return ErroreGraph(HttpStatusCode.NotFound, "notFound", $"Percorso non simulato: {req.Method} {percorso}");
    }
}

/// <summary>L'applicazione di prova con Microsoft simulato al posto dei servizi veri.</summary>
public sealed class SharePointApp : TestApp
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(s =>
        {
            s.AddSingleton<MicrosoftFinto>();
            s.AddHttpClient("graph").ConfigurePrimaryHttpMessageHandler(sp => sp.GetRequiredService<MicrosoftFinto>());
            s.AddHttpClient("entra").ConfigurePrimaryHttpMessageHandler(sp => sp.GetRequiredService<MicrosoftFinto>());
        });
    }
}
