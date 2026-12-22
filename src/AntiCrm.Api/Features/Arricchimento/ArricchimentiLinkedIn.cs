using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Admin;
using AntiCrm.Api.Features.Entita;
using AntiCrm.Api.Features.Feed;
using AntiCrm.Api.Infrastructure;
using AntiCrm.Enrichment.Company;
using AntiCrm.Enrichment.Email;
using AntiCrm.Enrichment.Http;
using AntiCrm.Enrichment.LinkedIn;
using AntiCrm.Enrichment.Text;
using AntiCrm.Enrichment.Web;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Arricchimento;

/// <summary>
/// Una sessione LinkedIn per cookie personale: ogni utente usa il proprio account (Setup › LinkedIn).
/// Le sessioni restano in cache per utente e cookie, con ricreazione al cambio e un tetto per non accumularle all'infinito.
/// Un semaforo per cookie (supera il gate unico): sullo stesso account resta una richiesta alla
/// volta, account diversi lavorano in parallelo. I semafori sopravvivono all'espulsione della sessione dalla cache, così
/// una sessione ricreata per lo stesso cookie non apre una seconda richiesta in parallelo.
/// </summary>
public sealed class LinkedInServizio(Func<string, ILinkedInHttp>? apriSessione = null,
    TimeSpan? attesaMin = null, TimeSpan? attesaMax = null, CodaLogSistema? codaLog = null, ILinkedInCacheStore? cache = null, IConsumiLinkedIn? consumi = null) : IDisposable
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly Dictionary<string, SemaphoreSlim> _gate = [];
    private readonly Dictionary<string, (ILinkedInHttp Http, LinkedInSession Session)> _sessioni = [];
    private readonly Func<string, ILinkedInHttp> _apriSessione = apriSessione ?? (cookie => new CurlLinkedInHttp(cookie));
    private const int SessioniMassime = 8;

    public sealed record Strumenti(LinkedInSession Session, CompanyResolver Resolver, People People, PersonFinder Persone);

    /// <summary>
    /// La sessione per il cookie personale dell'utente: una sessione per utente e cookie, in cache.
    /// Serve sia agli arricchimenti sia alla prova di connessione in Impostazioni › Diagnostica.
    /// </summary>
    public async Task<LinkedInSession> SessioneAsync(string? utenteId, ImpostazioniArricchimento imp, CancellationToken ct)
    {
        var cookie = await imp.CookieLinkedInAsync(utenteId, ct)
            ?? throw new ArricchimentoException(TipoErrore.BloccoRisorsa, (await imp.MotivoCookieMancanteAsync(utenteId, ct))!);
        var chiave = $"{utenteId}\u0000{cookie}";
        await _lock.WaitAsync(ct);
        try
        {
            if (!_sessioni.TryGetValue(chiave, out var sessione))
            {
                if (!_gate.TryGetValue(cookie, out var gate)) _gate[cookie] = gate = new SemaphoreSlim(1, 1);
                var http = _apriSessione(cookie);
                var conteggio = consumi is not null && utenteId is not null
                    ? (Func<string, CancellationToken, Task>)((tipo, token) => consumi.RegistraAsync(utenteId, tipo, token))
                    : null;
                sessione = (http, new LinkedInSession(http, attesaMin, attesaMax, gate: gate, cacheStore: cache)
                {
                    ErroreRichiesta = RegistraErrore,
                    RichiestaFatta = conteggio,
                });
                if (_sessioni.Count >= SessioniMassime)
                {
                    var vecchia = _sessioni.Keys.First();
                    if (_sessioni.Remove(vecchia, out var daButtare)) (daButtare.Http as IDisposable)?.Dispose();
                }
                _sessioni[chiave] = sessione;
            }
            return sessione.Session;
        }
        finally { _lock.Release(); }
    }

    /// <summary>
    /// Salva il li_at rinnovato da LinkedIn nelle sessioni dell'utente. Va chiamato a fine elemento, anche in caso di
    /// errore. Una scrittura alla volta: il semaforo della cache la serializza anche fra job paralleli dello stesso utente. Dopo il
    /// salvataggio la sessione resta in cache sotto il nuovo cookie, con lo stesso semaforo, così il job successivo la riusa.
    /// Mai un errore verso il chiamante: il job non deve fallire per questo. Il valore del cookie non va nei log.
    /// </summary>
    public async Task SalvaCookieRuotatoAsync(string? utenteId, ImpostazioniArricchimento imp, CancellationToken ct)
    {
        if (utenteId is not { Length: > 0 }) return;
        try
        {
            await _lock.WaitAsync(ct);
            try
            {
                var prefisso = $"{utenteId}\u0000";
                foreach (var chiave in _sessioni.Keys.Where(k => k.StartsWith(prefisso, StringComparison.Ordinal)).ToList())
                {
                    var (http, session) = _sessioni[chiave];
                    var vecchio = chiave[prefisso.Length..];
                    var nuovo = http.LiAtCorrente;
                    if (string.IsNullOrWhiteSpace(nuovo) || nuovo == vecchio) continue;
                    if (!await imp.SalvaCookieRuotatoAsync(utenteId, vecchio, nuovo, http.LiAtScadeIl, ct)) continue;
                    _sessioni.Remove(chiave);
                    var chiaveNuova = $"{prefisso}{nuovo}";
                    if (_gate.TryGetValue(vecchio, out var gate)) _gate[nuovo] = gate;
                    if (_sessioni.TryGetValue(chiaveNuova, out var doppia)) (doppia.Http as IDisposable)?.Dispose();
                    _sessioni[chiaveNuova] = (http, session);
                }
            }
            finally { _lock.Release(); }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Solo il tipo dell'errore, mai il suo testo: potrebbe contenere il cookie.
            codaLog?.Accoda(new NuovoLogSistema(DateTime.UtcNow, "Avviso", "linkedin.cookie-non-salvato", "LinkedIn",
                $"Il cookie LinkedIn rinnovato non è stato salvato ({ex.GetType().Name})."));
        }
    }

    /// <summary>
    /// Ogni richiesta LinkedIn non riuscita va nel log di sistema, anche quando chi la fa la tollera e passa a un'alternativa:
    /// altrimenti un errore sistematico (es. una ricerca che LinkedIn rifiuta sempre) resta invisibile.
    /// </summary>
    private void RegistraErrore(string url, int status, string messaggio) =>
        codaLog?.Accoda(new NuovoLogSistema(DateTime.UtcNow, "Avviso", status > 0 ? $"linkedin.http-{status}" : "linkedin.rete", "LinkedIn",
            messaggio.Length > 4000 ? messaggio[..4000] : messaggio, Dettagli: url.Length > 2000 ? url[..2000] : url));

    public async Task<Strumenti> StrumentiAsync(ContestoItem ctx, CancellationToken ct)
    {
        var imp = ctx.Services.GetRequiredService<ImpostazioniArricchimento>();
        var session = await SessioneAsync(ctx.Job.UtenteId, imp, ct);
        var resolver = new CompanyResolver(session);
        return new Strumenti(session, resolver, new People(session, resolver), new PersonFinder(session, resolver));
    }

    /// <summary>Traduce gli errori LinkedIn nella tassonomia dei job: blocco/auth → pausa, 404 → saltato.</summary>
    public static async Task<T> EseguiAsync<T>(Func<Task<T>> f)
    {
        try { return await f(); }
        catch (LinkedInBlockedException ex) { throw new ArricchimentoException(TipoErrore.BloccoRisorsa, ex.Message, ex); }
        catch (LinkedInAuthException ex) { throw new ArricchimentoException(TipoErrore.BloccoRisorsa, "Cookie LinkedIn scaduto o non valido: aggiornalo in Setup › LinkedIn. " + ex.Message, ex); }
        catch (LinkedInNotFoundException ex) { throw new ArricchimentoException(TipoErrore.NonTrovato, ex.Message, ex); }
        catch (LinkedInException ex) { throw new ArricchimentoException(TipoErrore.Transitorio, ex.Message, ex); }
    }

    /// <summary>Disponibilità per l'utente corrente, o per l'utente indicato quando non c'è una richiesta HTTP.</summary>
    public static async Task<string?> CookieMancanteAsync(IServiceProvider sp, CancellationToken ct, string? utenteId = null)
    {
        await using var scope = sp.CreateAsyncScope();
        var http = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>().HttpContext;
        var utente = utenteId ?? (http?.User.Identity?.IsAuthenticated == true ? http.User.Id() : null);
        return await scope.ServiceProvider.GetRequiredService<ImpostazioniArricchimento>().MotivoCookieMancanteAsync(utente, ct);
    }

    public void Dispose()
    {
        foreach (var (http, _) in _sessioni.Values) (http as IDisposable)?.Dispose();
        _sessioni.Clear();
    }
}

internal static class AiutiAzienda
{
    public static async Task<Azienda> AziendaAsync(ContestoItem ctx, int id, CancellationToken ct) =>
        await ctx.Db.Aziende.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id, ct)
        ?? throw new ArricchimentoException(TipoErrore.NonTrovato, "Azienda inesistente");

    public static Task<string?> LinkedInAziendaAsync(ContestoItem ctx, int id, CancellationToken ct) =>
        AziendaAsync(ctx, id, ct).ContinueWith(t => t.Result.LinkedInAzienda, CancellationToken.None, TaskContinuationOptions.RunContinuationsAsynchronously, TaskScheduler.Default);

    public static string? LinkedInAzienda(ContestoItem ctx, Azienda a) => a.LinkedInAzienda;
}

/// <summary>linkedin.cerca-contatto: trova il profilo da nome + azienda e propone l'aggancio.</summary>
public sealed class CercaContattoLinkedIn(LinkedInServizio li, WebSearch search) : IArricchimento
{
    public string Tipo => "linkedin.cerca-contatto";
    public EntitaTipo Entita => EntitaTipo.Contatto;
    public string Nome => "Cerca su LinkedIn";
    public string Descrizione => "Cerca il profilo con nome e azienda, prima con la ricerca web e poi su LinkedIn (tra i dipendenti attuali, se la pagina aziendale è nota), e propone l'aggancio.";
    public string Risorsa => Risorse.LinkedIn;
    public double SecondiStimati => 12;
    public Task<string?> NonDisponibileAsync(IServiceProvider sp, CancellationToken ct) => LinkedInServizio.CookieMancanteAsync(sp, ct);

