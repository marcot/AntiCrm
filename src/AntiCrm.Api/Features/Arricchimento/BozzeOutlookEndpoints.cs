using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Entita;
using AntiCrm.Api.Features.Query;
using AntiCrm.Api.Features.Recenti;
using AntiCrm.Api.Features.SharePoint;
using AntiCrm.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Arricchimento;

public sealed record AnteprimaBozzeRequest(SelezioneRequest Selezione);
/// <param name="InvioDiretto">Vero: le email partono subito (job «Invia email da Outlook») invece di restare bozze.</param>
public sealed record NuovoJobBozzeRequest(SelezioneRequest Selezione, Dictionary<string, int> TemplatePerTipo, bool InvioDiretto = false);

/// <summary>Elenco per Tipo azienda prima del job «Crea bozze Outlook» (o «Invia email da Outlook»), e creazione del job con i template scelti.</summary>
public static class BozzeOutlookEndpoints
{
    private const int MassimoAziende = 20_000;

    public static void MapBozzeOutlook(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/jobs/bozze-outlook").RequireAuthorization();

        api.MapPost("/anteprima", async (AnteprimaBozzeRequest r, HttpContext ctx, AppDbContext db, QueryService qs,
            VisualizzazioniRecentiService recenti, Office365Store store, CancellationToken ct) =>
        {
            var ids = await EntitaEndpoints.IdsAsync(EntitaTipo.Azienda, r.Selezione, qs, recenti, ctx.User.Id(), ct);
            if (ids.Count == 0) return Errore.Bad("Nessuna azienda selezionata");
            if (ids.Count > MassimoAziende) return Errore.Bad($"Troppe aziende in un solo job (massimo {MassimoAziende:N0})");

            var righe = await LeggiAziendeAsync(db, ids, ct);
            var conEmail = await AziendeConEmailAsync(db, ids, ct);
            var templates = (await db.ModelliEmailPersonali.AsNoTracking().Where(x => x.UtenteId == ctx.User.Id() && x.Attivo).ToListAsync(ct));

            var gruppi = righe.GroupBy(x => ParametriBozzeOutlook.Chiave(x.TipoAzienda))
                .Select(g =>
                {
                    var tipo = g.First().TipoAzienda;
                    var (specifico, proposto) = Proponi(templates, tipo);
                    return new
                    {
                        Tipo = ParametriBozzeOutlook.Chiave(tipo),
                        Aziende = g.Count(),
                        TemplateSpecifico = specifico is null ? null : Dto(specifico),
                        TemplateProposto = proposto is null ? null : Dto(proposto),
                        // Warning: manca il template specifico del tipo (per «Non classificato» quello specifico è il generico predefinito).
                        Warning = specifico is null,
                    };
                })
                .OrderBy(g => g.Tipo == ParametriBozzeOutlook.ChiaveSenzaTipo).ThenBy(g => g.Tipo).ToList();

            return Results.Ok(new
            {
                Totale = righe.Count,
                SenzaContattoConEmail = righe.Count(x => !conEmail.Contains(x.Id)),
                NonDaValutare = righe.Count(x => x.Qualifica != Qualifica.DaValutare),
                Gruppi = gruppi,
                Templates = templates.OrderBy(t => t.Nome).Select(Dto),
                Motivi = await store.DiagnosticaAsync(ctx.User.Id(), ct),
                (await store.ConfigAsync(ct)).InvioDiretto,
            });
        });

        api.MapPost("", async (NuovoJobBozzeRequest r, HttpContext ctx, AppDbContext db, QueryService qs,
            VisualizzazioniRecentiService recenti, Office365Store store, Office365Log log, RegistroArricchimenti reg,
            JobWorker worker, CancellationToken ct) =>
        {
            var utenteId = ctx.User.Id();
            var invio = r.InvioDiretto;
            var etichetta = invio ? "email Outlook" : "bozze Outlook";
            var motivi = await store.DiagnosticaAsync(utenteId, ct);
            if (motivi.Count > 0)
            {
                await log.ScriviAsync(Office365Log.Avviso, "office365.job.rifiutato", $"Job {etichetta} rifiutato: integrazione non utilizzabile",
                    string.Join("\n", motivi.Select(m => $"[{m.Codice}] {m.Dettagli}")), ctx: ctx, ct: ct);
                return Errore.Bad($"Le {etichetta} non sono utilizzabili: " + string.Join("; ", motivi.Select(m => m.Messaggio)));
            }
            if (invio && !(await store.ConfigAsync(ct)).InvioDiretto)
            {
                await log.ScriviAsync(Office365Log.Avviso, "office365.job.rifiutato", "Job email Outlook rifiutato: invio diretto non abilitato",
                    $"Impostazione «{Office365Store.KeyConfig}» con invioDiretto=false", ctx: ctx, ct: ct);
                return Errore.Bad("L'invio diretto delle email non è abilitato dall'amministratore");
            }
            if (reg.Trova(invio ? InviaEmailOutlook.TipoJob : CreaBozzaOutlook.TipoJob) is not { } arr) return Errore.Bad("Tipo di job non disponibile");

            var ids = await EntitaEndpoints.IdsAsync(EntitaTipo.Azienda, r.Selezione, qs, recenti, utenteId, ct);
            if (ids.Count == 0) return Errore.Bad("Nessuna azienda selezionata");
            if (ids.Count > MassimoAziende) return Errore.Bad($"Troppe aziende in un solo job (massimo {MassimoAziende:N0})");

            var righe = await LeggiAziendeAsync(db, ids, ct);
            var tipiPresenti = righe.Select(x => ParametriBozzeOutlook.Chiave(x.TipoAzienda)).Distinct().ToList();
            var mappa = r.TemplatePerTipo ?? [];
            var mancanti = tipiPresenti.Where(t => !mappa.ContainsKey(t)).ToList();
            if (mancanti.Count > 0) return Errore.Bad("Scegli un template per: " + string.Join(", ", mancanti));
            var usati = mappa.Where(kv => tipiPresenti.Contains(kv.Key)).Select(kv => kv.Value).Distinct().ToList();
            var validi = await db.ModelliEmailPersonali.AsNoTracking()
                .Where(x => x.UtenteId == utenteId && x.Attivo && usati.Contains(x.Id)).Select(x => x.Id).ToListAsync(ct);
            if (usati.Any(id => !validi.Contains(id))) return Errore.Bad("Un template scelto non esiste o non è attivo");

            var parametri = JsonSerializer.Serialize(new ParametriBozzeOutlook(mappa.Where(kv => tipiPresenti.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value)),
                ParametriBozzeOutlook.Json);
            var descr = invio
                ? ids.Count == 1 ? "Email Outlook a un'azienda" : $"Email Outlook a {ids.Count} aziende"
                : ids.Count == 1 ? "Bozza Outlook su un'azienda" : $"Bozze Outlook su {ids.Count} aziende";
            var job = await ArricchimentoEndpoints.CreaJobAsync(db, arr, ids, utenteId, descr, null, parametri, ct);
            await log.ScriviAsync(Office365Log.Informazione, "office365.job.creato", $"Job {etichetta} creato su {ids.Count} aziende",
                $"jobId={job.Id}; tipo={arr.Tipo}; tipi={string.Join(",", tipiPresenti)}; templatePerTipo={parametri}", ctx: ctx, ct: ct);
            worker.Sveglia();
            return Results.Ok(new { job = new { job.Id, job.Descrizione, Stato = job.Stato.ToString(), job.Totale }, stimaSecondi = Math.Round(ids.Count * arr.SecondiStimati) });
        });
    }

