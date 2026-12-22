using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AntiCrm.Api.Features.SharePoint;

/// <summary>Errore di una chiamata a Microsoft Graph, con gli identificativi che servono all'IT per ritrovare la richiesta.</summary>
public sealed class GraphException(int stato, string codice, string messaggio, string? requestId, string? clientRequestId, TimeSpan? riprovaDopo = null)
    : Exception(messaggio)
{
    public int Stato { get; } = stato;
    public string Codice { get; } = codice;
    public string? RequestId { get; } = requestId;
    public string? ClientRequestId { get; } = clientRequestId;
    public TimeSpan? RiprovaDopo { get; } = riprovaDopo;

    /// <summary>Cause che passano da sole: limiti, indisponibilità, file bloccato (423), timeout di rete (stato 0).</summary>
    public bool Transitoria => Stato is 0 or 408 or 423 or 429 or 500 or 502 or 503 or 504;
    /// <summary>Il token d'accesso non è accettato: si prova a rinnovarlo, poi si chiede di ricollegare.</summary>
    public bool NonAutorizzato => Stato == 401;
    public bool NonTrovato => Stato == 404;
    public bool Conflitto => Stato is 409 or 412;
    public bool Vietato => Stato == 403;

    public string Dettagli => $"HTTP {Stato} {Codice}; request-id={RequestId ?? "-"}; client-request-id={ClientRequestId ?? "-"}";
}

/// <summary>Errore dell'endpoint dei token di Microsoft Entra ID.</summary>
public sealed class TokenException(string codice, string descrizione, bool transitorio) : Exception(descrizione)
{
    public string Codice { get; } = codice;
    /// <summary>Rete o servizio non raggiungibile: si ritenta. Altrimenti (invalid_grant, interaction_required…) serve ricollegare.</summary>
    public bool Transitorio { get; } = transitorio;
}

public sealed record RispostaToken(string AccessToken, string? RefreshToken, int ScadeTraSecondi);
public sealed record SitoSp(string Id, string Nome, string? Url);
public sealed record LibreriaSp(string Id, string Nome, string? Url);
public sealed record ElementoSp(string Id, string Nome, bool Cartella, long Dimensione, string? ETag, string? Url, string? ModificatoDa);
public sealed record ProfiloMs(string? Nome, string? Email);
/// <param name="ConAllegati">Il messaggio ha allegati: alcuni server (o le regole del tenant) mettono il rapporto di
/// mancata consegna in un allegato message/rfc822 e lasciano nel corpo solo un avviso.</param>
public sealed record MessaggioOutlook(string Id, DateTime RicevutoIl, string Oggetto, string Mittente, string Corpo,
    bool ConAllegati = false, bool InErrori = false);

/// <summary>Chiamate a Microsoft Graph e a Entra ID. Il trasporto è un HttpClient con nome, sostituibile nei test.</summary>
public sealed class GraphClient(IHttpClientFactory http)
{
    public const string ClientGraph = "graph";
    public const string ClientEntra = "entra";
    public const string BaseGraph = "https://graph.microsoft.com/v1.0/";
    public const string BaseEntra = "https://login.microsoftonline.com/";

    /// <summary>
    /// Permessi delegati: Files.ReadWrite.All per scrivere nella libreria, Sites.Read.All per cercare i siti (la ricerca non
    /// accetta Files.*), offline_access per rinnovare la sessione, User.Read per mostrare l'account collegato.
    /// </summary>
    public const string Scope = "https://graph.microsoft.com/Files.ReadWrite.All https://graph.microsoft.com/Sites.Read.All offline_access User.Read";

    /// <summary>Scope per la bozza email: Mail.ReadWrite + offline_access (non include Sites/Files). User.Read serve a
    /// <c>GET /me</c> con cui si legge l'account collegato: senza, Graph risponde 403 Authorization_RequestDenied.</summary>
    public const string ScopeMail = "https://graph.microsoft.com/Mail.ReadWrite https://graph.microsoft.com/User.Read offline_access";

