using System.Security.Cryptography;
using System.Text;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Assistente;

public sealed record WhatsAppPinRequest(string Pin);
public sealed record WhatsAppInbound(string MessageId, string From, string Text);

public static class WhatsAppEndpoints
{
    private static readonly PasswordHasher<string> PinHasher = new();
    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    public static void MapWhatsApp(this IEndpointRouteBuilder app)
    {
        var users = app.MapGroup("/api/whatsapp").RequireAuthorization();
        users.MapGet("/status", async (HttpContext ctx, AppDbContext db, IHttpClientFactory factory, IConfiguration config, CancellationToken ct) =>
        {
            var link = await db.WhatsAppLinks.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == ctx.User.Id(), ct);
            string? phoneNumber = null;
            try
            {
                using var bridge = Bridge(factory, config);
                if (bridge is not null)
                {
                    using var status = await bridge.GetAsync("status", ct);
                    if (status.IsSuccessStatusCode)
                    {
                        using var json = await System.Text.Json.JsonDocument.ParseAsync(await status.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
                        if (json.RootElement.TryGetProperty("phoneNumber", out var number)) phoneNumber = number.GetString();
                    }
                }
            }
            catch (HttpRequestException) { }
            return Results.Ok(new { connected = link?.Sender is not null, sender = link?.Sender, phoneNumber });
        });
        users.MapPost("/link", async (HttpContext ctx, AppDbContext db, CancellationToken ct) =>
        {
            var uid = ctx.User.Id();
            var link = await db.WhatsAppLinks.SingleOrDefaultAsync(x => x.UserId == uid, ct);
            if (link?.Sender is not null) return Results.Conflict(new { message = "WhatsApp già collegato" });
            link ??= new WhatsAppLink { UserId = uid };
            var code = Convert.ToHexString(RandomNumberGenerator.GetBytes(12));
            link.CodeHash = Hash(code);
            link.CodeExpiresAt = DateTime.UtcNow.AddMinutes(10);
            if (link.Id == 0) db.WhatsAppLinks.Add(link);
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { code, expiresAt = link.CodeExpiresAt });
        });
        users.MapDelete("/link", async (HttpContext ctx, AppDbContext db, CancellationToken ct) =>
        {
            var link = await db.WhatsAppLinks.SingleOrDefaultAsync(x => x.UserId == ctx.User.Id(), ct);
            if (link is not null)
            {
                link.Sender = null;
                link.CodeHash = null;
                link.CodeExpiresAt = null;
                link.ConversationId = null;
                await db.SaveChangesAsync(ct);
            }
            return Results.NoContent();
        });
        users.MapPut("/pin", async (WhatsAppPinRequest req, HttpContext ctx, AppDbContext db, CancellationToken ct) =>
        {
            if (req.Pin.Length != 6 || !req.Pin.All(char.IsAsciiDigit)) return Results.BadRequest(new { message = "Il PIN deve avere 6 cifre" });
            var link = await db.WhatsAppLinks.SingleOrDefaultAsync(x => x.UserId == ctx.User.Id(), ct);
            link ??= new WhatsAppLink { UserId = ctx.User.Id() };
            link.PinHash = PinHasher.HashPassword(link.UserId, req.Pin);
            link.PinFailures = 0;
            link.PinLockedUntil = null;
            if (link.Id == 0) db.WhatsAppLinks.Add(link);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        var admin = app.MapGroup("/api/admin/whatsapp").RequireAuthorization(p => p.RequireRole(Ruoli.Admin));
        admin.MapGet("/status", async (IHttpClientFactory factory, IConfiguration config, CancellationToken ct) =>
        {
            var bridge = Bridge(factory, config);
            if (bridge is null) return Results.Ok(new { connected = false, qr = (string?)null });
            try { return Results.Content(await bridge.GetStringAsync("status", ct), "application/json"); }
            catch (HttpRequestException) { return Results.Ok(new { connected = false, qr = (string?)null }); }
        });
        // Elenco e revoca dei collegamenti dei singoli utenti: serve all'amministratore quando un telefono si perde o un utente lascia.
        admin.MapGet("/links", async (AppDbContext db, CancellationToken ct) =>
        {
            var now = DateTime.UtcNow;
            var rows = await (from l in db.WhatsAppLinks.AsNoTracking()
                              join u in db.Users.AsNoTracking() on l.UserId equals u.Id
                              where l.Sender != null
                              orderby u.NomeVisualizzato, u.Email
                              select new
                              {
                                  userId = l.UserId,
                                  nome = u.NomeVisualizzato,
                                  email = u.Email,
                                  attivo = u.Attivo,
                                  sender = l.Sender,
                                  pinImpostato = l.PinHash != null,
                                  pinBloccatoFino = l.PinLockedUntil > now ? l.PinLockedUntil : null,
                              }).ToListAsync(ct);
            return Results.Ok(rows);
        });
        admin.MapDelete("/links/{userId}", async (string userId, HttpContext ctx, AppDbContext db, ILogger<WhatsAppLink> log, CancellationToken ct) =>
        {
            var link = await db.WhatsAppLinks.SingleOrDefaultAsync(x => x.UserId == userId && x.Sender != null, ct);
            if (link is null) return Results.NotFound(new { message = "Nessun collegamento WhatsApp per questo utente" });
            link.Sender = null;
            link.CodeHash = null;
            link.CodeExpiresAt = null;
            link.ConversationId = null;
            await db.SaveChangesAsync(ct);
            log.LogInformation("Collegamento WhatsApp dell'utente {UserId} revocato dall'amministratore {AdminId}", userId, ctx.User.Id());
            return Results.NoContent();
        });
        admin.MapPost("/logout", async (IHttpClientFactory factory, IConfiguration config, AppDbContext db, CancellationToken ct) =>
        {
            var bridge = Bridge(factory, config);
            if (bridge is null) return Results.Problem("Bridge non configurato", statusCode: 503);
            var response = await bridge.PostAsync("logout", null, ct);
            if (!response.IsSuccessStatusCode) return Results.Problem("Logout WhatsApp non riuscito", statusCode: 502);
            await db.WhatsAppLinks.ExecuteUpdateAsync(x => x.SetProperty(v => v.Sender, (string?)null)
                .SetProperty(v => v.ConversationId, (int?)null), ct);
            return Results.NoContent();
        });

        app.MapPost("/api/internal/whatsapp/messages", HandleInbound).AllowAnonymous();
        app.MapPost("/api/internal/whatsapp/state", (HttpContext ctx, IConfiguration config) =>
            ValidBridge(ctx, config) ? Results.NoContent() : Results.Unauthorized()).AllowAnonymous();
    }

    private static HttpClient? Bridge(IHttpClientFactory factory, IConfiguration config)
    {
        var token = config["WHATSAPP_BRIDGE_SECRET"];
        if (string.IsNullOrWhiteSpace(token)) return null;
        var client = factory.CreateClient();
        client.BaseAddress = new Uri(config["WHATSAPP_BRIDGE_URL"] ?? "http://127.0.0.1:3210/");
        client.DefaultRequestHeaders.Add("X-Bridge-Token", token);
        return client;
    }

    private const int MaxLinkLotto = 3;

    /// <summary>Link alle schede dei record di un lotto di modifica, se sono pochi: per una modifica su un solo record è la scheda stessa.</summary>
    private static async Task<string> LinkLottoAsync(AppDbContext db, string payload, string baseUrl, CancellationToken ct)
    {
        try
        {
            var batchId = System.Text.Json.JsonDocument.Parse(payload).RootElement.GetProperty("batchId").GetInt32();
            var batch = await db.AggiornamentiMassivi.AsNoTracking().FirstOrDefaultAsync(x => x.Id == batchId, ct);
            if (batch is null || batch.Trovate is < 1 or > MaxLinkLotto) return "";
            var ids = await db.RigheAggiornamento.AsNoTracking().Where(x => x.AggiornamentoMassivoId == batchId)
                .OrderBy(x => x.Id).Select(x => x.EntitaId).Take(MaxLinkLotto).ToListAsync(ct);
            string? codice = null;
            if (batch.OggettoCustomId is int oid)
                codice = await db.OggettiCustom.AsNoTracking().Where(o => o.Id == oid).Select(o => o.Codice).FirstOrDefaultAsync(ct);
            var urls = ids.Select(id => WhatsAppFormattazione.UrlRecord(baseUrl, codice is null ? batch.Entita : "oggetto", id, codice))
                .OfType<string>().ToList();
            return urls.Count == 0 ? "" : (urls.Count == 1 ? "Scheda: " : "Schede:\n") + string.Join("\n", urls);
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException)
        { return ""; }
    }

    private static async Task<IResult> HandleInbound(WhatsAppInbound req, HttpContext ctx, AppDbContext db,
        IConfiguration config, IServiceScopeFactory scopes, CancellationToken ct)
    {
        if (!ValidBridge(ctx, config)) return Results.Unauthorized();
        if (req.MessageId.Length is < 1 or > 256 || req.From.Length is < 3 or > 128 || req.Text.Length is < 1 or > 4000)
            return Results.BadRequest();
        var prior = await db.WhatsAppProcessedMessages.AsNoTracking().FirstOrDefaultAsync(x => x.MessageId == req.MessageId, ct);
        // La risposta in cache è di chi l'ha ottenuta: un altro mittente con lo stesso ID non la riceve.
        if (prior is not null) return Results.Ok(new { reply = prior.Sender == req.From ? prior.Reply : "" });
        var processed = new WhatsAppProcessedMessage { MessageId = req.MessageId, Sender = req.From };
        db.WhatsAppProcessedMessages.Add(processed);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException)
        {
            return Results.Ok(new { reply = "" });
        }
        // Il messaggio è già registrato: se l'elaborazione fallisce, si libera l'id così che un nuovo invio non riceva una risposta vuota.
        try { return await ElaboraAsync(req, processed, db, config, scopes, ct); }
        catch
        {
            db.ChangeTracker.Clear();
            await db.WhatsAppProcessedMessages.Where(x => x.MessageId == req.MessageId).ExecuteDeleteAsync(CancellationToken.None);
            throw;
        }
    }

