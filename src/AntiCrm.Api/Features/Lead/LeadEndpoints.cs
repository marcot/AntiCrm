using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;
using AntiCrm.Api.Features.BlackList;
using AntiCrm.Api.Features.Entita;

namespace AntiCrm.Api.Features.Lead;

public sealed record LeadRequest(string? Nome, string? Cognome, string? Email, string? Telefono,
    string? Azienda, string? Fonte, Dictionary<string, string?>? Campi);

public sealed record OpportunitaRequest(string Nome, int AziendaId, int? ContattoId, int? FaseId,
    decimal? Valore, string? Valuta, int? Probabilita, DateTime? ChiusuraPrevista, string? Note);

public sealed record OpportunitaUpdateRequest(string? Nome, int? FaseId, decimal? Valore, string? Valuta,
    int? Probabilita, DateTime? ChiusuraPrevista, string? Note);

public sealed record ConsensoPubblicoRequest(string Email, string Finalita, string VersioneInformativa,
    bool Concesso, string? Modulo, string? SubmissionId);

public sealed record RevocaConsensoRequest(string Soggetto, string Finalita);
public sealed record ConsensoAdminRequest(string Soggetto, string Finalita, string VersioneInformativa, bool Concesso, string? Prova);
public sealed record RegolaScoringRequest(string Nome, string Campo, string Operatore, string? Valore, int Punti, bool Attiva = true);
public sealed record RichiestaInteressatoRequest(string Email, TipoRichiestaInteressato Tipo, string? Descrizione);
public sealed record VerificaRichiestaInteressatoRequest(string? Prova);
public sealed record FinalitaTrattamentoRequest(int ConservazioneGiorni, bool RichiedeDoubleOptIn, bool Attiva);

public static class LeadEndpoints
{
    private static readonly ConcurrentDictionary<string, (DateTime Started, int Count)> PublicRequests = new();