    /// <summary>Scope con l'invio diretto: aggiunge Mail.Send. Si chiede al collegamento solo se l'Admin ha abilitato
    /// l'invio, e al rinnovo solo quando si invia: chi ha collegato l'account senza Mail.Send continua a creare bozze.</summary>
    public const string ScopeMailInvio = ScopeMail + " https://graph.microsoft.com/Mail.Send";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan CachePostaDurata = TimeSpan.FromMinutes(1);
    private readonly ConcurrentDictionary<string, SnapshotPosta> cachePosta = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, DateTimeOffset> pausePosta = new(StringComparer.Ordinal);
    private sealed record SnapshotPosta(DateTime Da, DateTime LettoIl, IReadOnlyList<MessaggioOutlook> Messaggi);

    // ---- Accesso (authorization code con PKCE)

    public static (string Verifier, string Challenge) Pkce()
    {
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(48));
        return (verifier, Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))));
    }

    public static string Base64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static string UrlAutorizzazione(string tenant, string clientId, string redirectUri, string state, string challenge) =>
        $"{BaseEntra}{Uri.EscapeDataString(tenant)}/oauth2/v2.0/authorize?client_id={Uri.EscapeDataString(clientId)}&response_type=code" +
        $"&redirect_uri={Uri.EscapeDataString(redirectUri)}&response_mode=query&scope={Uri.EscapeDataString(Scope)}" +
        $"&state={Uri.EscapeDataString(state)}&code_challenge={Uri.EscapeDataString(challenge)}&code_challenge_method=S256&prompt=select_account";

    public Task<RispostaToken> ScambiaCodiceAsync(string tenant, string clientId, string segreto, string code, string verifier,
        string redirectUri, CancellationToken ct) =>
        TokenAsync(tenant, new()
        {
            ["client_id"] = clientId, ["client_secret"] = segreto, ["grant_type"] = "authorization_code", ["code"] = code,
            ["redirect_uri"] = redirectUri, ["code_verifier"] = verifier, ["scope"] = Scope,
        }, ct);

    public Task<RispostaToken> RinnovaAsync(string tenant, string clientId, string segreto, string refreshToken, CancellationToken ct) =>
        TokenAsync(tenant, new()
        {
            ["client_id"] = clientId, ["client_secret"] = segreto, ["grant_type"] = "refresh_token", ["refresh_token"] = refreshToken,
            ["scope"] = Scope,
        }, ct);

    private async Task<RispostaToken> TokenAsync(string tenant, Dictionary<string, string> campi, CancellationToken ct)
    {
        HttpResponseMessage r;
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{BaseEntra}{Uri.EscapeDataString(tenant)}/oauth2/v2.0/token") { Content = new FormUrlEncodedContent(campi) };
            r = await http.CreateClient(ClientEntra).SendAsync(req, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new TokenException("rete", "Microsoft non è raggiungibile", transitorio: true);
        }
        using (r)
        {
            var corpo = await r.Content.ReadAsStringAsync(ct);
            JsonElement j = default;
            try { j = JsonDocument.Parse(string.IsNullOrWhiteSpace(corpo) ? "{}" : corpo).RootElement; } catch (JsonException) { }
            if (r.IsSuccessStatusCode && j.ValueKind == JsonValueKind.Object && j.TryGetProperty("access_token", out var at))
                return new RispostaToken(at.GetString()!, j.TryGetProperty("refresh_token", out var rt) ? rt.GetString() : null,
                    j.TryGetProperty("expires_in", out var ei) && ei.TryGetInt32(out var sec) ? sec : 3600);
            var codice = j.ValueKind == JsonValueKind.Object && j.TryGetProperty("error", out var e) ? e.GetString() ?? "errore" : $"http_{(int)r.StatusCode}";
            // La descrizione di Entra può contenere identificativi di traccia: tronca e togli gli a-capo per il log.
            var desc = j.ValueKind == JsonValueKind.Object && j.TryGetProperty("error_description", out var d) ? (d.GetString() ?? "").Split('\n')[0] : "";
            throw new TokenException(codice, desc.Length > 300 ? desc[..300] : desc, transitorio: (int)r.StatusCode >= 500 || r.StatusCode == HttpStatusCode.TooManyRequests);
        }
    }

    // ---- Graph

    private async Task<JsonElement> InviaAsync(HttpMethod metodo, string percorso, string token, HttpContent? contenuto, CancellationToken ct, string? ifMatch = null)
    {
        var ok = await InviaGrezzoAsync(metodo, percorso, token, contenuto, ct, ifMatch);
        return string.IsNullOrWhiteSpace(ok) ? default : JsonDocument.Parse(ok).RootElement.Clone();
    }

    /// <summary>Come <see cref="InviaAsync"/>, ma restituisce il corpo della risposta così com'è (es. il MIME di un allegato).</summary>
    private async Task<string> InviaGrezzoAsync(HttpMethod metodo, string percorso, string token, HttpContent? contenuto, CancellationToken ct, string? ifMatch = null)
    {
        var clientRequestId = Guid.NewGuid().ToString();
        using var req = new HttpRequestMessage(metodo, percorso.StartsWith("http") ? percorso : BaseGraph + percorso.TrimStart('/')) { Content = contenuto };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.TryAddWithoutValidation("client-request-id", clientRequestId);
        if (ifMatch is not null) req.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        HttpResponseMessage r;
        try { r = await http.CreateClient(ClientGraph).SendAsync(req, ct); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new GraphException(0, "rete", "Microsoft Graph non è raggiungibile", null, clientRequestId);
        }
        using (r)
        {
            var requestId = r.Headers.TryGetValues("request-id", out var v) ? v.FirstOrDefault() : null;
            if (r.IsSuccessStatusCode) return await r.Content.ReadAsStringAsync(ct);
            var corpo = await r.Content.ReadAsStringAsync(ct);
            string codice = $"http_{(int)r.StatusCode}", msg = r.ReasonPhrase ?? "";
            try
            {
                var e = JsonDocument.Parse(corpo).RootElement.GetProperty("error");
                codice = e.TryGetProperty("code", out var c) ? c.GetString() ?? codice : codice;
                msg = e.TryGetProperty("message", out var m) ? m.GetString() ?? msg : msg;
            }
            catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException) { }
            TimeSpan? attesa = r.Headers.RetryAfter?.Delta ?? (r.Headers.RetryAfter?.Date is { } d ? d - DateTimeOffset.UtcNow : null);
            throw new GraphException((int)r.StatusCode, codice, msg.Length > 300 ? msg[..300] : msg, requestId, clientRequestId, attesa);
        }
    }

    private static string Q(string s) => Uri.EscapeDataString(s);

    /// <summary>
    /// Legge i messaggi recenti dalla Posta in arrivo e dalle cartelle «Errori» della casella Outlook.
    /// Riusa per un minuto una scansione più ampia già eseguita per la stessa casella.
    /// </summary>
    /// <param name="mailboxKey">Identificativo stabile della casella, usato per isolare il cooldown.</param>
    /// <param name="scanGroupKey">Identificativo del gruppo di controlli che può condividere una scansione.</param>
    /// <param name="token">Token Microsoft Graph delegato alla casella.</param>
    /// <param name="da">Data minima di ricezione dei messaggi da includere.</param>
    /// <param name="ct">Token di annullamento della richiesta.</param>
    /// <returns>Messaggi recenti della casella.</returns>
    /// <exception cref="GraphException">Se Graph rifiuta la lettura o la casella è in cooldown per throttling.</exception>
    public async Task<IReadOnlyList<MessaggioOutlook>> MessaggiPostaConsegnaAsync(string mailboxKey, string scanGroupKey,
        string token, DateTime da, CancellationToken ct)
    {
        if (pausePosta.TryGetValue(mailboxKey, out var riprendiIl) && riprendiIl > DateTimeOffset.UtcNow)
            throw new GraphException(429, "ApplicationThrottled", "La casella Outlook è in pausa dopo una risposta di throttling",
                null, null, riprendiIl - DateTimeOffset.UtcNow);

        var chiaveCache = $"{mailboxKey}:{scanGroupKey}";
        if (cachePosta.TryGetValue(chiaveCache, out var snapshot)
            && DateTime.UtcNow - snapshot.LettoIl < CachePostaDurata && da >= snapshot.Da)
            return snapshot.Messaggi;

        try
        {
            var messaggi = await LeggiMessaggiPostaConsegnaAsync(token, da, ct);
            cachePosta[chiaveCache] = new SnapshotPosta(da, DateTime.UtcNow, messaggi);
            pausePosta.TryRemove(mailboxKey, out _);
            return messaggi;
        }
        catch (GraphException ex) when (ex.Stato == 429)
        {
            var attesa = ex.RiprovaDopo is { } suggerita && suggerita > TimeSpan.Zero
                ? suggerita : TimeSpan.FromMinutes(1);
            pausePosta[mailboxKey] = DateTimeOffset.UtcNow.Add(attesa);
            throw;
        }
    }

    private async Task<IReadOnlyList<MessaggioOutlook>> LeggiMessaggiPostaConsegnaAsync(string token, DateTime da, CancellationToken ct)
    {
        var filtro = Q(da.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture));
        var messaggi = new List<MessaggioOutlook>();
        var cartelleErrori = await CartelleErroriAsync(token, ct);
        var cartelle = new List<string> { "inbox" };
        cartelle.AddRange(cartelleErrori);
        foreach (var cartella in cartelle.Distinct(StringComparer.Ordinal))
        {
            var percorso = $"me/mailFolders/{Q(cartella)}/messages?$filter=receivedDateTime%20ge%20{filtro}&$orderby=receivedDateTime%20desc&$select=id,receivedDateTime,subject,body,from,hasAttachments&$top=100";
            for (var pagina = 0; pagina < 5 && percorso is not null; pagina++)
            {
                var j = await InviaAsync(HttpMethod.Get, percorso, token, null, ct);
                if (j.TryGetProperty("value", out var value) && value.ValueKind == JsonValueKind.Array)
                    messaggi.AddRange(value.EnumerateArray().Select(m => new MessaggioOutlook(
                        m.TryGetProperty("id", out var id) ? id.GetString() ?? "" : "",
                        m.TryGetProperty("receivedDateTime", out var r) && DateTime.TryParse(r.GetString(), out var ricevuto) ? ricevuto.ToUniversalTime() : DateTime.MinValue,
                        m.TryGetProperty("subject", out var s) ? s.GetString() ?? "" : "",
                        m.TryGetProperty("from", out var f) && f.ValueKind == JsonValueKind.Object
                            && f.TryGetProperty("emailAddress", out var ea) && ea.ValueKind == JsonValueKind.Object
                            && ea.TryGetProperty("address", out var a) ? a.GetString() ?? "" : "",
                        m.TryGetProperty("body", out var b) && b.ValueKind == JsonValueKind.Object
                            && b.TryGetProperty("content", out var c) ? c.GetString() ?? "" : "",
                        m.TryGetProperty("hasAttachments", out var ha) && ha.ValueKind == JsonValueKind.True,
                        cartelleErrori.Contains(cartella))));
                percorso = j.TryGetProperty("@odata.nextLink", out var next) ? next.GetString() : null;
            }
        }
        return messaggi;
    }

    private const long DimensioneMassimaAllegato = 2_000_000;

    /// <summary>
    /// Testo degli allegati di un messaggio, per i rapporti di mancata consegna inoltrati come allegato: per un elemento
    /// Outlook (message/rfc822 in Graph) il MIME completo, che include destinatari e stato di consegna; per un file .eml
    /// o testuale il contenuto. Considera al più <paramref name="massimo"/> allegati e ignora quelli oltre 2 MB o senza dimensione.
    /// </summary>
    public async Task<string> TestoAllegatiAsync(string token, string messaggioId, CancellationToken ct, int massimo = 5)
    {
        if (string.IsNullOrWhiteSpace(messaggioId)) throw new ArgumentException("ID messaggio Outlook mancante", nameof(messaggioId));
        var base_ = $"me/messages/{Q(messaggioId)}/attachments";
        var elenco = await InviaAsync(HttpMethod.Get, $"{base_}?$select=id,size&$top={massimo}", token, null, ct);
        if (!elenco.TryGetProperty("value", out var value) || value.ValueKind != JsonValueKind.Array) return "";
        var testi = new List<string>();
        foreach (var a in value.EnumerateArray().Take(massimo))
        {
            var id = a.TryGetProperty("id", out var i) ? i.GetString() : null;
            if (string.IsNullOrWhiteSpace(id)) continue;
            // Il limite vale per ogni tipo di allegato: un messaggio «postmaster» con un allegato enorme non deve finire in memoria.
            if (!a.TryGetProperty("size", out var sz) || !sz.TryGetInt64(out var dim) || dim > DimensioneMassimaAllegato) continue;
            // La proiezione dell'elenco non garantisce @odata.type: si legge il tipo dall'allegato completo.
            var el = await InviaAsync(HttpMethod.Get, $"{base_}/{Q(id)}", token, null, ct);
            var tipo = el.TryGetProperty("@odata.type", out var t) ? t.GetString() ?? "" : "";
            if (tipo.EndsWith("itemAttachment", StringComparison.OrdinalIgnoreCase))
            {
                // Il MIME comprende anche intestazioni, destinatari e delivery-status, spesso assenti dal solo corpo.
                testi.Add(TestoMime(await InviaGrezzoAsync(HttpMethod.Get, $"{base_}/{Q(id)}/$value", token, null, ct)));
            }
            else if (tipo.EndsWith("fileAttachment", StringComparison.OrdinalIgnoreCase))
            {
                var contentType = (el.TryGetProperty("contentType", out var ctp) ? ctp.GetString() : null)?.ToLowerInvariant() ?? "";
                var nome = (el.TryGetProperty("name", out var n) ? n.GetString() : null)?.ToLowerInvariant() ?? "";
                if (!contentType.StartsWith("message/", StringComparison.Ordinal) && !contentType.StartsWith("text/", StringComparison.Ordinal)
                    && !nome.EndsWith(".eml", StringComparison.Ordinal)) continue;
                if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty("contentBytes", out var cb) || cb.GetString() is not { } b64) continue;
                try { testi.Add(TestoMime(Encoding.Latin1.GetString(Convert.FromBase64String(b64)))); }
                catch (FormatException) { }
            }
        }
        return string.Join("\n", testi);
    }

    /// <summary>
    /// Rende leggibile un MIME grezzo quanto basta per riconoscere un NDR: unisce le righe spezzate del quoted-printable e
    /// ne decodifica i caratteri. La parte message/delivery-status (Final-Recipient, Status, Diagnostic-Code) è già in chiaro.
    /// </summary>
    internal static string TestoMime(string mime)
    {
        var testo = System.Text.RegularExpressions.Regex.Replace(mime, @"=\r?\n", "");
        return System.Text.RegularExpressions.Regex.Replace(testo, @"=([0-9A-Fa-f]{2})",
            m => ((char)Convert.ToByte(m.Groups[1].Value, 16)).ToString());
    }

    /// <summary>Marca come letto un rapporto di mancata consegna già riconosciuto dal monitor.</summary>
    public async Task SegnaMessaggioComeLettoAsync(string token, string messaggioId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(messaggioId)) throw new ArgumentException("ID messaggio Outlook mancante", nameof(messaggioId));
        await InviaAsync(HttpMethod.Patch, $"me/messages/{Q(messaggioId)}", token, JsonContent.Create(new { isRead = true }), ct);
    }

    /// <summary>Sposta un rapporto riconosciuto nella cartella «Errori», creandola se manca.</summary>
    public async Task SpostaMessaggioInErroriAsync(string token, string messaggioId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(messaggioId)) throw new ArgumentException("ID messaggio Outlook mancante", nameof(messaggioId));
        var cartella = (await CartelleErroriAsync(token, ct)).FirstOrDefault();
        if (cartella is null)
        {
            var creata = await InviaAsync(HttpMethod.Post, "me/mailFolders", token,
                JsonContent.Create(new { displayName = "Errori" }), ct);
            cartella = creata.GetProperty("id").GetString() ?? throw new InvalidOperationException("ID della cartella Errori mancante");
        }
        await InviaAsync(HttpMethod.Post, $"me/messages/{Q(messaggioId)}/move", token,
            JsonContent.Create(new { destinationId = cartella }), ct);
    }

    private async Task<IReadOnlyList<string>> CartelleErroriAsync(string token, CancellationToken ct)
    {
        var daEsplorare = new Queue<string?>();
        daEsplorare.Enqueue(null);
        var visitate = new HashSet<string>(StringComparer.Ordinal);
        var errori = new HashSet<string>(StringComparer.Ordinal);
        while (daEsplorare.Count > 0 && visitate.Count < 1000)
        {
            var genitore = daEsplorare.Dequeue();
            var percorso = genitore is null
                ? "me/mailFolders?$select=id,displayName,childFolderCount&$top=100"
                : $"me/mailFolders/{Q(genitore)}/childFolders?$select=id,displayName,childFolderCount&$top=100";
            for (var pagina = 0; pagina < 5 && percorso is not null; pagina++)
            {
                var j = await InviaAsync(HttpMethod.Get, percorso, token, null, ct);
                if (j.TryGetProperty("value", out var value) && value.ValueKind == JsonValueKind.Array)
                {
                    foreach (var cartella in value.EnumerateArray())
                    {
                        if (!cartella.TryGetProperty("id", out var idElemento) || string.IsNullOrWhiteSpace(idElemento.GetString())) continue;
                        var id = idElemento.GetString()!;
                        if (!visitate.Add(id)) continue;
                        var nome = cartella.TryGetProperty("displayName", out var displayName) ? displayName.GetString() : null;
                        if (string.Equals(nome, "Errori", StringComparison.OrdinalIgnoreCase)) errori.Add(id);
                        if (cartella.TryGetProperty("childFolderCount", out var figli) && figli.TryGetInt32(out var numeroFigli) && numeroFigli > 0)
                            daEsplorare.Enqueue(id);
                    }
                }
                percorso = j.TryGetProperty("@odata.nextLink", out var next) ? next.GetString() : null;
            }
        }
        return errori.ToList();
    }

    private static ElementoSp Elemento(JsonElement e) => new(
        e.GetProperty("id").GetString()!, e.GetProperty("name").GetString() ?? "", e.TryGetProperty("folder", out var cartella) && cartella.ValueKind == JsonValueKind.Object,
        e.TryGetProperty("size", out var s) && s.TryGetInt64(out var n) ? n : 0,
        e.TryGetProperty("eTag", out var t) ? t.GetString() : null,
        e.TryGetProperty("webUrl", out var u) ? u.GetString() : null,
        e.TryGetProperty("lastModifiedBy", out var lm) && lm.TryGetProperty("user", out var us) && us.TryGetProperty("displayName", out var dn) ? dn.GetString() : null);

    public async Task<ProfiloMs> ProfiloAsync(string token, CancellationToken ct)
    {
        var j = await InviaAsync(HttpMethod.Get, "me?$select=displayName,mail,userPrincipalName", token, null, ct);
        return new(j.TryGetProperty("displayName", out var n) ? n.GetString() : null,
            (j.TryGetProperty("mail", out var m) ? m.GetString() : null) ?? (j.TryGetProperty("userPrincipalName", out var u) ? u.GetString() : null));
    }

    public async Task<IReadOnlyList<SitoSp>> CercaSitiAsync(string token, string ricerca, CancellationToken ct)
    {
        var j = await InviaAsync(HttpMethod.Get, $"sites?search={Q(string.IsNullOrWhiteSpace(ricerca) ? "*" : ricerca)}&$top=50", token, null, ct);
        return [.. j.GetProperty("value").EnumerateArray().Select(s => new SitoSp(s.GetProperty("id").GetString()!,
            (s.TryGetProperty("displayName", out var d) ? d.GetString() : null) ?? (s.TryGetProperty("name", out var n) ? n.GetString() : null) ?? "",
            s.TryGetProperty("webUrl", out var u) ? u.GetString() : null))];
    }

    public async Task<IReadOnlyList<LibreriaSp>> LibrerieAsync(string token, string siteId, CancellationToken ct)
    {
        var j = await InviaAsync(HttpMethod.Get, $"sites/{Q(siteId)}/drives?$select=id,name,webUrl,driveType", token, null, ct);
        return [.. j.GetProperty("value").EnumerateArray().Select(d => new LibreriaSp(d.GetProperty("id").GetString()!,
            d.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "", d.TryGetProperty("webUrl", out var u) ? u.GetString() : null))];
    }

    /// <summary>Contenuto di una cartella (la radice se <paramref name="itemId"/> è nullo), con tutte le pagine.</summary>
    public async Task<IReadOnlyList<ElementoSp>> FigliAsync(string token, string driveId, string? itemId, CancellationToken ct)
    {
        var tutti = new List<ElementoSp>();
        var url = $"drives/{Q(driveId)}/{(itemId is null ? "root" : $"items/{Q(itemId)}")}/children?$top=200";
        for (var pagina = 0; pagina < 20 && url is not null; pagina++)
        {
            var j = await InviaAsync(HttpMethod.Get, url, token, null, ct);
            tutti.AddRange(j.GetProperty("value").EnumerateArray().Select(Elemento));
            url = j.TryGetProperty("@odata.nextLink", out var next) ? next.GetString() : null;
        }
        return tutti;
    }

    public async Task<ElementoSp> ElementoAsync(string token, string driveId, string itemId, CancellationToken ct) =>
        Elemento(await InviaAsync(HttpMethod.Get, $"drives/{Q(driveId)}/items/{Q(itemId)}", token, null, ct));

    public async Task<ElementoSp> CreaCartellaAsync(string token, string driveId, string? parentId, string nome, CancellationToken ct) =>
        Elemento(await InviaAsync(HttpMethod.Post, $"drives/{Q(driveId)}/{(parentId is null ? "root" : $"items/{Q(parentId)}")}/children", token,
            JsonContent.Create(new Dictionary<string, object> { ["name"] = nome, ["folder"] = new { }, ["@microsoft.graph.conflictBehavior"] = "fail" }), ct));

    /// <summary>Il foglio pubblicato pesa pochi MB: un file più grande non è il nostro e non lo si scarica in memoria.</summary>
    public const long LimiteDownload = 25L * 1024 * 1024;

    public async Task<byte[]> ScaricaAsync(string token, string driveId, string itemId, CancellationToken ct)
    {
        var clientRequestId = Guid.NewGuid().ToString();
        using var req = new HttpRequestMessage(HttpMethod.Get, $"{BaseGraph}drives/{Q(driveId)}/items/{Q(itemId)}/content");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.TryAddWithoutValidation("client-request-id", clientRequestId);
        HttpResponseMessage r;
        try { r = await http.CreateClient(ClientGraph).SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new GraphException(0, "rete", "Microsoft Graph non è raggiungibile", null, clientRequestId);
        }
        using (r)
        {
            if (!r.IsSuccessStatusCode)
                throw new GraphException((int)r.StatusCode, $"http_{(int)r.StatusCode}", r.ReasonPhrase ?? "",
                    r.Headers.TryGetValues("request-id", out var v) ? v.FirstOrDefault() : null, clientRequestId);
            if (r.Content.Headers.ContentLength > LimiteDownload)
                throw new GraphException(413, "tooLarge", $"Il file supera {LimiteDownload / 1048576} MB", null, clientRequestId);
            // Si legge a blocchi con lo stesso tetto: l'intestazione può mancare o mentire.
            await using var flusso = await r.Content.ReadAsStreamAsync(ct);
            using var memoria = new MemoryStream();
            var buffer = new byte[81920];
            int letti;
            while ((letti = await flusso.ReadAsync(buffer, ct)) > 0)
            {
                memoria.Write(buffer, 0, letti);
                if (memoria.Length > LimiteDownload)
                    throw new GraphException(413, "tooLarge", $"Il file supera {LimiteDownload / 1048576} MB", null, clientRequestId);
            }
            return memoria.ToArray();
        }
    }

    private static ByteArrayContent Xlsx(byte[] contenuto)
    {
        var c = new ByteArrayContent(contenuto);
        c.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        return c;
    }

    /// <summary>Crea un nuovo file; non sostituisce mai uno esistente con lo stesso nome (si controlla prima e si chiede «fail» a Graph).</summary>
    public async Task<ElementoSp> CreaFileAsync(string token, string driveId, string? parentId, string nome, byte[] contenuto, CancellationToken ct)
    {
        if ((await FigliAsync(token, driveId, parentId, ct)).Any(f => string.Equals(f.Nome, nome, StringComparison.OrdinalIgnoreCase)))
            throw new GraphException(409, "nameAlreadyExists", $"Nella cartella esiste già «{nome}»", null, null);
        var percorso = $"drives/{Q(driveId)}/{(parentId is null ? "root" : $"items/{Q(parentId)}")}:/{Q(nome)}:/content?@microsoft.graph.conflictBehavior=fail";
        return Elemento(await InviaAsync(HttpMethod.Put, percorso, token, Xlsx(contenuto), ct));
    }

    public async Task<ElementoSp> SostituisciAsync(string token, string driveId, string itemId, byte[] contenuto, CancellationToken ct) =>
        Elemento(await InviaAsync(HttpMethod.Put, $"drives/{Q(driveId)}/items/{Q(itemId)}/content", token, Xlsx(contenuto), ct));

    // ---- Bozza email

    public Task<RispostaToken> ScambiaCodiceMailAsync(string tenant, string clientId, string segreto, string code, string verifier,
        string redirectUri, CancellationToken ct, string scope = ScopeMail) =>
        TokenAsync(tenant, new()
        {
            ["client_id"] = clientId, ["client_secret"] = segreto, ["grant_type"] = "authorization_code", ["code"] = code,
            ["redirect_uri"] = redirectUri, ["code_verifier"] = verifier, ["scope"] = scope,
        }, ct);

    public Task<RispostaToken> RinnovaMailAsync(string tenant, string clientId, string segreto, string refreshToken, CancellationToken ct,
        string scope = ScopeMail) =>
        TokenAsync(tenant, new()
        {
            ["client_id"] = clientId, ["client_secret"] = segreto, ["grant_type"] = "refresh_token", ["refresh_token"] = refreshToken,
            ["scope"] = scope,
        }, ct);

    public static string UrlAutorizzazioneMail(string tenant, string clientId, string redirectUri, string state, string challenge,
        string scope = ScopeMail) =>
        $"{BaseEntra}{Uri.EscapeDataString(tenant)}/oauth2/v2.0/authorize?client_id={Uri.EscapeDataString(clientId)}&response_type=code" +
        $"&redirect_uri={Uri.EscapeDataString(redirectUri)}&response_mode=query&scope={Uri.EscapeDataString(scope)}" +
        $"&state={Uri.EscapeDataString(state)}&code_challenge={Uri.EscapeDataString(challenge)}&code_challenge_method=S256&prompt=select_account";

    /// <summary>Crea una bozza nella cartella Drafts di Outlook. Restituisce gli identificativi Graph della bozza.</summary>
    public async Task<BozzaOutlookResult> CreaBozzaAsync(string token, string to, string subject, string bodyHtml, CancellationToken ct)
    {
        // Per creare una bozza Graph vuole il messaggio direttamente nella radice del corpo: il wrapper
        // { "message": … } è solo di sendMail e produce 400 UnableToDeserializePostBody.
        var payload = new
        {
            subject,
            body = new { contentType = "HTML", content = bodyHtml },
            toRecipients = new[] { new { emailAddress = new { address = to } } },
        };
        var j = await InviaAsync(HttpMethod.Post, "me/mailFolders/drafts/messages", token, JsonContent.Create(payload), ct);
        return new BozzaOutlookResult(
            j.TryGetProperty("id", out var id) ? id.GetString() ?? "" : "",
            j.TryGetProperty("webLink", out var w) ? w.GetString() ?? "" : "");
    }

    /// <summary>
    /// Invia subito il messaggio con <c>POST /me/sendMail</c> e lo salva in Posta inviata. Graph risponde 202 senza
    /// corpo: non c'è un identificativo né un link da restituire.
    /// </summary>
    public async Task InviaMailAsync(string token, string to, string subject, string bodyHtml, CancellationToken ct)
    {
        // Al contrario della bozza, sendMail vuole il messaggio dentro { "message": … }.
        var payload = new
        {
            message = new
            {
                subject,
                body = new { contentType = "HTML", content = bodyHtml },
                toRecipients = new[] { new { emailAddress = new { address = to } } },
            },
            saveToSentItems = true,
        };
        await InviaAsync(HttpMethod.Post, "me/sendMail", token, JsonContent.Create(payload), ct);
    }
}

/// <param name="QualificaAggiornata">Vero se l'Azienda ha ricevuto l'aggiornamento della qualifica previsto per l'operazione confermata da Graph.</param>
public sealed record BozzaOutlookResult(string MessageId, string WebUrl, bool QualificaAggiornata = false);