    /// <summary>Template di un tipo: lo specifico (predefinito, poi il più recente) e quello proposto (specifico, generico predefinito, primo attivo).</summary>
    public static (ModelloEmailPersonale? Specifico, ModelloEmailPersonale? Proposto) Proponi(IReadOnlyList<ModelloEmailPersonale> attivi, TipoAzienda? tipo)
    {
        var generico = attivi.Where(x => x.TipoAzienda is null && x.Predefinito).OrderByDescending(x => x.UpdatedAt).ThenBy(x => x.Id).FirstOrDefault();
        var specifico = tipo is null
            ? generico
            : attivi.Where(x => x.TipoAzienda == tipo).OrderByDescending(x => x.Predefinito).ThenByDescending(x => x.UpdatedAt).ThenBy(x => x.Id).FirstOrDefault();
        var proposto = specifico ?? generico ?? attivi.OrderBy(x => x.Nome).ThenBy(x => x.Id).FirstOrDefault();
        return (specifico, proposto);
    }

    private static object Dto(ModelloEmailPersonale t) => new { t.Id, t.Nome, TipoAzienda = t.TipoAzienda?.ToString(), t.Predefinito };

    private sealed record RigaAzienda(int Id, TipoAzienda? TipoAzienda, string? Qualifica);

    private static async Task<List<RigaAzienda>> LeggiAziendeAsync(AppDbContext db, IReadOnlyList<int> ids, CancellationToken ct)
    {
        var righe = new List<RigaAzienda>();
        foreach (var chunk in ids.Chunk(500))
            righe.AddRange(await db.Aziende.AsNoTracking().Where(a => chunk.Contains(a.Id))
                .Select(a => new RigaAzienda(a.Id, a.TipoAzienda, a.Qualifica == null ? null : a.Qualifica.Nome)).ToListAsync(ct));
        return righe;
    }

    private static async Task<HashSet<int>> AziendeConEmailAsync(AppDbContext db, IReadOnlyList<int> ids, CancellationToken ct)
    {
        var set = new HashSet<int>();
        foreach (var chunk in ids.Chunk(500))
            set.UnionWith(await db.Contatti.AsNoTracking()
                .Where(c => chunk.Contains(c.AziendaId) && c.Attivo && c.CancellazioneGdprIl == null && c.Email != null && c.Email != "")
                .Select(c => c.AziendaId).Distinct().ToListAsync(ct));
        return set;
    }
}