    private static async Task<IResult> ElaboraAsync(WhatsAppInbound req, WhatsAppProcessedMessage processed, AppDbContext db,
        IConfiguration config, IServiceScopeFactory scopes, CancellationToken ct)
    {
        string reply;
        if (req.Text.StartsWith("COLLEGA ", StringComparison.OrdinalIgnoreCase) ||
            req.Text.Trim().Length == 24 && req.Text.Trim().All(char.IsAsciiHexDigit))
        {
            var code = req.Text.StartsWith("COLLEGA ", StringComparison.OrdinalIgnoreCase) ? req.Text[8..].Trim() : req.Text.Trim();
            var hash = Hash(code);
            var link = await db.WhatsAppLinks.FirstOrDefaultAsync(x => x.CodeHash == hash && x.CodeExpiresAt > DateTime.UtcNow, ct);
            if (link is null || await db.Users.AnyAsync(x => x.Id == link.UserId && !x.Attivo, ct)
                || await db.WhatsAppLinks.AnyAsync(x => x.Sender == req.From && x.UserId != link.UserId, ct))
                reply = "Codice non valido o scaduto.";
            else
            {
                link.Sender = req.From;
                link.CodeHash = null;
                link.CodeExpiresAt = null;
                await db.SaveChangesAsync(ct);
                reply = "WhatsApp collegato ad AntiCrm.";
            }
        }
        else
        {
            var link = await db.WhatsAppLinks.FirstOrDefaultAsync(x => x.Sender == req.From, ct);
            var user = link is null ? null : await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == link.UserId && x.Attivo, ct);
            // Un numero non collegato (o di un utente disattivato) non riceve risposta: il servizio non si rivela a chi scrive a caso
            // e non si espone a segnalazioni di spam. Chi ha un codice lo invia con COLLEGA e riceve l'esito.
            if (link is null || user is null) reply = "";
            else if (req.Text.StartsWith("CONFERMA ", StringComparison.OrdinalIgnoreCase))
            {
                var parts = req.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length != 3 || !int.TryParse(parts[1], out var actionId) || link.PinHash is null)
                    reply = "Formato: CONFERMA <id> <PIN>. Imposta prima un PIN nelle impostazioni AntiCrm.";
                else if (link.PinLockedUntil > DateTime.UtcNow) reply = "PIN bloccato temporaneamente.";
                else
                {
                    // Blocco scaduto: si riparte da zero, una sola volta e solo se è davvero scaduto.
                    if (link.PinLockedUntil is not null)
                        await db.WhatsAppLinks.Where(x => x.Id == link.Id && x.PinLockedUntil <= DateTime.UtcNow).ExecuteUpdateAsync(x => x
                            .SetProperty(v => v.PinLockedUntil, (DateTime?)null).SetProperty(v => v.PinFailures, 0), ct);
                    // Il tentativo si conta prima della verifica e in modo atomico: richieste parallele non aggirano il limite.
                    await db.WhatsAppLinks.Where(x => x.Id == link.Id)
                        .ExecuteUpdateAsync(x => x.SetProperty(v => v.PinFailures, v => v.PinFailures + 1), ct);
                    var attempts = await db.WhatsAppLinks.AsNoTracking().Where(x => x.Id == link.Id).Select(x => x.PinFailures).SingleAsync(ct);
                    if (attempts > 5 || PinHasher.VerifyHashedPassword(link.UserId, link.PinHash, parts[2]) == PasswordVerificationResult.Failed)
                    {
                        if (attempts >= 5)
                            await db.WhatsAppLinks.Where(x => x.Id == link.Id).ExecuteUpdateAsync(x => x
                                .SetProperty(v => v.PinLockedUntil, DateTime.UtcNow.AddMinutes(15)), ct); // il contatore non si azzera: oltre 5 non si verifica più
                        reply = attempts > 5 ? "PIN bloccato temporaneamente." : "PIN non valido.";
                    }
                    else
                    {
                        await db.WhatsAppLinks.Where(x => x.Id == link.Id).ExecuteUpdateAsync(x => x.SetProperty(v => v.PinFailures, 0), ct);
                        await using var scope = scopes.CreateAsyncScope();
                        var serviceDb = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                        var admin = await VisibilitaContext.EAdminAsync(serviceDb, user.Id, ct);
                        scope.ServiceProvider.GetRequiredService<IVisibilitaContext>().ImpostaUtente(user.Id, admin);
                        scope.ServiceProvider.GetRequiredService<IAuditContext>().Imposta(user.Id, Origine.Utente);
                        try { await scope.ServiceProvider.GetRequiredService<AssistenteService>().ConfermaAsync(actionId, user.Id, admin, ct); reply = "Proposta confermata."; }
                        catch (Exception ex) when (ex is KeyNotFoundException or UnauthorizedAccessException or AssistenteException)
                        { reply = "Proposta non disponibile o non confermabile."; }
                    }
                }
            }
            else if (!string.Equals(config["WHATSAPP_AI_BUDGET_CONFIRMED"], "true", StringComparison.OrdinalIgnoreCase))
                reply = "Assistente WhatsApp sospeso: il budget AI condiviso non è configurato.";
            else
            {
                await using var scope = scopes.CreateAsyncScope();
                var serviceDb = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var admin = await VisibilitaContext.EAdminAsync(serviceDb, user.Id, ct);
                scope.ServiceProvider.GetRequiredService<IVisibilitaContext>().ImpostaUtente(user.Id, admin);
                scope.ServiceProvider.GetRequiredService<IAuditContext>().Imposta(user.Id, Origine.Utente);
                var conversation = link.ConversationId is int id
                    ? await serviceDb.ConversazioniAssistente.FirstOrDefaultAsync(x => x.Id == id && x.UtenteId == user.Id, ct)
                    : null;
                if (conversation is null)
                {
                    conversation = new ConversazioneAssistente { UtenteId = user.Id, Titolo = "WhatsApp" };
                    serviceDb.ConversazioniAssistente.Add(conversation);
                    await serviceDb.SaveChangesAsync(ct);
                    link.ConversationId = conversation.Id;
                    await db.SaveChangesAsync(ct);
                }
                try
                {
                    await scope.ServiceProvider.GetRequiredService<AssistenteService>()
                        .InviaAsync(conversation.Id, new NuovoMessaggioAssistente(req.Text, null), user.Id, admin, ct);
                    var last = await serviceDb.MessaggiAssistente.AsNoTracking()
                        .Where(x => x.ConversazioneAssistenteId == conversation.Id && x.Ruolo == "assistente")
                        .OrderByDescending(x => x.Id).Select(x => new { x.Contenuto, x.Dati }).FirstOrDefaultAsync(ct);
                    reply = last?.Contenuto ?? "Richiesta elaborata.";
                    // I dati di ricerche e analisi nella chat web sono una tabella: qui diventano righe di testo.
                    var baseUrl = scope.ServiceProvider.GetRequiredService<AppSettings>().AppBaseUrl;
                    var dati = WhatsAppFormattazione.Dati(last?.Dati, baseUrl);
                    if (dati.Length > 0) reply += "\n\n" + dati;
                    var proposals = await serviceDb.AzioniAssistente.AsNoTracking()
                        .Where(x => x.ConversazioneAssistenteId == conversation.Id && x.Stato == "in_attesa")
                        .OrderByDescending(x => x.Id).Take(1).ToListAsync(ct);
                    if (proposals.Count > 0)
                    {
                        var proposta = proposals[0];
                        var anteprima = WhatsAppFormattazione.Proposta(proposta.Tipo, proposta.Anteprima, baseUrl);
                        var schede = proposta.Tipo == "aggiornamento_massivo" ? await LinkLottoAsync(serviceDb, proposta.Payload, baseUrl, ct) : "";
                        reply += $"\n\n*Proposta {proposta.Id}*: {proposta.Riepilogo}"
                            + (anteprima.Length > 0 ? "\n" + anteprima : "")
                            + (schede.Length > 0 ? "\n" + schede : "")
                            + "\n\n" + WhatsAppFormattazione.Conferma(proposta.Id);
                    }
                }
                catch (Exception ex) when (ex is AssistenteException or UnauthorizedAccessException)
                { reply = "La richiesta non è disponibile. Controlla l'assistente in AntiCrm."; }
            }
        }
        processed.Reply = reply[..Math.Min(reply.Length, 5000)];
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { reply });
    }

    private static bool ValidBridge(HttpContext ctx, IConfiguration config)
    {
        var expected = config["WHATSAPP_BRIDGE_SECRET"];
        var supplied = ctx.Request.Headers["X-Bridge-Token"].ToString();
        return !string.IsNullOrWhiteSpace(expected) && supplied.Length == expected.Length &&
            CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(supplied), Encoding.UTF8.GetBytes(expected));
    }
}
