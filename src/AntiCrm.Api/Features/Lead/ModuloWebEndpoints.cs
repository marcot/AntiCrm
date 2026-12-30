using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;
using AntiCrm.Api.Features.BlackList;

namespace AntiCrm.Api.Features.Lead;

public sealed record ModuloWebRequest(string Slug, string Nome, JsonElement Configurazione,
    string? HtmlTemplate, string? CssTemplate, int? VersioneInformativaId);

public sealed record SubmissionModuloRequest(Dictionary<string, string?> Campi, Dictionary<string, bool>? Consensi, string? SubmissionId);

public static partial class ModuloWebEndpoints
{
    private static readonly ModuloWebLimiter Limite = new();

    [GeneratedRegex("<(script|iframe|object|embed|base)\\b|on[a-z]+\\s*=|javascript:", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MarkupPericoloso();

    [GeneratedRegex("@import|url\\s*\\(|expression\\s*\\(", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CssPericoloso();

    public static void MapModuliWeb(this IEndpointRouteBuilder app)
    {
        var admin = app.MapGroup("/api/admin/moduli-web").RequireAuthorization(p => p.RequireRole(Ruoli.Admin));
        admin.MapGet("", async (AppDbContext db, CancellationToken ct) =>
        {
            var moduli = await db.ModuliWeb.Include(x => x.VersioneInformativa).OrderBy(x => x.Slug).ThenByDescending(x => x.NumeroVersione).ToListAsync(ct);
            var finalita = await CaricaFinalitaAsync(db, ct);
            foreach (var modulo in moduli) modulo.AvvisiConformita = ValutaConformita(modulo, finalita);
            return Results.Ok(moduli);
        });

        admin.MapPost("", async (ModuloWebRequest request, AppDbContext db, CancellationToken ct) =>
        {
            var validation = Valida(request);
            if (validation is not null) return Errore.Bad(validation);
            var slug = request.Slug.Trim().ToLowerInvariant();
            if (await db.ModuliWeb.AnyAsync(x => x.Slug == slug, ct)) return Errore.Conflict("Slug già utilizzato");
            var modulo = Crea(request, slug, 1);
            modulo.Stato = ModuloWebStato.Bozza;
            db.ModuliWeb.Add(modulo);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/admin/moduli-web/{modulo.Id}", modulo);
        });

        // Anteprima autenticata della versione esatta, incluse le Bozze. Il form resta
        // interattivo per provare campi e validazione nativa, ma non può inviare dati.
        admin.MapGet("/{id:int}/anteprima", async (int id, HttpContext http, AppDbContext db, CancellationToken ct) =>
        {
            var modulo = await db.ModuliWeb.AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == id, ct);
            if (modulo is null) return Errore.NotFound("Versione non trovata");
            http.Response.Headers.ContentSecurityPolicy = "default-src 'none'; style-src 'unsafe-inline'; form-action 'none'; base-uri 'none'";
            return Results.Content(Render(modulo, await CaricaFinalitaAsync(db, ct), anteprima: true), "text/html; charset=utf-8");
        });

        admin.MapPut("/{id:int}", async (int id, ModuloWebRequest request, AppDbContext db, CancellationToken ct) =>
        {
            var modulo = await db.ModuliWeb.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (modulo is null) return Errore.NotFound();
            var validation = Valida(request);
            if (validation is not null) return Errore.Bad(validation);
            var slug = request.Slug.Trim().ToLowerInvariant();
            if (await db.ModuliWeb.AnyAsync(x => x.Id != id && x.Slug == slug, ct)) return Errore.Conflict("Slug già utilizzato");
            modulo.Slug = slug; modulo.Nome = request.Nome.Trim(); modulo.Configurazione = request.Configurazione.GetRawText();
            modulo.HtmlTemplate = request.HtmlTemplate ?? ""; modulo.CssTemplate = request.CssTemplate ?? ""; modulo.VersioneInformativaId = request.VersioneInformativaId;
            await db.SaveChangesAsync(ct);
            return Results.Ok(modulo);
        });

        // Clona la versione Attiva in una nuova Bozza (incrementa NumeroVersione)
        admin.MapPost("/{id:int}/versione", async (int id, AppDbContext db, CancellationToken ct) =>
        {
            var modulo = await db.ModuliWeb.FirstOrDefaultAsync(x => x.Id == id && x.Stato == ModuloWebStato.Attiva, ct);
            if (modulo is null) return Errore.NotFound("Modulo non trovato o non Attivo");
            var nuova = new ModuloWeb
            {
                Slug = modulo.Slug,
                Nome = modulo.Nome,
                NumeroVersione = modulo.NumeroVersione + 1,
                Stato = ModuloWebStato.Bozza,
                Configurazione = modulo.Configurazione,
                HtmlTemplate = modulo.HtmlTemplate,
                CssTemplate = modulo.CssTemplate,
                VersioneInformativaId = modulo.VersioneInformativaId,
            };
            db.ModuliWeb.Add(nuova);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/admin/moduli-web/{nuova.Id}", nuova);
        });

        // Pubblica una versione Bozza: la rende Attiva, le precedenti Attiva diventano Archiviata
        admin.MapPost("/{id:int}/pubblica", async (int id, AppDbContext db, CancellationToken ct) =>
        {
            var bozza = await db.ModuliWeb.FirstOrDefaultAsync(x => x.Id == id && x.Stato == ModuloWebStato.Bozza, ct);
            if (bozza is null) return Errore.NotFound("Versione non trovata o non è in Bozza");
            var vecchiaAttiva = await db.ModuliWeb.FirstOrDefaultAsync(x => x.Slug == bozza.Slug && x.Stato == ModuloWebStato.Attiva, ct);
            if (vecchiaAttiva is not null)
            {
                vecchiaAttiva.Stato = ModuloWebStato.Archiviata;
                db.ModuliWeb.Update(vecchiaAttiva);
            }
            bozza.Stato = ModuloWebStato.Attiva;
            await db.SaveChangesAsync(ct);
            return Results.Ok(bozza);
        });

        admin.MapDelete("/{id:int}", async (int id, AppDbContext db, CancellationToken ct) =>
        {
            var modulo = await db.ModuliWeb.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (modulo is null) return Errore.NotFound();
            // Se è Attiva, la prima Bozza o Archiviata con lo stesso slug diventa Attiva
            if (modulo.Stato == ModuloWebStato.Attiva)
            {
                var fallback = await db.ModuliWeb
                    .Where(x => x.Slug == modulo.Slug && x.Stato != ModuloWebStato.Attiva)
                    .OrderByDescending(x => x.NumeroVersione)
                    .FirstOrDefaultAsync(ct);
                if (fallback is not null)
                {
                    fallback.Stato = ModuloWebStato.Attiva;
                    db.ModuliWeb.Update(fallback);
                }
            }
            db.ModuliWeb.Remove(modulo);
            await db.SaveChangesAsync(ct);
            return Results.Ok();
        });

        // GET pubblico: sempre la versione Attiva
        app.MapGet("/moduli-web/{slug}", async (string slug, HttpContext http, AppDbContext db, CancellationToken ct) =>
        {
            var modulo = await db.ModuliWeb.AsNoTracking().Include(x => x.VersioneInformativa)
                .FirstOrDefaultAsync(x => x.Slug == slug && x.Stato == ModuloWebStato.Attiva, ct);
            if (modulo is null) return Errore.NotFound("Modulo non disponibile");
            http.Response.Headers.ContentSecurityPolicy = "default-src 'none'; style-src 'unsafe-inline'; form-action 'self'; base-uri 'none'";
            return Results.Content(Render(modulo, await CaricaFinalitaAsync(db, ct)), "text/html; charset=utf-8");
        });

        // Testo dell'informativa collegata al modulo pubblicato: il link del blocco consensi punta qui.
        app.MapGet("/api/public/moduli-web/{slug}/informativa", async (string slug, HttpContext http, AppDbContext db, CancellationToken ct) =>
        {
            var versione = await db.ModuliWeb.AsNoTracking().Where(x => x.Slug == slug && x.Stato == ModuloWebStato.Attiva)
                .Select(x => x.VersioneInformativa).FirstOrDefaultAsync(ct);
            if (versione is null) return Errore.NotFound("Informativa non disponibile");
            var corpo = string.Concat(versione.Testo.Split("\n\n", StringSplitOptions.RemoveEmptyEntries)
                .Select(paragrafo => "<p>" + System.Net.WebUtility.HtmlEncode(paragrafo.Trim()).Replace("\n", "<br>", StringComparison.Ordinal) + "</p>"));
            return PagineConsenso.Documento(http, StatusCodes.Status200OK, "Informativa sulla privacy", corpo);
        });

        // Accetta sia il form HTML della pagina pubblica (POST di un form) sia il JSON delle integrazioni.
        app.MapGet("/moduli-web/{slug}/inviato", (HttpContext http) =>
        {
            http.Response.Headers.ContentSecurityPolicy = "default-src 'none'; style-src 'unsafe-inline'; base-uri 'none'";
            return Results.Content("<!doctype html><html lang=it><head><meta charset=utf-8><meta name=viewport content=\"width=device-width, initial-scale=1\"><title>Grazie</title></head><body><main><h1>Grazie</h1><p>Abbiamo ricevuto la tua richiesta.</p></main></body></html>", "text/html; charset=utf-8");
        });

        app.MapPost("/api/public/moduli-web/{slug}/submit", async (string slug, HttpRequest req, HttpContext http, AppDbContext db, IMailSender mail, AppSettings settings, ILoggerFactory loggers, AntiCrm.Api.Features.BlackList.BlackListService blackList, LeadRecordService leads, CancellationToken ct) =>
        {
            var daForm = req.HasFormContentType;
            var request = daForm ? await RichiestaDaForm(req, ct) : await req.ReadFromJsonAsync<SubmissionModuloRequest>(ct);
            if (request is null) return Errore.Bad("Dati del modulo non validi");
            var modulo = await db.ModuliWeb.AsNoTracking().Include(x => x.VersioneInformativa)
                .FirstOrDefaultAsync(x => x.Slug == slug && x.Stato == ModuloWebStato.Attiva, ct);
            if (modulo is null) return Errore.NotFound("Modulo non disponibile");
            if (!Limite.Consenti(slug, http.Connection.RemoteIpAddress?.ToString() ?? "unknown")) return Results.StatusCode(StatusCodes.Status429TooManyRequests);
            if (request.Campi.Count == 0 || request.Campi.Count > 100) return Errore.Bad("Dati del modulo non validi");
            var config = LeggiConfig(modulo.Configurazione);
            var campi = new Dictionary<string, string?>(request.Campi, StringComparer.OrdinalIgnoreCase);
            foreach (var (chiave, valore) in config.Defaults)
                if (!campi.ContainsKey(chiave) || string.IsNullOrWhiteSpace(campi[chiave])) campi[chiave] = valore;
            var richiestaConDefault = request with { Campi = campi };
            var errori = ValidaCampi(config, campi);
            if (errori.Count > 0) return Errore.Bad("Controlla i dati del modulo", errori);
            var consenso = request.Consensi ?? [];
            foreach (var finalitaObbligatoria in config.FinalitaObbligatorie)
                if (!consenso.GetValueOrDefault(finalitaObbligatoria)) return Errore.Bad("Manca un consenso obbligatorio", new Dictionary<string, string[]> { [finalitaObbligatoria] = ["Il consenso è obbligatorio"] });
            var stato = await leads.StatoDefaultAsync(ct);
            if (stato is null) return Errore.Bad("Modulo non configurato");
            var codiciFinalita = consenso.Keys.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var finalita = await db.FinalitaTrattamenti.Where(x => codiciFinalita.Contains(x.Codice) && x.Attiva).ToListAsync(ct);
            if (finalita.Count != codiciFinalita.Length) return Errore.Bad("Finalità non valida");
            if (finalita.Any(x => x.BaseGiuridica != BaseGiuridica.Consenso)) return Errore.Bad("Il modulo può richiedere solo finalità basate sul consenso");
            if (finalita.Count > 0 && modulo.VersioneInformativaId is null)
                return Errore.Bad("Il modulo non ha una versione informativa configurata");
            var avvisi = ValutaConformita(modulo, await CaricaFinalitaAsync(db, ct));
            if (avvisi.Any(a => a.StartsWith("Nessuna informativa", StringComparison.Ordinal) || a.StartsWith("Nessuna finalità", StringComparison.Ordinal)))
                loggers.CreateLogger(typeof(ModuloWebEndpoints)).LogWarning("Modulo {Slug} raccolto senza consenso valido: {Avvisi}", slug, string.Join(" | ", avvisi));
            var campiLead = CampiLead(richiestaConDefault, config, modulo, stato.Nome);
            var email = campiLead["email"] as string;
            if (finalita.Any(x => RegoleConsenso.RichiedeConferma(x) && consenso.GetValueOrDefault(x.Codice)) && string.IsNullOrWhiteSpace(email))
                return Errore.Bad("Per questa finalità è necessaria un'email per confermare il consenso");
            campiLead["avvisoBlackList"] = await blackList.MotivoBusinessAsync(email, ct);
            // Lead e consensi nella stessa transazione: o entrambi, o nessuno.
            await using var transazione = await db.Database.BeginTransactionAsync(ct);
            RecordOggetto lead;
            try { lead = await leads.CreaAsync(campiLead, null, ct); }
            catch (LeadException ex) { return Errore.Bad(ex.Message); }
            var tokenRevoche = new Dictionary<string, string>();
            var tokenOptIns = new Dictionary<string, string>();
            foreach (var finalitaItem in finalita)
            {
                var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
                var richiedeDoubleOptIn = RegoleConsenso.RichiedeConferma(finalitaItem) && consenso[finalitaItem.Codice];
                var record = new Consenso
                {
                    Soggetto = email ?? request.SubmissionId ?? "submission:" + Guid.NewGuid().ToString("N"),
                    EmailNormalizzata = email,
                    FinalitaTrattamentoId = finalitaItem.Id,
                    VersioneInformativaId = modulo.VersioneInformativaId ?? 0,
                    Concesso = consenso[finalitaItem.Codice] && !richiedeDoubleOptIn, RichiestoDoubleOptIn = richiedeDoubleOptIn, RegistratoIl = DateTime.UtcNow, Fonte = "modulo-web", Modulo = modulo.Slug,
                    SubmissionId = request.SubmissionId, IndirizzoIp = http.Connection.RemoteIpAddress?.ToString(), UserAgent = http.Request.Headers.UserAgent.ToString(),
                    TokenRevocaHash = HashToken(token), TokenRevocaScadenza = DateTime.UtcNow.AddDays(180),
                };
                db.Consensi.Add(record);
                if (richiedeDoubleOptIn)
                {
                    var optIn = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
                    record.TokenOptInHash = HashToken(optIn); record.TokenOptInScadenza = DateTime.UtcNow.AddHours(48);
                    tokenOptIns[finalitaItem.Codice] = optIn;
                }
                tokenRevoche[finalitaItem.Codice] = token;
            }
            await db.SaveChangesAsync(ct);
            await transazione.CommitAsync(ct);
            foreach (var (codice, optIn) in tokenOptIns)
            {
                var baseUrl = settings.AppBaseUrl.TrimEnd('/');
                await mail.SendAsync(MailTemplates.ConfermaConsenso(email!, $"{baseUrl}/api/public/consensi/opt-in/{optIn}", $"{baseUrl}/api/public/consensi/{tokenRevoche[codice]}/revoca"), ct);
            }
            // I token di conferma e di revoca viaggiano solo per email all'interessato: la risposta pubblica non li contiene mai.
            return daForm
                ? Results.Redirect($"/moduli-web/{slug}/inviato")
                : Results.Created($"/api/leads/{lead.Id}", new { lead.Id, crmKey = $"L-{lead.Id:D6}" });
        });
    }

    /// <summary>Converte il POST di un form HTML: i campi sono il dato, le checkbox <c>consenso.&lt;finalita&gt;</c> sono i consensi concessi.</summary>
    private static async Task<SubmissionModuloRequest> RichiestaDaForm(HttpRequest req, CancellationToken ct)
    {
        var form = await req.ReadFormAsync(ct);
        const string prefisso = "consenso.";
        var campi = form.Where(x => !x.Key.StartsWith(prefisso, StringComparison.OrdinalIgnoreCase))
            .ToDictionary(x => x.Key, x => (string?)x.Value.ToString(), StringComparer.OrdinalIgnoreCase);
        var consensi = form.Keys.Where(k => k.StartsWith(prefisso, StringComparison.OrdinalIgnoreCase))
            .ToDictionary(k => k[prefisso.Length..], _ => true, StringComparer.OrdinalIgnoreCase);
        return new SubmissionModuloRequest(campi, consensi, form.TryGetValue("submissionId", out var sid) ? sid.ToString() : null);
    }

    private static string? Valida(ModuloWebRequest r)
    {
        if (!Regex.IsMatch(r.Slug.Trim(), "^[a-z0-9][a-z0-9-]{1,118}$")) return "Slug non valido";
        if (string.IsNullOrWhiteSpace(r.Nome) || r.Nome.Length > 160) return "Nome non valido";
        if (MarkupPericoloso().IsMatch(r.HtmlTemplate ?? "")) return "HTML non consentito";
        if (CssPericoloso().IsMatch(r.CssTemplate ?? "")) return "CSS non consentito";
        if (r.Configurazione.ValueKind is not JsonValueKind.Object) return "Configurazione non valida";
        return null;
    }

    private static string HashToken(string token) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token.Trim())));