    public async Task<EsitoArricchimento> EseguiAsync(ContestoItem ctx, CancellationToken ct)
    {
        var c = await ctx.Db.Contatti.AsNoTracking().FirstOrDefaultAsync(x => x.Id == ctx.EntitaId, ct)
            ?? throw new ArricchimentoException(TipoErrore.NonTrovato, "Contatto inesistente");
        if (c.LinkedInAgganciatoIl is not null) return EsitoArricchimento.Saltato("Già agganciato a LinkedIn", EsitiItem.GiaAggiornato);
        if (c.Nome.Contains('@')) return EsitoArricchimento.Saltato("Il contatto non ha un nome di persona", EsitiItem.PrerequisitoMancante);
        var a = await AiutiAzienda.AziendaAsync(ctx, c.AziendaId, ct);

        // Profilo già noto dal file: basta confermarlo come aggancio.
        if (PersonFinder.ProfileIdDaUrl(c.LinkedIn) is { } pid)
        {
            var e = new EsitoArricchimento { Riepilogo = "Profilo già presente nei dati: proposto l'aggancio", Codice = EsitiItem.Elaborato };
            e.Proposte.Add(new PropostaNuova(CampiSpeciali.AggancioLinkedIn,
                JsonSerializer.Serialize(new AggancioLinkedIn(PersonFinder.NormalizzaUrlProfilo(c.LinkedIn!), pid, null, null, c.NomeCompleto), ProposteService.Json),
                90, "URL del profilo già presente nel record"));
            return e;
        }

        var s = await li.StrumentiAsync(ctx, ct);
        var candidati = await LinkedInServizio.EseguiAsync(() => s.Persone.SearchPersonAsync(c.NomeCompleto, a.RagioneSociale, a.LinkedInAzienda, ct,
            RicercaWebProfili.Da(search)));
        var esito = new EsitoArricchimento
        {
            Grezzo = candidati.Take(10).Select(x => new { x.Persona.Name, x.Persona.Role, x.Persona.LinkedInUrl, x.Persona.Location, x.Punteggio, x.Motivi }),
        };
        var best = candidati.FirstOrDefault();
        if (best is null || best.Punteggio < 50)
        {
            esito.Codice = candidati.Count == 0 ? EsitiItem.NonTrovato : EsitiItem.DatoIncerto;
            esito.Riepilogo = "Nessun profilo plausibile";
            esito.Anomalia = candidati.Count == 0 ? "Nessun profilo trovato su LinkedIn" : $"Nessun profilo abbastanza simile (il migliore: {best!.Persona.Name}, {best.Punteggio}/100)";
            return esito;
        }
        esito.Codice = EsitiItem.Elaborato;
        esito.Riepilogo = $"{best.Persona.Name} · {best.Persona.Role} ({best.Punteggio}/100)";
        var altri = string.Join("; ", candidati.Skip(1).Take(3).Select(x => $"{x.Persona.Name} ({x.Punteggio})"));
        esito.Proposte.Add(new PropostaNuova(CampiSpeciali.AggancioLinkedIn,
            JsonSerializer.Serialize(new AggancioLinkedIn(PersonFinder.NormalizzaUrlProfilo(best.Persona.LinkedInUrl), PersonFinder.ProfileIdDaUrl(best.Persona.LinkedInUrl),
                best.Persona.Role, best.Persona.Location, best.Persona.Name), ProposteService.Json),
            best.Punteggio, $"{string.Join(", ", best.Motivi)}{(altri.Length > 0 ? $". Altri candidati: {altri}" : "")}"));
        return esito;
    }
}

/// <summary>linkedin.importa-profilo e linkedin.verifica-impiego condividono la lettura del profilo agganciato.</summary>
public abstract class ProfiloLinkedInBase(LinkedInServizio li) : IArricchimento
{
    public abstract string Tipo { get; }
    public EntitaTipo Entita => EntitaTipo.Contatto;
    public abstract string Nome { get; }
    public abstract string Descrizione { get; }
    public string Risorsa => Risorse.LinkedIn;
    public double SecondiStimati => 6;
    public Task<string?> NonDisponibileAsync(IServiceProvider sp, CancellationToken ct) => LinkedInServizio.CookieMancanteAsync(sp, ct);

    /// <summary>Contatto, Azienda, profilo letto ed errori tollerati durante la lettura (da riportare in <see cref="EsitoArricchimento.ErroriInterni"/>).</summary>
    protected async Task<(Contatto C, Azienda A, ProfiloLinkedIn P, List<string> Avvisi)?> LeggiAsync(ContestoItem ctx, CancellationToken ct)
    {
        var c = await ctx.Db.Contatti.AsNoTracking().FirstOrDefaultAsync(x => x.Id == ctx.EntitaId, ct)
            ?? throw new ArricchimentoException(TipoErrore.NonTrovato, "Contatto inesistente");
        if (PersonFinder.ProfileIdDaUrl(c.LinkedIn) is null) return null;
        var a = await AiutiAzienda.AziendaAsync(ctx, c.AziendaId, ct);
        var s = await li.StrumentiAsync(ctx, ct);
        var avvisi = new List<string>();
        var p = await LinkedInServizio.EseguiAsync(() => s.Persone.FetchProfileAsync(c.LinkedIn!, ct, avvisi));
        return (c, a, p, avvisi);
    }

    public abstract Task<EsitoArricchimento> EseguiAsync(ContestoItem ctx, CancellationToken ct);
}

public sealed class ImportaProfiloLinkedIn(LinkedInServizio li) : ProfiloLinkedInBase(li)
{
    public override string Tipo => "linkedin.importa-profilo";
    public override string Nome => "Importa da LinkedIn";
    public override string Descrizione => "Legge headline, località ed esperienze dal profilo agganciato; propone il ruolo attuale.";

    public override async Task<EsitoArricchimento> EseguiAsync(ContestoItem ctx, CancellationToken ct)
    {
        if (await LeggiAsync(ctx, ct) is not var (c, a, p, avvisi)) return EsitoArricchimento.Saltato("Contatto non agganciato a LinkedIn: usa prima \"Cerca su LinkedIn\"", EsitiItem.PrerequisitoMancante);
        // Con più incarichi in corso il ruolo da proporre è quello nell'azienda del contatto, non il primo della lista.
        var v = PersonFinder.CheckEmployment(p, a.RagioneSociale, a.LinkedInAzienda);
        var attuale = v.Stato == StatiImpiego.Confermato ? v.Esperienza ?? p.Attuale : p.Attuale;
        var esito = new EsitoArricchimento
        {
            Riepilogo = $"{p.Headline ?? "senza headline"} · {p.Esperienze.Count} esperienze",
            Grezzo = p,
            AggiornamentiDiretti = (db, _) =>
            {
                var t = db.Contatti.First(x => x.Id == c.Id);
                t.LinkedInHeadline = p.Headline ?? t.LinkedInHeadline;
                t.LinkedInLocalita = p.Localita ?? t.LinkedInLocalita;
                t.LinkedInProfileId ??= p.ProfileId;
            },
        };
        if (p.Esperienze.Count > 0)
            esito.Proposte.Add(new PropostaNuova(CampiSpeciali.Esperienze,
                JsonSerializer.Serialize(p.Esperienze.Select(e => new EsperienzaInput(e.Azienda, e.AziendaLinkedInUrl, e.Ruolo, e.Inizio, e.Fine, e.Attuale)), ProposteService.Json),
                95, "Esperienze dal profilo LinkedIn"));
        var ruolo = attuale?.Ruolo ?? p.Headline;
        if (!string.IsNullOrWhiteSpace(ruolo) && ruolo.Length <= 200)
            esito.Proposte.Add(new PropostaNuova("ruolo", ruolo, attuale?.Ruolo is not null ? 85 : 70,
                attuale?.Ruolo is not null ? "Ruolo dell'esperienza attuale" : "Headline del profilo"));
        esito.ErroriInterni.AddRange(avvisi);
        return esito;
    }
}

public sealed class VerificaImpiegoLinkedIn(LinkedInServizio li) : ProfiloLinkedInBase(li)
{
    public override string Tipo => "linkedin.verifica-impiego";
    public override string Nome => "Verifica impiego";
    public override string Descrizione => "Controlla sul profilo agganciato se l'esperienza attuale è ancora nell'azienda del CRM.";

    public override async Task<EsitoArricchimento> EseguiAsync(ContestoItem ctx, CancellationToken ct)
    {
        if (await LeggiAsync(ctx, ct) is not var (c, a, p, avvisi)) return EsitoArricchimento.Saltato("Contatto non agganciato a LinkedIn: usa prima \"Cerca su LinkedIn\"", EsitiItem.PrerequisitoMancante);
        var v = PersonFinder.CheckEmployment(p, a.RagioneSociale, a.LinkedInAzienda);
        // L'ultima posizione condivisa sul profilo (ruolo dell'incarico in corso nell'azienda) è la fonte più affidabile
        // del ruolo: quando l'azienda è confermata, prevale su quanto scritto nell'headline.
        var incarico = v.Stato == StatiImpiego.Confermato ? v.Esperienza ?? p.Attuale : null;
        var posizione = !string.IsNullOrWhiteSpace(incarico?.Ruolo) ? incarico!.Ruolo!.Trim() : null;
        var esito = new EsitoArricchimento
        {
            Codice = v.Stato switch
            {
                StatiImpiego.Cambiato => EsitiItem.DatoDiverso,
                StatiImpiego.Incerto => EsitiItem.DatoIncerto,
                _ => EsitiItem.Elaborato,
            },
            Riepilogo = $"{v.Stato}: {v.Motivo}" + (posizione is not null ? $" · Posizione attuale: {posizione}" : ""),
            Grezzo = new { v.Stato, v.AziendaDichiarata, v.Motivo, v.Confidenza, Attuale = incarico ?? p.Attuale, Attuali = p.Attuali },
            AggiornamentiDiretti = (db, _) =>
            {
                var t = db.Contatti.First(x => x.Id == c.Id);
                t.StatoImpiego = v.Stato;
                t.AziendaAttualeDichiarata = v.AziendaDichiarata;
                t.ImpiegoVerificatoIl = DateTime.UtcNow;
            },
        };
        esito.Anomalia = v.Stato switch
        {
            StatiImpiego.Cambiato => $"Il contatto sembra non lavorare più in azienda: ora risulta presso {v.AziendaDichiarata}",
            StatiImpiego.Incerto => $"Impiego non verificabile: {v.Motivo}",
            _ => null,
        };
        // "Non lavora più lì" non è mai automatico (soglia null per questo tipo): lo decide un utente.
        if (v.Stato == StatiImpiego.Cambiato && c.Attivo)
            esito.Proposte.Add(new PropostaNuova("attivo", "false", v.Confidenza, $"{v.Motivo}. Azienda attuale dichiarata: {v.AziendaDichiarata}"));
        // Il ruolo della posizione attuale condivisa su LinkedIn prevale sull'headline: si propone come ruolo del
        // contatto, con confidenza alta perché l'azienda è confermata.
        if (posizione is { Length: <= 200 } && !string.Equals(posizione, c.Ruolo, StringComparison.Ordinal))
            esito.Proposte.Add(new PropostaNuova("ruolo", posizione, 90, "Posizione attuale su LinkedIn (prevale sull'headline del profilo)"));
        esito.ErroriInterni.AddRange(avvisi);
        return esito;
    }
}

