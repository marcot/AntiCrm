using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Arricchimento;
using AntiCrm.Api.Features.Query;
using AntiCrm.Api.Features.Report;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Assistente;

/// <summary>Esito di uno strumento: testo compatto per il modello (solo metadati) e tabella per l'utente.</summary>
public sealed record RisultatoStrumento(string PerIlModello, object PerLUtente);

/// <summary>
/// Strumenti di sola lettura dell'assistente: consultano il catalogo e interrogano i dati con i servizi già
/// filtrati per ruolo e visibilità. Tornano al modello metadati di catalogo e riepiloghi operativi, mentre le righe dei
/// record analizzati vanno solo all'utente e non lasciano mai il server verso il provider.
/// </summary>
public sealed class AssistenteStrumenti(AppDbContext db, QueryService query, ReportService report)
{
    public const int MaxCampi = 300;
    public const int MaxCampiPerIlModello = 150;
    public const int MaxValori = 200;
    public const int MaxRigheAnalisi = 50;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Metadati del catalogo: i campi di Azienda, Contatto o di un oggetto custom (chiave, tipo, operatori), i valori di un
    /// campo a lista (<c>campo</c>) oppure l'elenco degli oggetti custom con le loro relazioni (<c>entita: "oggetti"</c>).
    /// </summary>
    public async Task<RisultatoStrumento> MetadatiAsync(string payload, CancellationToken ct)
    {
        var p = Deserialize<MetadatiPayload>(payload);
        var entita = p.Entita?.Trim().ToLowerInvariant() ?? "";
        if (entita == "oggetti") return await OggettiAsync(ct);
        var (catalogo, nome) = await CatalogoPerAsync(entita, p.Oggetto, ct);

        if (!string.IsNullOrWhiteSpace(p.Campo))
        {
            var colonna = catalogo.Trova(p.Campo.Trim()) ?? throw new AssistenteException($"Il campo «{p.Campo}» non esiste in {nome} o non è visibile");
            return ValoriCampo(colonna, nome);
        }

        var righe = catalogo.Colonne.Take(MaxCampi).Select(c => new Dictionary<string, object?>
        {
            ["chiave"] = c.Key,
            ["etichetta"] = c.Label,
            ["tipo"] = c.Tipo.ToString(),
            ["gruppo"] = c.Gruppo,
            ["operatori"] = c.Virtuale ? "(solo visualizzazione)" : string.Join(", ", Operatori.Per(c.Tipo)),
            ["valori"] = HaValori(c) ? c.Opzioni!.Length : null,
        }).ToList();
        var perIlModello = string.Join("\n", catalogo.Colonne.Take(MaxCampiPerIlModello).Select(c =>
            $"{c.Key} | {c.Label} | {c.Tipo}{(HaValori(c) ? $" | {c.Opzioni!.Length} valori" : "")}{(c.Virtuale ? " | solo visualizzazione" : "")}"));
        if (catalogo.Colonne.Count > MaxCampiPerIlModello) perIlModello += $"\n(altri {catalogo.Colonne.Count - MaxCampiPerIlModello} campi non elencati)";
        return new RisultatoStrumento($"Campi di {nome} (chiave | etichetta | tipo):\n{perIlModello}",
            new { entita = $"metadati:{nome}", total = righe.Count, columns = new[] { "chiave", "etichetta", "tipo", "gruppo", "operatori", "valori" }, rows = righe });
    }