    private static ModuloWeb Crea(ModuloWebRequest r, string slug, int versione) => new()
    {
        Slug = slug, Nome = r.Nome.Trim(), NumeroVersione = versione,
        Configurazione = r.Configurazione.GetRawText(),
        HtmlTemplate = r.HtmlTemplate ?? "", CssTemplate = r.CssTemplate ?? "", VersioneInformativaId = r.VersioneInformativaId,
    };

    private const string DefaultCss = @"
:root {
  color-scheme: light;
  --mc-ink: #172a31;
  --mc-muted: #53666d;
  --mc-paper: #ffffff;
  --mc-field: #f3f7f7;
  --mc-rule: #cbd7d9;
  --mc-accent: #176b72;
  --mc-accent-dark: #10535a;
  --mc-danger: #b42318;
  font-family: ""IBM Plex Sans"", ""Segoe UI"", sans-serif;
}

* { box-sizing: border-box; }

html { min-width: 320px; background: var(--mc-field); }

body {
  min-height: 100vh;
  margin: 0;
  color: var(--mc-ink);
  background: var(--mc-field);
  font-size: 1rem;
  line-height: 1.55;
}

::selection { color: var(--mc-paper); background: var(--mc-accent); }

.mc-page {
  width: min(100% - 2rem, 70rem);
  min-height: 100vh;
  margin-inline: auto;
  padding-block: clamp(3rem, 10vw, 8rem);
  display: grid;
  grid-template-columns: minmax(0, 1fr) minmax(20rem, 28rem);
  align-items: center;
  gap: clamp(3rem, 8vw, 8rem);
}

.mc-intro { max-width: 38rem; }

.mc-intro h1 {
  max-width: 24ch;
  margin: 0 0 1.5rem;
  font-size: clamp(1.75rem, 4vw, 3.25rem);
  font-weight: 600;
  letter-spacing: -0.04em;
  line-height: 0.98;
  text-wrap: balance;
}

.mc-intro p {
  max-width: 34rem;
  margin: 0;
  color: var(--mc-muted);
  font-size: clamp(1.05rem, 2vw, 1.25rem);
}

.mc-panel {
  overflow: hidden;
  border: 1px solid var(--mc-rule);
  border-radius: 0.65rem;
  background: var(--mc-paper);
}

.mc-panel-heading {
  padding: 1rem 1.25rem 0.875rem;
  border-bottom: 1px solid var(--mc-rule);
}

.mc-panel-heading h2 {
  margin: 0 0 0.25rem;
  color: var(--mc-ink);
  font-size: 1.35rem;
  line-height: 1.3;
}

.mc-panel-heading p {
  margin: 0;
  color: var(--mc-muted);
  font-size: 0.825rem;
}

.mc-form {
  padding: 1.25rem;
  display: grid;
  gap: 0.75rem;
}

.mc-field { display: grid; gap: 0.25rem; }

.mc-field label {
  font-size: 0.825rem;
  font-weight: 600;
}

.mc-field input,
.mc-field textarea {
  width: 100%;
  min-height: 2.5rem;
  padding: 0.5rem 0.75rem;
  border: 1px solid var(--mc-rule);
  border-radius: 0.4rem;
  outline: none;
  background: var(--mc-paper);
  color: var(--mc-ink);
  font: inherit;
  transition: border-color 120ms ease-out, box-shadow 120ms ease-out;
}

.mc-field textarea { min-height: 7rem; resize: vertical; }

.mc-field input:focus-visible,
.mc-field textarea:focus-visible {
  border-color: var(--mc-accent);
  box-shadow: 0 0 0 3px rgb(23 107 114 / 18%);
}

.mc-field input:user-invalid,
.mc-field textarea:user-invalid { border-color: var(--mc-danger); }

.mc-required { color: var(--mc-danger); }

.mc-form button {
  min-height: 2.75rem;
  margin-top: 0.25rem;
  padding: 0.7rem 1.25rem;
  border: 1px solid var(--mc-accent-dark);
  border-radius: 0.4rem;
  background: var(--mc-accent);
  color: var(--mc-paper);
  font: inherit;
  font-weight: 600;
  cursor: pointer;
  box-shadow: 0 1px 1px rgb(16 83 90 / 24%);
  transition: background-color 120ms ease-out, transform 120ms ease-out, box-shadow 120ms ease-out;
}

.mc-form button:hover { background: var(--mc-accent-dark); }

.mc-form button:focus-visible {
  outline: 3px solid rgb(23 107 114 / 24%);
  outline-offset: 2px;
}

.mc-form button:active { transform: translateY(1px); box-shadow: none; }
.mc-form button:disabled { opacity: 0.55; cursor: not-allowed; }

@media (max-width: 760px) {
  .mc-page {
    width: min(100% - 1.5rem, 34rem);
    padding-block: 3.5rem;
    grid-template-columns: 1fr;
    align-content: center;
    gap: 2.25rem;
  }

  .mc-intro h1 { font-size: clamp(1.75rem, 7vw, 2.5rem); }
}

@media (prefers-reduced-motion: reduce) {
  *, *::before, *::after { scroll-behavior: auto !important; transition: none !important; }
}";