    public static void MapLead(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();

        api.MapGet("/leads", async (int? stato, string? q, LeadRecordService leads, AppDbContext db, CancellationToken ct) =>
        {
            string? nomeStato = null;
            if (stato is { } statoId)
            {
                nomeStato = await db.StatiLead.AsNoTracking().Where(x => x.Id == statoId).Select(x => x.Nome).FirstOrDefaultAsync(ct);
                if (nomeStato is null) return Results.Ok(new List<object>());
            }
            var oggettoId = await leads.OggettoIdAsync(ct);
            var testo = q?.Trim();
            // I campi stanno nel JSON del record: il filtro e l'ordinamento si fanno qui, sui record del solo oggetto lead.
            var candidati = new List<(RecordOggetto Record, Dictionary<string, JsonElement> Campi)>();
            foreach (var record in await db.RecordOggetto.AsNoTracking().Where(x => x.OggettoCustomId == oggettoId).ToListAsync(ct))
            {
                var campi = LeadRecordService.CampiDi(record);
                if (nomeStato is not null && LeadRecordService.Testo(campi, "stato") != nomeStato) continue;
                if (!string.IsNullOrWhiteSpace(testo) && !CorrispondeA(record, campi, testo)) continue;
                candidati.Add((record, campi));
            }
            var pagina = candidati.OrderByDescending(x => PunteggioDi(x.Campi)).ThenByDescending(x => x.Record.CreatedAt).Take(500).ToList();
            var stati = await db.StatiLead.AsNoTracking().ToListAsync(ct);
            var collegamenti = await CollegamentiAsync(db, leads, pagina.Select(x => x.Record.Id).ToList(), ct);
            return Results.Ok(pagina.Select(x =>
            {
                var c = x.Campi;
                var collegato = collegamenti[x.Record.Id];
                var statoLead = StatoDi(stati, c);
                return new
                {
                    x.Record.Id, CrmKey = CrmKey(x.Record.Id),
                    nome = LeadRecordService.Testo(c, "nome"), cognome = LeadRecordService.Testo(c, "cognome"),
                    email = LeadRecordService.Testo(c, "email"), aziendaDichiarata = LeadRecordService.Testo(c, "aziendaDichiarata"),
                    fonte = LeadRecordService.Testo(c, "fonte"), punteggio = PunteggioDi(c),
                    stato = statoLead is null ? null : new { statoLead.Codice, statoLead.Nome },
                    collegato.AziendaId, collegato.ContattoId, collegato.OpportunitaId, x.Record.Version,
                };
            }).ToList());
        });

        api.MapGet("/leads/{id:int}", async (int id, LeadRecordService leads, AppDbContext db, CancellationToken ct) =>
        {
            var record = await leads.CaricaAsync(id, ct);
            if (record is null) return Errore.NotFound();
            var collegamenti = (await CollegamentiAsync(db, leads, [record.Id], ct))[record.Id];
            return Results.Ok(Dettaglio(record, await StatoDelRecordAsync(leads, record, ct), collegamenti));
        });

        api.MapPost("/leads", async (LeadRequest request, LeadRecordService leads, CancellationToken ct) =>
        {
            var stato = await leads.StatoDefaultAsync(ct);
            if (stato is null) return Errore.Bad("Nessuno stato Lead attivo configurato");
            var errori = Valida(request);
            if (errori.Count > 0) return Errore.Bad("Controlla i dati del Lead", errori);
            var campi = CampiScrittura(request, new Dictionary<string, JsonElement>(), []);
            campi["stato"] = stato.Nome;
            try
            {
                // Nessun proprietario: come prima, il lead resta visibile a tutti gli utenti.
                var record = await leads.CreaAsync(campi, null, ct);
                return Results.Created($"/api/leads/{record.Id}", Dettaglio(record, stato, new CollegamentiLead(null, null, null)));
            }
            catch (LeadException ex)
            {
                return Errore.Bad(ex.Message);
            }
        });

        api.MapPut("/leads/{id:int}", async (int id, LeadRequest request, int? version, LeadRecordService leads, AppDbContext db, CancellationToken ct) =>
        {
            var record = await leads.CaricaAsync(id, ct);
            if (record is null) return Errore.NotFound();
            var precedenti = LeadRecordService.CampiDi(record);
            if (Anonimo(precedenti)) return Errore.Conflict("Lead già anonimizzato: i dati personali sono stati rimossi");
            if (version is not { } v) return Errore.Bad("Versione mancante");
            var errori = Valida(request);
            if (errori.Count > 0) return Errore.Bad("Controlla i dati del Lead", errori);
            var daSvuotare = request.Campi is null ? Array.Empty<string>() : await PersonalizzatiAttiviAsync(db, leads, ct);
            try
            {
                await leads.AggiornaAsync(record, CampiScrittura(request, precedenti, daSvuotare), v, ct);
            }
            catch (LeadException ex) when (ex.Vietato)
            {
                return Errore.Forbidden(ex.Message);
            }
            catch (LeadException ex) when (ex.Conflitto)
            {
                return Errore.Conflict(ex.Message);
            }
            catch (LeadException ex)
            {
                return Errore.Bad(ex.Message);
            }
            var collegamenti = (await CollegamentiAsync(db, leads, [record.Id], ct))[record.Id];
            return Results.Ok(Dettaglio(record, await StatoDelRecordAsync(leads, record, ct), collegamenti));
        });

        api.MapPost("/leads/{id:int}/score", async (int id, LeadScoringService scoring, LeadRecordService leads, CancellationToken ct) =>
        {
            var record = await leads.CaricaAsync(id, ct);
            if (record is null) return Errore.NotFound();
            var result = await scoring.CalcolaAsync(record, ct);
            try
            {
                await leads.AggiornaAsync(record, new Dictionary<string, object?>
                {
                    ["punteggio"] = result.Punteggio,
                    ["motivazionePunteggio"] = string.IsNullOrEmpty(result.Motivazione) ? null : result.Motivazione,
                }, record.Version, ct);
            }
            catch (LeadException ex) when (ex.Vietato)
            {
                return Errore.Forbidden(ex.Message);
            }
            catch (LeadException ex) when (ex.Conflitto)
            {
                return Errore.Conflict(ex.Message);
            }
            catch (LeadException ex)
            {
                return Errore.Bad(ex.Message);
            }
            return Results.Ok(new { record.Id, Punteggio = result.Punteggio, MotivazionePunteggio = result.Motivazione });
        });

        api.MapGet("/leads/{id:int}/matches", async (int id, LeadRecordService leads, AppDbContext db, CancellationToken ct) =>
        {
            var record = await leads.CaricaAsync(id, ct);
            if (record is null) return Errore.NotFound();
            var campi = LeadRecordService.CampiDi(record);
            var email = LeadRecordService.Testo(campi, "email");
            var aziendaDichiarata = LeadRecordService.Testo(campi, "aziendaDichiarata");
            var matches = new List<LeadMatch>();
            if (!string.IsNullOrWhiteSpace(email))
            {
                matches.AddRange(await db.Contatti.AsNoTracking().Where(x => x.Email == email).Select(x => new LeadMatch("contatto", x.Id, x.Nome + " " + (x.Cognome ?? ""), 100, "Email identica")).ToListAsync(ct));
            }
            if (!string.IsNullOrWhiteSpace(aziendaDichiarata))
            {
                var nome = aziendaDichiarata.Trim();
                matches.AddRange(await db.Aziende.AsNoTracking().Where(x => x.RagioneSociale.Contains(nome)).Select(x => new LeadMatch("azienda", x.Id, x.RagioneSociale, 80, "Ragione sociale compatibile")).Take(20).ToListAsync(ct));
            }
            return Results.Ok(matches.GroupBy(x => (x.Tipo, x.Id)).Select(x => x.OrderByDescending(m => m.Punteggio).First()).OrderByDescending(x => x.Punteggio));
        });

        api.MapPost("/leads/{id:int}/converti", async (int id, ConversioneLeadRequest request, LeadConversionService conversione, LeadRecordService leads, HttpContext ctx, CancellationToken ct) =>
        {
            var record = await leads.CaricaAsync(id, ct);
            if (record is null) return Errore.NotFound();
            if (LeadRecordService.Testo(LeadRecordService.CampiDi(record), "convertitoIl") is not null) return Errore.Conflict("Lead già convertito");
            try
            {
                var esito = await conversione.ConvertiAsync(record, request, ctx.User.Id(), ct);
                return esito is null ? Errore.Conflict("Lead già convertito") : Results.Ok(esito);
            }
            catch (InvalidOperationException ex) { return Errore.Bad(ex.Message); }
        });

        api.MapGet("/opportunita", async (OpportunitaRecordService opportunita, CancellationToken ct) => Results.Ok(await opportunita.ElencoAsync(ct)));

        api.MapGet("/opportunita/{id:int}", async (int id, OpportunitaRecordService opportunita, CancellationToken ct) =>
        {
            var o = await opportunita.DettaglioAsync(id, ct);
            return o is null ? Errore.NotFound("Opportunità non trovata") : Results.Ok(o);
        });

        api.MapPut("/opportunita/{id:int}", async (int id, OpportunitaUpdateRequest request, int? version, OpportunitaRecordService opportunita, CancellationToken ct) =>
        {
            if (version is not { } v) return Errore.Bad("Versione mancante");
            try
            {
                if (await opportunita.AggiornaAsync(id, request, v, ct) is null) return Errore.NotFound("Opportunità non trovata");
            }
            catch (OpportunitaException ex) when (ex.Vietato)
            {
                return Errore.Forbidden(ex.Message);
            }
            catch (OpportunitaException ex) when (ex.Conflitto)
            {
                return Errore.Conflict(ex.Message);
            }
            catch (OpportunitaException ex)
            {
                return Errore.Bad(ex.Message);
            }
            return Results.Ok(await opportunita.DettaglioAsync(id, ct));
        });

        api.MapGet("/fasi-opportunita", async (AppDbContext db, CancellationToken ct) => Results.Ok(await db.FasiOpportunita.AsNoTracking().OrderBy(x => x.Ordine).ToListAsync(ct)));

        api.MapPost("/opportunita", async (OpportunitaRequest request, OpportunitaRecordService opportunita, CancellationToken ct) =>
        {
            try
            {
                var record = await opportunita.CreaAsync(request, ct);
                return Results.Created($"/api/opportunita/{record.Id}", await opportunita.DettaglioAsync(record.Id, ct));
            }
            catch (OpportunitaException ex)
            {
                return Errore.Bad(ex.Message);
            }
        });

        var admin = app.MapGroup("/api/admin/sales").RequireAuthorization(p => p.RequireRole(Ruoli.Admin));
        admin.MapGet("/stati-lead", async (AppDbContext db, CancellationToken ct) => Results.Ok(await db.StatiLead.AsNoTracking().OrderBy(x => x.Ordine).ToListAsync(ct)));
        admin.MapGet("/fasi-opportunita", async (AppDbContext db, CancellationToken ct) => Results.Ok(await db.FasiOpportunita.AsNoTracking().OrderBy(x => x.Ordine).ToListAsync(ct)));
        admin.MapGet("/finalita", async (AppDbContext db, CancellationToken ct) => Results.Ok(await db.FinalitaTrattamenti.AsNoTracking().Where(x => x.Attiva).OrderBy(x => x.Codice).ToListAsync(ct)));
        admin.MapPut("/finalita/{codice}", async (string codice, FinalitaTrattamentoRequest request, AppDbContext db, CancellationToken ct) =>
        {
            if (request.ConservazioneGiorni is < 0 or > 36500) return Errore.Bad("Tempo di conservazione non valido");
            var finalita = await db.FinalitaTrattamenti.FirstOrDefaultAsync(x => x.Codice == codice, ct);
            if (finalita is null) return Errore.NotFound("Finalità inesistente");
            // Per i consensi facoltativi la conferma via email è sempre attiva: il flag non può disattivarla.
            finalita.ConservazioneGiorni = request.ConservazioneGiorni;
            finalita.RichiedeDoubleOptIn = request.RichiedeDoubleOptIn || RegoleConsenso.ConfermaObbligatoria(finalita);
            finalita.Attiva = request.Attiva;
            await db.SaveChangesAsync(ct);
            return Results.Ok(finalita);
        });
        admin.MapGet("/regole-scoring", async (AppDbContext db, CancellationToken ct) => Results.Ok(await db.RegoleScoringLead.AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct)));
        admin.MapPost("/regole-scoring", async (RegolaScoringRequest request, AppDbContext db, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.Nome) || string.IsNullOrWhiteSpace(request.Campo) || request.Punti is < -1000 or > 1000)
                return Errore.Bad("Regola di scoring non valida");
            var rule = new RegolaScoringLead { Nome = request.Nome.Trim(), Campo = request.Campo.Trim(), Operatore = request.Operatore.Trim().ToLowerInvariant(), Valore = request.Valore?.Trim(), Punti = request.Punti, Attiva = request.Attiva };
            db.RegoleScoringLead.Add(rule);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/admin/sales/regole-scoring/{rule.Id}", rule);
        });
        admin.MapPost("/retention/run", async (LeadPrivacyRetentionService retention, CancellationToken ct) => Results.Ok(await retention.AnonimizzaScadutiAsync(ct)));

        admin.MapPost("/leads/{id:int}/anonimizza", async (int id, LeadRecordService leads, AppDbContext db, CancellationToken ct) =>
        {
            var record = await leads.CaricaAsync(id, ct);
            if (record is null) return Errore.NotFound("Lead non trovato");
            var giàAnonimizzato = Anonimo(LeadRecordService.CampiDi(record));
            if (!giàAnonimizzato) { Anonimizza(record, DateTime.UtcNow); await db.SaveChangesAsync(ct); }
            return Results.Ok(new { record.Id, AnonimizzatoIl = LeadRecordService.Data(LeadRecordService.CampiDi(record), "anonimizzatoIl"), giàAnonimizzato });
        });

        admin.MapGet("/consensi", ElencoConsensiAsync);

        // Nome di contratto non legato all'area commerciale; /api/admin/sales/consensi resta alias.
        var privacyAdmin = app.MapGroup("/api/admin").RequireAuthorization(p => p.RequireRole(Ruoli.Admin));
        privacyAdmin.MapGet("/consensi", ElencoConsensiAsync);
        privacyAdmin.MapPost("/consensi", InserisciConsensoManualeAsync);
        privacyAdmin.MapPost("/consensi/revoca", RevocaConsensoAdminAsync);

        admin.MapPost("/consensi/revoca", RevocaConsensoAdminAsync);

        app.MapPost("/api/public/consensi", async (ConsensoPubblicoRequest request, HttpContext http, AppDbContext db, IMailSender mail, AppSettings settings, BlackListService bl, CancellationToken ct) =>
        {
            if (!ConsentiPubblico("consenso", http.Connection.RemoteIpAddress?.ToString() ?? "unknown")) return Results.StatusCode(StatusCodes.Status429TooManyRequests);
            var email = NormalizzaEmail(request.Email);
            if (!FormatoEmail(email)) return Errore.Bad("Email non valida");
            var finalita = await db.FinalitaTrattamenti.FirstOrDefaultAsync(x => x.Codice == request.Finalita && x.Attiva, ct);
            var informativa = await db.VersioniInformativa.FirstOrDefaultAsync(x => x.Numero == request.VersioneInformativa && x.Attiva, ct);
            if (finalita is null || informativa is null) return Errore.Bad("Finalità o informativa non disponibili");
            if (finalita.BaseGiuridica == BaseGiuridica.Consenso && finalita.Obbligatoria && !request.Concesso)
                return Errore.Bad("Il consenso richiesto è necessario per inviare il modulo");
            // Un consenso facoltativo non si attiva da un form anonimo: resta in attesa finché l'interessato conferma dall'email.
            var richiedeDoubleOptIn = RegoleConsenso.RichiedeConferma(finalita) && request.Concesso;
            var consenso = new Consenso
            {
                Soggetto = email, EmailNormalizzata = email, FinalitaTrattamentoId = finalita.Id, VersioneInformativaId = informativa.Id,
                Concesso = request.Concesso && !richiedeDoubleOptIn, RichiestoDoubleOptIn = richiedeDoubleOptIn, RegistratoIl = DateTime.UtcNow, Fonte = "modulo-web", Modulo = request.Modulo?.Trim(),
                SubmissionId = request.SubmissionId?.Trim(), IndirizzoIp = http.Connection.RemoteIpAddress?.ToString(),
                UserAgent = http.Request.Headers.UserAgent.ToString(), Prova = JsonSerializer.Serialize(new { metodo = http.Request.Method, percorso = http.Request.Path.Value }),
            };
            var tokenRevoca = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
            consenso.TokenRevocaHash = HashToken(tokenRevoca);
            consenso.TokenRevocaScadenza = DateTime.UtcNow.AddDays(180);
            string? tokenOptIn = null;
            if (richiedeDoubleOptIn)
            {
                tokenOptIn = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
                consenso.TokenOptInHash = HashToken(tokenOptIn);
                consenso.TokenOptInScadenza = DateTime.UtcNow.AddHours(48);
            }
            db.Consensi.Add(consenso);
            await db.SaveChangesAsync(ct);
            if (tokenOptIn is not null)
            {
                var baseUrl = settings.AppBaseUrl.TrimEnd('/');
                await mail.SendAsync(MailTemplates.ConfermaConsenso(email, $"{baseUrl}/api/public/consensi/opt-in/{tokenOptIn}", $"{baseUrl}/api/public/consensi/{tokenRevoca}/revoca"), ct);
            }
            // Con conferma pendente il token di revoca va solo nell'email: chi ha inviato il modulo non deve poter revocare il consenso altrui quando sarà confermato.
            return Results.Created($"/api/public/consensi/{consenso.Id}", new { consenso.Id, consenso.Concesso, consenso.RichiestoDoubleOptIn, consenso.RegistratoIl, tokenRevoca = richiedeDoubleOptIn ? null : tokenRevoca });
        });

        // I link delle email aprono una pagina (GET) con un bottone: la modifica avviene solo sul POST del form.
        // Il POST con ?form=1 risponde con una pagina; senza il parametro resta il contratto JSON delle integrazioni.
        app.MapGet("/api/public/consensi/opt-in/{token}", (string token, HttpContext http) =>
            PagineConsenso.Pagina(http, StatusCodes.Status200OK, "Conferma il consenso",
                "Confermando, accetti di ricevere le comunicazioni per le quali hai chiesto il consenso.",
                $"/api/public/consensi/opt-in/{Uri.EscapeDataString(token)}?form=1", "Conferma il consenso"));

        app.MapPost("/api/public/consensi/opt-in/{token}", async (string token, HttpContext http, AppDbContext db, BlackListService bl, CancellationToken ct) =>
        {
            var daForm = http.Request.Query.ContainsKey("form");
            var consenso = await db.Consensi.FirstOrDefaultAsync(x => x.TokenOptInHash == HashToken(token) && x.TokenOptInScadenza > DateTime.UtcNow && x.RichiestoDoubleOptIn && !x.Concesso && x.RevocatoIl == null, ct);
            if (consenso is null)
                return daForm
                    ? PagineConsenso.Pagina(http, StatusCodes.Status404NotFound, "Link non valido", "Il link di conferma non è valido o è scaduto. Puoi dare di nuovo il consenso dal modulo.")
                    : Errore.NotFound("Token di conferma non valido o scaduto");
            consenso.Concesso = true; consenso.VerificatoIl = DateTime.UtcNow; consenso.TokenOptInHash = null; consenso.TokenOptInScadenza = null;
            await db.SaveChangesAsync(ct);
            // Solo il consenso appena verificato può superare la proiezione della stessa finalità;
            // nessuna ricerca globale per email deve rimuovere altri scopi o esclusioni business.
            await bl.RimuoviProiezioneGdprCompatibileAsync(consenso, ct);
            return daForm
                ? PagineConsenso.Pagina(http, StatusCodes.Status200OK, "Consenso confermato", "Grazie, abbiamo registrato il tuo consenso.")
                : Results.Ok(new { consenso.Id, consenso.Concesso, consenso.VerificatoIl });
        });

        app.MapGet("/api/public/consensi/{token}/revoca", (string token, HttpContext http) =>
            PagineConsenso.Pagina(http, StatusCodes.Status200OK, "Revoca il consenso",
                "Confermando, revochi il consenso. Per tornare a ricevere le comunicazioni dovrai dare un nuovo consenso.",
                $"/api/public/consensi/{Uri.EscapeDataString(token)}/revoca?form=1", "Revoca il consenso"));

        app.MapPost("/api/public/consensi/{token}/revoca", async (string token, HttpContext http, AppDbContext db, BlackListService bl, CancellationToken ct) =>
        {
            var daForm = http.Request.Query.ContainsKey("form");
            var consenso = await db.Consensi.FirstOrDefaultAsync(x => x.TokenRevocaHash == HashToken(token) && x.TokenRevocaScadenza > DateTime.UtcNow && x.Concesso && x.RevocatoIl == null
                && !db.Consensi.Any(r => r.Id != x.Id && r.EmailNormalizzata == x.EmailNormalizzata
                    && r.FinalitaTrattamentoId == x.FinalitaTrattamentoId && r.RegistratoIl > x.RegistratoIl && r.RevocatoIl != null), ct);
            if (consenso is null)
                return daForm
                    ? PagineConsenso.Pagina(http, StatusCodes.Status404NotFound, "Link non valido", "Il link non è valido, è scaduto o la scelta è già stata registrata.")
                    : Errore.NotFound("Token di revoca non valido o scaduto");
            var ora = DateTime.UtcNow;
            await using var transazione = await db.Database.BeginTransactionAsync(ct);
            // Il consenso originale è immutabile: la revoca è un nuovo evento append-only,
            // con una finalità precisa e una nuova chiave primaria.
            var eventoRevoca = new Consenso
            {
                Soggetto = consenso.Soggetto, EmailNormalizzata = consenso.EmailNormalizzata,
                FinalitaTrattamentoId = consenso.FinalitaTrattamentoId, VersioneInformativaId = consenso.VersioneInformativaId,
                Concesso = true, RevocatoIl = ora, VerificatoIl = consenso.VerificatoIl ?? ora,
                RegistratoIl = ora, Fonte = "unsubscribe", Prova = "revoca tramite token",
            };
            db.Consensi.Add(eventoRevoca);
            await db.SaveChangesAsync(ct);
            await bl.ProiettaGdprAsync(LivelloBlackList.Contatto, consenso.EmailNormalizzata!, OrigineBlackList.RevocaConsenso, consenso: eventoRevoca, ct: ct);
            await transazione.CommitAsync(ct);
            return daForm
                ? PagineConsenso.Pagina(http, StatusCodes.Status200OK, "Consenso revocato", "Abbiamo registrato la revoca del consenso.")
                : Results.NoContent();
        });

        app.MapPost("/api/public/privacy-requests", async (RichiestaInteressatoRequest request, HttpContext http, AppDbContext db, CancellationToken ct) =>
        {
            if (!ConsentiPubblico("privacy", http.Connection.RemoteIpAddress?.ToString() ?? "unknown")) return Results.StatusCode(StatusCodes.Status429TooManyRequests);
            var email = NormalizzaEmail(request.Email);
            if (!FormatoEmail(email)) return Errore.Bad("Email non valida");
            var richiesta = new RichiestaInteressato { Email = email, Soggetto = email, Tipo = request.Tipo, Descrizione = request.Descrizione?.Trim(), Scadenza = DateTime.UtcNow.AddDays(30) };
            db.RichiesteInteressati.Add(richiesta);
            await db.SaveChangesAsync(ct);
            return Results.Accepted($"/api/admin/richieste-interessati/{richiesta.Id}", new { requestId = richiesta.Id, stato = richiesta.Stato.ToString(), scadenza = richiesta.Scadenza });
        });

        // Form pubblico per l'interessato, linkato dall'informativa. Scrive la stessa richiesta del JSON qui sopra.
        app.MapGet("/api/public/privacy-requests/modulo", (HttpContext http) =>
            PagineConsenso.Documento(http, StatusCodes.Status200OK, "Richiesta sui tuoi dati", ModuloRichiestaPrivacy()));

        app.MapPost("/api/public/privacy-requests/modulo", async (HttpRequest req, HttpContext http, AppDbContext db, CancellationToken ct) =>
        {
            if (!ConsentiPubblico("privacy", http.Connection.RemoteIpAddress?.ToString() ?? "unknown"))
                return PagineConsenso.Pagina(http, StatusCodes.Status429TooManyRequests, "Troppe richieste", "Riprova tra qualche minuto.");
            var campi = await req.ReadFormAsync(ct);
            var email = NormalizzaEmail(campi["email"].ToString());
            if (!FormatoEmail(email))
                return PagineConsenso.Pagina(http, StatusCodes.Status400BadRequest, "Email non valida", "Controlla l'indirizzo email e riprova.");
            if (!Enum.TryParse<TipoRichiestaInteressato>(campi["tipo"].ToString(), ignoreCase: false, out var tipo))
                return PagineConsenso.Pagina(http, StatusCodes.Status400BadRequest, "Richiesta non valida", "Scegli il tipo di richiesta e riprova.");
            var descrizione = Pulisci(campi["descrizione"].ToString());
            if (descrizione is { Length: > 2000 }) descrizione = descrizione[..2000];
            var richiesta = new RichiestaInteressato { Email = email, Soggetto = email, Tipo = tipo, Descrizione = descrizione, Scadenza = DateTime.UtcNow.AddDays(30) };
            db.RichiesteInteressati.Add(richiesta);
            await db.SaveChangesAsync(ct);
            return PagineConsenso.Pagina(http, StatusCodes.Status200OK, "Richiesta ricevuta",
                "Abbiamo registrato la tua richiesta. Ti risponderemo entro 30 giorni.");
        });

        admin.MapGet("/richieste-interessati", async (AppDbContext db, CancellationToken ct) => Results.Ok(await db.RichiesteInteressati.AsNoTracking().OrderByDescending(x => x.CreatedAt).Take(1000).ToListAsync(ct)));
        admin.MapPost("/richieste-interessati/{id:int}/verifica", async (int id, VerificaRichiestaInteressatoRequest request, AppDbContext db, CancellationToken ct) =>
        {
            var richiesta = await db.RichiesteInteressati.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (richiesta is null) return Errore.NotFound();
            if (richiesta.EvasaIl is not null) return Errore.Conflict("Richiesta già evasa");
            if (string.IsNullOrWhiteSpace(request.Prova)) return Errore.Bad("La prova di verifica è obbligatoria");
            richiesta.Stato = StatoRichiestaInteressato.InVerifica;
            richiesta.Esito = $"Identità verificata: {request.Prova.Trim()}";
            await db.SaveChangesAsync(ct);
            return Results.Ok(richiesta);
        });
        admin.MapPost("/richieste-interessati/{id:int}/evadi", async (int id, string? esito, AppDbContext db, HttpContext ctx, BlackListService bl, EntitaService entita, LeadRecordService leads, CancellationToken ct) =>
        {
            var richiesta = await db.RichiesteInteressati.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (richiesta is null) return Errore.NotFound();
            if (richiesta.EvasaIl is not null) return Results.Ok(richiesta);
            if (richiesta.Stato != StatoRichiestaInteressato.InVerifica)
                return Errore.Conflict("La richiesta deve essere verificata prima dell'evasione");
            var email = NormalizzaEmail(richiesta.Email ?? richiesta.Soggetto);
            await using var transazione = await db.Database.BeginTransactionAsync(ct);
            var ora = DateTime.UtcNow;
            if (richiesta.Tipo == TipoRichiestaInteressato.Cancellazione && FormatoEmail(email))
            {
                // La proiezione viene creata prima di rimuovere la chiave in chiaro.
                await bl.ProiettaGdprAsync(LivelloBlackList.Contatto, email, OrigineBlackList.CancellazioneGdpr,
                    richiestaId: richiesta.Id, ct: ct);
                var contatto = await db.Contatti.FirstOrDefaultAsync(x => x.Email == email, ct);
                if (contatto is not null) await entita.CancellaGdprAsync(contatto, ct);
                // I lead sono record dell'oggetto di sistema: si anonimizzano quelli con quell'email e non ancora anonimi.
                var oggettoId = await leads.OggettoIdAsync(ct);
                var daAnonimizzare = (await db.RecordOggetto.Where(x => x.OggettoCustomId == oggettoId).ToListAsync(ct))
                    .Where(r => LeadRecordService.Testo(LeadRecordService.CampiDi(r), "email") == email && !Anonimo(LeadRecordService.CampiDi(r)));
                foreach (var record in daAnonimizzare) Anonimizza(record, ora);
            }
            else if (richiesta.Tipo == TipoRichiestaInteressato.Opposizione && FormatoEmail(email))
            {
                await bl.AggiungiOptOutAsync(email, OrigineBlackList.RichiestaInteressato, richiesta.Id, ct);
            }
            richiesta.Stato = StatoRichiestaInteressato.Evasa; richiesta.Esito = esito?.Trim() ?? richiesta.Esito;
            richiesta.EvasaIl = ora; richiesta.EvasaDa = ctx.User.Id();
            await db.SaveChangesAsync(ct);
            await transazione.CommitAsync(ct);
            return Results.Ok(richiesta);
        });
    }

    private static async Task<IResult> ElencoConsensiAsync(string? email, string? finalita, string? stato, AppDbContext db, CancellationToken ct)
    {
        var q = db.Consensi.AsNoTracking().Include(x => x.FinalitaTrattamento).Include(x => x.VersioneInformativa).AsQueryable();
        if (!string.IsNullOrWhiteSpace(email)) q = q.Where(x => x.EmailNormalizzata == NormalizzaEmail(email));
        if (!string.IsNullOrWhiteSpace(finalita)) q = q.Where(x => x.FinalitaTrattamento!.Codice == finalita);
        switch (stato?.ToLowerInvariant())
        {
            case "attivo": q = q.Where(x => x.Concesso && x.RevocatoIl == null); break;
            case "revocato": q = q.Where(x => x.RevocatoIl != null); break;
            case "pending": q = q.Where(x => x.RichiestoDoubleOptIn && x.VerificatoIl == null && x.RevocatoIl == null); break;
            case "negato": q = q.Where(x => !x.Concesso && !x.RichiestoDoubleOptIn); break;
        }
        var consensi = await q.OrderByDescending(x => x.RegistratoIl).Take(1000).ToListAsync(ct);
        var ids = consensi.Select(x => x.Id).ToArray();
        var proiezioni = await db.EsclusioniGdpr.AsNoTracking().Where(x => x.ConsensoId != null && ids.Contains(x.ConsensoId.Value))
            .Select(x => new { x.ConsensoId, x.ScadeIl, x.GenerataIl, x.RimossaIl, x.FinalitaTrattamentoId }).ToListAsync(ct);
        return Results.Ok(consensi.Select(x => new
        {
            x.Id, x.Soggetto, x.EmailNormalizzata, x.Concesso, x.RegistratoIl, x.RevocatoIl, x.VerificatoIl, x.Fonte, x.Modulo,
            finalita = x.FinalitaTrattamento!.Codice, informativa = x.VersioneInformativa!.Numero, x.SubmissionId,
            proiezioni = proiezioni.Where(p => p.ConsensoId == x.Id).Select(p => new { p.ScadeIl, p.GenerataIl, p.RimossaIl, p.FinalitaTrattamentoId }),
        }));
    }

    private static async Task<IResult> InserisciConsensoManualeAsync(ConsensoAdminRequest request, HttpContext ctx, AppDbContext db,
        BlackListService bl, CancellationToken ct)
    {
        var email = NormalizzaEmail(request.Soggetto);
        if (!FormatoEmail(email)) return Errore.Bad("Email non valida");
        var finalita = await db.FinalitaTrattamenti.FirstOrDefaultAsync(x => x.Codice == request.Finalita && x.Attiva, ct);
        var informativa = await db.VersioniInformativa.FirstOrDefaultAsync(x => x.Numero == request.VersioneInformativa && x.Attiva, ct);
        if (finalita is null || informativa is null) return Errore.Bad("Finalità o informativa non disponibili");
        var ora = DateTime.UtcNow;
        var consenso = new Consenso
        {
            Soggetto = email, EmailNormalizzata = email, FinalitaTrattamentoId = finalita.Id, VersioneInformativaId = informativa.Id,
            Concesso = request.Concesso, VerificatoIl = request.Concesso ? ora : null, RegistratoIl = ora, Fonte = "manuale",
            Prova = JsonSerializer.Serialize(new { richiesta = request.Prova, operatore = ctx.User.Id() }),
        };
        db.Consensi.Add(consenso);
        await db.SaveChangesAsync(ct);
        if (consenso.Concesso) await bl.RimuoviProiezioneGdprCompatibileAsync(consenso, ct);
        else await bl.ProiettaGdprAsync(LivelloBlackList.Contatto, email, OrigineBlackList.Manuale, consenso: consenso, ct: ct);
        return Results.Created($"/api/admin/consensi/{consenso.Id}", new { consenso.Id, consenso.Concesso, consenso.VerificatoIl, consenso.RegistratoIl });
    }

    private static async Task<IResult> RevocaConsensoAdminAsync(RevocaConsensoRequest request, AppDbContext db, BlackListService bl, CancellationToken ct)
    {
        var soggetto = NormalizzaEmail(request.Soggetto);
        if (!FormatoEmail(soggetto)) return Errore.Bad("Email non valida");
        var finalita = await db.FinalitaTrattamenti.FirstOrDefaultAsync(x => x.Codice == request.Finalita && x.Attiva, ct);
        var informativa = await db.VersioniInformativa.Where(x => x.Attiva).OrderByDescending(x => x.PubblicataIl).FirstOrDefaultAsync(ct);
        if (finalita is null) return Errore.NotFound("Finalità inesistente");
        if (informativa is null) return Errore.Bad("Nessuna informativa attiva disponibile");
        var attivi = await db.Consensi.AsNoTracking().Where(x => x.Soggetto == soggetto && x.FinalitaTrattamentoId == finalita.Id && x.Concesso && x.RevocatoIl == null).CountAsync(ct);
        var ora = DateTime.UtcNow;
        await using var transazione = await db.Database.BeginTransactionAsync(ct);
        // Anche la revoca amministrativa è un evento append-only: non modifica le prove già registrate.
        var eventoRevoca = new Consenso
        {
            Soggetto = soggetto, EmailNormalizzata = soggetto, FinalitaTrattamentoId = finalita.Id, VersioneInformativaId = informativa.Id,
            Concesso = true, RevocatoIl = ora, VerificatoIl = ora, RegistratoIl = ora, Fonte = "manuale", Prova = "revoca amministrativa",
        };
        db.Consensi.Add(eventoRevoca);
        await db.SaveChangesAsync(ct);
        await bl.ProiettaGdprAsync(LivelloBlackList.Contatto, soggetto, OrigineBlackList.RevocaConsenso, consenso: eventoRevoca, ct: ct);
        await transazione.CommitAsync(ct);
        return Results.Ok(new { revocati = attivi, revocatoIl = ora });
    }

    private static Dictionary<string, string[]> Valida(LeadRequest r)
    {
        var e = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(r.Nome) && string.IsNullOrWhiteSpace(r.Email)) e["nome"] = ["Indica almeno nome o email"];
        if (r.Email is { Length: > 254 } || (r.Email is not null && !FormatoEmail(NormalizzaEmail(r.Email)))) e["email"] = ["Email non valida"];
        return e;
    }

    /// <summary>Campi di sistema del record lead: tutto il resto è un campo personalizzato.</summary>
    private static readonly HashSet<string> CampiCore = new(StringComparer.OrdinalIgnoreCase)
    {
        "name", "nome", "cognome", "email", "telefono", "aziendaDichiarata", "fonte", "moduloWeb", "punteggio",
        "motivazionePunteggio", "avvisoBlackList", "submissionId", "payloadOriginale", "stato", "convertitoIl", "convertitoDa", "anonimizzatoIl",
    };

    /// <summary>Campi che restano dopo l'anonimizzazione: non contengono dati personali.</summary>
    private static readonly HashSet<string> CampiNonPersonali = new(StringComparer.OrdinalIgnoreCase)
    {
        "fonte", "moduloWeb", "punteggio", "motivazionePunteggio", "avvisoBlackList", "stato", "convertitoIl", "convertitoDa",
    };

    private sealed record CollegamentiLead(int? AziendaId, int? ContattoId, int? OpportunitaId);

    private static string CrmKey(int id) => $"L-{id:D6}";

    private static bool Anonimo(Dictionary<string, JsonElement> campi) => LeadRecordService.Testo(campi, "anonimizzatoIl") is not null;

    private static int PunteggioDi(Dictionary<string, JsonElement> campi) =>
        campi.TryGetValue("punteggio", out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var punti) ? punti : 0;

    private static bool CorrispondeA(RecordOggetto record, Dictionary<string, JsonElement> campi, string testo) =>
        new[]
        {
            LeadRecordService.Testo(campi, "nome"), LeadRecordService.Testo(campi, "cognome"), LeadRecordService.Testo(campi, "email"),
            LeadRecordService.Testo(campi, "aziendaDichiarata"), CrmKey(record.Id),
        }.Any(x => x?.Contains(testo, StringComparison.OrdinalIgnoreCase) == true);

    private static async Task<StatoLead?> StatoDelRecordAsync(LeadRecordService leads, RecordOggetto record, CancellationToken ct) =>
        LeadRecordService.Testo(LeadRecordService.CampiDi(record), "stato") is { } nome ? await leads.StatoDaNomeAsync(nome, ct) : null;

    private static StatoLead? StatoDi(IEnumerable<StatoLead> stati, Dictionary<string, JsonElement> campi) =>
        LeadRecordService.Testo(campi, "stato") is { } nome ? stati.FirstOrDefault(x => x.Nome == nome) : null;

    /// <summary>Id di Azienda, Contatto e Opportunità di ogni lead, dalle relazioni tra oggetti (non dalle colonne).</summary>
    private static async Task<Dictionary<int, CollegamentiLead>> CollegamentiAsync(AppDbContext db, LeadRecordService leads, IReadOnlyCollection<int> ids, CancellationToken ct)
    {
        var risultato = ids.ToDictionary(id => id, _ => new CollegamentiLead(null, null, null));
        if (ids.Count == 0) return risultato;
        var oggettoId = await leads.OggettoIdAsync(ct);
        var definizioni = await db.DefinizioniRelazione.AsNoTracking()
            .Where(x => x.SorgenteTipo == "oggetto" && x.SorgenteOggettoId == oggettoId && x.Attiva).ToListAsync(ct);
        var chiavi = definizioni.Where(x => x.Chiave is LeadRecordService.RelAzienda or LeadRecordService.RelContatto or LeadRecordService.RelOpportunita)
            .ToDictionary(x => x.Id, x => x.Chiave);
        var idList = ids.ToList();
        var collegamenti = await db.RelazioniOggetto.AsNoTracking()
            .Where(x => x.SorgenteRecordId != null && idList.Contains(x.SorgenteRecordId.Value)).ToListAsync(ct);
        foreach (var link in collegamenti.Where(x => chiavi.ContainsKey(x.DefinizioneRelazioneId)))
        {
            var id = link.SorgenteRecordId!.Value;
            var c = risultato[id];
            risultato[id] = chiavi[link.DefinizioneRelazioneId] switch
            {
                LeadRecordService.RelAzienda => c with { AziendaId = link.DestinazioneAziendaId },
                LeadRecordService.RelContatto => c with { ContattoId = link.DestinazioneContattoId },
                _ => c with { OpportunitaId = link.DestinazioneRecordId },
            };
        }
        return risultato;
    }

    /// <summary>Chiavi dei campi personalizzati attivi dell'oggetto lead.</summary>
    private static async Task<string[]> PersonalizzatiAttiviAsync(AppDbContext db, LeadRecordService leads, CancellationToken ct)
    {
        var oggettoId = await leads.OggettoIdAsync(ct);
        var chiavi = await db.CampiOggetto.AsNoTracking().Where(x => x.OggettoCustomId == oggettoId && x.Attivo).Select(x => x.Chiave).ToListAsync(ct);
        return chiavi.Where(x => !CampiCore.Contains(x)).ToArray();
    }

    /// <summary>I campi del record per creazione e modifica. Con campi personalizzati in input, quelli attivi non inviati si svuotano.</summary>
    private static Dictionary<string, object?> CampiScrittura(LeadRequest r, Dictionary<string, JsonElement> precedenti, IEnumerable<string> daSvuotare)
    {
        var nome = Pulisci(r.Nome);
        var cognome = Pulisci(r.Cognome);
        var email = r.Email is null ? null : NormalizzaEmail(r.Email);
        var campi = new Dictionary<string, object?>();
        foreach (var chiave in daSvuotare) campi[chiave] = null;
        foreach (var (chiave, valore) in r.Campi ?? new Dictionary<string, string?>())
            if (!CampiCore.Contains(chiave)) campi[chiave] = valore;
        campi["name"] = LeadRecordService.TitoloDi(nome, cognome, email);
        campi["nome"] = nome;
        campi["cognome"] = cognome;
        campi["email"] = email;
        campi["telefono"] = Pulisci(r.Telefono);
        campi["aziendaDichiarata"] = Pulisci(r.Azienda);
        campi["fonte"] = Pulisci(r.Fonte) ?? LeadRecordService.Testo(precedenti, "fonte");
        return campi;
    }

    /// <summary>Rimuove i dati personali dal record (GDPR): la struttura resta per l'audit.</summary>
    private static void Anonimizza(RecordOggetto record, DateTime ora)
    {
        var conservati = LeadRecordService.CampiDi(record).Where(x => CampiNonPersonali.Contains(x.Key))
            .ToDictionary(x => x.Key, x => x.Value);
        conservati["anonimizzatoIl"] = JsonSerializer.SerializeToElement(ora);
        record.CustomFields = JsonSerializer.Serialize(conservati);
        record.Titolo = "Lead anonimizzato";
    }

    /// <summary>Il lead nella forma che le schermate già leggono. «campi» è il JSON dei soli campi personalizzati, come prima.</summary>
    private static object Dettaglio(RecordOggetto record, StatoLead? stato, CollegamentiLead collegamenti)
    {
        var c = LeadRecordService.CampiDi(record);
        return new
        {
            record.Id, CrmKey = CrmKey(record.Id), record.Version,
            Nome = LeadRecordService.Testo(c, "nome"), Cognome = LeadRecordService.Testo(c, "cognome"),
            Email = LeadRecordService.Testo(c, "email"), Telefono = LeadRecordService.Testo(c, "telefono"),
            azienda = LeadRecordService.Testo(c, "aziendaDichiarata"), Fonte = LeadRecordService.Testo(c, "fonte"),
            ModuloWeb = LeadRecordService.Testo(c, "moduloWeb"), Punteggio = PunteggioDi(c),
            MotivazionePunteggio = LeadRecordService.Testo(c, "motivazionePunteggio"),
            collegamenti.AziendaId, collegamenti.ContattoId, collegamenti.OpportunitaId,
            ConvertitoIl = LeadRecordService.Data(c, "convertitoIl"), AnonimizzatoIl = LeadRecordService.Data(c, "anonimizzatoIl"),
            stato = stato is null ? null : new { stato.Codice, stato.Nome, stato.Chiuso, stato.Convertito },
            campi = CampiPersonalizzati(c),
        };
    }

    private static string CampiPersonalizzati(Dictionary<string, JsonElement> campi) =>
        JsonSerializer.Serialize(campi.Where(x => !CampiCore.Contains(x.Key)).ToDictionary(x => x.Key, x => x.Value));

    private static Task<FaseOpportunita?> DefaultFaseAsync(AppDbContext db, CancellationToken ct) => db.FasiOpportunita.Where(x => x.Attiva && !x.Chiusa).OrderBy(x => x.Ordine).FirstOrDefaultAsync(ct);
    private static string? Pulisci(string? value) => string.IsNullOrWhiteSpace(value) ? null : string.Join(' ', value.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    private static string NormalizzaEmail(string value) => value.Trim().ToLowerInvariant();
    internal static bool FormatoEmail(string value) => value.Length <= 254 && value.Contains('@') && value.IndexOf('@') > 0 && value.LastIndexOf('.') > value.IndexOf('@') + 1;
    private static string HashToken(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token.Trim())));

    private static string ModuloRichiestaPrivacy()
    {
        var tipi = new (string Codice, string Etichetta)[]
        {
            ("Accesso", "Vedere i dati che ho su di voi"),
            ("Rettifica", "Correggere i miei dati"),
            ("Cancellazione", "Cancellare i miei dati"),
            ("Limitazione", "Limitare il trattamento dei miei dati"),
            ("Opposizione", "Oppormi al trattamento dei miei dati"),
            ("Portabilita", "Ricevere i miei dati in formato leggibile da una macchina"),
        };
        return "<form method=post action=\"/api/public/privacy-requests/modulo\">"
            + "<label for=email>Email</label><input id=email name=email type=email required autocomplete=email>"
            + "<label for=tipo>Cosa vuoi fare</label><select id=tipo name=tipo required>"
            + string.Concat(tipi.Select(t => $"<option value=\"{t.Codice}\">{t.Etichetta}</option>"))
            + "</select><label for=descrizione>Dettagli (facoltativi)</label><textarea id=descrizione name=descrizione rows=4 maxlength=2000></textarea>"
            + "<button type=submit>Invia la richiesta</button></form>";
    }

    private static bool ConsentiPubblico(string tipo, string chiave)
    {
        var id = tipo + ":" + chiave;
        var now = DateTime.UtcNow;
        while (true)
        {
            var current = PublicRequests.GetOrAdd(id, _ => (now, 0));
            if (now - current.Started > TimeSpan.FromHours(1))
            {
                if (PublicRequests.TryUpdate(id, (now, 1), current)) return true;
                continue;
            }
            if (current.Count >= 30) return false;
            if (PublicRequests.TryUpdate(id, (current.Started, current.Count + 1), current)) return true;
        }
    }
}
