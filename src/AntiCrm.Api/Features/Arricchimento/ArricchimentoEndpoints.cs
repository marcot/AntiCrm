using System.Diagnostics;
using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Entita;
using AntiCrm.Api.Features.Query;
using AntiCrm.Api.Features.Recenti;
using AntiCrm.Api.Features.Viste;
using AntiCrm.Api.Infrastructure;
using AntiCrm.Enrichment.Email;
using AntiCrm.Enrichment.LinkedIn;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Arricchimento;

public sealed record NuovoJobRequest(string Tipo, SelezioneRequest Selezione, JsonElement? Parametri);
public sealed record TuttiRequest(EntitaTipo Entita, SelezioneRequest Selezione);
public sealed record DecisioneRequest(List<long> Ids, string Azione);
public sealed record ImpostazioniRequest(Dictionary<string, int?> Soglie, LimitiRisorse Limiti, bool? ProxyEmailPubblici = null,
    int? NumeroProxyEmail = null, bool? VerificaProxySpamhaus = null, string? ChiaveSpamhaus = null,
    int? MinimoProxySpamhaus = null, bool? IndovinaEmailPrincipale = null, bool? ClassificaTipoAutomatico = null,
    int? MonitorInvioOutlookMinuti = null);
public sealed record OrdineRuoliRequest(List<string>? Ordine);
public sealed record PianificazioneRequest(string Nome, string Tipo, int VistaId, int FrequenzaGiorni, bool Attiva, int? OggettoCustomId = null);

public static class ArricchimentoEndpoints
{
    public static object JobDto(Job j, string? esito = null, string? livello = null, object? record = null,
        int? frequenzaGiorni = null, DateTime? prossimaEsecuzione = null, DateTime? inAttesaFino = null) => new
    {
        j.Id, j.Tipo, Entita = j.Entita.ToString(), j.Descrizione, Stato = j.Stato.ToString(), j.Totale, j.Completati, j.Falliti, j.Saltati,
        j.UtenteId, j.CreatoIl, j.AvviatoIl, j.FinitoIl, j.MotivoPausa, j.PianificazioneId, j.DopoJobId, Esito = esito, Livello = livello, Record = record,
        FrequenzaGiorni = frequenzaGiorni, ProssimaEsecuzione = prossimaEsecuzione, InAttesaFino = inAttesaFino,
    };

    /// <summary>
    /// Per i job attivi con item rimandati (un ritentativo o un controllo programmato, come il monitor Outlook),
    /// il prossimo tentativo più vicino: la pagina mostra «Esegui ora» solo per questi job.
    /// </summary>
    private static async Task<Dictionary<int, DateTime>> InAttesaAsync(AppDbContext db, IEnumerable<Job> jobs, CancellationToken ct)
    {
        var ids = jobs.Where(j => j.Stato is StatoJob.InCoda or StatoJob.InCorso).Select(j => j.Id).ToList();
        if (ids.Count == 0) return [];
        var ora = DateTime.UtcNow;
        var rimandati = await db.JobItems.AsNoTracking()
            .Where(i => ids.Contains(i.JobId) && i.Stato == StatoItem.InCoda && i.ProssimoTentativo != null && i.ProssimoTentativo > ora)
            .Select(i => new { i.JobId, Quando = i.ProssimoTentativo!.Value }).ToListAsync(ct);
        return rimandati.GroupBy(x => x.JobId).ToDictionary(g => g.Key, g => g.Min(x => x.Quando));
    }

    /// <summary>
    /// Per i job su un solo record, il riferimento al record (nome e id): nell'elenco Attività serve a capire
    /// su chi è stato lanciato l'arricchimento e ad aprirlo.
    /// </summary>
    private static async Task<Dictionary<int, object>> RecordSingoliAsync(AppDbContext db, IReadOnlyCollection<Job> jobs, CancellationToken ct)
    {
        var risultato = new Dictionary<int, object>();
        var singoli = jobs.Where(j => j.Totale == 1).ToList();
        if (singoli.Count == 0) return risultato;
        var ids = singoli.Select(j => j.Id).ToList();
        var items = await db.JobItems.Where(i => ids.Contains(i.JobId)).Select(i => new { i.JobId, i.EntitaId }).ToListAsync(ct);
        int? IdDi(Job j) => items.FirstOrDefault(x => x.JobId == j.Id)?.EntitaId;
        var aziendeIds = singoli.Where(j => j.Entita == EntitaTipo.Azienda).Select(IdDi).OfType<int>().Distinct().ToList();
        var contattiIds = singoli.Where(j => j.Entita == EntitaTipo.Contatto).Select(IdDi).OfType<int>().Distinct().ToList();
        var aziende = await db.Aziende.Where(a => aziendeIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.RagioneSociale, ct);
        var contatti = await db.Contatti.Where(c => contattiIds.Contains(c.Id)).Select(c => new { c.Id, Nome = c.Nome + (c.Cognome == null ? "" : " " + c.Cognome) })
            .ToDictionaryAsync(c => c.Id, c => c.Nome, ct);
        foreach (var j in singoli)
        {
            if (IdDi(j) is not { } entitaId) continue;
            var nome = j.Entita == EntitaTipo.Azienda ? aziende.GetValueOrDefault(entitaId) : contatti.GetValueOrDefault(entitaId);
            risultato[j.Id] = new { Entita = j.Entita.ToString(), Id = entitaId, Nome = nome ?? $"#{entitaId}" };
        }
        return risultato;
    }

    /// <summary>
    /// L'esito da mostrare nell'elenco Attività: conteggi degli stati finali per job su più record;
    /// per job singoli, l'ultimo errore o l'ultimo esito registrato con il suo livello.
    /// </summary>
    private static async Task<Dictionary<int, (string? Testo, string? Livello)>> EsitiAsync(AppDbContext db, IReadOnlyCollection<Job> jobs, CancellationToken ct)
    {
        var esiti = new Dictionary<int, (string?, string?)>();
        var multipli = jobs.Where(j => j.Totale > 1).ToList();
        if (multipli.Count > 0)
        {
            // Per i job su più record l'ultimo esito individuale è fuorviante: aggrega gli esiti espliciti degli item,
            // lasciando il dettaglio (compresi gli errori) nella pagina del job.
            var idsMultipli = multipli.Select(j => j.Id).ToList();
            var conteggi = await db.JobItems.Where(i => idsMultipli.Contains(i.JobId) &&
                    (i.Esito != null || i.Stato == StatoItem.Completato || i.Stato == StatoItem.Fallito || i.Stato == StatoItem.Saltato || i.Stato == StatoItem.Annullato))
                .GroupBy(i => new { i.JobId, i.Esito, i.Stato })
                .Select(g => new { g.Key.JobId, g.Key.Esito, g.Key.Stato, Numero = g.Count() }).ToListAsync(ct);
            foreach (var j in multipli)
            {
                var parti = conteggi.Where(c => c.JobId == j.Id)
                    .Select(c => (
                        Ordine: EsitiItem.Ordine(c.Esito),
                        // Item senza codice (righe precedenti a questa versione): ordine fisso per stato.
                        Stato: c.Esito is null ? c.Stato switch
                        {
                            StatoItem.Completato => 0,
                            StatoItem.Fallito => 1,
                            StatoItem.Saltato => 2,
                            _ => 3,
                        } : 0,
                        Label: EsitiItem.Etichetta(c.Esito) ?? c.Stato switch
                        {
                            StatoItem.Completato => "Completati",
                            StatoItem.Fallito => "Non riusciti",
                            StatoItem.Saltato => "Saltati",
                            _ => "Annullati",
                        },
                        c.Numero))
                    .OrderBy(x => x.Ordine).ThenBy(x => x.Stato).ThenByDescending(x => x.Numero)
                    .Select(x => $"{x.Label}: {x.Numero}").ToList();
                if (parti.Count > 0)
                    esiti[j.Id] = (string.Join(" · ", parti), conteggi.Any(c => c.JobId == j.Id &&
                        (EsitiItem.Livello(c.Esito) == Livelli.Errore || (c.Esito is null && c.Stato == StatoItem.Fallito))) ? Livelli.Errore : Livelli.Info);
                else if (j.MotivoPausa is { Length: > 0 } motivo && j.Stato is StatoJob.InPausa or StatoJob.Fallito)
                    esiti[j.Id] = (motivo, Livelli.Errore);
            }
        }

        var singoli = jobs.Where(j => j.Totale <= 1).ToList();
        if (singoli.Count == 0) return esiti;
        var ids = singoli.Select(j => j.Id).ToList();
        var ultimi = await db.JobItems.Where(i => ids.Contains(i.JobId) && i.FinitoIl != null)
            .GroupBy(i => i.JobId).Select(g => new { JobId = g.Key, Id = g.Max(x => x.Id) }).ToListAsync(ct);
        var ultimiFalliti = await db.JobItems.Where(i => ids.Contains(i.JobId) && i.Stato == StatoItem.Fallito)
            .GroupBy(i => i.JobId).Select(g => new { JobId = g.Key, Id = g.Max(x => x.Id) }).ToListAsync(ct);
        var itemIds = ultimi.Select(x => x.Id).Concat(ultimiFalliti.Select(x => x.Id)).Distinct().ToList();
        var items = await db.JobItems.Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);

