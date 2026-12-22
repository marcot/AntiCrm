using System.Collections.Concurrent;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Query;
using AntiCrm.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.SharePoint;

public sealed record AppSharePointRequest(string? TenantId, string? ClientId, string? Segreto, DateTime? SegretoScade);
public sealed record ImpostazioniSharePointRequest(int FrequenzaMinuti, bool Attiva, List<string>? ColonneEscluse);
public sealed record NuovaCartellaRequest(string DriveId, string? ParentId, string Nome);
public sealed record DestinazioneRequest(string SiteId, string? SiteNome, string DriveId, string? DriveNome, string? CartellaId, string? CartellaPercorso);
public sealed record ScegliFileRequest(string SiteId, string? SiteNome, string DriveId, string? DriveNome, string? CartellaId, string? CartellaPercorso, string FileId);
public sealed record CreaFileRequest(string SiteId, string? SiteNome, string DriveId, string? DriveNome, string? CartellaId, string? CartellaPercorso, string? Nome);

/// <summary>Accessi in corso: lo stato di ogni «Accedi con Microsoft» (PKCE) vive pochi minuti in memoria.</summary>
public sealed class AccessiMicrosoftInCorso
{
    private readonly ConcurrentDictionary<string, (string Verifier, string UserId, DateTime Creato)> _stati = new();

    public string Apri(string verifier, string userId)
    {
        foreach (var vecchio in _stati.Where(x => DateTime.UtcNow - x.Value.Creato > TimeSpan.FromMinutes(15)).Select(x => x.Key)) _stati.TryRemove(vecchio, out _);
        // Tetto agli accessi in sospeso: se sono troppi si scartano i più vecchi.
        while (_stati.Count >= 50 && _stati.OrderBy(x => x.Value.Creato).Select(x => x.Key).FirstOrDefault() is { } piuVecchio) _stati.TryRemove(piuVecchio, out _);
        var state = GraphClient.Base64Url(System.Security.Cryptography.RandomNumberGenerator.GetBytes(24));
        _stati[state] = (verifier, userId, DateTime.UtcNow);
        return state;
    }

    public (string Verifier, string UserId)? Chiudi(string state) =>
        _stati.TryRemove(state, out var v) && DateTime.UtcNow - v.Creato < TimeSpan.FromMinutes(15) ? (v.Verifier, v.UserId) : null;
}

public static class SharePointEndpoints
{
    public const string PercorsoCallback = "/api/integrazioni/microsoft/callback";

    private static string RedirectUri(AppSettings settings) => settings.AppBaseUrl.TrimEnd('/') + PercorsoCallback;

    private static IResult Errore502(string message) => Results.Json(new { message }, statusCode: StatusCodes.Status502BadGateway);

    /// <summary>Traduce un errore di Microsoft in un messaggio per l'Admin che usa il wizard.</summary>
    private static IResult DaErrore(Exception ex) => ex switch
    {
        GraphException g when g.NonAutorizzato => Errore.Unauthorized("L'accesso Microsoft non è valido: ricollega l'account"),
        GraphException g when g.Vietato => Errore.Forbidden("L'account collegato non ha il permesso per questa operazione"),
        GraphException g when g.NonTrovato => Errore.NotFound("Elemento non trovato su SharePoint"),
        GraphException g when g.Conflitto => Errore.Conflict(g.Message),
        GraphException g => Errore502($"Microsoft Graph ha risposto con un errore ({g.Dettagli})"),
        TokenException t when t.Transitorio => Errore502("Microsoft non è raggiungibile: riprova tra poco"),
        TokenException => Errore.Unauthorized("L'accesso Microsoft non è più valido: ricollega l'account"),
        _ => throw ex,
    };

    private static async Task<IResult> ConAccessoAsync(IServiceProvider sp, Func<ConfigSharePoint, SharePointStore, Task<IResult>> f, CancellationToken ct)
    {
        var store = sp.GetRequiredService<SharePointStore>();
        var cfg = await store.ConfigAsync(ct);
        if (!cfg.AppConfigurata) return Errore.Bad("Inserisci prima i dati dell'app Microsoft");
        try { return await f(cfg, store); }
        catch (Exception ex) when (ex is GraphException or TokenException) { return DaErrore(ex); }
    }

