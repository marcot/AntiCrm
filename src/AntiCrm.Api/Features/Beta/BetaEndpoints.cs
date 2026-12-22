using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using System.Text;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Export;
using AntiCrm.Api.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Beta;

public sealed record IscrizioneBetaRequest(string? Nome, string? Email, bool Consenso, string? Token, string? Risposta, string? Sito);

/// <summary>
/// Iscrizione alla beta dal sito pubblico: `GET /api/beta/sfida` dà la domanda, `POST /api/beta` registra nome ed
/// email con il consenso. Sono le sole rotte pubbliche in scrittura: niente sessione né token CSRF, quindi controlli propri
/// (sfida firmata, campo trappola, tempo minimo, limite per indirizzo) e nessuna informazione sull'esistenza di un indirizzo.
/// </summary>
public static partial class BetaEndpoints
{
    /// <summary>Versione dell'informativa mostrata nel modulo: si aggiorna quando cambia il testo del consenso.</summary>
    public const string VersioneInformativa = "2026-10";

    [GeneratedRegex(@"^[A-Za-z0-9.!#$%&'*+/=?^_`{|}~-]{1,64}@[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?(?:\.[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?)*\.[A-Za-z]{2,24}$")]
    private static partial Regex FormatoEmail();

    /// <summary>Spazi ridotti, nessun carattere di controllo.</summary>
    private static string Pulisci(string? s) => Regex.Replace((s ?? "").Trim(), @"\s+", " ");

    public static Dictionary<string, string[]> Valida(IscrizioneBetaRequest r, out string nome, out string email)
    {
        var errori = new Dictionary<string, string[]>();
        nome = Pulisci(r.Nome);
        email = (r.Email ?? "").Trim();
        if (nome.Length < 2) errori["nome"] = ["Scrivi il tuo nome (almeno 2 caratteri)"];
        else if (nome.Length > 80) errori["nome"] = ["Il nome è troppo lungo (massimo 80 caratteri)"];
        else if (nome.Any(char.IsControl) || nome.IndexOfAny(['<', '>']) >= 0 || !nome.Any(char.IsLetter)) errori["nome"] = ["Il nome contiene caratteri non validi"];

        if (email.Length == 0) errori["email"] = ["Scrivi la tua email"];
        else if (email.Length > 254 || !FormatoEmail().IsMatch(email) || email.Contains("..") || email.StartsWith('.') || email.Split('@')[0].EndsWith('.')
                 || !System.Net.Mail.MailAddress.TryCreate(email, out var indirizzo) || indirizzo.Address != email)
            errori["email"] = ["L'indirizzo email non sembra valido: controlla che sia del tipo nome@azienda.it"];

        if (!r.Consenso) errori["consenso"] = ["Per iscriverti serve il consenso"];
        return errori;
    }

    public static void MapBeta(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/beta/sfida", (BetaSfida sfida) =>
        {
            var s = sfida.Nuova();
            return Results.Json(new { token = s.Token, domanda = s.Domanda }, statusCode: 200, contentType: "application/json");
        });