    private const string TemplateDefault = "<main><h1>{{title}}</h1><form method=post action=\"{{form.action}}\"><label>Email <input name=email type=email required></label>{{consensi}}<p>{{informativa.link}}</p><button type=submit>Invia</button></form></main>";

    private static string Render(ModuloWeb modulo, IReadOnlyDictionary<string, FinalitaTrattamento> finalita, bool anteprima = false)
    {
        var action = anteprima ? "#anteprima" : $"/api/public/moduli-web/{modulo.Slug}/submit";
        var config = LeggiConfig(modulo.Configurazione);
        // I segnaposto del consenso vanno per ultimi: il testo delle finalità non viene mai riletto come segnaposto.
        var body = (string.IsNullOrWhiteSpace(modulo.HtmlTemplate) ? TemplateDefault : modulo.HtmlTemplate)
            .Replace("{{title}}", System.Net.WebUtility.HtmlEncode(modulo.Nome), StringComparison.Ordinal)
            .Replace("{{form.action}}", action, StringComparison.Ordinal)
            .Replace("{{consensi}}", BloccoConsensi(config, finalita), StringComparison.Ordinal)
            .Replace("{{informativa.link}}", modulo.VersioneInformativaId is null ? "" : $"<a href=\"/api/public/moduli-web/{Uri.EscapeDataString(modulo.Slug)}/informativa\" target=_blank rel=noopener>Leggi l'informativa</a>", StringComparison.Ordinal);
        var css = string.IsNullOrWhiteSpace(modulo.CssTemplate)
            ? DefaultCss
            : modulo.CssTemplate.Replace("</style>", "", StringComparison.OrdinalIgnoreCase);
        var formAction = anteprima ? "'none'" : "'self'";
        var robots = anteprima ? "<meta name=robots content=\"noindex,nofollow\">" : "";
        var title = (anteprima ? "Anteprima · " : "") + System.Net.WebUtility.HtmlEncode(modulo.Nome);
        return $"<!doctype html><html lang=it><head><meta charset=utf-8><meta name=viewport content=\"width=device-width, initial-scale=1\">{robots}<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; style-src 'unsafe-inline'; form-action {formAction}; base-uri 'none'\"><title>{title}</title><style>{css}</style></head><body>{body}</body></html>";
    }