        foreach (var j in singoli)
        {
            if (ultimiFalliti.FirstOrDefault(x => x.JobId == j.Id) is { } f && items.TryGetValue(f.Id, out var fallito))
                esiti[j.Id] = (ConEtichetta(fallito, fallito.Errore ?? $"record #{fallito.EntitaId}: non riuscito"), Livelli.Errore);
            else if (j.MotivoPausa is { Length: > 0 } motivo && j.Stato is StatoJob.InPausa or StatoJob.Fallito)
                esiti[j.Id] = (motivo, Livelli.Errore);
            else if (ultimi.FirstOrDefault(x => x.JobId == j.Id) is { } u && items.TryGetValue(u.Id, out var concluso))
            {
                var (testo, livello) = RiepilogoELivello(concluso);
                esiti[j.Id] = (ConEtichetta(concluso, testo), livello);
            }
        }
        return esiti;
    }

    /// <summary>All'esito esplicito antepone la sua etichetta, così il testo resta comprensibile anche fuori dal job.</summary>
    private static string? ConEtichetta(JobItem i, string? testo) =>
        EsitiItem.Etichetta(i.Esito) is { } etichetta ? (testo is { Length: > 0 } ? $"{etichetta}: {testo}" : etichetta) : testo;

    /// <summary>
    /// Ordine di "Tutti gli arricchimenti": (tipo, tipo da cui dipende). Un passo parte quando il precedente è concluso,
    /// così ad esempio la verifica d'impiego usa il profilo appena agganciato.
    /// </summary>
    public static readonly (string Tipo, string? Dopo)[] CatenaContatto =
    [
        ("linkedin.cerca-contatto", null),
        ("linkedin.importa-profilo", "linkedin.cerca-contatto"),
        ("linkedin.verifica-impiego", "linkedin.cerca-contatto"),
        ("email.indovina", null),
        ("email.verifica", "email.indovina"),
    ];

    public static readonly (string Tipo, string? Dopo)[] CatenaAzienda =
    [
        ("azienda.verifica-sito", null),
        ("azienda.trova-linkedin", "azienda.verifica-sito"),
        ("azienda.trova-sito-da-linkedin", "azienda.trova-linkedin"),
        ("azienda.trova-referenti", "azienda.trova-linkedin"),
        ("azienda.email-personale", "azienda.trova-referenti"),
        ("azienda.profilo", "azienda.verifica-sito"),
        ("azienda.classifica-tipo", "azienda.profilo"),
        ("azienda.sito-e-contatto-reportaziende", null),
    ];

    /// <summary>Crea un job con gli id fissati alla creazione.</summary>
    public static Task<Job> CreaJobAsync(AppDbContext db, IArricchimento arr, IReadOnlyCollection<int> ids, string utenteId, string descrizione,
        int? pianificazioneId, string? parametri, CancellationToken ct, int? dopoJobId = null)
        => CreaJobConItemAsync(db, arr, ids.Select(id => (id, (string?)null)).ToArray(), utenteId, descrizione,
            pianificazioneId, parametri, ct, dopoJobId);

    /// <summary>Crea un job mantenendo i parametri specifici di ogni elemento.</summary>
    internal static async Task<Job> CreaJobConItemAsync(AppDbContext db, IArricchimento arr,
        IReadOnlyCollection<(int EntitaId, string? Parametri)> items, string utenteId, string descrizione,
        int? pianificazioneId, string? parametri, CancellationToken ct, int? dopoJobId = null)
    {
        var job = new Job
        {
            Tipo = arr.Tipo, Entita = arr.Entita, Stato = StatoJob.InCoda, Totale = items.Count, UtenteId = utenteId,
            CreatoIl = DateTime.UtcNow, Descrizione = descrizione, PianificazioneId = pianificazioneId, Parametri = parametri,
            DopoJobId = dopoJobId,
        };
        // Job ed elementi si pubblicano insieme: salvati in due tempi, il worker può vedere un job «InCoda» senza elementi, chiuderlo
        // subito come completato con 0 fatti e lasciare gli elementi in coda per sempre (visto in CI su runner lenti).
        await using var tx = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        db.Jobs.Add(job);
        await db.SaveChangesAsync(ct);
        foreach (var chunk in items.Chunk(1000))
        {
            db.JobItems.AddRange(chunk.Select(item => new JobItem
            {
                JobId = job.Id, EntitaId = item.EntitaId, Stato = StatoItem.InCoda, Parametri = item.Parametri,
            }));
            await db.SaveChangesAsync(ct);
        }
        if (tx is not null) await tx.CommitAsync(ct);
        db.ChangeTracker.Clear();
        return job;
    }

    public static void MapArricchimento(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();

        api.MapGet("/arricchimenti/tipi", async (RegistroArricchimenti reg, IServiceProvider sp, CancellationToken ct) =>
        {
            var list = new List<object>();
            foreach (var a in reg.Tutti.OrderBy(a => a.Entita).ThenBy(a => a.Nome))
                list.Add(new
                {
                    a.Tipo, Entita = a.Entita.ToString(), a.Nome, a.Descrizione, a.Risorsa, a.SecondiStimati,
                    NonDisponibile = await a.NonDisponibileAsync(sp, ct),
                    Pianificabile = PoliticaPianificazioni.Pianificabile(a.Tipo),
                    SoloDialog = PoliticaPianificazioni.SoloDialogDedicato.Contains(a.Tipo),
                });
            return Results.Ok(list);
        });

        // Pagina dell'Amministrazione (Ruoli cercati): la lettura è riservata all'Admin come la scrittura.
        api.MapGet("/arricchimenti/ruoli", async (HttpContext ctx, ImpostazioniArricchimento imp, CancellationToken ct) =>
        {
            var predefinito = People.CategorieRuoliDescrizioni.Select(c => c.Nome).ToList();
            var ordine = await imp.OrdineRuoliAsync(ct) ?? [.. Enumerable.Range(0, predefinito.Count)];
            return Results.Ok(new
            {
                modificabile = ctx.User.IsAdmin(),
                ordinePredefinito = predefinito,
                ruoli = ordine.Select((i, pos) => new { Priorita = pos + 1, People.CategorieRuoliDescrizioni[i].Nome, People.CategorieRuoliDescrizioni[i].Esempi }),
            });
        }).RequireAuthorization(p => p.RequireRole(Ruoli.Admin));

        api.MapPost("/jobs", async (NuovoJobRequest r, HttpContext ctx, AppDbContext db, QueryService qs,
            VisualizzazioniRecentiService recenti, RegistroArricchimenti reg, ImpostazioniArricchimento imp, JobWorker worker,
            IServiceProvider sp, CancellationToken ct) =>
        {
            var arr = reg.Trova(r.Tipo);
            if (arr is null) return Errore.Bad($"Arricchimento sconosciuto: {r.Tipo}");
            if (await arr.NonDisponibileAsync(sp, ct) is { } motivo) return Errore.Bad(motivo);
            if (await MotivoLimiteLinkedInAsync(db, arr, imp, ctx.User.Id(), ct) is { } limite) return Errore.Conflict(limite);
            var ids = await EntitaEndpoints.IdsAsync(arr.Entita, r.Selezione, qs, recenti, ctx.User.Id(), ct);
            if (ids.Count == 0) return Errore.Bad("Nessun record selezionato");
            if (ids.Count > 20000) return Errore.Bad("Troppi record in un solo job (massimo 20.000)");
            var descr = ids.Count == 1 ? $"{arr.Nome} su un record" : $"{arr.Nome} su {ids.Count} record";
            var job = await CreaJobAsync(db, arr, ids, ctx.User.Id(), descr, null, r.Parametri?.GetRawText(), ct);
            worker.Sveglia();
            return Results.Ok(new { job = JobDto(job), stimaSecondi = Math.Round(ids.Count * arr.SecondiStimati) });
        });

        // "Tutti gli arricchimenti disponibili": un job per tipo, concatenati dove un passo dipende dal precedente.
        api.MapPost("/jobs/tutti", async (TuttiRequest r, HttpContext ctx, AppDbContext db, QueryService qs,
            VisualizzazioniRecentiService recenti, RegistroArricchimenti reg, ImpostazioniArricchimento imp, JobWorker worker,
            IServiceProvider sp, CancellationToken ct) =>
        {
            var ids = await EntitaEndpoints.IdsAsync(r.Entita, r.Selezione, qs, recenti, ctx.User.Id(), ct);
            if (ids.Count == 0) return Errore.Bad("Nessun record selezionato");
            if (ids.Count > 20000) return Errore.Bad("Troppi record in un solo comando (massimo 20.000)");
            var creati = new Dictionary<string, Job>();
            var nonDisponibili = new List<object>();
            var dove = ids.Count == 1 ? "un record" : $"{ids.Count} record";
            foreach (var (tipo, dopo) in r.Entita == EntitaTipo.Azienda ? CatenaAzienda : CatenaContatto)
            {
                if (reg.Trova(tipo) is not { } arr) continue;
                if (await arr.NonDisponibileAsync(sp, ct) is { } motivo)
                {
                    nonDisponibili.Add(new { tipo, arr.Nome, motivo });
                    continue;
                }
                if (await MotivoLimiteLinkedInAsync(db, arr, imp, ctx.User.Id(), ct) is { } motivoLimite)
                {
                    nonDisponibili.Add(new { tipo, arr.Nome, motivo = motivoLimite });
                    continue;
                }
                // Se il passo precedente non è disponibile si aggancia a quello ancora prima (o parte subito).
                var prec = dopo;
                while (prec is not null && !creati.ContainsKey(prec))
                    prec = (r.Entita == EntitaTipo.Azienda ? CatenaAzienda : CatenaContatto).FirstOrDefault(x => x.Tipo == prec).Dopo;
                var job = await CreaJobAsync(db, arr, ids, ctx.User.Id(), $"{arr.Nome} su {dove} (tutti gli arricchimenti)", null, null, ct,
                    prec is null ? null : creati[prec].Id);
                creati[tipo] = job;
            }
            if (creati.Count == 0) return Errore.Bad("Nessun arricchimento disponibile: " + string.Join("; ", nonDisponibili.Select(x => x.ToString())));
            worker.Sveglia();
            return Results.Ok(new { jobs = creati.Values.Select(j => JobDto(j)), nonDisponibili });
        });

        // Operazioni di un record: in corso, in coda o concluse da poco (pannello sulla scheda).
        api.MapGet("/jobs/record", async (EntitaTipo entita, int id, AppDbContext db, HttpContext ctx, CancellationToken ct) =>
        {
            var limite = DateTime.UtcNow.AddMinutes(-30);
            var uid = ctx.User.Id();
            var admin = ctx.User.IsAdmin();
            var items = await db.JobItems.Include(i => i.Job)
                .Where(i => i.EntitaId == id && i.Job!.Entita == entita && (admin || i.Job.UtenteId == uid || i.Job.Tipo == "linkedin.traccia-impiego")
                    && (i.Stato == StatoItem.InCoda || i.Stato == StatoItem.InCorso || i.FinitoIl >= limite))
                .OrderByDescending(i => i.Id).Take(30).ToListAsync(ct);
            return Results.Ok(items.Select(i =>
            {
                var (riepilogo, livello) = RiepilogoELivello(i);
                return new
                {
                    Job = JobDto(i.Job!), ItemId = i.Id, StatoItem = i.Stato.ToString(), i.Tentativi, i.ProssimoTentativo, i.AvviatoIl, i.FinitoIl,
                    Riepilogo = riepilogo, Livello = livello, i.Errore, i.Esito, EsitoEtichetta = EsitiItem.Etichetta(i.Esito),
                };
            }));
        });

        // Elenco Attività: prima i job in pausa (da riprendere), poi i job in esecuzione e infine tutti gli altri;
        // dentro i gruppi resta l'ordinamento corrente dal più recente. L'ordine si applica prima della paginazione.
        api.MapGet("/jobs", async (string? stato, string? tipo, int? page, AppDbContext db, HttpContext ctx, CancellationToken ct) =>
        {
            const int size = 50;
            var q = db.Jobs.AsQueryable();
            // Ogni utente vede i propri job; l'Admin vede tutti.
            if (!ctx.User.IsAdmin()) q = q.Where(j => j.UtenteId == ctx.User.Id() || j.Tipo == "linkedin.traccia-impiego");
            // I job conclusi eliminabili in blocco: si contano prima dei filtri della lista, che non limitano l'azione globale.
            var conclusi = await q.CountAsync(j => j.Stato == StatoJob.Completato || j.Stato == StatoJob.Fallito || j.Stato == StatoJob.Annullato, ct);
            if (!string.IsNullOrWhiteSpace(tipo)) q = q.Where(j => j.Tipo == tipo);
            if (stato == "attivi") q = q.Where(j => j.Stato == StatoJob.InCoda || j.Stato == StatoJob.InCorso || j.Stato == StatoJob.InPausa);
            var totale = await q.CountAsync(ct);
            var jobs = await q.OrderByDescending(j => j.Stato == StatoJob.InPausa)
                .ThenByDescending(j => j.Stato == StatoJob.InCorso)
                .ThenByDescending(j => j.Id)
                .Skip((Math.Max(page ?? 1, 1) - 1) * size).Take(size).ToListAsync(ct);
            // I job nati da una pianificazione mostrano frequenza e prossima esecuzione calcolate dal piano.
            var pianoIds = jobs.Select(j => j.PianificazioneId).Where(x => x is not null).Select(x => x!.Value).Distinct().ToList();
            var piani = await db.Pianificazioni.AsNoTracking()
                .Where(p => pianoIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, ct);
            var esiti = await EsitiAsync(db, jobs, ct);
            var record = await RecordSingoliAsync(db, jobs, ct);
            var inAttesa = await InAttesaAsync(db, jobs, ct);
            return Results.Ok(new { total = totale, conclusi, jobs = jobs.Select(j =>
            {
                var piano = j.PianificazioneId is { } pid ? piani.GetValueOrDefault(pid) : null;
                var prossima = piano is { Attiva: true, UltimaEsecuzione: { } ultima }
                    ? (DateTime?)ultima.AddDays(piano.FrequenzaGiorni)
                    : null;
                return JobDto(j, esiti.GetValueOrDefault(j.Id).Testo, esiti.GetValueOrDefault(j.Id).Livello, record.GetValueOrDefault(j.Id),
                    piano?.FrequenzaGiorni, prossima, inAttesa.TryGetValue(j.Id, out var fino) ? fino : null);
            }) });
        });

        api.MapGet("/jobs/{id:int}", async (int id, StatoItem? stato, string? esito, int? page, AppDbContext db, HttpContext ctx, CancellationToken ct) =>
        {
            var job = await db.Jobs.FindAsync([id], ct);
            // Un job di un altro utente risponde come se non esistesse.
            if (job is null || !JobAccesso.PuoVedere(ctx, job)) return Errore.NotFound();
            var q = db.JobItems.Where(i => i.JobId == id);
            if (stato is { } s) q = q.Where(i => i.Stato == s);
            if (!string.IsNullOrEmpty(esito)) q = q.Where(i => i.Esito == esito);
            const int size = 100;
            var total = await q.CountAsync(ct);
            var items = await q.OrderBy(i => i.Id).Skip((Math.Max(page ?? 1, 1) - 1) * size).Take(size).ToListAsync(ct);
            var ids = items.Select(i => i.EntitaId).ToList();
            var nomi = job.Entita == EntitaTipo.Azienda
                ? await db.Aziende.Where(a => ids.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.RagioneSociale, ct)
                : await db.Contatti.Where(c => ids.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Nome + (c.Cognome == null ? "" : " " + c.Cognome), ct);
            // Tabella riassuntiva della scheda: conteggio per esito esplicito, prima le difficoltà.
            var conteggi = await db.JobItems.Where(i => i.JobId == id && i.Esito != null)
                .GroupBy(i => i.Esito).Select(g => new { Codice = g.Key!, Numero = g.Count() }).ToListAsync(ct);
            var esiti = conteggi.Select(c => new { c.Codice, Etichetta = EsitiItem.Etichetta(c.Codice), Livello = EsitiItem.Livello(c.Codice), c.Numero })
                .OrderBy(x => EsitiItem.Ordine(x.Codice)).ThenByDescending(x => x.Numero).ToList();
            var inAttesaJob = await InAttesaAsync(db, [job], ct);
            return Results.Ok(new
            {
                job = JobDto(job, inAttesaFino: inAttesaJob.TryGetValue(job.Id, out var fino) ? fino : null),
                total,
                esiti,
                items = items.Select(i => new
                {
                    i.Id, i.EntitaId, Nome = nomi.GetValueOrDefault(i.EntitaId, $"#{i.EntitaId}"), Stato = i.Stato.ToString(), i.Tentativi,
                    i.AvviatoIl, i.FinitoIl, i.Errore, Riepilogo = Riepilogo(i.Risultato), Risultato = i.Risultato, i.ProssimoTentativo,
                    i.Esito, EsitoEtichetta = EsitiItem.Etichetta(i.Esito), EsitoLivello = EsitiItem.Livello(i.Esito),
                }),
            });
        });

        // Azzera tutti i job e i loro item (Admin): utile per ripulire le attività senza toccare il database.
        // Le proposte nate da questi job mantengono i loro campi, perdono solo il riferimento al job di origine.
        api.MapPost("/jobs/azzera", async (HttpContext ctx, AppDbContext db, JobWorker worker, CancellationToken ct) =>
        {
            if (!ctx.User.IsAdmin()) return Errore.Forbidden();
            if (await AttivitaInCorsoAsync(db, ct) is { } motivo) return Errore.Conflict(motivo);
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            // Le proposte hanno FK verso Job e JobItem: si staccano prima di cancellare i job.
            await db.Proposte.Where(p => p.JobId != null)
                .ExecuteUpdateAsync(u => u.SetProperty(p => p.JobId, (int?)null).SetProperty(p => p.JobItemId, (long?)null), ct);
            // Gli items si cancellano con il job (cascade), ma lo facciamo esplicitamente per il conteggio.
            var jobItems = await db.JobItems.ExecuteDeleteAsync(ct);
            var job = await db.Jobs.ExecuteDeleteAsync(ct);
            await tx.CommitAsync(ct);
            worker.Sveglia();
            return Results.Ok(new { jobItems, job });
        });

        // Elimina in blocco i job conclusi (Completato, Fallito, Annullato) e i loro item. A differenza di
        // /jobs/azzera non tocca le attività in coda, in corso o in pausa: si può ripulire l'elenco mentre altre
        // girano. Le proposte nate da questi job restano in Proposte, senza il riferimento al job di origine.
        api.MapPost("/jobs/azzera-completati", async (HttpContext ctx, AppDbContext db, JobWorker worker, CancellationToken ct) =>
        {
            if (!ctx.User.IsAdmin()) return Errore.Forbidden();
            // Il sottoinsieme resta sul database: nessun elenco di id da materializzare.
            var conclusi = db.Jobs.Where(j => j.Stato == StatoJob.Completato || j.Stato == StatoJob.Fallito || j.Stato == StatoJob.Annullato);
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            // Le proposte hanno FK verso Job e JobItem: si staccano prima di cancellare i job.
            await db.Proposte.Where(p => conclusi.Any(j => j.Id == p.JobId))
                .ExecuteUpdateAsync(u => u.SetProperty(p => p.JobId, (int?)null).SetProperty(p => p.JobItemId, (long?)null), ct);
            // Gli items si cancellano con il job (cascade), ma lo facciamo esplicitamente per il conteggio.
            var jobItems = await db.JobItems.Where(i => conclusi.Any(j => j.Id == i.JobId)).ExecuteDeleteAsync(ct);
            var job = await conclusi.ExecuteDeleteAsync(ct);
            await tx.CommitAsync(ct);
            worker.Sveglia();
            return Results.Ok(new { jobItems, job });
        });

        // Ferma tutti i job attivi (in coda, in corso o in pausa): i propri, oppure tutti per un amministratore.
        api.MapPost("/jobs/ferma-tutti", async (HttpContext ctx, AppDbContext db, JobWorker worker, CancellationToken ct) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var utenteId = ctx.User.Id();
            var admin = ctx.User.IsAdmin();
            var attivi = await db.Jobs.Where(j => (admin || (j.UtenteId == utenteId && j.Tipo != "linkedin.traccia-impiego")) &&
                (j.Stato == StatoJob.InCoda || j.Stato == StatoJob.InCorso || j.Stato == StatoJob.InPausa)).ToListAsync(ct);
            foreach (var job in attivi) await AnnullaJobAsync(db, job, ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            worker.Sveglia();
            return Results.Ok(new { fermati = attivi.Count });
        });

        api.MapPost("/jobs/{id:int}/{azione}", async (int id, string azione, HttpContext ctx, AppDbContext db, JobWorker worker,
            RegistroArricchimenti registro, ImpostazioniArricchimento imp, CancellationToken ct) =>
        {
            var job = await db.Jobs.FindAsync([id], ct);
            if (job is null) return Errore.NotFound();
            if (job.Tipo == "linkedin.traccia-impiego" && !ctx.User.IsAdmin())
                return Errore.Forbidden("Solo un amministratore può gestire il job di tracking");
            if (job.UtenteId != ctx.User.Id() && !ctx.User.IsAdmin()) return Errore.Forbidden("Puoi gestire solo i tuoi job");
            // L'eliminazione definitiva è riservata all'Amministratore.
            if (azione == "elimina" && !ctx.User.IsAdmin()) return Errore.Forbidden("Solo un amministratore può eliminare un'attività");
            switch (azione)
            {
                case "pausa" when job.Stato is StatoJob.InCoda or StatoJob.InCorso:
                    job.Stato = StatoJob.InPausa;
                    job.MotivoPausa = "Messo in pausa da un utente";
                    break;
                case "riprendi" when job.Stato is StatoJob.InPausa:
                    if (await MotivoLimiteLinkedInJobAsync(db, job, registro, imp, ct) is { } motivoLimiteRiprendi) return Errore.Conflict(motivoLimiteRiprendi);
                    job.Stato = StatoJob.InCoda;
                    job.MotivoPausa = null;
                    break;
                case "riprova" when job.Stato is StatoJob.Completato or StatoJob.Fallito:
                    if (await MotivoLimiteLinkedInJobAsync(db, job, registro, imp, ct) is { } motivoLimiteRiprova) return Errore.Conflict(motivoLimiteRiprova);
                    if (job.PianificazioneId is { } pianificazioneId && await db.Jobs.AnyAsync(j => j.PianificazioneId == pianificazioneId && j.Id != id &&
                        (j.Stato == StatoJob.InCoda || j.Stato == StatoJob.InCorso || j.Stato == StatoJob.InPausa), ct))
                        return Errore.Conflict("Questa verifica è già in esecuzione");
                    await db.JobItems.Where(i => i.JobId == id && i.Stato == StatoItem.Fallito)
                        .ExecuteUpdateAsync(u => u.SetProperty(i => i.Stato, StatoItem.InCoda).SetProperty(i => i.Tentativi, 0)
                            .SetProperty(i => i.Esito, (string?)null), ct);
                    job.Stato = StatoJob.InCoda;
                    job.FinitoIl = null;
                    break;
                case "riavvia" when job.Stato == StatoJob.Annullato:
                    if (await MotivoLimiteLinkedInJobAsync(db, job, registro, imp, ct) is { } motivoLimiteRiavvia) return Errore.Conflict(motivoLimiteRiavvia);
                    if (job.PianificazioneId is { } pianificazioneAnnullata && await db.Jobs.AnyAsync(j => j.PianificazioneId == pianificazioneAnnullata && j.Id != id &&
                        (j.Stato == StatoJob.InCoda || j.Stato == StatoJob.InCorso || j.Stato == StatoJob.InPausa), ct))
                        return Errore.Conflict("Questa verifica è già in esecuzione");
                    var ripartiti = await db.JobItems.Where(i => i.JobId == id && i.Stato == StatoItem.Annullato)
                        .ExecuteUpdateAsync(u => u.SetProperty(i => i.Stato, StatoItem.InCoda).SetProperty(i => i.Tentativi, 0)
                            .SetProperty(i => i.Esito, (string?)null).SetProperty(i => i.FinitoIl, (DateTime?)null), ct);
                    job.Saltati = Math.Max(0, job.Saltati - ripartiti);
                    job.Stato = StatoJob.InCoda;
                    job.FinitoIl = null;
                    job.MotivoPausa = null;
                    break;
                case "rifai" when job.Stato == StatoJob.Completato:
                    if (registro.Trova(job.Tipo) is not { } arr) return Errore.Bad($"Tipo di arricchimento sconosciuto: {job.Tipo}");
                    if (await MotivoLimiteLinkedInAsync(db, arr, imp, ctx.User.Id(), ct) is { } motivo) return Errore.Conflict(motivo);
                    var items = await db.JobItems.Where(i => i.JobId == id).OrderBy(i => i.Id)
                        .Select(i => new { i.EntitaId, i.Parametri }).ToListAsync(ct);
                    if (items.Count == 0) return Errore.Conflict("Questa attività non contiene record da rifare");
                    var nuovo = await CreaJobConItemAsync(db, arr, items.Select(i => (i.EntitaId, i.Parametri)).ToArray(),
                        ctx.User.Id(), $"{job.Descrizione} (rifatto dal job #{job.Id})", null, job.Parametri, ct);
                    worker.Sveglia();
                    return Results.Ok(JobDto(nuovo));
                case "esegui-ora" when job.Stato is StatoJob.InCoda or StatoJob.InCorso:
                    // Anticipa ad adesso gli item rimandati (ritentativi e controlli programmati); il worker li prende al giro successivo.
                    var adesso = DateTime.UtcNow;
                    var anticipati = await db.JobItems
                        .Where(i => i.JobId == id && i.Stato == StatoItem.InCoda && i.ProssimoTentativo != null && i.ProssimoTentativo > adesso)
                        .ExecuteUpdateAsync(u => u.SetProperty(i => i.ProssimoTentativo, (DateTime?)null), ct);
                    if (anticipati == 0) return Errore.Conflict("Questo job non ha elementi in attesa da eseguire");
                    break;
                case "annulla" when job.Stato is StatoJob.InCoda or StatoJob.InCorso or StatoJob.InPausa:
                    await AnnullaJobAsync(db, job, ct);
                    break;
                case "elimina" when job.Stato is StatoJob.Completato or StatoJob.Fallito or StatoJob.Annullato:
                    // Amministratore: rimuove definitivamente un'attività conclusa. Le proposte nate da questo job restano
                    // utilizzabili (in Proposte): perdono solo il riferimento all'attività di origine.
                    await db.Proposte.Where(p => p.JobId == id)
                        .ExecuteUpdateAsync(u => u.SetProperty(p => p.JobId, (int?)null).SetProperty(p => p.JobItemId, (long?)null), ct);
                    // Gli item si cancellano da soli con il job (cascade); i job che dipendevano da questo
                    // (catena «Tutti») ripartono: il worker non trova più l'antecedente e procede.
                    db.Jobs.Remove(job);
                    break;
                default:
                    return Errore.Conflict($"Azione \"{azione}\" non possibile su un job {job.Stato}");
            }
            await db.SaveChangesAsync(ct);
            worker.Sveglia();
            return Results.Ok(JobDto(job));
        });

        // Avanzamento in tempo reale (Server-Sent Events). id = 0: tutti i job.
        api.MapGet("/jobs/{id:int}/events", async (int id, HttpContext ctx, AppDbContext db, JobEventi eventi) =>
        {
            var job = id == 0 ? null : await db.Jobs.AsNoTracking().FirstOrDefaultAsync(j => j.Id == id, ctx.RequestAborted);
            if (id < 0 || (id != 0 && (job is null || !JobAccesso.PuoVedere(ctx, job))))
            {
                ctx.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }
            ctx.Response.Headers.ContentType = "text/event-stream";
            ctx.Response.Headers.CacheControl = "no-cache";
            ctx.Response.Headers["X-Accel-Buffering"] = "no";
            var (sub, reader) = eventi.Iscrivi(id);
            try
            {
                await ctx.Response.WriteAsync(": ok\n\n", ctx.RequestAborted);
                await ctx.Response.Body.FlushAsync(ctx.RequestAborted);
                while (!ctx.RequestAborted.IsCancellationRequested)
                {
                    using var cts = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
                    cts.CancelAfter(TimeSpan.FromSeconds(20));
                    try
                    {
                        var e = await reader.ReadAsync(cts.Token);
                        if (id == 0 && !ctx.User.IsAdmin())
                        {
                            var visibile = await db.Jobs.AsNoTracking().AnyAsync(j => j.Id == e.JobId &&
                                (j.UtenteId == ctx.User.Id() || j.Tipo == "linkedin.traccia-impiego"), ctx.RequestAborted);
                            if (!visibile) continue;
                        }
                        await ctx.Response.WriteAsync($"data: {JsonSerializer.Serialize(e, ProposteService.Json)}\n\n", ctx.RequestAborted);
                    }
                    catch (OperationCanceledException) when (!ctx.RequestAborted.IsCancellationRequested)
                    {
                        await ctx.Response.WriteAsync(": ping\n\n", ctx.RequestAborted);
                    }
                    await ctx.Response.Body.FlushAsync(ctx.RequestAborted);
                }
            }
            catch (OperationCanceledException) { }
            finally { eventi.Annulla(sub); }
        });

        // ---- Proposte
        api.MapGet("/proposte", async (StatoProposta? stato, string? tipo, EntitaTipo? entita, int? entitaId, int? aziendaId, int? jobId, int? confMin,
            long? propostaId, int? page, AppDbContext db, CancellationToken ct) =>
        {
            var q = db.Proposte.AsQueryable();
            // Una proposta mostra valori di un record: solo su record visibili all'utente (i filtri EF valgono anche qui).
            q = q.Where(p => (p.Entita == EntitaTipo.Azienda && db.Aziende.Any(a => a.Id == p.EntitaId))
                || (p.Entita == EntitaTipo.Contatto && db.Contatti.Any(c => c.Id == p.EntitaId))
                || (p.Entita != EntitaTipo.Azienda && p.Entita != EntitaTipo.Contatto && db.RecordOggetto.Any(r => r.Id == p.EntitaId)));
            q = q.Where(p => p.Stato == (stato ?? StatoProposta.InAttesa));
            if (!string.IsNullOrEmpty(tipo)) q = q.Where(p => p.Tipo == tipo);
            if (entita is { } e) q = q.Where(p => p.Entita == e);
            if (entitaId is { } eid) q = q.Where(p => p.EntitaId == eid);
            if (aziendaId is { } aid) q = q.Where(p => p.AziendaId == aid);
            if (jobId is { } jid) q = q.Where(p => p.JobId == jid);
            if (confMin is { } cm) q = q.Where(p => p.Confidenza >= cm);
            if (propostaId is { } pid) q = q.Where(p => p.Id == pid);
            const int size = 50;
            var total = await q.CountAsync(ct);
            var rows = await q.OrderByDescending(p => p.Confidenza).ThenByDescending(p => p.Id).Skip((Math.Max(page ?? 1, 1) - 1) * size).Take(size).ToListAsync(ct);
            var aziende = rows.Select(r => r.AziendaId).OfType<int>().Distinct().ToList();
            var contatti = rows.Where(r => r.Entita == EntitaTipo.Contatto).Select(r => r.EntitaId).Distinct().ToList();
            var na = await db.Aziende.Where(a => aziende.Contains(a.Id))
                .Select(a => new { a.Id, a.RagioneSociale, a.Citta, a.Provincia }).ToDictionaryAsync(a => a.Id, ct);
            var nc = await db.Contatti.Where(c => contatti.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Nome + (c.Cognome == null ? "" : " " + c.Cognome), ct);
            return Results.Ok(new
            {
                total,
                rows = rows.Select(p => new
                {
                    p.Id, Entita = p.Entita.ToString(), p.EntitaId, p.AziendaId, p.Tipo, p.Campo, p.ValoreAttuale, p.ValoreProposto, p.Confidenza,
                    p.Evidenze, p.JobItemId, p.JobId, Stato = p.Stato.ToString(), p.CreataIl, p.DecisaIl, p.DecisaDa,
                    Azienda = p.AziendaId is { } x ? na.GetValueOrDefault(x)?.RagioneSociale : null,
                    AziendaCitta = p.AziendaId is { } y ? na.GetValueOrDefault(y)?.Citta : null,
                    AziendaProvincia = p.AziendaId is { } z ? na.GetValueOrDefault(z)?.Provincia : null,
                    Contatto = p.Entita == EntitaTipo.Contatto ? nc.GetValueOrDefault(p.EntitaId) : null,
                }),
            });
        });

        api.MapPost("/proposte/decidi", async (DecisioneRequest r, HttpContext ctx, IServiceScopeFactory scopes, CancellationToken ct) =>
        {
            if (r.Azione is not ("applica" or "rifiuta")) return Errore.Bad("Azione non valida");
            int ok = 0;
            var errori = new List<string>();
            var dalBlocco = Stopwatch.StartNew();
            foreach (var id in r.Ids.Distinct().Take(5000))
            {
                // Con molte proposte il database non va tenuto occupato di continuo: SQLite non ha una coda equa per la scrittura
                // e gli altri scrittori (worker, utenti) restano in attesa. Ogni ~200 ms di lavoro si lascia libero per altrettanto.
                if (dalBlocco.ElapsedMilliseconds >= 200)
                {
                    await Task.Delay(dalBlocco.Elapsed, CancellationToken.None);
                    dalBlocco.Restart();
                }
                // Uno scope per proposta: un errore di validazione non contamina le altre.
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var svc = scope.ServiceProvider.GetRequiredService<ProposteService>();
                var p = await db.Proposte.FindAsync([id], ct);
                if (p is null || p.Stato != StatoProposta.InAttesa) continue;
                if (r.Azione == "rifiuta")
                {
                    await svc.RifiutaAsync(p, ctx.User.Id(), ct);
                    ok++;
                    continue;
                }
                var rif = await Riferimenti.LoadAsync(db, ct);
                if (await svc.ApplicaAsync(p, ctx.User.Id(), rif, ct) is { } err) errori.Add($"#{id}: {err}");
                else ok++;
            }
            return Results.Ok(new { ok, errori });
        });

        // La programmazione è consultabile da tutti gli utenti autenticati; le mutazioni restano Admin.
        api.MapGet("/pianificazioni", async (AppDbContext db, CancellationToken ct) =>
            Results.Ok(await ElencoPianificazioniAsync(db, ct)));

        // ---- Impostazioni (Admin)
        var admin = app.MapGroup("/api/admin").RequireAuthorization(p => p.RequireRole(Ruoli.Admin));
        // Alias mantenuto per i client Admin esistenti; la consultazione pubblica è disponibile sopra.
        admin.MapGet("/pianificazioni", async (AppDbContext db, CancellationToken ct) =>
            Results.Ok(await ElencoPianificazioniAsync(db, ct)));
        admin.MapGet("/arricchimenti", async (ImpostazioniArricchimento imp, AppDbContext db, IEmailProxyPool proxyPool,
            CancellationToken ct) =>
        {
            var pool = (proxyPool as IEmailProxyPoolDiagnostics)?.Diagnostics();
            var linkedinUso = await JobWorker.LinkedInUsoOggiAsync(db, ct);
            // Il budget è per account: l'avviso sul limite segue l'account più vicino al tetto.
            var linkedinOggi = linkedinUso.Count == 0 ? 0 : linkedinUso.Max(u => u.Totale);
            return Results.Ok(new
            {
                soglie = await imp.SoglieAsync(ct),
                limiti = await imp.LimitiAsync(ct),
                linkedinOggi,
                linkedinUso,
                predefiniti = LimitiRisorse.Predefiniti with { LinkedInGiornaliero = imp.LinkedInGiornalieroPredefinito() },
                profili = LimitiRisorse.Profili.Select(x => new { x.Id, x.Workers, x.Smtp, x.Web, x.Llm }),
                cpu = Environment.ProcessorCount,
                proxyEmailPubblici = await imp.ProxyEmailPubbliciAsync(ct),
                numeroProxyEmail = await imp.NumeroProxyEmailAsync(ct),
                minimoProxySpamhaus = await imp.MinimoProxySpamhausAsync(ct),
                verificaProxySpamhaus = await imp.VerificaProxySpamhausAsync(ct),
                spamhaus = await imp.SpamhausInfoAsync(ct),
                indovinaEmailPrincipale = await imp.IndovinaEmailPrincipaleAttivoAsync(ct),
                classificaTipoAutomatico = await imp.ClassificaTipoAutomaticoAttivoAsync(ct),
                monitorInvioOutlookMinuti = await imp.MonitorInvioOutlookMinutiAsync(ct),
                // Stato del pool, senza indirizzi: quanti proxy validi sono pronti adesso e se una ricerca è in corso.
                proxyPool = pool is null ? null : new
                {
                    caricato = pool.Loaded,
                    pronti = pool.Ready,
                    inCorso = pool.Refreshing,
                    ultimoRefresh = pool.LastRefresh,
                    errore = pool.LastRefreshStats?.Error,
                },
            });
        });
        admin.MapPost("/engine/{azione}", async (string azione, ImpostazioniArricchimento imp, JobWorker worker, CancellationToken ct) =>
        {
            var attivo = azione.ToLowerInvariant() switch
            {
                "avvia" => true,
                "ferma" => false,
                _ => (bool?)null,
            };
            if (attivo is not { } valore) return Errore.Bad("Azione engine non riconosciuta: usa avvia o ferma");
            await imp.SalvaEngineAttivoAsync(valore, ct);
            // Il worker potrebbe essere in attesa: il nuovo stato deve avere effetto subito.
            worker.Sveglia();
            return Results.Ok(new { attivo = valore });
        });
        // Scarta i proxy SOCKS5 pronti e riavvia subito la loro individuazione in background: il refresh può
        // durare minuti, l'esito arriva nel log di sistema (verifica-email.proxy-refresh) e in Diagnostica.
        admin.MapPost("/arricchimenti/proxy/rigenera", (IEmailProxyPool pool, IHostApplicationLifetime lifetime,
            ILoggerFactory loggers) =>
        {
            if (pool is not IEmailProxyPoolReset reset)
                return Errore.Bad("Il pool dei proxy in uso non si può rigenerare");
            if (!reset.Invalidate())
                return Errore.Conflict("È già in corso un'individuazione dei proxy: attendi che finisca e riprova");
            var logger = loggers.CreateLogger("VerificaEmail.Proxy");
            var ct = lifetime.ApplicationStopping;
            _ = Task.Run(async () =>
            {
                try { await pool.PrepareAsync(ct); }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
                catch (Exception ex)
                {
                    // Le statistiche dell'errore sono già nel log di sistema: qui basta la traccia tecnica.
                    logger.LogWarning(ex, "Rigenerazione dei proxy non riuscita");
                }
            }, CancellationToken.None);
            return Results.Accepted();
        });
        admin.MapPut("/arricchimenti", async (ImpostazioniRequest r, ImpostazioniArricchimento imp, AppDbContext db, JobWorker worker, CancellationToken ct) =>
        {
            if (r.Limiti.Errore() is { } erroreLimiti) return Errore.Bad(erroreLimiti);
            if (r.NumeroProxyEmail is { } np && (np < 1 || np > ImpostazioniArricchimento.NumeroProxyEmailMax))
                return Errore.Bad($"Il numero di proxy per la verifica email deve essere fra 1 e {ImpostazioniArricchimento.NumeroProxyEmailMax}");
            if (r.MinimoProxySpamhaus is { } minProxy && (minProxy < 1 || minProxy > ImpostazioniArricchimento.MinimoProxySpamhausMax))
                return Errore.Bad($"Il minimo di proxy validi dopo Spamhaus deve essere fra 1 e {ImpostazioniArricchimento.MinimoProxySpamhausMax}");
            if (r.MonitorInvioOutlookMinuti is { } minutiMonitor && (minutiMonitor < 1 || minutiMonitor > ImpostazioniArricchimento.MonitorInvioOutlookMinutiMax))
                return Errore.Bad($"Il monitoraggio Outlook deve durare fra 1 e {ImpostazioniArricchimento.MonitorInvioOutlookMinutiMax} minuti");
            await imp.SalvaSoglieAsync(r.Soglie, ct);
            await imp.SalvaLimitiAsync(r.Limiti, ct);
            if (r.ProxyEmailPubblici is { } proxy) await imp.SalvaProxyEmailPubbliciAsync(proxy, ct);
            if (r.NumeroProxyEmail is { } numProxy) await imp.SalvaNumeroProxyEmailAsync(numProxy, ct);
            if (r.MinimoProxySpamhaus is { } minimoProxy) await imp.SalvaMinimoProxySpamhausAsync(minimoProxy, ct);
            if (r.ChiaveSpamhaus is not null) await imp.SalvaSpamhausQueryKeyAsync(r.ChiaveSpamhaus, ct);
            if (r.VerificaProxySpamhaus is { } spamhaus) await imp.SalvaVerificaProxySpamhausAsync(spamhaus, ct);
            if (r.IndovinaEmailPrincipale is { } indovina) await imp.SalvaIndovinaEmailPrincipaleAsync(indovina, ct);
            if (r.ClassificaTipoAutomatico is { } classifica) await imp.SalvaClassificaTipoAutomaticoAsync(classifica, ct);
            if (r.MonitorInvioOutlookMinuti is { } monitor) await imp.SalvaMonitorInvioOutlookMinutiAsync(monitor, ct);
            worker.Sveglia();
            return Results.NoContent();
        });

        admin.MapPut("/ruoli", async (OrdineRuoliRequest r, ImpostazioniArricchimento imp, CancellationToken ct) =>
        {
            var noti = People.CategorieRuoliDescrizioni.Select(c => c.Nome).ToHashSet();
            var ordine = r.Ordine ?? [];
            if (ordine.Count != noti.Count || ordine.Distinct().Count() != noti.Count || !ordine.All(noti.Contains))
                return Errore.Bad("Ordine non valido: servono tutte le categorie, una volta ciascuna");
            await imp.SalvaOrdineRuoliAsync(ordine, ct);
            return Results.NoContent();
        });

        admin.MapPost("/pianificazioni", async (PianificazioneRequest r, HttpContext ctx, AppDbContext db, RegistroArricchimenti reg, CancellationToken ct) =>
        {
            if (await ValidaPianificazioneAsync(r, ctx.User.Id(), db, reg, ct) is { } err) return Errore.Bad(err);
            var p = new Pianificazione { Nome = r.Nome.Trim(), Tipo = r.Tipo, VistaId = r.VistaId, OggettoCustomId = r.OggettoCustomId, FrequenzaGiorni = r.FrequenzaGiorni, Attiva = r.Attiva };
            db.Pianificazioni.Add(p);
            await db.SaveChangesAsync(ct);
            return Results.Ok(p);
        });
        admin.MapPut("/pianificazioni/{id:int}", async (int id, PianificazioneRequest r, HttpContext ctx, AppDbContext db, RegistroArricchimenti reg, CancellationToken ct) =>
        {
            var p = await db.Pianificazioni.FindAsync([id], ct);
            if (p is null) return Errore.NotFound();
            if (await ValidaPianificazioneAsync(r, ctx.User.Id(), db, reg, ct) is { } err) return Errore.Bad(err);
            (p.Nome, p.Tipo, p.VistaId, p.OggettoCustomId, p.FrequenzaGiorni, p.Attiva) = (r.Nome.Trim(), r.Tipo, r.VistaId, r.OggettoCustomId, r.FrequenzaGiorni, r.Attiva);
            await db.SaveChangesAsync(ct);
            return Results.Ok(p);
        });
        admin.MapPost("/pianificazioni/{id:int}/avvia", async (int id, HttpContext ctx, EsecuzionePianificazioni esecuzione,
            JobWorker worker, CancellationToken ct) =>
        {
            var esito = await esecuzione.AvviaAsync(id, ctx.User.Id(), automatica: false, ct);
            if (esito.NonTrovata) return Errore.NotFound();
            if (esito.Conflitto) return Errore.Conflict(esito.Errore!);
            if (esito.Job is not { } job) return Errore.Bad(esito.Errore ?? "Verifica non avviata");
            worker.Sveglia();
            return Results.Ok(JobDto(job));
        });
        admin.MapPost("/pianificazioni/{id:int}/ferma", async (int id, AppDbContext db, JobWorker worker, CancellationToken ct) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            if (!await db.Pianificazioni.AnyAsync(p => p.Id == id, ct)) return Errore.NotFound();
            var job = await db.Jobs.Where(j => j.PianificazioneId == id &&
                    (j.Stato == StatoJob.InCoda || j.Stato == StatoJob.InCorso || j.Stato == StatoJob.InPausa))
                .OrderByDescending(j => j.Id).FirstOrDefaultAsync(ct);
            if (job is null) return Errore.Conflict("Nessuna verifica in corso da fermare");
            await AnnullaJobAsync(db, job, ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            worker.Sveglia();
            return Results.Ok(JobDto(job));
        });
        admin.MapDelete("/pianificazioni/{id:int}", async (int id, AppDbContext db, CancellationToken ct) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var p = await db.Pianificazioni.FindAsync([id], ct);
            if (p is null) return Errore.NotFound();
            if (await db.Jobs.AnyAsync(j => j.PianificazioneId == id &&
                (j.Stato == StatoJob.InCoda || j.Stato == StatoJob.InCorso || j.Stato == StatoJob.InPausa), ct))
                return Errore.Conflict("Ferma la verifica prima di eliminarla");
            db.Pianificazioni.Remove(p);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Results.NoContent();
        });
    }

    private static async Task AnnullaJobAsync(AppDbContext db, Job job, CancellationToken ct)
    {
        job.Stato = StatoJob.Annullato;
        job.FinitoIl = DateTime.UtcNow;
        var annullati = await db.JobItems.Where(i => i.JobId == job.Id && i.Stato == StatoItem.InCoda)
            .ExecuteUpdateAsync(u => u.SetProperty(i => i.Stato, StatoItem.Annullato).SetProperty(i => i.Esito, EsitiItem.Annullato).SetProperty(i => i.FinitoIl, DateTime.UtcNow), ct);
        job.Saltati += annullati;
    }

    /// <summary>
    /// Motivo per cui un arricchimento LinkedIn non può partire ora: l'account di <paramref name="utenteId"/> è nella pausa
    /// dopo un blocco o ha già esaurito il budget giornaliero, altrimenti null. Lo applicano l'avvio di un job, la ripresa di
    /// uno in pausa e l'avvio manuale di una pianificazione.
    /// </summary>
    public static async Task<string?> MotivoLimiteLinkedInAsync(AppDbContext db, IArricchimento arr, ImpostazioniArricchimento imp, string utenteId,
        CancellationToken ct)
    {
        if (arr.Risorsa != Risorse.LinkedIn) return null;
        if (await imp.MotivoFermoLinkedInAsync(utenteId, ct) is { } fermo) return fermo;
        var limiti = await imp.LimitiAsync(ct);
        var adesso = DateTime.UtcNow;
        var uso = await BudgetLinkedIn.OggiAsync(db, utenteId, ct, adesso);
        if (!BudgetLinkedIn.Superato(uso, limiti)) return null;
        return BudgetLinkedIn.Messaggio(uso, limiti, arr as ICostoLinkedIn, adesso) ?? JobWorker.MotivoLimiteGiornalieroLinkedIn;
    }

    /// <summary>Stesso controllo a partire da un job esistente: il tipo e l'account (il cookie) sono quelli del job.</summary>
    public static async Task<string?> MotivoLimiteLinkedInJobAsync(AppDbContext db, Job job, RegistroArricchimenti registro, ImpostazioniArricchimento imp, CancellationToken ct)
    {
        var arr = registro.Trova(job.Tipo);
        if (arr is null || arr.Risorsa != Risorse.LinkedIn) return null;
        if (await imp.MotivoFermoLinkedInAsync(job.UtenteId, ct) is { } fermo) return fermo;
        var limiti = await imp.LimitiAsync(ct);
        var adesso = DateTime.UtcNow;
        var uso = await BudgetLinkedIn.OggiAsync(db, job.UtenteId, ct, adesso);
        return BudgetLinkedIn.Messaggio(uso, limiti, arr as ICostoLinkedIn, adesso);
    }

    private static async Task<IEnumerable<object>> ElencoPianificazioniAsync(AppDbContext db, CancellationToken ct)
    {
        var pianificazioni = await db.Pianificazioni.AsNoTracking().OrderBy(p => p.Nome).ToListAsync(ct);
        var attivi = await db.Jobs.AsNoTracking().Where(j => j.PianificazioneId != null &&
                (j.Stato == StatoJob.InCoda || j.Stato == StatoJob.InCorso || j.Stato == StatoJob.InPausa))
            .OrderByDescending(j => j.Id).Select(j => new { j.Id, j.PianificazioneId, j.Stato }).ToListAsync(ct);
        var perPianificazione = attivi.GroupBy(j => j.PianificazioneId!.Value).ToDictionary(g => g.Key, g => g.First());
        return pianificazioni.Select(p =>
        {
            var job = perPianificazione.GetValueOrDefault(p.Id);
            return (object)new
            {
                p.Id, p.Nome, p.Tipo, p.VistaId, p.OggettoCustomId, p.FrequenzaGiorni, p.Attiva, p.UltimaEsecuzione,
                p.CreatedAt, p.CreatedBy, p.UpdatedAt, p.UpdatedBy,
                Pianificabile = PoliticaPianificazioni.Pianificabile(p.Tipo),
                JobAttivoId = job?.Id, StatoJob = job?.Stato.ToString(),
            };
        }).ToList();
    }

    private static async Task<string?> ValidaPianificazioneAsync(PianificazioneRequest r, string utenteId, AppDbContext db, RegistroArricchimenti reg, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Nome)) return "Il nome è obbligatorio";
        if (r.FrequenzaGiorni is < 1 or > 365) return "La frequenza va da 1 a 365 giorni";
        var arr = reg.Trova(r.Tipo);
        if (arr is null) return "Arricchimento sconosciuto";
        if (!PoliticaPianificazioni.Pianificabile(r.Tipo)) return "Questo arricchimento non è disponibile nelle pianificazioni";
        if (r.Tipo == MonitorConsegnaOutlook.TipoJob)
        {
            if (r.OggettoCustomId is not { } oggettoId || !await db.OggettiCustom.AnyAsync(o => o.Id == oggettoId && o.Codice == "attivita" && o.Attivo, ct))
                return "Controlla consegna Outlook richiede una vista dell'oggetto Attività";
            var vistaOggetto = await db.VisteOggetto.FirstOrDefaultAsync(v => v.Id == r.VistaId && v.OggettoCustomId == oggettoId
                && (v.OwnerId == utenteId || v.Condivisa), ct);
            return vistaOggetto is null ? "Vista Attività inesistente o non accessibile" : null;
        }
        if (r.OggettoCustomId is not null) return "Questo arricchimento richiede una vista Aziende o Contatti";
        var v = await db.Viste.FindAsync([r.VistaId], ct);
        if (v is null) return "Vista inesistente";
        if (v.Entita != arr.Entita) return $"La vista deve essere di {(arr.Entita == EntitaTipo.Azienda ? "Aziende" : "Contatti")}";
        return null;
    }

    public static (string? Riepilogo, string? Livello) RiepilogoELivello(JobItem i)
    {
        string? livello = i.Stato switch
        {
            StatoItem.Fallito => Livelli.Errore,
            StatoItem.Saltato => Livelli.Info,
            StatoItem.Completato => Livelli.Info,
            _ => null,
        };
        if (i.Risultato is { } r && r.StartsWith('{'))
            try
            {
                var root = JsonDocument.Parse(r).RootElement;
                if (root.TryGetProperty("livello", out var l) && l.ValueKind == JsonValueKind.String) livello = l.GetString();
                var testo = root.TryGetProperty("riepilogo", out var t) ? t.GetString() : null;
                if (root.TryGetProperty("anomalia", out var a) && a.ValueKind == JsonValueKind.String) testo = $"{a.GetString()} ({testo})";
                return (testo, livello);
            }
            catch (JsonException) { }
        return (i.Risultato ?? i.Errore, livello);
    }

    private static string? Riepilogo(string? risultato)
    {
        if (risultato is null) return null;
        if (!risultato.StartsWith('{')) return risultato;
        try
        {
            return JsonDocument.Parse(risultato).RootElement.TryGetProperty("riepilogo", out var r) ? r.GetString() : null;
        }
        catch (JsonException) { return risultato; }
    }

    /// <summary>Controlla se ci sono job in corso: utile per bloccare operazioni distruttive.</summary>
    private static async Task<string?> AttivitaInCorsoAsync(AppDbContext db, CancellationToken ct) =>
        await db.Jobs.AnyAsync(j => j.Stato == StatoJob.InCoda || j.Stato == StatoJob.InCorso, ct)
            ? "Ci sono attività in corso: attendi che finiscano (o annullale) prima di cancellare tutto"
            : null;
}