/// <summary>linkedin.traccia-impiego: confronta ogni lettura con l'ultima osservazione e pubblica il Feed.</summary>
public sealed class TracciaImpiegoLinkedIn(LinkedInServizio li, FeedService feed) : ProfiloLinkedInBase(li)
{
    public override string Tipo => "linkedin.traccia-impiego";
    public override string Nome => "Traccia cambi di impiego";
    public override string Descrizione => "Confronta l'esperienza attuale LinkedIn con l'ultima osservazione e pubblica gli aggiornamenti nel Feed.";

    public override async Task<EsitoArricchimento> EseguiAsync(ContestoItem ctx, CancellationToken ct)
    {
        if (await LeggiAsync(ctx, ct) is not var (c, a, p, avvisi))
            return EsitoArricchimento.Saltato("Contatto non agganciato a LinkedIn: usa prima \"Cerca su LinkedIn\"", EsitiItem.PrerequisitoMancante);

        var verifica = PersonFinder.CheckEmployment(p, a.RagioneSociale, a.LinkedInAzienda);
        // Con più incarichi in corso si traccia quello nell'azienda del contatto (se confermato), altrimenti il primo.
        var attuale = verifica.Stato == StatiImpiego.Confermato ? verifica.Esperienza ?? p.Attuale : p.Attuale;
        var azienda = attuale?.Azienda?.Trim();
        var ruolo = attuale?.Ruolo?.Trim();
        var hash = Hash(azienda, ruolo, attuale?.AziendaLinkedInUrl, verifica.Stato);
        var prima = await ctx.Db.SnapshotImpieghi.AsNoTracking().FirstOrDefaultAsync(x => x.ContattoId == c.Id, ct);
        var stessaAzienda = verifica.Stato == StatiImpiego.Confermato;
        var eventi = new List<string>();
        var ora = DateTime.UtcNow;

        if (prima is not null && !string.Equals(prima.Hash, hash, StringComparison.Ordinal))
        {
            if (stessaAzienda && !string.IsNullOrWhiteSpace(prima.Azienda) && !string.IsNullOrWhiteSpace(azienda)
                && !string.Equals(prima.Azienda, azienda, StringComparison.OrdinalIgnoreCase))
            {
                await feed.RegistraAsync(ctx.Db, new NuovoEventoFeed(TipiEventoFeed.EntratoInAzienda, EntitaTipo.Contatto, c.Id,
                    c.AziendaId, StatiEventoFeed.DaConfermare, verifica.Confidenza, prima.Azienda, azienda,
                    verifica.Motivo, ctx.Job.Id, null, ora), ct);
                eventi.Add(TipiEventoFeed.EntratoInAzienda);
            }
            else if (!stessaAzienda && !string.IsNullOrWhiteSpace(prima.Azienda))
            {
                var tipo = !string.IsNullOrWhiteSpace(azienda) && !string.Equals(prima.Azienda, azienda, StringComparison.OrdinalIgnoreCase)
                    ? TipiEventoFeed.CambioAzienda : TipiEventoFeed.UscitoDaAzienda;
                await feed.RegistraAsync(ctx.Db, new NuovoEventoFeed(tipo, EntitaTipo.Contatto, c.Id, c.AziendaId,
                    StatiEventoFeed.DaConfermare, verifica.Confidenza, prima.Azienda, azienda,
                    verifica.Motivo, ctx.Job.Id, null, ora), ct);
                eventi.Add(tipo);
            }
            // Un'osservazione precedente senza ruolo (profilo non letto) non prova un cambio di ruolo.
            else if (stessaAzienda && !string.Equals(prima.Ruolo, ruolo, StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(ruolo) && !string.IsNullOrWhiteSpace(prima.Ruolo))
            {
                await feed.RegistraAsync(ctx.Db, new NuovoEventoFeed(TipiEventoFeed.CambioRuolo, EntitaTipo.Contatto, c.Id,
                    c.AziendaId, StatiEventoFeed.DaConfermare, 90, prima.Ruolo, ruolo,
                    "Posizione attuale su LinkedIn", ctx.Job.Id, null, ora), ct);
                eventi.Add(TipiEventoFeed.CambioRuolo);
            }
        }

        var snapshot = new SnapshotImpiegoLinkedIn
        {
            ContattoId = c.Id,
            Azienda = azienda,
            AziendaLinkedInUrl = attuale?.AziendaLinkedInUrl,
            Ruolo = ruolo,
            Hash = hash,
            Stato = verifica.Stato,
            OsservatoIl = ora,
        };
        if (prima is null) ctx.Db.SnapshotImpieghi.Add(snapshot);
        else ctx.Db.SnapshotImpieghi.Update(snapshot);
        var esito = new EsitoArricchimento
        {
            Codice = eventi.Count == 0 ? EsitiItem.NessunaModifica : EsitiItem.DatoDiverso,
            Riepilogo = eventi.Count == 0 ? "Nessun cambiamento rilevato" : string.Join(", ", eventi),
            Grezzo = new { verifica.Stato, verifica.AziendaDichiarata, Attuale = attuale, SnapshotPrecedente = prima },
            AggiornamentiDiretti = (db, _) =>
            {
                var t = db.Contatti.First(x => x.Id == c.Id);
                t.StatoImpiego = verifica.Stato;
                t.AziendaAttualeDichiarata = verifica.AziendaDichiarata;
                t.ImpiegoVerificatoIl = ora;
            },
        };
        if (verifica.Stato == StatiImpiego.Cambiato && c.Attivo)
            esito.Proposte.Add(new PropostaNuova("attivo", "false", verifica.Confidenza, verifica.Motivo));
        if (stessaAzienda && ruolo is { Length: <= 200 } && !string.Equals(ruolo, c.Ruolo, StringComparison.Ordinal))
            esito.Proposte.Add(new PropostaNuova("ruolo", ruolo, 90, "Posizione attuale su LinkedIn"));
        esito.ErroriInterni.AddRange(avvisi);
        return esito;
    }

    private static string Hash(params string?[] values)
    {
        var raw = string.Join("|", values.Select(v => v?.Trim().ToLowerInvariant() ?? ""));
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(raw)));
    }
}

/// <summary>azienda.verifica-sito: trova il sito dalla ragione sociale quando manca e ne verifica la P.IVA.</summary>
public sealed class VerificaSito(IWebFetcher http, WebSearch search, LinkedInServizio li) : IArricchimento
{
    public const string TipoJob = "azienda.verifica-sito";
    public string Tipo => TipoJob;
    public EntitaTipo Entita => EntitaTipo.Azienda;
    public string Nome => "Trova e verifica sito aziendale";
    public string Descrizione => "Cerca il sito tramite ragione sociale se manca, anche dal tab About di LinkedIn, poi verifica la P.IVA pubblicata.";
    public string Risorsa => Risorse.Web;
    public double SecondiStimati => 10;
    public Task<string?> NonDisponibileAsync(IServiceProvider sp, CancellationToken ct) => Task.FromResult<string?>(null);

    /// <summary>Quanti domini storici provare: oltre, il costo in letture supera il beneficio.</summary>
    private const int MaxCandidatiStorici = 8;