    private static Task<Dictionary<string, FinalitaTrattamento>> CaricaFinalitaAsync(AppDbContext db, CancellationToken ct) =>
        db.FinalitaTrattamenti.AsNoTracking().Where(x => x.Attiva).ToDictionaryAsync(x => x.Codice, StringComparer.OrdinalIgnoreCase, ct);

    /// <summary>Blocco consensi generato dalle finalità del modulo: caselle non pre-spuntate, con descrizione e obbligo esplicito.</summary>
    private static string BloccoConsensi(Config config, IReadOnlyDictionary<string, FinalitaTrattamento> finalita)
    {
        var voci = config.FinalitaObbligatorie.Select(codice => (Codice: codice, Obbligatoria: true))
            .Concat(config.FinalitaFacoltative.Select(codice => (Codice: codice, Obbligatoria: false)))
            .Where(x => finalita.ContainsKey(x.Codice))
            .Select(x =>
            {
                var f = finalita[x.Codice];
                var descrizione = string.IsNullOrWhiteSpace(f.Descrizione) ? "" : "<small>" + System.Net.WebUtility.HtmlEncode(f.Descrizione) + "</small>";
                return "<label class=mc-consenso><input type=checkbox name=\"consenso." + System.Net.WebUtility.HtmlEncode(f.Codice) + "\" value=on"
                    + (x.Obbligatoria ? " required" : "") + "><span><strong>" + System.Net.WebUtility.HtmlEncode(f.Nome) + "</strong>"
                    + (x.Obbligatoria ? " <em>(obbligatorio)</em>" : "") + descrizione + "</span></label>";
            });
        return "<fieldset class=mc-consensi>" + string.Concat(voci) + "</fieldset>";
    }