        app.MapPost("/api/beta", async (IscrizioneBetaRequest r, HttpContext ctx, AppDbContext db, AppSettings settings, BetaSfida sfida, BetaLimite limite,
            IServiceScopeFactory scopes, ILogger<IscrizioneBetaRequest> log, CancellationToken ct) =>
        {
            // Prima di ogni altra cosa: i tetti. Sono i soli controlli che costano nulla e che non dipendono dall'indirizzo dichiarato.
            if (!limite.Consenti(BetaLimite.Chiave(ctx)))
                return Results.Json(new { message = "Troppe richieste: riprova tra un po'" }, statusCode: StatusCodes.Status429TooManyRequests);
            // Il tetto complessivo conta le iscrizioni vere: ogni uscita che non registra nulla restituisce il posto preso.
            var registrata = false;
            try
            {
                // Dimensioni sensate prima di qualunque elaborazione del testo: il modulo non manda mai più di qualche decina di caratteri.
                if ((r.Nome?.Length ?? 0) > 400 || (r.Email?.Length ?? 0) > 400 || (r.Risposta?.Length ?? 0) > 16 || (r.Sito?.Length ?? 0) > 400)
                    return Errore.Bad("Controlla i dati inseriti");

                // Campo trappola: lo riempie solo un programma. Si risponde come se fosse andata bene e non si registra nulla.
                if (!string.IsNullOrWhiteSpace(r.Sito)) return Results.StatusCode(StatusCodes.Status201Created);

                var errori = Valida(r, out var nome, out var email);
                if (errori.Count > 0) return Errore.Bad("Controlla i dati inseriti", errori);

                switch (sfida.Verifica(r.Token, r.Risposta))
                {
                    case EsitoSfida.Valida: break;
                    case EsitoSfida.Errata:
                        return Errore.Bad("La risposta alla domanda non è corretta", new Dictionary<string, string[]> { ["risposta"] = ["La risposta non è corretta: riprova"] });
                    case EsitoSfida.TroppoPresto:
                        return Errore.Bad("Hai inviato il modulo troppo in fretta: riprova tra un istante", new Dictionary<string, string[]> { ["risposta"] = ["Riprova tra un istante"] });
                    default:
                        return Errore.Bad("La domanda è scaduta: ne abbiamo preparata una nuova", new Dictionary<string, string[]> { ["risposta"] = ["La domanda è scaduta: ne abbiamo preparata una nuova"] });
                }

                var normalizzata = email.ToLowerInvariant();
                if (await db.InteressiBeta.CountAsync(ct) >= settings.BetaMassimo)
                    return Results.Json(new { message = "Le iscrizioni alla beta sono chiuse al momento" }, statusCode: StatusCodes.Status503ServiceUnavailable);
                // Chi è già iscritto riceve la stessa risposta di chi si iscrive ora: il modulo non rivela quali indirizzi ci sono.
                if (!await db.InteressiBeta.AnyAsync(x => x.EmailNormalizzata == normalizzata, ct))
                {
                    var ora = DateTime.UtcNow;
                    db.InteressiBeta.Add(new InteresseBeta
                    {
                        Nome = nome, Email = email, EmailNormalizzata = normalizzata, ConsensoIl = ora, CreatedAt = ora,
                        VersioneInformativa = VersioneInformativa, Origine = "landing",
                    });
                    try { await db.SaveChangesAsync(ct); }
                    catch (DbUpdateException) { return Results.StatusCode(StatusCodes.Status201Created); }   // due invii insieme: ne resta uno
                    registrata = true;
                    if (limite.PuoAvvisare()) await AvvisaAdminAsync(scopes, log, nome, email);
                }
                return Results.StatusCode(StatusCodes.Status201Created);
            }
            finally
            {
                if (!registrata) limite.Rimborsa();
            }
        });

        var admin = app.MapGroup("/api/admin/beta").RequireAuthorization(p => p.RequireRole(Ruoli.Admin));

        admin.MapGet("", async (AppDbContext db, CancellationToken ct) =>
        {
            var righe = await db.InteressiBeta.AsNoTracking().OrderByDescending(x => x.CreatedAt).Take(5000)
                .Select(x => new { x.Id, x.Nome, x.Email, x.ConsensoIl, x.VersioneInformativa, x.Origine }).ToListAsync(ct);
            return Results.Ok(new { totale = await db.InteressiBeta.CountAsync(ct), righe });
        });

        admin.MapDelete("/{id:int}", async (int id, AppDbContext db, CancellationToken ct) =>
        {
            var n = await db.InteressiBeta.Where(x => x.Id == id).ExecuteDeleteAsync(ct);
            return n == 0 ? Errore.NotFound() : Results.NoContent();
        });

        admin.MapGet("/export", async (AppDbContext db, CancellationToken ct) =>
        {
            var righe = await db.InteressiBeta.AsNoTracking().OrderBy(x => x.CreatedAt).ToListAsync(ct);
            var sb = new StringBuilder("Nome,Email,Consenso il (UTC),Informativa\r\n");
            foreach (var x in righe)
                sb.Append(ExportEndpoints.Quote(ExportEndpoints.AntiFormula(x.Nome))).Append(',').Append(ExportEndpoints.Quote(ExportEndpoints.AntiFormula(x.Email))).Append(',')
                  .Append(x.ConsensoIl.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)).Append(',').Append(ExportEndpoints.Quote(x.VersioneInformativa)).Append("\r\n");
            var bytes = new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
            return Results.File(bytes, "text/csv; charset=utf-8", $"iscritti-beta-{DateTime.UtcNow:yyyyMMdd}.csv");
        });
    }

    /// <summary>Una email a ogni amministratore. Un errore di invio non fa fallire l'iscrizione.</summary>
    private static async Task AvvisaAdminAsync(IServiceScopeFactory scopes, ILogger log, string nome, string email)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var mail = scope.ServiceProvider.GetRequiredService<IMailSender>();
            var testo = $"Nuova iscrizione alla beta di anticrm: {nome} <{email}>. Trovi l'elenco in Amministrazione › Iscritti beta.";
            var html = $"<p>Nuova iscrizione alla beta di anticrm:</p><p><strong>{WebUtility.HtmlEncode(nome)}</strong> &lt;{WebUtility.HtmlEncode(email)}&gt;</p><p>Trovi l'elenco in Amministrazione › Iscritti beta.</p>";
            foreach (var a in await users.GetUsersInRoleAsync(Ruoli.Admin))
                if (!string.IsNullOrWhiteSpace(a.Email)) await mail.SendAsync(new MailMessage(a.Email, "anticrm — nuova iscrizione alla beta", html, testo));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning("Impossibile avvisare gli amministratori della nuova iscrizione alla beta: {Errore}", ex.Message);
        }
    }
}