    /// <summary>Interroga i dati con la definizione di un report (aggregazioni comprese): sola lettura, risultato solo per l'utente.</summary>
    public async Task<object> AnalisiAsync(string payload, CancellationToken ct)
    {
        var r = Deserialize<AnteprimaRequest>(payload);
        var risultato = await report.EseguiAsync(r.Definizione, 1, null, ct, MaxRigheAnalisi);
        var usate = new Dictionary<string, int>();
        var colonne = risultato.Colonne.Select(c =>
        {
            var n = usate.GetValueOrDefault(c.Etichetta) + 1;
            usate[c.Etichetta] = n;
            return n == 1 ? c.Etichetta : $"{c.Etichetta} ({n})";
        }).ToList();
        var righe = risultato.Righe.Select(riga =>
        {
            var d = new Dictionary<string, object?>();
            for (var i = 0; i < colonne.Count && i < riga.Length; i++) d[colonne[i]] = riga[i];
            return d;
        }).ToList();
        // Ragione sociale di un'Azienda, Nome di un Contatto e Name di un record custom portano l'id del record (lo stesso
        // dei report): la chat ne fa un link alla scheda. L'id viaggia solo verso l'utente, non torna al modello.
        var idOggetti = risultato.Colonne.Where(c => c.OggettoId is not null).Select(c => c.OggettoId!.Value).Distinct().ToList();
        var codici = idOggetti.Count == 0 ? [] : await db.OggettiCustom.AsNoTracking()
            .Where(o => idOggetti.Contains(o.Id)).ToDictionaryAsync(o => o.Id, o => o.Codice, ct);
        var links = risultato.Righe.Select((_, r) =>
        {
            var d = new Dictionary<string, object>();
            if (risultato.IdRighe is null || r >= risultato.IdRighe.Count) return d;
            for (var i = 0; i < colonne.Count && i < risultato.Colonne.Count; i++)
            {
                var c = risultato.Colonne[i];
                if (c.Ancora is not null)
                {
                    if (risultato.IdRighe[r].TryGetValue(c.ChiaveAncora ?? c.Istanza, out var id))
                        d[colonne[i]] = new { tipo = c.Ancora, id };
                }
                else if (c.OggettoId is { } oid && c.Campo is "name" or "titolo" or "custom.nome"
                    && codici.TryGetValue(oid, out var codice) && risultato.IdRighe[r].TryGetValue(c.Istanza, out var idRecord))
                    d[colonne[i]] = new { tipo = "Oggetto", id = idRecord, oggetto = codice };
            }
            return d;
        }).ToList();
        return new { entita = "analisi", total = risultato.Total, columns = colonne, rows = righe, links };
    }

    /// <summary>Legge lo stato sintetico di un job visibile all'utente, senza restituire i record elaborati.</summary>
    public async Task<RisultatoStrumento> StatoJobAsync(string payload, string utenteId, bool admin, CancellationToken ct)
    {
        var p = Deserialize<StatoJobPayload>(payload);
        if (p.Id is not > 0) throw new AssistenteException("ID job non valido");

        var job = await db.Jobs.AsNoTracking().FirstOrDefaultAsync(j => j.Id == p.Id.Value, ct);
        if (job is null || !JobAccesso.PuoVedere(utenteId, admin, job))
            throw new AssistenteException("Job non trovato o non visibile");

        var perIlModello = $"Job #{job.Id}: tipo {job.Tipo}; stato {job.Stato}; totale {job.Totale}; "
            + $"completati {job.Completati}; falliti {job.Falliti}; saltati {job.Saltati}; "
            + $"avviato il {job.AvviatoIl:O}; terminato il {job.FinitoIl:O}.";
        return new RisultatoStrumento(perIlModello, new
        {
            entita = "job",
            total = 1,
            columns = new[] { "id", "tipo", "stato", "totale", "completati", "falliti", "saltati", "avviatoIl", "finitoIl" },
            rows = new[]
            {
                new
                {
                    id = job.Id,
                    tipo = job.Tipo,
                    stato = job.Stato.ToString(),
                    totale = job.Totale,
                    completati = job.Completati,
                    falliti = job.Falliti,
                    saltati = job.Saltati,
                    avviatoIl = job.AvviatoIl,
                    finitoIl = job.FinitoIl,
                },
            },
        });
    }

    /// <summary>Job restituiti al massimo da <see cref="ElencoJobAsync"/>.</summary>
    public const int MaxJobElenco = 50;