    /// <summary>
    /// Avvisi sulla raccolta del consenso. Non bloccano né la pubblicazione né l'invio: restano visibili nell'editor
    /// e, se il modulo raccoglie dati senza alcuna prova di consenso, nel log.
    /// </summary>
    public static List<string> ValutaConformita(ModuloWeb modulo, IReadOnlyDictionary<string, FinalitaTrattamento> finalita)
    {
        var avvisi = new List<string>();
        var config = LeggiConfig(modulo.Configurazione);
        if (modulo.VersioneInformativaId is null || modulo.VersioneInformativa is null)
            avvisi.Add("Nessuna informativa collegata: il modulo non può raccogliere un consenso valido.");
        else if (!modulo.VersioneInformativa.Attiva)
            avvisi.Add("L'informativa collegata non è attiva.");
        var codici = config.FinalitaObbligatorie.Concat(config.FinalitaFacoltative).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (codici.Count == 0)
            avvisi.Add("Nessuna finalità di consenso configurata: il modulo raccoglie dati personali senza prova di consenso.");
        foreach (var codice in codici.Where(x => !finalita.ContainsKey(x)))
            avvisi.Add($"La finalità «{codice}» non esiste o non è attiva.");
        if (!string.IsNullOrWhiteSpace(modulo.HtmlTemplate))
        {
            var template = modulo.HtmlTemplate;
            var generaConsensi = template.Contains("{{consensi}}", StringComparison.Ordinal);
            if (!generaConsensi && !Regex.IsMatch(template, "name\\s*=\\s*\"?consenso\\.", RegexOptions.IgnoreCase))
                avvisi.Add("Il template personalizzato non raccoglie il consenso: aggiungi il segnaposto {{consensi}}.");
            if (!generaConsensi)
                foreach (var codice in codici.Where(x => !Regex.IsMatch(template, "name\\s*=\\s*\"?consenso\\." + Regex.Escape(x) + "\\b", RegexOptions.IgnoreCase)))
                    avvisi.Add($"La finalità «{codice}» non compare nel template personalizzato.");
            if (Regex.IsMatch(template, "<input[^>]*name\\s*=\\s*\"?consenso\\.[^>]*\\bchecked\\b", RegexOptions.IgnoreCase))
                avvisi.Add("Una casella di consenso è pre-spuntata: il consenso deve essere dato in modo esplicito.");
        }
        return avvisi;
    }