/// <summary>Esegue le Pianificazioni scadute (una volta ogni N giorni) creando un job sui record della Vista.</summary>
public sealed class Pianificatore(IServiceScopeFactory scopes, JobWorker worker,
    ILogger<Pianificatore> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var impostazioni = scope.ServiceProvider.GetRequiredService<ImpostazioniArricchimento>();
                if (await impostazioni.EngineAttivoAsync(stop)) await GiroAsync(stop);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogError(ex, "Errore nel pianificatore"); }
            await Task.Delay(TimeSpan.FromMinutes(10), stop).ContinueWith(_ => { }, TaskScheduler.Default);
        }
    }

    public async Task GiroAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var esecuzione = scope.ServiceProvider.GetRequiredService<EsecuzionePianificazioni>();
        var pianificazioni = await db.Pianificazioni.AsNoTracking().Where(p => p.Attiva)
            .Select(p => new { p.Id, p.Nome, p.Tipo, p.CreatedBy }).ToListAsync(ct);
        foreach (var p in pianificazioni.Where(p => PoliticaPianificazioni.Pianificabile(p.Tipo)))
        {
            var esito = await esecuzione.AvviaAsync(p.Id, p.CreatedBy ?? AuditContext.Sistema, automatica: true, ct);
            if (esito.Job is { } job)
            {
                logger.LogInformation("Pianificazione {Nome}: job su {N} record", p.Nome, job.Totale);
                worker.Sveglia();
            }
            else if (esito.Errore is { } motivo && !esito.Conflitto)
                logger.LogWarning("Pianificazione {Nome} rimandata: {Motivo}", p.Nome, motivo);
        }
    }
}

/// <summary>Accesso ai job: un job è dell'utente che l'ha avviato; l'Admin vede tutti i job.</summary>
internal static class JobAccesso
{
    public static bool PuoVedere(HttpContext ctx, Job job) => PuoVedere(ctx.User.Id(), ctx.User.IsAdmin(), job);

    public static bool PuoVedere(string utenteId, bool admin, Job job) => admin
        || job.UtenteId == utenteId
        || job.Tipo == "linkedin.traccia-impiego";
}