    /// <summary>
    /// Elenca i job visibili all'utente (i propri e quelli condivisi di tracking LinkedIn; l'Admin tutti), dal più recente.
    /// Filtri facoltativi: stato («attivi», «conclusi» o un valore di <see cref="StatoJob"/>), tipo (es. «linkedin.trova-referenti»)
    /// e limite. Al modello vanno solo ID, tipo, stato, conteggi e date: la descrizione, che può nominare aziende, resta all'utente.
    /// </summary>
    public async Task<RisultatoStrumento> ElencoJobAsync(string payload, string utenteId, bool admin, CancellationToken ct)
    {
        var p = Deserialize<ElencoJobPayload>(string.IsNullOrWhiteSpace(payload) ? "{}" : payload);
        var q = db.Jobs.AsNoTracking();
        if (!admin) q = q.Where(j => j.UtenteId == utenteId || j.Tipo == "linkedin.traccia-impiego");
        switch (p.Stato?.Trim())
        {
            case null or "":
                break;
            case var s when s.Equals("attivi", StringComparison.OrdinalIgnoreCase):
                q = q.Where(j => j.Stato == StatoJob.InCoda || j.Stato == StatoJob.InCorso || j.Stato == StatoJob.InPausa);
                break;
            case var s when s.Equals("conclusi", StringComparison.OrdinalIgnoreCase):
                q = q.Where(j => j.Stato == StatoJob.Completato || j.Stato == StatoJob.Fallito || j.Stato == StatoJob.Annullato);
                break;
            case var s when Enum.TryParse<StatoJob>(s, true, out var stato) && Enum.IsDefined(stato):
                q = q.Where(j => j.Stato == stato);
                break;
            default:
                throw new AssistenteException(
                    $"Stato job «{p.Stato}» non valido: usa attivi, conclusi oppure {string.Join(", ", Enum.GetNames<StatoJob>())}");
        }
        if (!string.IsNullOrWhiteSpace(p.Tipo)) q = q.Where(j => j.Tipo == p.Tipo.Trim());

        var totale = await q.CountAsync(ct);
        var limite = Math.Clamp(p.Limite ?? 20, 1, MaxJobElenco);
        var jobs = await q.OrderByDescending(j => j.Id).Take(limite).ToListAsync(ct);

        var perIlModello = jobs.Count == 0
            ? "Nessun job trovato con questi filtri."
            : $"Job trovati: {totale} (mostrati {jobs.Count}, dal più recente).\n" + string.Join("\n", jobs.Select(j =>
                $"#{j.Id}: tipo {j.Tipo}; stato {j.Stato}; totale {j.Totale}; completati {j.Completati}; falliti {j.Falliti}; "
                + $"saltati {j.Saltati}; creato il {j.CreatoIl:O}; terminato il {j.FinitoIl:O}"));
        return new RisultatoStrumento(perIlModello, new
        {
            entita = "jobs",
            total = totale,
            columns = new[] { "id", "tipo", "descrizione", "stato", "totale", "completati", "falliti", "saltati", "creatoIl", "finitoIl" },
            rows = jobs.Select(j => new
            {
                id = j.Id,
                tipo = j.Tipo,
                descrizione = j.Descrizione,
                stato = j.Stato.ToString(),
                totale = j.Totale,
                completati = j.Completati,
                falliti = j.Falliti,
                saltati = j.Saltati,
                creatoIl = j.CreatoIl,
                finitoIl = j.FinitoIl,
            }).ToList(),
        });
    }

    private static bool HaValori(Colonna c) => c.Opzioni is { Length: > 0 } && c.Tipo != TipoColonna.Utente;

    private static RisultatoStrumento ValoriCampo(Colonna colonna, string nome)
    {
        var operatori = colonna.Virtuale ? "(solo visualizzazione)" : string.Join(", ", Operatori.Per(colonna.Tipo));
        if (!HaValori(colonna))
            return new RisultatoStrumento(
                $"Il campo {colonna.Key} ({colonna.Label}) di {nome} è di tipo {colonna.Tipo}, senza elenco di valori. Operatori: {operatori}.",
                new
                {
                    entita = $"metadati:{nome}.{colonna.Key}", total = 1, columns = new[] { "chiave", "etichetta", "tipo", "operatori" },
                    rows = new[] { new Dictionary<string, object?> { ["chiave"] = colonna.Key, ["etichetta"] = colonna.Label, ["tipo"] = colonna.Tipo.ToString(), ["operatori"] = operatori } },
                });
        var valori = colonna.Opzioni!.Take(MaxValori).ToList();
        return new RisultatoStrumento(
            $"Valori del campo {colonna.Key} ({colonna.Label}) di {nome}, tipo {colonna.Tipo}, operatori {operatori}: {string.Join("; ", valori)}"
            + (colonna.Opzioni!.Length > valori.Count ? $" (altri {colonna.Opzioni.Length - valori.Count} non elencati)" : ""),
            new
            {
                entita = $"metadati:{nome}.{colonna.Key}", total = colonna.Opzioni.Length, columns = new[] { "valore" },
                rows = valori.Select(v => new Dictionary<string, object?> { ["valore"] = v }).ToList(),
            });
    }