    private static Config ModuloConfig(string json)
    {
        try { return JsonSerializer.Deserialize<Config>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? new(); } catch (JsonException) { return new(); }
    }

    private static Config LeggiConfig(string json) => ModuloConfig(json);

    private static Dictionary<string, string[]> ValidaCampi(Config config, Dictionary<string, string?> campi) => config.Campi
        .Where(x => x.Obbligatorio && string.IsNullOrWhiteSpace(campi.GetValueOrDefault(x.Chiave)))
        .ToDictionary(x => x.Chiave, x => new[] { "Campo obbligatorio" });

    /// <summary>
    /// Campi del record lead creato dal modulo (proprietario assente: visibile a tutti). Il titolo è nome e cognome, o l'email.
    /// I campi del form non mappati restano nel payload originale: il record accetta solo i campi dell'oggetto lead.
    /// </summary>
    private static Dictionary<string, object?> CampiLead(SubmissionModuloRequest request, Config config, ModuloWeb modulo, string statoNome)
    {
        string? Campo(string target)
        {
            var chiave = config.Mappature.GetValueOrDefault(target) ?? target;
            var valore = request.Campi.GetValueOrDefault(chiave);
            return string.IsNullOrWhiteSpace(valore) ? config.Defaults.GetValueOrDefault(target) ?? config.Defaults.GetValueOrDefault(chiave) : valore;
        }
        var nome = Campo("nome");
        var cognome = Campo("cognome");
        var email = Campo("email")?.Trim().ToLowerInvariant();
        return new Dictionary<string, object?>
        {
            ["name"] = LeadRecordService.TitoloDi(nome, cognome, string.IsNullOrWhiteSpace(email) ? null : email),
            ["nome"] = nome,
            ["cognome"] = cognome,
            ["email"] = email,
            ["telefono"] = Campo("telefono"),
            ["aziendaDichiarata"] = Campo("azienda"),
            ["fonte"] = "modulo-web",
            ["moduloWeb"] = modulo.Slug,
            ["punteggio"] = 0,
            ["submissionId"] = request.SubmissionId,
            ["payloadOriginale"] = JsonSerializer.Serialize(request.Campi),
            ["stato"] = statoNome,
        };
    }

    private sealed record CampoConfig(string Chiave, bool Obbligatorio = false);
    private sealed class Config
    {
        public List<CampoConfig> Campi { get; init; } = [];
        public Dictionary<string, string> Mappature { get; init; } = [];
        public Dictionary<string, string?> Defaults { get; init; } = [];
        public List<string> FinalitaObbligatorie { get; init; } = [];
        public List<string> FinalitaFacoltative { get; init; } = [];
    }

    private sealed class ModuloWebLimiter
    {
        private readonly ConcurrentDictionary<string, (DateTime Started, int Count)> _requests = new();
        public bool Consenti(string slug, string address)
        {
            var key = slug + ":" + address;
            var now = DateTime.UtcNow;
            while (true)
            {
                var current = _requests.GetOrAdd(key, _ => (now, 0));
                if (now - current.Started > TimeSpan.FromHours(1))
                {
                    if (_requests.TryUpdate(key, (now, 1), current)) return true;
                    continue;
                }
                if (current.Count >= 30) return false;
                if (_requests.TryUpdate(key, (current.Started, current.Count + 1), current)) return true;
            }
        }
    }
}