    /// <summary>
    /// Domini annotati in passato per questa azienda (campo «Siti candidati»): sono la traccia delle ricerche
    /// precedenti — per esempio i domini citati nelle note della pipeline storica — e valgono come candidati da
    /// verificare, senza consumare query ai motori.
    /// </summary>
    private static List<string> CandidatiStorici(Azienda a, ContestoItem ctx) =>
        (EntityWriter.LeggiAzienda(a, "custom.siti_candidati", ctx.Rif) ?? "")
            .Split([';', ',', '\n', '\r', '\t', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(x => x.Contains('.') && !x.Contains('@'))
            .Select(x => x.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? x : $"https://{x.TrimEnd('/')}/")
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(MaxCandidatiStorici)
            .ToList();

    /// <summary>
    /// Provider di posta generici italiani, da aggiungere a <see cref="EmailRules.FreeEmailDomains"/>: l'indirizzo di
    /// un contatto su questi domini non dice nulla sul sito dell'azienda. Le PEC sono dei gestori, non dell'azienda.
    /// </summary>
    private static readonly HashSet<string> DominiPostaGenerici = new(StringComparer.OrdinalIgnoreCase)
    {
        "libero.it", "virgilio.it", "alice.it", "tin.it", "tiscali.it", "fastwebnet.it", "email.it", "inwind.it",
        "iol.it", "katamail.com", "live.it", "hotmail.it", "outlook.it", "icloud.com", "pec.it", "legalmail.it",
        "arubapec.it", "pecimprese.it", "postecert.it", "cert.legalmail.it", "pec.libero.it", "gigapec.it",
    };

    /// <summary>
    /// Domini che l'azienda già rivela: la chiave esterna «dominio_sito» e il dominio delle email dei suoi
    /// contatti (escluse caselle generiche e PEC). Costano una lettura invece di una query ai motori.
    /// </summary>
    internal static async Task<List<string>> CandidatiDaSegnaliAsync(Azienda a, ContestoItem ctx, CancellationToken ct)
    {
        var domini = new List<string>();
        if (ctx.Rif.Tipi.TryGetValue("dominio_sito", out var tipo))
        {
            var chiave = await ctx.Db.ChiaviEsterne.AsNoTracking()
                .Where(k => k.AziendaId == a.Id && k.TipoId == tipo.Id).Select(k => k.Valore).FirstOrDefaultAsync(ct);
            if (!string.IsNullOrWhiteSpace(chiave)) domini.Add(chiave.Trim());
        }
        var email = await ctx.Db.Contatti.AsNoTracking()
            .Where(c => c.AziendaId == a.Id && c.Email != null).Select(c => c.Email!).ToListAsync(ct);
        domini.AddRange(email
            .Select(e => e.Trim().ToLowerInvariant())
            .Where(e => e.Count(c => c == '@') == 1)
            .Select(e => e[(e.IndexOf('@') + 1)..])
            .Where(d => d.Contains('.') && !EmailRules.FreeEmailDomains.Contains(d) && !DominiPostaGenerici.Contains(d))
            .GroupBy(d => d).OrderByDescending(g => g.Count()).Select(g => g.Key));
        return domini
            .Select(d => d.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? d : $"https://{d.TrimEnd('/')}/")
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(4)
            .ToList();
    }

    public async Task<EsitoArricchimento> EseguiAsync(ContestoItem ctx, CancellationToken ct)
    {
        var a = await AiutiAzienda.AziendaAsync(ctx, ctx.EntitaId, ct);
        // Senza P.IVA il job lavora comunque su nome e sede: l'esito non supera «unverified» (al massimo 70, da rivedere
        // a mano). La P.IVA, quando c'è e compare sul sito, è ciò che porta la confidenza a 100.
        var senzaPiva = string.IsNullOrWhiteSpace(a.PartitaIva);
        var candidati = CandidatiStorici(a, ctx)
            .Concat(await CandidatiDaSegnaliAsync(a, ctx, ct))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(MaxCandidatiStorici)
            .ToList();
        LinkedInServizio.Strumenti? strumenti = null;
        async Task<string> SitoDaLinkedInAsync(string slug, CancellationToken token)
        {
            try
            {
                strumenti ??= await li.StrumentiAsync(ctx, token);
                return await LinkedInServizio.EseguiAsync(() => strumenti.Resolver.WebsiteDaAboutAsync(slug, token));
            }
            catch (ArricchimentoException)
            {
                // LinkedIn è una sorgente facoltativa per questo job web: cookie mancante, blocco o errore
                // non devono impedire di provare gli altri risultati della ricerca.
                return "";
            }
        }
        var r = await new SiteChecker(http, search, SitoDaLinkedInAsync)
            .VerifyOrFindSiteAsync(a.PartitaIva, a.Sito, a.RagioneSociale, a.Citta, candidati, ct,
                AiutiAzienda.LinkedInAzienda(ctx, a), "storico", a.Telefono);
        // Confidenza del sito trovato: la P.IVA esatta sulla homepage (o su una pagina contatti) identifica il sito (100);
        // il refuso di una cifra è 80; il caso «unverified» arriva dalla pagina LinkedIn (80), da nome e città sulle
        // pagine del sito (75) o dai candidati più deboli (60, 50). Il motore può dichiarare una confidenza più bassa
        // (marchio, sito di servizio, nessun segnale geografico). Senza P.IVA in anagrafica nessuna proposta
        // supera 70. Un sito con homepage non italiana perde 25 punti, e sotto 50 il candidato si scarta.
        int? confidenza = null, confidenzaIndizi = null;
        var pivaDiversaPubblicata = false;
        if (r.CorrectedSite is not null)
        {
            confidenza = r.Status switch
            {
                "near_match" => 80,
                "unverified" => r.Source switch { "linkedin_about" => 80, "sito_non_risponde" => 60, "piva_diversa" => 60, "dominio_nome" => 50, _ => 75 },
                _ => 100,
            };
            if (r.Confidenza is { } dalMotore) confidenza = dalMotore;
            if (senzaPiva) confidenza = Math.Min(confidenza.Value, 70);
            // Il sito pubblica una P.IVA diversa da quella attesa (refuso, capogruppo, omonimo): è una prova contraria e la
            // confidenza resta sotto la soglia, quindi il candidato è scartato. Se invece non ne pubblica nessuna, manca
            // solo la conferma e la confidenza resta quella degli indizi (nome, sede, telefono, LinkedIn).
            confidenzaIndizi = confidenza;
            pivaDiversaPubblicata = !senzaPiva && r.Status != "corrected" && (r.Found.Count > 0 || r.NearVat is not null);
            if (pivaDiversaPubblicata) confidenza = Math.Min(confidenza.Value, SiteChecker.ConfidenzaMinima - 1);
            if (r.LinguaItaliana == false) confidenza = Math.Max(0, confidenza.Value - SiteChecker.PenalitaLinguaNonItaliana);
        }
        var scartato = confidenza is { } cf && cf < SiteChecker.ConfidenzaMinima;
        var statoFinale = scartato ? "not_found" : r.Status;
        var esito = new EsitoArricchimento
        {
            Codice = r.Status switch
            {
                "match" => EsitiItem.Elaborato,
                "corrected" or "mismatch" or "wrong_company" => EsitiItem.DatoDiverso,
                "near_match" or "unverified" => EsitiItem.DatoIncerto,
                "not_found" => EsitiItem.NonTrovato,
                "site_unreachable" or "site_blocked" => EsitiItem.FonteNonRaggiungibile,
                "no_site" or "no_input" => EsitiItem.PrerequisitoMancante,
                _ => null,
            },
            Riepilogo = scartato
                ? $"scartato {r.CorrectedSite} (confidenza {confidenza} < {SiteChecker.ConfidenzaMinima}{(r.LinguaItaliana == false ? ", pagina non in italiano" : "")})"
                : $"{r.Status}{(r.CorrectedSite is null ? "" : $" → {r.CorrectedSite}")}{(r.FoundOn.Length > 0 ? $" ({r.FoundOn})" : "")}{(confidenza is { } c ? $" [confidenza {c}]" : "")}",
            Grezzo = new { r.Status, Confidenza = confidenza, ConfidenzaIndizi = confidenzaIndizi, ConfidenzaMotore = r.Confidenza, LinguaItaliana = r.LinguaItaliana, Scartato = scartato,
                Risultati = r.CorrectedSite is null ? [] : new[] { new { Sito = r.CorrectedSite, Confidenza = confidenza, ConfidenzaIndizi = confidenzaIndizi, r.Source, Scartato = scartato } }, r.Expected, r.Found, r.FoundOn, r.Checked, r.NameStatus, r.NameFoundOn, r.LocalitaStatus, r.LocalitaFoundOn, r.CorrectedSite, r.GivenSite, r.GivenSiteStatus, r.Source, r.Note, r.Errors, r.SearchErrors, r.Diagnostica, CheckedAlternatives = r.CheckedAlternatives.Select(a => new { a.Site, a.Status, a.NameStatus }) },
            AggiornamentiDiretti = (db, rif) =>
            {
                var t = db.Aziende.First(x => x.Id == a.Id);
                if (rif.Campi.ContainsKey((EntitaTipo.Azienda, "stato_verifica_sito")))
                    EntityWriter.ImpostaAzienda(t, "custom.stato_verifica_sito", statoFinale, rif, new ErroriValidazione());
            },
        };
        if (scartato) esito.Codice = EsitiItem.NonTrovato;
        esito.Anomalia = scartato
            ? $"Trovato {r.CorrectedSite} ma con confidenza {confidenza} (minimo {SiteChecker.ConfidenzaMinima}){(pivaDiversaPubblicata ? ": pubblica una P.IVA diversa da " + r.Expected : "")}{(r.LinguaItaliana == false ? "; la homepage non è in italiano" : "")}: scartato, nessuna proposta"
            : r.Status switch
        {
            "corrected" => r.Source switch
            {
                "domain_guess" => $"Nessun sito indicato: trovato {r.CorrectedSite} costruendo il dominio dalla ragione sociale e verificato con la Partita IVA",
                "linkedin_about" => $"Il sito indicato non era quello dell'azienda: {r.CorrectedSite} è dichiarato nel tab About di LinkedIn e pubblica la Partita IVA",
                _ => string.IsNullOrWhiteSpace(r.GivenSite)
                    ? $"Nessun sito indicato: trovato {r.CorrectedSite} tramite ricerca web e verificato con la Partita IVA"
                    : $"Il sito indicato non era quello dell'azienda: trovato {r.CorrectedSite}",
            },
            "near_match" => $"Il sito pubblica «{string.Join(", ", r.Found)}» invece della P.IVA attesa {r.Expected}: differenza di una cifra, probabile refuso da confermare",
            "unverified" when senzaPiva => $"L'azienda non ha la P.IVA in anagrafica: {r.CorrectedSite} riporta nome e sede (o telefono) coincidenti, ma non si può confermare. Da rivedere",
            "unverified" when r.Source == "linkedin_about" => $"LinkedIn indica {r.CorrectedSite} come sito aziendale, ma la homepage non pubblica la P.IVA {r.Expected}: da confermare",
            "unverified" when r.Source == "sito_non_risponde" => $"Il sito indicato non risponde: {r.CorrectedSite} riporta il nome dell'azienda ma non la P.IVA {r.Expected}, da confermare",
            "unverified" when r.Source == "piva_diversa" => $"Il sito {r.CorrectedSite} ha il nome e la sede dell'anagrafica ma pubblica una P.IVA diversa ({string.Join(", ", r.Found)}) da {r.Expected}: da confermare",
            "unverified" when r.Source == "dominio_nome" => $"Il dominio {r.CorrectedSite} coincide con il nome dell'azienda ma non pubblica né la P.IVA {r.Expected} né la sede: prova debole, da confermare",
            "unverified" => $"Il sito {r.CorrectedSite} non pubblica la P.IVA {r.Expected}, ma nome e città dell'anagrafica coincidono: da confermare",
            "wrong_company" => "Il sito indicato è di un'altra azienda e non ne è stato trovato uno con questa P.IVA",
            "mismatch" => $"Il sito pubblica una P.IVA diversa ({string.Join(", ", r.Found)})",
            "not_found" => string.IsNullOrWhiteSpace(r.GivenSite)
                ? "Nessun sito indicato: la ricerca web dalla Ragione sociale non ha trovato un dominio verificabile"
                : "Il sito non pubblica la P.IVA: sito non confermato",
            "site_unreachable" => "Il sito non risponde",
            "site_blocked" => "Il sito rifiuta le richieste automatiche",
            "no_site" => "Nessun sito: impossibile verificare",
            _ => null,
        };
        if (r.CorrectedSite is { } nuovo && !scartato)
            esito.Proposte.Add(new PropostaNuova("sito", nuovo, confidenza!.Value, r.Note));
        return esito;
    }
}

/// <summary>azienda.trova-linkedin: pagina LinkedIn aziendale (link sul sito → ricerca X-ray web → slug → ricerca interna).</summary>
public sealed class TrovaLinkedInAzienda(LinkedInServizio li, IWebFetcher http, WebSearch search) : IArricchimento, ICostoLinkedIn
{
    /// <summary>Ricerche interne al massimo per azienda: i termini provati dal resolver (<see cref="CompanyResolver.MaxSearchTerms"/>).</summary>
    public int RicercheMassime => CompanyResolver.MaxSearchTerms;

    /// <summary>Nessuna lettura di profilo: pagine aziendali e API Voyager delle organizzazioni contano come altre richieste.</summary>
    public int ProfiliMassimi => 0;

    /// <summary>
    /// L'anomalia di «Ricerca non disponibile»: oltre al fatto dice cosa fare. Un redirect non risolto o un 401/403 sulla
    /// ricerca interna indicano quasi sempre il cookie li_at scaduto (la pagina aziendale si legge ancora, la ricerca no).
    /// </summary>
    public static string AnomaliaRicercaNonDisponibile(string? errore)
    {
        const string base_ = "Ricerca LinkedIn non disponibile per questa sessione: nessuna pagina trovata";
        var e = (errore ?? "").Trim();
        if (e.Length == 0) return base_;
        var cookie = e.Contains("redirect", StringComparison.OrdinalIgnoreCase) || e.Contains("HTTP 401") || e.Contains("HTTP 403")
            || e.Contains("li_at", StringComparison.OrdinalIgnoreCase);
        return cookie
            ? $"{base_}. Probabile cookie li_at scaduto o da rinnovare in Setup › LinkedIn, poi rilancia gli elementi. Dettaglio: {e}"
            : $"{base_}. Dettaglio: {e}";
    }

    public string Tipo => "azienda.trova-linkedin";
    public EntitaTipo Entita => EntitaTipo.Azienda;
    public string Nome => "Trova pagina LinkedIn";
    public string Descrizione => "Trova la pagina LinkedIn aziendale con il link sul sito e la ricerca web X-ray prima dei tentativi su LinkedIn.";
    public string Risorsa => Risorse.LinkedIn;
    public double SecondiStimati => 15;
    public Task<string?> NonDisponibileAsync(IServiceProvider sp, CancellationToken ct) => LinkedInServizio.CookieMancanteAsync(sp, ct);

    public async Task<EsitoArricchimento> EseguiAsync(ContestoItem ctx, CancellationToken ct)
    {
        var a = await AiutiAzienda.AziendaAsync(ctx, ctx.EntitaId, ct);
        if (!string.IsNullOrWhiteSpace(a.LinkedInAzienda)) return EsitoArricchimento.Saltato("Pagina LinkedIn già nota", EsitiItem.GiaAggiornato);
        var query = (a.Sito ?? "").Trim().Length > 0 ? a.Sito! : a.RagioneSociale;
        var queryEUrlLinkedIn = CompanyResolver.IsLinkedInJobUrl(query) || CompanyResolver.CompanyUrlRegex().IsMatch(query);
        // Evita di scaricare pagine LinkedIn come se fossero il sito aziendale: il job URL viene risolto solo da ID espliciti.
        var checker = new SiteChecker(http, search);
        var (slugs, siteStatus, siteNote) = queryEUrlLinkedIn
            ? (new List<string>(), "skipped_linkedin_url", new List<string>())
            : await checker.LinkedInSlugsOnSiteAsync(query, ct);
        var s = await li.StrumentiAsync(ctx, ct);
        // Il resolver prova la ricerca web prima degli slug stimati e della ricerca interna di LinkedIn; qui si
        // registra solo com'è andata per il risultato grezzo del job.
        List<string> webSlugs = [];
        var webStatus = "not_run";
        var webNote = new List<string>();
        async Task<IReadOnlyList<string>> DalWeb(CancellationToken token)
        {
            (webSlugs, webStatus, webNote) = await checker.LinkedInSlugsOnWebAsync(a.RagioneSociale, a.Citta, a.Sito, token);
            return webSlugs;
        }
        // L'affidabilità del sito pesa sulla conferma: se la verifica del sito non l'ha confermata (o il sito manca),
        // il dominio non è una prova sicura e la pagina non può attaccarsi in automatico.
        var statoSito = EntityWriter.LeggiAzienda(a, "custom.stato_verifica_sito", ctx.Rif);
        var sitoConfermato = statoSito is "match" or "corrected";
        // Le anagrafiche del CRM sono italiane: un'omonima con sede all'estero non è la stessa azienda.
        var paeseAtteso = CompanyResolver.PaeseAtteso(a.PartitaIva, a.Citta, a.Provincia);
        // Domini che l'azienda già usa (sito in anagrafica, email dei contatti): se la pagina dichiara uno di questi è la sua.
        var dominiNoti = (await VerificaSito.CandidatiDaSegnaliAsync(a, ctx, ct)).Select(Domini.Registrabile).Where(d => d.Length > 0).Distinct().ToList();
        if (Domini.Registrabile(a.Sito) is { Length: > 0 } dominioSito && sitoConfermato) dominiNoti.Add(dominioSito);
        // Il sito che la pagina dichiara si legge come nella verifica del sito: se pubblica la P.IVA dell'azienda la pagina è sua.
        async Task<string> ConfermaSito(string sito, CancellationToken token)
        {
            var e = await checker.ComparePartitaIvaAsync(a.PartitaIva, sito, a.RagioneSociale, token, a.Citta, TimeSpan.FromSeconds(25), a.Telefono);
            if (e.Status == "match") return CompanyResolver.SitoPaginaConfermato;
            if (e.Status == "mismatch") return CompanyResolver.SitoPaginaAltraAzienda;
            return e.NameStatus == "present" && e.LocalitaStatus == "present" ? CompanyResolver.SitoPaginaNomeESede : "";
        }
        var r = await LinkedInServizio.EseguiAsync(() => s.Resolver.ResolveAsync(query, a.RagioneSociale, slugs, DalWeb,
            sitoConfermato ? null : CompanyResolver.TettoSitoNonConfermato, paeseAtteso, ct: ct,
            contesto: new CompanyResolver.ContestoAzienda(a.Citta, a.Provincia, dominiNoti), confermaSito: ConfermaSito));
        var esito = new EsitoArricchimento
        {
            Codice = r.Status switch
            {
                "confident" => EsitiItem.Elaborato,
                "uncertain" => EsitiItem.DatoIncerto,
                "not_found" => EsitiItem.NonTrovato,
                "search_unavailable" => EsitiItem.RicercaNonDisponibile,
                "error" => EsitiItem.Errore,
                _ => null,
            },
            Riepilogo = $"{r.Status}{(r.Best is null ? "" : $" → {r.Best.LinkedInUrl} ({r.Best.Confidence:0.00})")}",
            Grezzo = new { r.Status, r.Error, siteStatus, siteNote, webStatus, webSlugs, webNote, statoSito, sitoConfermato, paeseAtteso, Best = r.Best is null ? null : new { r.Best.LinkedInUrl, r.Best.Name, r.Best.Website, r.Best.Paese, r.Best.Citta, r.Best.Settore, r.Best.Dipendenti, r.Best.Confidence, r.Best.Reasons }, Alternates = r.Alternates?.Select(x => new { x.Name, x.LinkedInUrl, x.Paese, x.Confidence, x.Reasons }) },
        };
        esito.Anomalia = r.Status switch
        {
            "uncertain" => "Pagina trovata ma con confidenza bassa: va confermata",
            "not_found" => "Nessuna pagina LinkedIn aziendale trovata",
            "search_unavailable" => AnomaliaRicercaNonDisponibile(r.Error),
            "error" => $"Errore nella ricerca: {r.Error}",
            _ => null,
        };
        if (r.Best is { } best && r.Status is "confident" or "uncertain")
        {
            var conf = (int)Math.Round(best.Confidence * 100);
            var sede = best.Paese.Length > 0 ? $" · sede: {best.Citta}{(best.Citta.Length > 0 && best.Paese.Length > 0 ? ", " : "")}{best.Paese}" : "";
            var ev = $"{best.Name}{sede}{string.Join(string.Empty, best.Reasons.Where(x => x.StartsWith("paese_diverso")).Select(x => $" · {x}"))} · {string.Join(", ", best.Reasons.Where(x => !x.StartsWith("paese_diverso")))}{(best.Website.Length > 0 ? $" · sito su LinkedIn: {best.Website}" : "")}"
                + (sitoConfermato ? "" : ". Il sito in anagrafica non è confermato: verifica che la pagina sia quella giusta");
            // Una sola proposta: la pagina vive nel campo core «Pagina LinkedIn aziendale».
            esito.Proposte.Add(new PropostaNuova("linkedInAzienda", best.LinkedInUrl, conf, ev));
        }
        return esito;
    }
}

/// <summary>
/// azienda.trova-referenti: importa come Contatti tutte le persone della pagina LinkedIn aziendale (fino al limite
/// per Azienda). Chi ha un ruolo dei Ruoli cercati ha la sua categoria e sale in classifica. Se l'Azienda non ha
/// un principale lo diventa il primo in classifica; se ce l'ha e il primo è migliore, se ne propone la sostituzione.
/// Per i referenti già presenti legge il profilo: se nell'ultimo mese hanno cambiato posizione nella stessa azienda,
/// la nuova posizione è pubblicata nel Feed (cambio ruolo, da confermare).
/// </summary>
public sealed class TrovaReferenti(LinkedInServizio li, FeedService feed, WebSearch search) : IArricchimento
{
    public string Tipo => "azienda.trova-referenti";
    public EntitaTipo Entita => EntitaTipo.Azienda;
    public string Nome => "Trova referenti";
    public string Descrizione => "Importa come contatti le persone della pagina LinkedIn aziendale; chi ha un ruolo dei Ruoli cercati è evidenziato e ordinato per priorità. Il primo diventa principale se l'azienda non ne ha uno, altrimenti, se è migliore di quello attuale, ne propone la sostituzione.";
    public string Risorsa => Risorse.LinkedIn;
    public double SecondiStimati => 45;
    public Task<string?> NonDisponibileAsync(IServiceProvider sp, CancellationToken ct) => LinkedInServizio.CookieMancanteAsync(sp, ct);

    public async Task<EsitoArricchimento> EseguiAsync(ContestoItem ctx, CancellationToken ct)
    {
        var a = await AiutiAzienda.AziendaAsync(ctx, ctx.EntitaId, ct);
        var linkedInAzienda = a.LinkedInAzienda;
        var slug = CompanyResolver.ExtractUniversalName(linkedInAzienda);
        if (slug.Length == 0) return EsitoArricchimento.Saltato("Pagina LinkedIn aziendale non nota: usa prima \"Trova pagina LinkedIn\"", EsitiItem.PrerequisitoMancante);
        var imp = ctx.Services.GetRequiredService<ImpostazioniArricchimento>();
        var limite = (await imp.LimitiAsync(ct)).ReferentiPerAzienda;
        var s = await li.StrumentiAsync(ctx, ct);
        var r = await LinkedInServizio.EseguiAsync(() => s.People.FetchCompanyPeopleAsync(slug, limite, ct: ct, ricercaWeb: RicercaWebProfili.Da(search)));
        var erroriInterni = new List<string>(r.Avvisi);

        // Già presenti: stesso profilo LinkedIn o stesso nome (anche fra le persone di questa stessa lettura).
        var esistenti = await ReferentiEsistenti.LeggiAsync(ctx.Db, a.Id, ct);
        var cambiPosizione = new List<string>();
        var ora = DateTime.UtcNow;
        var ordine = (await RuoliCercati.InOrdineAsync(ctx.Db, ct)).ToList();
        int Priorita(string? categoria) => categoria is null ? int.MaxValue : ordine.IndexOf(categoria) + 1;

        var entita = ctx.Services.GetRequiredService<EntitaService>();
        var persone = r.AllPeople.Take(limite).ToList();
        var righe = new List<object>();
        var creati = new List<Contatto>();
        var scartati = new List<string>();
        // Alcune persone arrivano dai cluster accessori della ricerca LinkedIn (suggerimenti, «persone correlate»)
        // e non lavorano davvero in azienda: hanno un nome in assonanza ma un'altra azienda attuale. Prima di creare
        // un contatto nuovo si legge il profilo e si tiene solo chi NON risulta esplicitamente presso un'altra
        // pagina aziendale. Profilo non leggibile o incerto: nel dubbio si importa solo chi ha già un ruolo esplicito da
        // una ricerca LinkedIn; candidati web e ruoli suggeriti restano fuori. Un blocco ferma le verifiche successive,
        // senza far fallire l'azienda.
        var esclusi = new List<string>();
        var verificaBloccata = false;
        var profiliRisparmiati = 0;
        foreach (var p in persone)
        {
            var presente = esistenti.Presente(p);
            string? altraAzienda = null;
            var categoriaRuolo = People.CategoriaDi(p.Role);
            var categoriaSuggerita = People.CategoriaDi(p.RoleHint);
            var ruoloDaVerificare = categoriaSuggerita is not null && categoriaRuolo != categoriaSuggerita;
            // Una persona trovata sul web non è filtrata sull'azienda attuale; una persona con ruolo suggerito dalla query
            // non espone invece il ruolo nell'headline. Entrambe si importano solo dopo la lettura del profilo.
            string? nonConfermata = !presente && (p.DalWeb || ruoloDaVerificare)
                ? p.DalWeb ? "trovata con la ricerca web, impiego non verificato" : "ruolo suggerito dalla ricerca, profilo non verificato"
                : null;
            // Meno richieste: chi arriva dalla ricerca LinkedIn con azienda e ruolo nell'headline non si verifica
            // sul profilo. I falsi positivi da escludere vengono dai cluster accessori, con l'headline di un'altra azienda.
            var confermataDallHeadline = !presente && !ruoloDaVerificare && ImpiegoDallHeadline(p, a.RagioneSociale);
            if (confermataDallHeadline) profiliRisparmiati++;
            if (!presente && !verificaBloccata && !confermataDallHeadline)
            {
                try
                {
                    var prof = await s.Persone.FetchProfileAsync(p.LinkedInUrl, ct, erroriInterni);
                    var categoriaPreferita = ruoloDaVerificare ? categoriaSuggerita : categoriaRuolo ?? categoriaSuggerita;
                    var v = PersonFinder.CheckEmployment(prof, a.RagioneSociale, linkedInAzienda, categoriaPreferita);
                    // Escluso solo se NESSUN incarico in corso è in questa azienda (un CEO può sedere anche nel board del gruppo).
                    if (v.Stato == StatiImpiego.Cambiato) altraAzienda = v.AziendaDichiarata ?? v.Motivo;
                    else if (v.Stato == StatiImpiego.Confermato)
                    {
                        if (v.Esperienza?.Ruolo is { Length: > 0 } ruolo)
                        {
                            // La posizione confermata nell'azienda prevale sull'headline della ricerca: un risultato
                            // «Dimitri Berlini · Quadrata» viene così importato come Chief Executive Officer.
                            p.Role = ruolo.Trim();
                            p.RoleHint = null;
                            nonConfermata = null;
                        }
                        else if (!ruoloDaVerificare) nonConfermata = null;
                        else nonConfermata = "il profilo conferma l'impiego ma non espone il ruolo suggerito dalla ricerca";
                    }
                    else if (nonConfermata is not null)
                        nonConfermata = p.DalWeb
                            ? $"trovata con la ricerca web, impiego incerto: {v.Motivo}"
                            : $"ruolo suggerito dalla ricerca, profilo incerto: {v.Motivo}";
                }
                catch (LinkedInBlockedException ex)
                {
                    verificaBloccata = true;
                    erroriInterni.Add($"Verifica dei profili interrotta da un blocco LinkedIn: {ex.Message}");
                }
                catch (LinkedInException ex)
                {
                    // Nel dubbio si importa solo chi aveva già ruolo e fonte LinkedIn affidabili; web e ruoli suggeriti
                    // restano fuori finché il profilo non li conferma.
                    erroriInterni.Add(nonConfermata is null
                        ? $"Profilo {p.LinkedInUrl} non leggibile, importato senza verifica: {ex.Message}"
                        : $"Profilo {p.LinkedInUrl} non leggibile, contatto non importato: {ex.Message}");
                }
            }
            if (altraAzienda is not null) nonConfermata = null;
            var categoria = RuoliCercati.Di(p.Role);
            var importata = !presente && altraAzienda is null && nonConfermata is null;
            righe.Add(new
            {
                p.Name,
                p.Role,
                p.LinkedInUrl,
                Categoria = categoria,
                Priorita = categoria is null ? (int?)null : Priorita(categoria),
                Importata = importata,
                AltraAzienda = altraAzienda,
                DalWeb = p.DalWeb,
                NonConfermata = nonConfermata
            });
            if (presente)
            {
                // Referente già in anagrafica: se nell'ultimo mese ha cambiato posizione qui, va nel Feed.
                if (!verificaBloccata && p.Name.Trim().Length > 0 && esistenti.Trova(p, out var noto))
                {
                    // Meno richieste: se l'headline riporta ancora il ruolo salvato, il profilo non si legge.
                    if (RuoloInvariato(p.Role, noto.Ruolo))
                    {
                        profiliRisparmiati++;
                        continue;
                    }
                    try
                    {
                        var prof = await s.Persone.FetchProfileAsync(p.LinkedInUrl, ct, erroriInterni);
                        var verifica = PersonFinder.CheckEmployment(prof, a.RagioneSociale, linkedInAzienda);
                        // L'incarico in corso in questa azienda, non il primo della lista: può averne altri altrove.
                        var incarico = verifica.Esperienza ?? prof.Attuale;
                        var nuovo = incarico?.Ruolo?.Trim();
                        if (verifica.Stato == StatiImpiego.Confermato && !string.IsNullOrWhiteSpace(nuovo)
                            && InizioNegliUltimiGiorni(incarico!.Inizio, ora, 30)
                            && !string.Equals(nuovo, noto.Ruolo?.Trim(), StringComparison.OrdinalIgnoreCase))
                        {
                            var evento = await feed.RegistraAsync(ctx.Db, new NuovoEventoFeed(TipiEventoFeed.CambioRuolo, EntitaTipo.Contatto, noto.Id,
                                a.Id, StatiEventoFeed.DaConfermare, Math.Max(verifica.Confidenza, 85), noto.Ruolo, nuovo,
                                $"Nuova posizione in {a.RagioneSociale} dal {incarico.Inizio} (Trova referenti)", ctx.Job.Id, null, ora), ct);
                            if (evento is not null) cambiPosizione.Add($"{p.Name}: {nuovo}");
                        }
                    }
                    catch (LinkedInBlockedException ex)
                    {
                        verificaBloccata = true;
                        erroriInterni.Add($"Verifica dei profili interrotta da un blocco LinkedIn: {ex.Message}");
                    }
                    catch (LinkedInException ex)
                    {
                        // Profilo non leggibile: nessun cambio rilevabile, ma l'errore si registra.
                        erroriInterni.Add($"Profilo {p.LinkedInUrl} non leggibile, cambio di posizione non verificato: {ex.Message}");
                    }
                }
                continue;
            }
            if (nonConfermata is not null)
            {
                esclusi.Add($"{p.Name} ({nonConfermata})");
                continue;
            }
            if (altraAzienda is not null)
            {
                esclusi.Add($"{p.Name} (risulta presso {altraAzienda})");
                continue;
            }
            var (c, scartato) = await esistenti.CreaAsync(ctx, entita, a.Id, p, ct);
            if (c is null) scartati.Add(scartato!);
            else creati.Add(c);
        }
        await ctx.Db.SaveChangesAsync(ct);

        // Principale: regola condivisa con il job Reportaziende (vedi PrincipaleAzienda).
        var principale = await PrincipaleAzienda.RegolaAsync(ctx, a.Id, ct);
        var promosso = principale.Promosso;
        var sostituzione = principale.Sostituzione;

        var neiRuoli = creati.Count(c => c.RuoloCercato is not null);
        var esito = new EsitoArricchimento
        {
            Codice = r.AllPeople.Count == 0 ? EsitiItem.NonTrovato : creati.Count > 0 || cambiPosizione.Count > 0 || promosso is not null || sostituzione is not null ? EsitiItem.Elaborato : EsitiItem.GiaAggiornato,
            Riepilogo = $"{persone.Count} persone (fonte: {(r.Source.Length > 0 ? r.Source : "nessuna")}): {creati.Count} nuovi contatti, {neiRuoli} nei Ruoli cercati"
                + (esclusi.Count > 0 ? $", {esclusi.Count} esclusi (altra azienda o impiego non confermato)" : "")
                + (cambiPosizione.Count > 0 ? $", {cambiPosizione.Count} cambi di posizione nel Feed ({string.Join("; ", cambiPosizione.Take(5))})" : "")
                + (promosso is not null ? $"; principale: {promosso}" : sostituzione is not null ? $"; proposto come principale: {principale.Proposto}" : "")
                + (profiliRisparmiati > 0 ? $"; {profiliRisparmiati} profili non letti (bastava l'headline)" : ""),
            Grezzo = righe,
        };
        if (sostituzione is not null) esito.Proposte.Add(sostituzione);
        esito.ErroriInterni.AddRange(erroriInterni);
        if (r.AllPeople.Count == 0) esito.Anomalia = "Nessuna persona visibile sulla pagina LinkedIn aziendale";
        else if (scartati.Count > 0) esito.Anomalia = $"{scartati.Count} persone non importate: {string.Join(", ", scartati.Take(5))}";
        else if (esclusi.Count > 0) esito.Anomalia = $"{esclusi.Count} persone escluse perché risultano presso un'altra azienda o l'impiego non è confermato: {string.Join(", ", esclusi.Take(5))}";
        return esito;
    }

    /// <summary>
    /// Vero se una persona della ricerca LinkedIn (non del web) ha l'azienda nell'headline: l'impiego si considera confermato
    /// senza leggere il profilo. Una persona trovata sul web va sempre verificata sul profilo.
    /// </summary>
    public static bool ImpiegoDallHeadline(PersonEntry p, string ragioneSociale) =>
        !p.DalWeb && RicercaWebProfili.CitaAzienda((p, ""), ragioneSociale);

    /// <summary>
    /// Vero se l'headline contiene ancora il ruolo salvato del contatto (parole intere, senza accenti e maiuscole): un cambio
    /// di posizione è improbabile e il profilo non si legge. Un ruolo salvato vuoto o di meno di 3 caratteri non basta.
    /// </summary>
    public static bool RuoloInvariato(string? headline, string? ruoloNoto)
    {
        var ruolo = PersonFinder.NormalizzaPersona(ruoloNoto);
        if (ruolo.Length < 3) return false;
        return $" {PersonFinder.NormalizzaPersona(headline)} ".Contains($" {ruolo} ", StringComparison.Ordinal);
    }

    /// <summary>
    /// True se la data di inizio dell'esperienza (LinkedIn: «yyyy-MM-dd» o «yyyy-MM») cade negli ultimi <paramref name="giorni"/> giorni.
    /// Con il solo mese basta che il mese sia iniziato e termini dentro la finestra.
    /// Un anno da solo o un valore non leggibile non bastano: nel dubbio nessun cambio.
    /// </summary>
    public static bool InizioNegliUltimiGiorni(string? inizio, DateTime oggi, int giorni)
    {
        if (string.IsNullOrWhiteSpace(inizio)) return false;
        var v = inizio.Trim();
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        var da = oggi.Date.AddDays(-giorni);
        if (v.Length >= 10 && DateTime.TryParseExact(v[..10], "yyyy-MM-dd", ci, System.Globalization.DateTimeStyles.None, out var data))
            return data <= oggi.Date.AddDays(1) && data >= da;
        if (DateTime.TryParseExact(v, "yyyy-MM", ci, System.Globalization.DateTimeStyles.None, out var mese))
            return mese <= oggi.Date && mese.AddMonths(1).AddDays(-1) >= da; // solo mese: basta che il mese tocchi la finestra
        return false;
    }
}

/// <summary>azienda.trova-sito-da-linkedin: legge il sito dalla pagina LinkedIn aziendale (tab «Informazioni»). Si esegue dopo «Trova pagina LinkedIn».</summary>
public sealed class TrovaSitoDaLinkedIn(LinkedInServizio li) : IArricchimento
{
    public string Tipo => "azienda.trova-sito-da-linkedin";
    public EntitaTipo Entita => EntitaTipo.Azienda;
    public string Nome => "Trova sito da LinkedIn";
    public string Descrizione => "Legge il sito dichiarato nel tab «Informazioni» della pagina LinkedIn aziendale e propone il dominio come nuovo sito.";
    public string Risorsa => Risorse.LinkedIn;
    public double SecondiStimati => 8;
    public Task<string?> NonDisponibileAsync(IServiceProvider sp, CancellationToken ct) => LinkedInServizio.CookieMancanteAsync(sp, ct);

    /// <summary>Paese ISO della scheda: il codice salvato, altrimenti l'Italia se la Nazione è quella (le anagrafiche sono italiane).</summary>
    public static string? PaeseScheda(string? paese, string? nazione)
    {
        if (!string.IsNullOrWhiteSpace(paese)) return paese.Trim().ToUpperInvariant();
        return string.Equals(nazione?.Trim(), "Italia", StringComparison.OrdinalIgnoreCase) ? "IT" : null;
    }

    /// <summary>
    /// Vero se la città della pagina e quella della scheda sono entrambe note e diverse, e nemmeno la provincia (sigla di due
    /// lettere) coincide: stessa provincia = stessa zona, non si scarta. Un dato mancante da una parte non basta.
    /// </summary>
    public static bool CittaDiversa(string? cittaScheda, string? provinciaScheda, string? cittaPagina, string? provinciaPagina)
    {
        var haCittaPagina = !string.IsNullOrWhiteSpace(cittaPagina);
        var haProvPagina = provinciaPagina?.Trim().Length == 2;
        var haCittaScheda = !string.IsNullOrWhiteSpace(cittaScheda);
        var haProvScheda = provinciaScheda?.Trim().Length == 2;
        if (!(haCittaPagina || haProvPagina) || !(haCittaScheda || haProvScheda)) return false;
        if (haCittaPagina && haCittaScheda && CompanyResolver.StessaCitta(cittaScheda, cittaPagina)) return false;
        if (haProvPagina && haProvScheda && string.Equals(provinciaScheda!.Trim(), provinciaPagina!.Trim(), StringComparison.OrdinalIgnoreCase)) return false;
        // Confronto possibile solo tra dati dello stesso tipo: città contro città, sigla contro sigla.
        return (haCittaPagina && haCittaScheda) || (haProvPagina && haProvScheda);
    }

    /// <summary>Vero solo se entrambi i Paesi sono noti e diversi: un dato mancante non basta a scartare la pagina.</summary>
    public static bool PaeseDiverso(string? paeseScheda, string? paesePagina) =>
        !string.IsNullOrWhiteSpace(paeseScheda) && !string.IsNullOrWhiteSpace(paesePagina)
        && !string.Equals(paeseScheda.Trim(), paesePagina.Trim(), StringComparison.OrdinalIgnoreCase);

    public async Task<EsitoArricchimento> EseguiAsync(ContestoItem ctx, CancellationToken ct)
    {
        var a = await AiutiAzienda.AziendaAsync(ctx, ctx.EntitaId, ct);
        var linkedInAzienda = a.LinkedInAzienda;
        var slug = CompanyResolver.ExtractUniversalName(linkedInAzienda);
        if (slug.Length == 0)
            return EsitoArricchimento.Saltato("Pagina LinkedIn aziendale non nota: usa prima \"Trova pagina LinkedIn\"", EsitiItem.PrerequisitoMancante);

        var s = await li.StrumentiAsync(ctx, ct);

        // La sede della pagina in un Paese diverso da quello della scheda: quasi certamente la pagina non è dell'azienda.
        // Il sito non si legge e non si propone; si propone di scollegare la pagina, sempre da confermare a mano.
        var dettagli = await LinkedInServizio.EseguiAsync(() => s.Resolver.DettagliAsync(slug, ct));
        var paeseScheda = PaeseScheda(a.Paese, a.Nazione);
        if (dettagli is not null && PaeseDiverso(paeseScheda, dettagli.Paese))
        {
            var sedePagina = string.Join(", ", new[] { dettagli.Citta, dettagli.Paese }.Where(x => x.Length > 0));
            var sedeScheda = string.Join(", ", new[] { a.Citta, paeseScheda }.Where(x => !string.IsNullOrWhiteSpace(x)));
            var valutazione = $"La pagina LinkedIn «{dettagli.Nome}» ha sede in {sedePagina}, la scheda aziendale in {sedeScheda}: " +
                "il Paese è diverso, quindi la pagina probabilmente non è quella dell'azienda. Il sito non è stato letto.";
            var scarto = new EsitoArricchimento
            {
                Codice = EsitiItem.Elaborato,
                Riepilogo = $"Pagina LinkedIn in un altro Paese ({dettagli.Paese}, scheda {paeseScheda}): sito scartato",
                Anomalia = "La pagina LinkedIn collegata sembra di un'altra azienda: va verificata",
                Grezzo = new { PaesePagina = dettagli.Paese, CittaPagina = dettagli.Citta, PaeseScheda = paeseScheda, a.Citta, Pagina = linkedInAzienda },
            };
            // Valore vuoto = scollegare la pagina. La soglia di un tipo senza soglia impostata evita l'applicazione automatica.
            scarto.Proposte.Add(new PropostaNuova("linkedInAzienda", null, 85, valutazione, SogliaDi: "azienda.valuta-pagina-linkedin"));
            return scarto;
        }

        // Stesso Paese ma città (e provincia) diverse: potrebbe essere una sede secondaria o un'omonima. Il sito non si modifica
        // da solo: si propone di scollegare la pagina, con confidenza più bassa, da valutare a mano.
        if (dettagli is not null && CittaDiversa(a.Citta, a.Provincia, dettagli.Citta, dettagli.Provincia))
        {
            var sedePagina = string.Join(", ", new[] { dettagli.Citta, dettagli.Paese }.Where(x => x.Length > 0));
            var sedeScheda = string.Join(", ", new[] { a.Citta, paeseScheda }.Where(x => !string.IsNullOrWhiteSpace(x)));
            var valutazione = $"La pagina LinkedIn «{dettagli.Nome}» ha sede in {sedePagina}, la scheda aziendale in {sedeScheda}: " +
                "il Paese è lo stesso ma la città è diversa, quindi la pagina potrebbe non essere quella dell'azienda (o essere una sede secondaria). Il sito non è stato letto.";
            var scarto = new EsitoArricchimento
            {
                Codice = EsitiItem.Elaborato,
                Riepilogo = $"Pagina LinkedIn in un'altra città ({dettagli.Citta}, scheda {a.Citta}): sito non proposto",
                Anomalia = "La sede della pagina LinkedIn collegata non coincide con quella della scheda: va verificata",
                Grezzo = new { PaesePagina = dettagli.Paese, CittaPagina = dettagli.Citta, ProvinciaPagina = dettagli.Provincia, PaeseScheda = paeseScheda, a.Citta, a.Provincia, Pagina = linkedInAzienda },
            };
            scarto.Proposte.Add(new PropostaNuova("linkedInAzienda", null, 70, valutazione, SogliaDi: "azienda.valuta-pagina-linkedin"));
            return scarto;
        }

        var website = await LinkedInServizio.EseguiAsync(() => s.Resolver.WebsiteDaAboutAsync(slug, ct));

        if (website.Length == 0)
            return EsitoArricchimento.Saltato("Il tab «Informazioni» della pagina LinkedIn non pubblica un sito", EsitiItem.NessunaModifica);

        // Normalizza: assicurati che sia un URL assoluto con https.
        if (!website.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !website.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            website = "https://" + website.TrimStart('/');

        var dominio = Domini.Registrabile(website);
        if (dominio.Length == 0)
            return EsitoArricchimento.Saltato("Il dominio estratto dal sito LinkedIn non è valido", EsitiItem.NessunaModifica);

        // Se il sito in anagrafica è già quello, non proponiamo nulla.
        if (!string.IsNullOrWhiteSpace(a.Sito) && Domini.Registrabile(a.Sito) == dominio)
            return EsitoArricchimento.Saltato("Il sito è già quello indicato in anagrafica", EsitiItem.GiaAggiornato);

        var confidenza = 90;
        var evidenze = $"Sito dichiarato nel tab «Informazioni» della pagina LinkedIn «{a.RagioneSociale}»";
        var esito = new EsitoArricchimento
        {
            Codice = EsitiItem.Elaborato,
            Riepilogo = $"Sito trovato: {website}",
            Grezzo = new { Website = website, Confidenza = confidenza },
        };
        esito.Proposte.Add(new PropostaNuova("sito", website, confidenza, evidenze));
        return esito;
    }
}

/// <summary>
/// azienda.profilo: descrizione servizi, competenze, partnership e gruppo con un modello linguistico (campi custom), più il
/// sito ufficiale quando il modello lo trova nel materiale e la Partita IVA lo conferma.
/// </summary>
public sealed class ProfiloAziendaArricchimento(IServiceProvider root, IWebFetcher http, WebSearch search) : IArricchimento
{
    public string Tipo => "azienda.profilo";
    public EntitaTipo Entita => EntitaTipo.Azienda;
    public string Nome => "Profilo aziendale (AI)";
    public string Descrizione => "Legge il sito e una ricerca web e propone i campi del profilo: descrizione dei servizi, competenze data/database e partnership (il gruppo solo se non trova altro). Se trova il sito ufficiale e questo pubblica la Partita IVA, aggiorna il sito.";
    public string Risorsa => Risorse.Llm;
    public double SecondiStimati => 30;

    public async Task<string?> NonDisponibileAsync(IServiceProvider sp, CancellationToken ct)
    {
        if (await root.GetRequiredService<ModelloLlmFornitore>().ModelloAsync(ct) is not null) return null;
        await using var scope = root.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ImpostazioniApplicazione>().MotivoModelloAssenteAsync(ct);
    }

    public async Task<EsitoArricchimento> EseguiAsync(ContestoItem ctx, CancellationToken ct)
    {
        var modello = await root.GetRequiredService<ModelloLlmFornitore>().ModelloAsync(ct)
            ?? throw new ArricchimentoException(TipoErrore.NonValido, await ctx.Services.GetRequiredService<ImpostazioniApplicazione>().MotivoModelloAssenteAsync(ct));
        var svc = root.GetRequiredService<ProfiloAziendale>();
        var a = await AiutiAzienda.AziendaAsync(ctx, ctx.EntitaId, ct);
        ProfiloAziendaleRisultato r;
        try { r = await svc.GeneraAsync(modello, a.RagioneSociale, a.Citta, a.Sito, ct); }
        catch (ModelloTransitorioException ex) { throw new ArricchimentoException(TipoErrore.Transitorio, ex.Message, ex); }
        var esito = new EsitoArricchimento
        {
            Codice = r.DescrizioneServizi is null ? EsitiItem.NonTrovato : EsitiItem.Elaborato,
            Riepilogo = r.DescrizioneServizi is null ? "Nessuna informazione accertata" : "Profilo generato",
            Grezzo = r,
            Anomalia = r.DescrizioneServizi is null ? $"Nessuna informazione accertata sui servizi{(r.Note is null ? "" : $": {r.Note}")}" : null,
        };
        var fonti = string.Join("; ", r.Fonti);
        // Si propone un campo per ogni dato accertato (descrizione servizi, competenze, partnership): ognuno si accetta o
        // si rifiuta da solo. L'appartenenza al gruppo è il ripiego quando nessuno dei tre è stato trovato.
        // Le fonti restano nelle evidenze di ogni proposta, non diventano un campo a sé.
        var evidenze = $"Sintesi AI con {modello.Nome} dalle fonti: {fonti}{(r.Note is null ? "" : $". Note: {r.Note}")}";
        foreach (var (chiave, valore) in new (string Chiave, string? Valore)[]
        {
            ("descrizione_servizi", r.DescrizioneServizi),
            ("competenze_data_database", r.CompetenzeDataDatabase),
            ("partnership_tecnologiche", r.PartnershipTecnologiche),
        })
        {
            if (valore is null || !ctx.Rif.Campi.ContainsKey((EntitaTipo.Azienda, chiave))) continue;
            esito.Proposte.Add(new PropostaNuova($"custom.{chiave}", valore, 70, evidenze, SoloSeVuoto: true));
        }
        if (esito.Proposte.Count == 0 && r.AppartenenzaGruppo is not null && ctx.Rif.Campi.ContainsKey((EntitaTipo.Azienda, "appartenenza_gruppo")))
            esito.Proposte.Add(new PropostaNuova("custom.appartenenza_gruppo", r.AppartenenzaGruppo, 70, evidenze, SoloSeVuoto: true));

        var (sito, notaSito) = await SitoUfficialeAsync(a, r.SitoUfficiale, modello.Nome, ct);
        if (notaSito is not null) esito.Riepilogo += $"; sito: {notaSito}";
        if (sito is not null)
        {
            esito.Proposte.Add(sito);
            if (r.DescrizioneServizi is null)
            {
                esito.Codice = EsitiItem.Elaborato;
                esito.Riepilogo = $"Nessuna informazione accertata sui servizi; sito: {notaSito}";
            }
        }
        return esito;
    }

    /// <summary>
    /// Il sito ufficiale indicato dal modello diventa una proposta solo se il dominio è diverso da quello in anagrafica e non
    /// è un portale. Il modello può sbagliare, quindi decide la Partita IVA come in «Trova e verifica sito aziendale»
    ///: esatta sulla homepage o su una pagina contatti vale 100 e la proposta si applica con la soglia di quel job;
    /// un refuso di una cifra vale 80; il solo nome dell'azienda sulle pagine 60. Un'altra P.IVA, un sito che non risponde o
    /// senza alcuna prova non producono proposte. Il sito attuale si sostituisce da solo solo se risponde senza la P.IVA giusta:
    /// se la pubblica anch'esso (due domini validi), ne ha una quasi uguale o non risponde, il cambio si propone a 70.
    /// Restituisce la proposta e una nota per il riepilogo.
    /// </summary>
    private async Task<(PropostaNuova? Proposta, string? Nota)> SitoUfficialeAsync(Azienda a, string? indicato, string nomeModello,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(indicato)) return (null, null);
        var valore = indicato.Trim();
        if (!valore.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !valore.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            valore = "https://" + valore.TrimStart('/');
        var dominio = Domini.Registrabile(valore);
        if (dominio.Length == 0 || SiteChecker.NotACompanySite.Contains(dominio) || !Uri.TryCreate(valore, UriKind.Absolute, out var uri))
            return (null, $"{indicato} scartato (non è il sito di un'azienda)");
        if (!string.IsNullOrWhiteSpace(a.Sito) && Domini.Registrabile(a.Sito) == dominio) return (null, null);
        var url = uri.GetLeftPart(UriPartial.Authority) + "/";
        var origine = $"Sito ufficiale indicato da {nomeModello} nel materiale del profilo aziendale";
        if (string.IsNullOrWhiteSpace(a.PartitaIva))
            return (new PropostaNuova("sito", url, 60, $"{origine}. Nessuna Partita IVA in anagrafica per verificarlo: da confermare"),
                $"{url} da confermare (manca la P.IVA)");

        var checker = new SiteChecker(http, search);
        var v = await checker.ComparePartitaIvaAsync(a.PartitaIva, url, a.RagioneSociale, ct, a.Citta);
        switch (v.Status)
        {
            case "match":
                // Il materiale arriva dal web e la P.IVA è pubblica: un dominio estraneo può pubblicarla. Come in «Trova e
                // verifica sito aziendale», un sito in anagrafica si sostituisce da solo solo se risponde e non pubblica la
                // P.IVA giusta; se la pubblica anch'esso, se ne ha una quasi uguale o non risponde, decide una persona.
                var attuale = string.IsNullOrWhiteSpace(a.Sito) ? null
                    : (await checker.ComparePartitaIvaAsync(a.PartitaIva, a.Sito, a.RagioneSociale, ct, a.Citta)).Status;
                if (attuale == "match")
                    return (new PropostaNuova("sito", url, 70,
                            $"{origine}: pubblica la Partita IVA su {v.FoundOn}, ma la pubblica anche il sito attuale {a.Sito}: scegli quale tenere",
                            SogliaDi: VerificaSito.TipoJob),
                        $"{url} da confermare (anche il sito attuale pubblica la P.IVA)");
                if (attuale is not (null or "not_found" or "mismatch" or "no_site"))
                    return (new PropostaNuova("sito", url, 70,
                            $"{origine}: pubblica la Partita IVA su {v.FoundOn}, ma il sito attuale {a.Sito} non si può escludere (esito {attuale}): da confermare",
                            SogliaDi: VerificaSito.TipoJob),
                        $"{url} da confermare (sito attuale non verificabile)");
                return (new PropostaNuova("sito", url, 100, $"{origine}: pubblica la Partita IVA {v.Expected} su {v.FoundOn}",
                    SogliaDi: VerificaSito.TipoJob), $"{url} (P.IVA verificata)");
            case "near_match":
                return (new PropostaNuova("sito", url, 80, $"{origine}. {v.Note}", SogliaDi: VerificaSito.TipoJob),
                    $"{url} da confermare (P.IVA con una cifra diversa)");
            case "not_found" when v.NameStatus == "present":
                return (new PropostaNuova("sito", url, 60,
                        $"{origine}: non pubblica la Partita IVA {v.Expected}, ma riporta il nome dell'azienda su {v.NameFoundOn}: da confermare",
                        SogliaDi: VerificaSito.TipoJob),
                    $"{url} da confermare (P.IVA non pubblicata)");
            case "mismatch":
                return (null, $"{url} scartato (pubblica un'altra P.IVA: {string.Join(", ", v.Found)})");
            case "site_unreachable" or "site_blocked":
                return (null, $"{url} non verificabile (il sito non risponde)");
            default:
                return (null, $"{url} scartato (né P.IVA né nome dell'azienda sulle pagine)");
        }
    }
}