    private async Task<(Catalogo Catalogo, string Nome)> CatalogoPerAsync(string entita, string? oggetto, CancellationToken ct)
    {
        switch (entita)
        {
            case "azienda": return (await query.CatalogoAsync(EntitaTipo.Azienda, ct), "azienda");
            case "contatto": return (await query.CatalogoAsync(EntitaTipo.Contatto, ct), "contatto");
            case "oggetto":
                var codice = oggetto?.Trim() ?? "";
                var og = await db.OggettiCustom.AsNoTracking().FirstOrDefaultAsync(x => x.Codice == codice && x.Attivo, ct)
                    ?? throw new AssistenteException($"Oggetto «{codice}» non trovato: chiedi l'elenco con entita \"oggetti\"");
                return (await query.CatalogoOggettoAsync(og.Id, ct), og.Codice);
            default:
                throw new AssistenteException("Entità non supportata: usa azienda, contatto, oggetto (con il codice) o oggetti");
        }
    }

    private async Task<RisultatoStrumento> OggettiAsync(CancellationToken ct)
    {
        var oggetti = await db.OggettiCustom.AsNoTracking().Where(x => x.Attivo).OrderBy(x => x.Plurale).ToListAsync(ct);
        var relazioni = await db.DefinizioniRelazione.AsNoTracking().Where(x => x.Attiva).ToListAsync(ct);
        string Nome(string tipo, int? id) => tipo == "oggetto" ? oggetti.FirstOrDefault(o => o.Id == id)?.Codice ?? "?" : tipo;
        var righe = oggetti.Select(o => new Dictionary<string, object?>
        {
            ["id"] = o.Id,
            ["oggetto"] = o.Codice,
            ["nome"] = o.Nome,
            ["plurale"] = o.Plurale,
            ["relazioni"] = string.Join("; ", relazioni
                .Where(r => (r.SorgenteTipo == "oggetto" && r.SorgenteOggettoId == o.Id) || (r.DestinazioneTipo == "oggetto" && r.DestinazioneOggettoId == o.Id))
                .Select(r => $"{r.Chiave}: {Nome(r.SorgenteTipo, r.SorgenteOggettoId)} → {Nome(r.DestinazioneTipo, r.DestinazioneOggettoId)}")),
        }).ToList();
        var perIlModello = righe.Count == 0
            ? "Nessun oggetto custom attivo (restano Azienda e Contatto)."
            : "Oggetti custom (id | codice | nome | relazioni):\n" + string.Join("\n", righe.Select(r => $"{r["id"]} | {r["oggetto"]} | {r["nome"]} | {r["relazioni"]}"));
        return new RisultatoStrumento(perIlModello,
            new { entita = "metadati:oggetti", total = righe.Count, columns = new[] { "id", "oggetto", "nome", "plurale", "relazioni" }, rows = righe });
    }

    private static T Deserialize<T>(string payload)
    {
        try { return JsonSerializer.Deserialize<T>(payload, Json) ?? throw new JsonException(); }
        catch (JsonException) { throw new AssistenteException("La richiesta AI non ha un formato AntiCRM valido"); }
    }

    private sealed record MetadatiPayload(string? Entita, string? Oggetto, string? Campo);
    private sealed record StatoJobPayload(int? Id);
    private sealed record ElencoJobPayload(string? Stato, string? Tipo, int? Limite);
}