    public static void MapSharePoint(this IEndpointRouteBuilder app)
    {
        // Cosa vedono tutti gli utenti: solo se c'è un'anomalia e da quando, senza dettagli tecnici.
        app.MapGet("/api/sharepoint/stato", async (SharePointStore store, PubblicazioneSharePoint pub, CancellationToken ct) =>
        {
            var (anomalia, dal) = PubblicazioneSharePoint.AnomaliaPubblica(await store.ConfigAsync(ct), await store.StatoAsync(ct), pub.Adesso());
            return Results.Ok(new { anomalia, dal });
        }).RequireAuthorization();

        var g = app.MapGroup("/api/admin/sharepoint").RequireAuthorization(p => p.RequireRole(Ruoli.Admin));

        g.MapGet("", async (SharePointStore store, PubblicazioneSharePoint pub, AppDbContext db, AppSettings settings, CancellationToken ct) =>
            Results.Ok(await StatoCompletoAsync(store, pub, db, settings, ct)));

        g.MapPut("/app", async (AppSharePointRequest r, SharePointStore store, CancellationToken ct) =>
        {
            var cfg = await store.ConfigAsync(ct);
            if (r.TenantId is not null) cfg.TenantId = r.TenantId.Trim();
            if (r.ClientId is not null) cfg.ClientId = r.ClientId.Trim();
            if (string.IsNullOrWhiteSpace(cfg.TenantId) || string.IsNullOrWhiteSpace(cfg.ClientId)) return Errore.Bad("Tenant ID e Client ID sono obbligatori");
            if (!Guid.TryParse(cfg.ClientId, out _)) return Errore.Bad("Il Client ID è un GUID (lo trovi nella registrazione dell'app in Entra ID)");
            if (cfg.TenantId.Contains('/') || cfg.TenantId.Contains(' ')) return Errore.Bad("Il Tenant ID non è valido");
            if (!string.IsNullOrWhiteSpace(r.Segreto)) await store.SalvaSegretoAsync(r.Segreto.Trim(), ct);
            else if (!await store.SegretoImpostatoAsync(ct)) return Errore.Bad("Inserisci il segreto dell'app");
            cfg.SegretoScade = r.SegretoScade ?? cfg.SegretoScade;
            await store.SalvaConfigAsync(cfg, ct);
            return Results.NoContent();
        });

        // Avvia «Accedi con Microsoft»: restituisce l'indirizzo a cui mandare il browser.
        g.MapPost("/accedi", async (HttpContext ctx, SharePointStore store, AccessiMicrosoftInCorso accessi, AppSettings settings, CancellationToken ct) =>
        {
            var cfg = await store.ConfigAsync(ct);
            if (!cfg.AppConfigurata || !await store.SegretoImpostatoAsync(ct)) return Errore.Bad("Inserisci prima i dati dell'app Microsoft");
            var (verifier, challenge) = GraphClient.Pkce();
            var state = accessi.Apri(verifier, ctx.User.Id());
            return Results.Ok(new { url = GraphClient.UrlAutorizzazione(cfg.TenantId!, cfg.ClientId!, RedirectUri(settings), state, challenge) });
        });

        g.MapDelete("/account", async (SharePointStore store, CancellationToken ct) =>
        {
            await store.SalvaTokenAsync(null, ct);
            var cfg = await store.ConfigAsync(ct);
            cfg.Attiva = false;
            await store.SalvaConfigAsync(cfg, ct);
            var s = await store.StatoAsync(ct);
            s.Stato = StatoPubblicazione.NonConfigurata; s.Motivo = s.Azione = null; s.AnomaliaDal = null; s.ProssimoTentativo = null; s.Tentativi = 0;
            s.EmailAdminIl = s.EmailPromemoriaIl = null; s.InRitardoSegnalato = false;
            await store.SalvaStatoAsync(s, ct);
            return Results.NoContent();
        });

        g.MapGet("/siti", (string? q, IServiceProvider sp, PubblicazioneSharePoint pub, GraphClient graph, CancellationToken ct) =>
            ConAccessoAsync(sp, async (cfg, store) =>
                Results.Ok(await pub.ConTokenAsync(sp, store, cfg, t => graph.CercaSitiAsync(t, q ?? "", ct), ct)), ct));

        g.MapGet("/librerie", (string siteId, IServiceProvider sp, PubblicazioneSharePoint pub, GraphClient graph, CancellationToken ct) =>
            ConAccessoAsync(sp, async (cfg, store) =>
                Results.Ok(await pub.ConTokenAsync(sp, store, cfg, t => graph.LibrerieAsync(t, siteId, ct), ct)), ct));

        // Cartelle e fogli Excel di una cartella (la radice se parentId è vuoto).
        g.MapGet("/cartella", (string driveId, string? parentId, IServiceProvider sp, PubblicazioneSharePoint pub, GraphClient graph, CancellationToken ct) =>
            ConAccessoAsync(sp, async (cfg, store) =>
            {
                var figli = await pub.ConTokenAsync(sp, store, cfg, t => graph.FigliAsync(t, driveId, string.IsNullOrEmpty(parentId) ? null : parentId, ct), ct);
                return Results.Ok(figli.Where(f => f.Cartella || f.Nome.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(f => f.Cartella).ThenBy(f => f.Nome, StringComparer.OrdinalIgnoreCase));
            }, ct));

        g.MapPost("/cartella", (NuovaCartellaRequest r, IServiceProvider sp, PubblicazioneSharePoint pub, GraphClient graph, CancellationToken ct) =>
            ConAccessoAsync(sp, async (cfg, store) =>
            {
                if (string.IsNullOrWhiteSpace(r.Nome) || r.Nome.IndexOfAny(['/', '\\', ':', '*', '?', '"', '<', '>', '|']) >= 0)
                    return Errore.Bad("Il nome della cartella non è valido");
                var cartella = await pub.ConTokenAsync(sp, store, cfg, t => graph.CreaCartellaAsync(t, r.DriveId, string.IsNullOrEmpty(r.ParentId) ? null : r.ParentId, r.Nome.Trim(), ct), ct);
                return Results.Ok(cartella);
            }, ct));

        // Sceglie un foglio esistente: si usa solo se ha il formato previsto, altrimenti non si tocca.
        g.MapPost("/file/scegli", (ScegliFileRequest r, IServiceProvider sp, PubblicazioneSharePoint pub, GraphClient graph, CancellationToken ct) =>
            ConAccessoAsync(sp, async (cfg, store) =>
            {
                var meta = await pub.ConTokenAsync(sp, store, cfg, t => graph.ElementoAsync(t, r.DriveId, r.FileId, ct), ct);
                if (meta.Cartella || !meta.Nome.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
                    return Errore.Bad("Scegli un file Excel (.xlsx)");
                if (meta.Dimensione > GraphClient.LimiteDownload)
                    return Errore.Bad($"«{meta.Nome}» pesa {meta.Dimensione / 1048576} MB: non è un foglio di AntiCRM, scegline un altro");
                byte[] contenuto;
                try { contenuto = await pub.ConTokenAsync(sp, store, cfg, t => graph.ScaricaAsync(t, r.DriveId, r.FileId, ct), ct); }
                catch (GraphException ex) when (ex.Stato == 413) { return Errore.Bad($"«{meta.Nome}» è troppo grande: scegline un altro"); }
                var esito = FoglioAziende.Valida(contenuto);
                if (!esito.Valido)
                    return Errore.Bad($"«{meta.Nome}» non ha il formato previsto, quindi non lo uso: {string.Join("; ", esito.Problemi)}. " +
                        "Scegli un altro file oppure lascia che AntiCRM ne crei uno nuovo.", new Dictionary<string, string[]> { ["problemi"] = [.. esito.Problemi] });
                await ImpostaDestinazioneAsync(store, cfg, r.SiteId, r.SiteNome, r.DriveId, r.DriveNome, r.CartellaId, r.CartellaPercorso, meta, etag: null, ct);
                return Results.Ok(new { fileId = meta.Id, nome = meta.Nome, url = meta.Url });
            }, ct));

        // Crea un nuovo foglio nel formato previsto; non sostituisce mai un file con lo stesso nome.
        g.MapPost("/file/crea", (CreaFileRequest r, IServiceProvider sp, PubblicazioneSharePoint pub, GraphClient graph, AppDbContext db, ChiaveBlackList hasher, QueryService qs, CancellationToken ct) =>
            ConAccessoAsync(sp, async (cfg, store) =>
            {
                var nome = string.IsNullOrWhiteSpace(r.Nome) ? FoglioAziende.NomeFilePredefinito : r.Nome.Trim();
                if (!nome.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase)) nome += ".xlsx";
                if (nome.IndexOfAny(['/', '\\', ':', '*', '?', '"', '<', '>', '|']) >= 0) return Errore.Bad("Il nome del file non è valido");
                var ora = pub.Adesso();
                var foglio = await FoglioAziende.GeneraAsync(db, hasher, qs, cfg.ColonneEscluse, ora, null, ct);
                var creato = await pub.ConTokenAsync(sp, store, cfg, t => graph.CreaFileAsync(t, r.DriveId, string.IsNullOrEmpty(r.CartellaId) ? null : r.CartellaId, nome, foglio.Contenuto, ct), ct);
                await ImpostaDestinazioneAsync(store, cfg, r.SiteId, r.SiteNome, r.DriveId, r.DriveNome, r.CartellaId, r.CartellaPercorso, creato, creato.ETag, ct);
                // Il foglio appena creato è già aggiornato.
                var s = await store.StatoAsync(ct);
                var (impronta, _) = await PubblicazioneSharePoint.ImprontaAsync(db, cfg, ct);
                s.Stato = StatoPubblicazione.Ok; s.Impronta = impronta; s.UltimoSuccesso = s.UltimoControllo = s.UltimoTentativo = ora; s.Righe = foglio.Righe;
                await store.SalvaStatoAsync(s, ct);
                return Results.Ok(new { fileId = creato.Id, nome = creato.Nome, url = creato.Url });
            }, ct));

        g.MapPut("/impostazioni", async (ImpostazioniSharePointRequest r, SharePointStore store, AppDbContext db, CancellationToken ct) =>
        {
            if (r.FrequenzaMinuti is < 5 or > 1440) return Errore.Bad("La frequenza va da 5 minuti a 24 ore");
            var cfg = await store.ConfigAsync(ct);
            if (r.Attiva && (!cfg.Destinazione || await store.TokenAsync(ct) is null)) return Errore.Bad("Collega l'account e scegli il file prima di attivare la pubblicazione");
            var disponibili = (await FoglioAziende.DisponibiliAsync(db, ct)).Select(c => c.Id).ToHashSet();
            cfg.FrequenzaMinuti = r.FrequenzaMinuti;
            cfg.Attiva = r.Attiva;
            cfg.ColonneEscluse = [.. (r.ColonneEscluse ?? []).Where(c => disponibili.Contains(c) && c != FoglioAziende.ChiaveCrm.Id).Distinct()];
            await store.SalvaConfigAsync(cfg, ct);
            return Results.NoContent();
        });

        // Pubblica subito (anche se la pubblicazione automatica è spenta): è la «prova» del wizard.
        g.MapPost("/pubblica", async (PubblicazioneSharePoint pub, SharePointStore store, AppDbContext db, AppSettings settings, CancellationToken ct) =>
        {
            var esito = await pub.PubblicaAsync(manuale: true, ct);
            return Results.Ok(new { esito.Eseguita, esito.Riuscita, esito.Messaggio, stato = await StatoCompletoAsync(store, pub, db, settings, ct) });
        });

        // Ritorno dalla schermata di consenso Microsoft.
        app.MapGet(PercorsoCallback, async (HttpContext ctx, string? code, string? state, string? error, string? error_description,
            SharePointStore store, GraphClient graph, AccessiMicrosoftInCorso accessi, AppSettings settings, CancellationToken ct) =>
        {
            static IResult Torna(string query) => Results.Redirect("/app/setup/sharepoint?" + query);
            if (!ctx.User.IsAdmin()) return Results.Redirect("/app/sign-in");
            if (string.IsNullOrEmpty(state) || accessi.Chiudi(state) is not { } aperto || aperto.UserId != ctx.User.Id())
                return Torna("errore=" + Uri.EscapeDataString("La richiesta di accesso è scaduta o non è valida: riprova"));
            if (!string.IsNullOrEmpty(error))
                return Torna("errore=" + Uri.EscapeDataString($"Microsoft ha rifiutato l'accesso ({error}){(string.IsNullOrEmpty(error_description) ? "" : ": " + error_description.Split('\n')[0])}"));
            if (string.IsNullOrEmpty(code)) return Torna("errore=" + Uri.EscapeDataString("Microsoft non ha restituito il codice di accesso"));
            var cfg = await store.ConfigAsync(ct);
            var segreto = await store.SegretoAsync(ct);
            if (!cfg.AppConfigurata || segreto is null) return Torna("errore=" + Uri.EscapeDataString("Dati dell'app Microsoft mancanti"));
            try
            {
                var t = await graph.ScambiaCodiceAsync(cfg.TenantId!, cfg.ClientId!, segreto, code, aperto.Verifier, RedirectUri(settings), ct);
                if (string.IsNullOrEmpty(t.RefreshToken)) return Torna("errore=" + Uri.EscapeDataString("Microsoft non ha concesso il rinnovo dell'accesso (offline_access)"));
                var profilo = await graph.ProfiloAsync(t.AccessToken, ct);
                await store.SalvaTokenAsync(new TokenSharePoint
                {
                    AccessToken = t.AccessToken, RefreshToken = t.RefreshToken, ScadeIl = DateTime.UtcNow.AddSeconds(t.ScadeTraSecondi),
                    AccountEmail = profilo.Email, AccountNome = profilo.Nome,
                }, ct);
                // Se la pubblicazione era ferma perché l'accesso non valeva più, si riparte da qui.
                var s = await store.StatoAsync(ct);
                if (s.Stato == StatoPubblicazione.DaRicollegare) { s.Stato = StatoPubblicazione.Avviso; s.Tentativi = 0; s.ProssimoTentativo = DateTime.UtcNow; await store.SalvaStatoAsync(s, ct); }
                return Torna("collegato=1");
            }
            catch (TokenException ex)
            {
                return Torna("errore=" + Uri.EscapeDataString($"Microsoft non ha accettato l'accesso ({ex.Codice}){(string.IsNullOrEmpty(ex.Message) ? "" : ": " + ex.Message)}"));
            }
            catch (GraphException ex)
            {
                return Torna("errore=" + Uri.EscapeDataString($"Accesso riuscito, ma Microsoft Graph ha risposto con un errore ({ex.Dettagli})"));
            }
        }).RequireAuthorization();
    }

    private static async Task ImpostaDestinazioneAsync(SharePointStore store, ConfigSharePoint cfg, string siteId, string? siteNome, string driveId,
        string? driveNome, string? cartellaId, string? cartellaPercorso, ElementoSp file, string? etag, CancellationToken ct)
    {
        cfg.SiteId = siteId; cfg.SiteNome = siteNome; cfg.DriveId = driveId; cfg.DriveNome = driveNome;
        cfg.CartellaId = cartellaId; cfg.CartellaPercorso = cartellaPercorso;
        cfg.FileId = file.Id; cfg.FileNome = file.Nome; cfg.FileUrl = file.Url;
        await store.SalvaConfigAsync(cfg, ct);
        // Nuova destinazione: stato da capo (la prima pubblicazione sostituisce il contenuto del file scelto).
        await store.SalvaStatoAsync(new StatoSharePoint { ETag = etag }, ct);
    }

    private static async Task<object> StatoCompletoAsync(SharePointStore store, PubblicazioneSharePoint pub, AppDbContext db, AppSettings settings, CancellationToken ct)
    {
        var cfg = await store.ConfigAsync(ct);
        var s = await store.StatoAsync(ct);
        var token = await store.TokenAsync(ct);
        var ora = pub.Adesso();
        var disponibili = await FoglioAziende.DisponibiliAsync(db, ct);
        var scelte = FoglioAziende.Scelte(disponibili, cfg.ColonneEscluse).Select(c => c.Id).ToHashSet();
        var redirect = RedirectUri(settings);
        var https = redirect.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || new Uri(redirect).IsLoopback;
        var passo = !cfg.AppConfigurata || !await store.SegretoImpostatoAsync(ct) ? 1 : token is null ? 2 : cfg.DriveId is null ? 3 : !cfg.Destinazione ? 4 : !cfg.Attiva ? 5 : 6;
        return new
        {
            passo,
            redirectUri = redirect,
            httpsOk = https,
            config = new
            {
                cfg.TenantId, cfg.ClientId, cfg.SegretoScade, segretoImpostato = await store.SegretoImpostatoAsync(ct),
                cfg.SiteId, cfg.SiteNome, cfg.DriveId, cfg.DriveNome, cfg.CartellaId, cfg.CartellaPercorso, cfg.FileId, cfg.FileNome, cfg.FileUrl,
                cfg.FrequenzaMinuti, cfg.Attiva,
            },
            account = token is null ? null : new { email = token.AccountEmail, nome = token.AccountNome },
            stato = new
            {
                stato = s.Stato.ToString(), s.Motivo, s.Azione, s.AnomaliaDal, s.UltimoTentativo, s.UltimoSuccesso, s.UltimoControllo, s.ProssimoTentativo,
                s.Tentativi, s.Righe, s.DurataMs, inRitardo = PubblicazioneSharePoint.InRitardo(cfg, s, ora),
            },
            colonne = disponibili.Select(c => new { c.Id, c.Intestazione, inclusa = scelte.Contains(c.Id), obbligatoria = c.Id == FoglioAziende.ChiaveCrm.Id }),
        };
    }
}
