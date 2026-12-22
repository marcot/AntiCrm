using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Admin;
using AntiCrm.Api.Features.Azioni;
using AntiCrm.Api.Features.Query;
using AntiCrm.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Entita;

public sealed record RelazioneRequest(string SorgenteTipo, int? SorgenteOggettoId, string DestinazioneTipo,
    int? DestinazioneOggettoId, string Name, string Etichetta, string EtichettaInversa, bool Obbligatoria, bool Attiva);
/// <summary>Version è quella del record sorgente: se indicata, un cambio concorrente dà 409 come per i campi.</summary>
public sealed record CollegaRequest(int? DestinazioneId, int? Version = null, string? AzioneContesto = null);

/// <summary>Query della lista dei record N collegati a un record 1.</summary>
public sealed record RelazioneEntranteQuery(string SorgenteTipo, int? SorgenteOggettoId, EntityQuery? Query);

/// <summary>Lookup N:1 configurabili, con FK fisiche distinte per Aziende, Contatti e record custom.</summary>
public static class RelazioniEndpoints
{
    public static void MapRelazioni(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/relazioni").RequireAuthorization();
        var admin = app.MapGroup("/api/admin/relazioni").RequireAuthorization(p => p.RequireRole(Ruoli.Admin));
        admin.MapGet("", async (AppDbContext db, CancellationToken ct) =>
            Results.Ok(await db.DefinizioniRelazione.OrderBy(x => x.SorgenteTipo).ThenBy(x => x.Chiave).ToListAsync(ct)));
        admin.MapPost("", async (RelazioneRequest r, AppDbContext db, CancellationToken ct) =>
        {
            if (!await ValidaTipiAsync(db, r.SorgenteTipo, r.SorgenteOggettoId, ct) ||
                !await ValidaTipiAsync(db, r.DestinazioneTipo, r.DestinazioneOggettoId, ct) ||
                !CatalogoBuilder.ChiaveSicura().IsMatch(r.Name ?? "") ||
                string.IsNullOrWhiteSpace(r.Etichetta) || string.IsNullOrWhiteSpace(r.EtichettaInversa))
                return Errore.Bad("Tipo, Developer Name o etichetta della relazione non validi");
            if (r.SorgenteTipo == "oggetto" && await db.CampiOggetto.AnyAsync(x => x.OggettoCustomId == r.SorgenteOggettoId && x.Chiave == r.Name, ct))
                return Errore.Conflict("Developer Name già usato da un campo dell'oggetto");
            if (await db.DefinizioniRelazione.AnyAsync(x => x.SorgenteTipo == r.SorgenteTipo && x.SorgenteOggettoId == r.SorgenteOggettoId && x.Chiave == r.Name, ct))
                return Errore.Conflict("Relazione già definita");
            if (r.Obbligatoria && (r.SorgenteTipo != "oggetto" || await db.RecordOggetto.AnyAsync(x => x.OggettoCustomId == r.SorgenteOggettoId, ct)))
                return Errore.Bad("Per ora una relazione obbligatoria è consentita solo su un oggetto custom senza record");
            var d = new DefinizioneRelazione
            {
                SorgenteTipo = r.SorgenteTipo, SorgenteOggettoId = r.SorgenteOggettoId,
                DestinazioneTipo = r.DestinazioneTipo, DestinazioneOggettoId = r.DestinazioneOggettoId,
                Chiave = r.Name, Etichetta = r.Etichetta.Trim(), EtichettaInversa = r.EtichettaInversa.Trim(),
                Obbligatoria = r.Obbligatoria, Attiva = r.Attiva,
            };
            db.DefinizioniRelazione.Add(d);
            await db.SaveChangesAsync(ct);
            return Results.Ok(d);
        });
        admin.MapPut("/{id:int}", async (int id, RelazioneRequest r, bool? conferma, AppDbContext db, CancellationToken ct) =>
        {
            var d = await db.DefinizioniRelazione.FindAsync([id], ct);
            if (d is null) return Errore.NotFound();
            if (d.Attiva && !r.Attiva && Dipendenze.Blocco(await Dipendenze.DiRelazioneAsync(db, d, ct), conferma == true) is { } usato)
                return usato;
            if (r.SorgenteTipo != d.SorgenteTipo || r.SorgenteOggettoId != d.SorgenteOggettoId ||
                r.DestinazioneTipo != d.DestinazioneTipo || r.DestinazioneOggettoId != d.DestinazioneOggettoId || r.Name != d.Chiave)
                return Errore.Bad("Tipi e Developer Name non si possono cambiare; crea una nuova relazione");
            if (string.IsNullOrWhiteSpace(r.Etichetta) || string.IsNullOrWhiteSpace(r.EtichettaInversa)) return Errore.Bad("Le etichette sono obbligatorie");
            if (r.Obbligatoria && !d.Obbligatoria) return Errore.Bad("Non è possibile rendere obbligatoria una relazione già in uso");
            d.Etichetta = r.Etichetta.Trim(); d.EtichettaInversa = r.EtichettaInversa.Trim();
            d.Obbligatoria = r.Obbligatoria; d.Attiva = r.Attiva;
            await db.SaveChangesAsync(ct);
            return Results.Ok(d);
        });

        api.MapGet("/schema", async (string tipo, int? oggettoId, AppDbContext db, CancellationToken ct) =>
        {
            if (!await ValidaTipiAsync(db, tipo, oggettoId, ct)) return Errore.Bad("Tipo non valido");
            var defs = await db.DefinizioniRelazione.Where(x => x.Attiva &&
                (x.SorgenteTipo == tipo && x.SorgenteOggettoId == oggettoId ||
                 x.DestinazioneTipo == tipo && x.DestinazioneOggettoId == oggettoId)).ToListAsync(ct);
            return Results.Ok(defs);
        });
        api.MapGet("/lookup/{tipo}", async (string tipo, int? oggettoId, string? q, AppDbContext db, CancellationToken ct) =>
        {
            if (!await ValidaTipiAsync(db, tipo, oggettoId, ct)) return Errore.Bad("Tipo non valido");
            q = (q ?? "").Trim();
            object rows = tipo switch
            {
                "azienda" => await db.Aziende
                    .Where(x => q == "" || x.RagioneSociale.Contains(q) || x.CrmKey.Contains(q))
                    .OrderBy(x => x.RagioneSociale).Take(20)
                    .Select(x => new { x.Id, Titolo = x.RagioneSociale, Sottotitolo = (string?)x.Citta })
                    .ToListAsync(ct),
                "contatto" => await db.Contatti
                    .Where(x => q == "" || x.Nome.Contains(q) || (x.Cognome ?? "").Contains(q) ||
                        (x.Nome + " " + (x.Cognome ?? "")).Contains(q) || x.CrmKey.Contains(q))
                    .OrderBy(x => x.Nome).ThenBy(x => x.Cognome).Take(20)
                    .Select(x => new { x.Id, Titolo = x.Nome + " " + (x.Cognome ?? ""), Sottotitolo = (string?)x.Azienda!.RagioneSociale })
                    .ToListAsync(ct),
                _ => await db.RecordOggetto
                    .Where(x => x.OggettoCustomId == oggettoId && (q == "" || x.Titolo.Contains(q)))
                    .OrderBy(x => x.Titolo).Take(20)
                    .Select(x => new { x.Id, Titolo = x.Titolo, Sottotitolo = (string?)null })
                    .ToListAsync(ct),
            };
            return Results.Ok(rows);
        });
        api.MapGet("/{tipo}/{id:int}/links", async (string tipo, int id, AppDbContext db, CancellationToken ct) =>
        {
            if (!await EsisteAsync(db, tipo, id, null, ct)) return Errore.NotFound();
            var defs = await db.DefinizioniRelazione.Where(x => x.Attiva).ToListAsync(ct);
            var rows = await db.RelazioniOggetto.Where(x =>
                (tipo == "azienda" && (x.SorgenteAziendaId == id || x.DestinazioneAziendaId == id)) ||
                (tipo == "contatto" && (x.SorgenteContattoId == id || x.DestinazioneContattoId == id)) ||
                (tipo == "oggetto" && (x.SorgenteRecordId == id || x.DestinazioneRecordId == id))).ToListAsync(ct);
            var result = new List<object>();
            foreach (var d in defs)
            {
                var source = rows.Where(x => x.DefinizioneRelazioneId == d.Id && SourceId(x, tipo) == id && d.SorgenteTipo == tipo).ToList();
                foreach (var row in source)
                {
                    var targetId = TargetId(row, d.DestinazioneTipo);
                    result.Add(new { definizione = d, direzione = "uscita", recordId = targetId,
                        titolo = await TitoloAsync(db, d.DestinazioneTipo, targetId, ct) });
                }
                var inverse = rows.Where(x => x.DefinizioneRelazioneId == d.Id && TargetId(x, tipo) == id && d.DestinazioneTipo == tipo).ToList();
                foreach (var row in inverse)
                {
                    var sourceId = SourceId(row, d.SorgenteTipo);
                    result.Add(new { definizione = d, direzione = "entrata", recordId = sourceId,
                        titolo = await TitoloAsync(db, d.SorgenteTipo, sourceId, ct) });
                }
            }
            return Results.Ok(result);
        });

        // La lista inversa non usa /links: gli ID vengono applicati alla QueryEngine, così ricerca e paginazione
        // avvengono sul tipo sorgente senza caricare tutti i titoli nel browser. Il limite è intenzionalmente fisso:
        // una scheda mostra al massimo 10 record per pagina.
        api.MapPost("/{tipo}/{id:int}/incoming/query", async (string tipo, int id, int? oggettoId,
            RelazioneEntranteQuery request, AppDbContext db, QueryService qs, CancellationToken ct) =>
        {
            if (!await ValidaTipiAsync(db, tipo, oggettoId, ct) || !await EsisteAsync(db, tipo, id, oggettoId, ct))
                return Errore.NotFound();
            if (!await ValidaTipiAsync(db, request.SorgenteTipo, request.SorgenteOggettoId, ct))
                return Errore.Bad("Tipo sorgente non valido");

            var defIds = await db.DefinizioniRelazione
                .Where(d => d.Attiva && d.DestinazioneTipo == tipo && d.DestinazioneOggettoId == oggettoId &&
                    d.SorgenteTipo == request.SorgenteTipo && d.SorgenteOggettoId == request.SorgenteOggettoId)
                .Select(d => d.Id)
                .ToListAsync(ct);
            var links = db.RelazioniOggetto.Where(x => defIds.Contains(x.DefinizioneRelazioneId));
            links = tipo switch
            {
                "azienda" => links.Where(x => x.DestinazioneAziendaId == id),
                "contatto" => links.Where(x => x.DestinazioneContattoId == id),
                _ => links.Where(x => x.DestinazioneRecordId == id),
            };
            var ids = request.SorgenteTipo switch
            {
                "azienda" => await links.Where(x => x.SorgenteAziendaId != null)
                    .Select(x => x.SorgenteAziendaId!.Value).Distinct().ToListAsync(ct),
                "contatto" => await links.Where(x => x.SorgenteContattoId != null)
                    .Select(x => x.SorgenteContattoId!.Value).Distinct().ToListAsync(ct),
                _ => await links.Where(x => x.SorgenteRecordId != null)
                    .Select(x => x.SorgenteRecordId!.Value).Distinct().ToListAsync(ct),
            };
            var query = (request.Query ?? new EntityQuery()) with { Ids = ids, PageSize = 10 };
            if (request.SorgenteTipo == "azienda")
                return Results.Ok(await qs.EseguiAsync(EntitaTipo.Azienda, query, ct));
            if (request.SorgenteTipo == "contatto")
                return Results.Ok(await qs.EseguiAsync(EntitaTipo.Contatto, query, ct));
            return Results.Ok(await qs.EseguiCustomAsync(request.SorgenteOggettoId!.Value, query, ct));
        });

        api.MapPut("/{defId:int}/record/{sourceId:int}", async (int defId, int sourceId, CollegaRequest r, AppDbContext db,
            AzioneService azioni, IVisibilitaContext vis, CancellationToken ct) =>
        {
            var def = await db.DefinizioniRelazione.FindAsync([defId], ct);
            if (def is null || !def.Attiva) return Errore.NotFound();
            if (!await EsisteAsync(db, def.SorgenteTipo, sourceId, def.SorgenteOggettoId, ct)) return Errore.Bad("Record sorgente inesistente o di tipo errato");
            if (!await PermessiModifica.PuoModificareSorgenteAsync(db, vis, def.SorgenteTipo, sourceId, ct)) return Errore.Forbidden();
            if (r.DestinazioneId is null && def.Obbligatoria) return Errore.Bad("La relazione è obbligatoria");
            if (r.DestinazioneId is { } target && !await EsisteAsync(db, def.DestinazioneTipo, target, def.DestinazioneOggettoId, ct))
                return Errore.Bad("Record destinatario inesistente o di tipo errato");
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            int? versione = null;
            if (r.Version is { } attesa)
            {
                // Il collegamento non cambia campi del sorgente, quindi l'audit non toccherebbe Version: lo si fa qui,
                // in modo atomico, solo se nessuno l'ha cambiata nel frattempo.
                var aggiornati = def.SorgenteTipo switch
                {
                    "azienda" => await db.Aziende.Where(x => x.Id == sourceId && x.Version == attesa).ExecuteUpdateAsync(u => u.SetProperty(x => x.Version, x => x.Version + 1), ct),
                    "contatto" => await db.Contatti.Where(x => x.Id == sourceId && x.Version == attesa).ExecuteUpdateAsync(u => u.SetProperty(x => x.Version, x => x.Version + 1), ct),
                    _ => await db.RecordOggetto.Where(x => x.Id == sourceId && x.Version == attesa).ExecuteUpdateAsync(u => u.SetProperty(x => x.Version, x => x.Version + 1), ct),
                };
                if (aggiornati == 0) return Errore.Conflict("Il record è stato modificato da un altro utente: ricarica la pagina e riprova.");
                versione = attesa + 1;
            }
            await azioni.ApplicaOrigineAsync(r.AzioneContesto, def.SorgenteTipo, def.SorgenteOggettoId, ct);
            await ImpostaAsync(db, def, sourceId, r.DestinazioneId, ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Results.Ok(new { version = versione });
        });
    }

    public static async Task ImpostaAsync(AppDbContext db, DefinizioneRelazione def, int source, int? target, CancellationToken ct)
    {
        var old = await db.RelazioniOggetto.FirstOrDefaultAsync(x => x.DefinizioneRelazioneId == def.Id &&
            (def.SorgenteTipo == "azienda" && x.SorgenteAziendaId == source ||
             def.SorgenteTipo == "contatto" && x.SorgenteContattoId == source ||
             def.SorgenteTipo == "oggetto" && x.SorgenteRecordId == source), ct);
        var precedente = old is null ? (int?)null : TargetId(old, def.DestinazioneTipo);
        if (precedente == target) return;
        await RegistraCambioAsync(db, def, source, precedente, target, ct);
        if (target is not { } dest)
        {
            if (old is not null) db.RelazioniOggetto.Remove(old);
            return;
        }
        var link = old ?? new RelazioneOggetto
        {
            DefinizioneRelazioneId = def.Id,
            SorgenteAziendaId = def.SorgenteTipo == "azienda" ? source : null,
            SorgenteContattoId = def.SorgenteTipo == "contatto" ? source : null,
            SorgenteRecordId = def.SorgenteTipo == "oggetto" ? source : null,
        };
        link.DestinazioneAziendaId = def.DestinazioneTipo == "azienda" ? dest : null;
        link.DestinazioneContattoId = def.DestinazioneTipo == "contatto" ? dest : null;
        link.DestinazioneRecordId = def.DestinazioneTipo == "oggetto" ? dest : null;
        if (old is null) db.RelazioniOggetto.Add(link);
    }
    /// <summary>
    /// Messaggio di blocco se altri record puntano a quelli da cancellare (politica RESTRICT sul lato entrante).
    /// I link fra record dello stesso insieme non bloccano: spariscono con <see cref="ScollegaAsync"/>.
    /// </summary>
    public static async Task<string?> CollegamentiInEntrataAsync(AppDbContext db, Insieme s, CancellationToken ct)
    {
        var entranti = await db.RelazioniOggetto
            .Where(x => (x.DestinazioneAziendaId != null && s.Aziende.Contains(x.DestinazioneAziendaId.Value)) ||
                        (x.DestinazioneContattoId != null && s.Contatti.Contains(x.DestinazioneContattoId.Value)) ||
                        (x.DestinazioneRecordId != null && s.Record.Contains(x.DestinazioneRecordId.Value)))
            .Where(x => !((x.SorgenteAziendaId != null && s.Aziende.Contains(x.SorgenteAziendaId.Value)) ||
                          (x.SorgenteContattoId != null && s.Contatti.Contains(x.SorgenteContattoId.Value)) ||
                          (x.SorgenteRecordId != null && s.Record.Contains(x.SorgenteRecordId.Value))))
            .GroupBy(x => x.DefinizioneRelazioneId).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);
        if (entranti.Count == 0) return null;
        var ids = entranti.Select(x => x.Key).ToList();
        var etichette = await db.DefinizioniRelazione.Where(d => ids.Contains(d.Id)).ToDictionaryAsync(d => d.Id, d => d.EtichettaInversa, ct);
        var dettaglio = string.Join(", ", entranti.Select(x => $"{etichette.GetValueOrDefault(x.Key, "Relazione")}: {x.N}"));
        return $"Impossibile eliminare: altri record vi sono collegati ({dettaglio}). Rimuovi prima quei collegamenti.";
    }

    /// <summary>
    /// Rimuove i link in uscita dai record dell'insieme (e, se richiesto, anche quelli in entrata),
    /// passando dallo stesso percorso di audit di una modifica manuale. Va chiamato prima di rimuovere i record.
    /// </summary>
    public static async Task ScollegaAsync(AppDbContext db, Insieme s, bool ancheInEntrata, CancellationToken ct)
    {
        var links = await db.RelazioniOggetto
            .Where(x => (x.SorgenteAziendaId != null && s.Aziende.Contains(x.SorgenteAziendaId.Value)) ||
                        (x.SorgenteContattoId != null && s.Contatti.Contains(x.SorgenteContattoId.Value)) ||
                        (x.SorgenteRecordId != null && s.Record.Contains(x.SorgenteRecordId.Value)) ||
                        (ancheInEntrata &&
                         ((x.DestinazioneAziendaId != null && s.Aziende.Contains(x.DestinazioneAziendaId.Value)) ||
                          (x.DestinazioneContattoId != null && s.Contatti.Contains(x.DestinazioneContattoId.Value)) ||
                          (x.DestinazioneRecordId != null && s.Record.Contains(x.DestinazioneRecordId.Value)))))
            .ToListAsync(ct);
        if (links.Count == 0) return;
        var defIds = links.Select(x => x.DefinizioneRelazioneId).Distinct().ToList();
        var defs = await db.DefinizioniRelazione.Where(d => defIds.Contains(d.Id)).ToDictionaryAsync(d => d.Id, ct);
        foreach (var link in links)
        {
            var def = defs[link.DefinizioneRelazioneId];
            await ImpostaAsync(db, def, SourceId(link, def.SorgenteTipo), null, ct);
        }
    }

    /// <summary>Record che si stanno cancellando insieme, per tipo.</summary>
    public sealed record Insieme(IReadOnlyCollection<int> Aziende, IReadOnlyCollection<int> Contatti, IReadOnlyCollection<int> Record)
    {
        public static Insieme Azienda(int id, IEnumerable<int> contatti) => new([id], contatti.ToList(), []);
        public static Insieme Contatto(int id) => new([], [id], []);
        public static Insieme RecordCustom(int id) => new([], [], [id]);
    }

    /// <summary>
    /// GDPR: oscura nello Storico dei record collegati il nome del Contatto fotografato nei cambi di relazione.
    /// Il filtro per ID può oscurare per eccesso un omonimo di altro tipo con lo stesso numero: è il verso sicuro.
    /// </summary>
    public static async Task OscuraContattoNelloStoricoAsync(AppDbContext db, int contattoId, string oscurato, CancellationToken ct)
    {
        var suffisso = $"(#{contattoId})";
        var defs = await db.DefinizioniRelazione.Where(d => d.DestinazioneTipo == "contatto" || d.SorgenteTipo == "contatto").ToListAsync(ct);
        foreach (var d in defs)
        {
            var (entita, campo) = d.DestinazioneTipo == "contatto"
                ? (NomeEntita(d.SorgenteTipo), $"relazione.{d.Chiave}")
                : (NomeEntita(d.DestinazioneTipo), $"relazione-inversa.{d.Chiave}");
            // Una definizione contatto→contatto vale in entrambi i versi.
            var campi = d.DestinazioneTipo == "contatto" && d.SorgenteTipo == "contatto"
                ? new[] { $"relazione.{d.Chiave}", $"relazione-inversa.{d.Chiave}" } : [campo];
            await db.Storico.Where(x => x.Entita == entita && campi.Contains(x.Campo))
                .Where(x => (x.ValoreVecchio != null && x.ValoreVecchio.EndsWith(suffisso)) || (x.ValoreNuovo != null && x.ValoreNuovo.EndsWith(suffisso)))
                .ExecuteUpdateAsync(u => u
                    .SetProperty(x => x.ValoreVecchio, x => x.ValoreVecchio != null && x.ValoreVecchio.EndsWith(suffisso) ? $"{oscurato} {suffisso}" : x.ValoreVecchio)
                    .SetProperty(x => x.ValoreNuovo, x => x.ValoreNuovo != null && x.ValoreNuovo.EndsWith(suffisso) ? $"{oscurato} {suffisso}" : x.ValoreNuovo), ct);
        }
    }

    /// <summary>Una sola variazione logica per il campo sorgente; sul target si registra anche il verso inverso.</summary>
    private static async Task RegistraCambioAsync(AppDbContext db, DefinizioneRelazione def, int source,
        int? precedente, int? corrente, CancellationToken ct)
    {
        var data = DateTime.UtcNow;
        var audit = db.Audit;
        var sorgenteAzienda = await AziendaIdAsync(db, def.SorgenteTipo, source, ct);
        var nomeSorgente = await TitoloAsync(db, def.SorgenteTipo, source, ct);
        async Task<string> NomeDestinazione(int id) =>
            $"{await TitoloAsync(db, def.DestinazioneTipo, id, ct) ?? "Record"} (#{id})";
        db.Storico.Add(new StoricoModifica
        {
            Entita = NomeEntita(def.SorgenteTipo), EntitaId = source, AziendaId = sorgenteAzienda,
            Operazione = Operazione.Update, Campo = $"relazione.{def.Chiave}",
            ValoreVecchio = precedente is { } old ? await NomeDestinazione(old) : null,
            ValoreNuovo = corrente is { } nuovo ? await NomeDestinazione(nuovo) : null,
            UtenteId = audit.UtenteId, Data = data, Origine = audit.Origine, OrigineId = audit.OrigineId,
        });
        foreach (var (id, aggiunta) in new[] { (precedente, false), (corrente, true) })
        {
            if (id is not { } targetId) continue;
            db.Storico.Add(new StoricoModifica
            {
                Entita = NomeEntita(def.DestinazioneTipo), EntitaId = targetId,
                AziendaId = await AziendaIdAsync(db, def.DestinazioneTipo, targetId, ct),
                Operazione = Operazione.Update, Campo = $"relazione-inversa.{def.Chiave}",
                ValoreVecchio = aggiunta ? null : $"{nomeSorgente ?? "Record"} (#{source})",
                ValoreNuovo = aggiunta ? $"{nomeSorgente ?? "Record"} (#{source})" : null,
                UtenteId = audit.UtenteId, Data = data, Origine = audit.Origine, OrigineId = audit.OrigineId,
            });
        }
    }

    private static string NomeEntita(string tipo) => tipo switch
    {
        "azienda" => nameof(Azienda), "contatto" => nameof(Contatto), _ => nameof(RecordOggetto),
    };

    private static async Task<int?> AziendaIdAsync(AppDbContext db, string tipo, int id, CancellationToken ct) => tipo switch
    {
        "azienda" => id,
        "contatto" => await db.Contatti.Where(c => c.Id == id).Select(c => (int?)c.AziendaId).FirstOrDefaultAsync(ct),
        _ => null,
    };

    private static async Task<bool> ValidaTipiAsync(AppDbContext db, string tipo, int? id, CancellationToken ct) =>
        tipo switch
        {
            "azienda" or "contatto" => id is null,
            "oggetto" => id is { } objectId && await db.OggettiCustom.AnyAsync(x => x.Id == objectId && x.Attivo, ct),
            _ => false,
        };
    public static async Task<bool> EsisteAsync(AppDbContext db, string tipo, int id, int? objectId, CancellationToken ct) =>
        tipo switch
        {
            "azienda" => await db.Aziende.AnyAsync(x => x.Id == id, ct),
            "contatto" => await db.Contatti.AnyAsync(x => x.Id == id, ct),
            "oggetto" => await db.RecordOggetto.AnyAsync(x => x.Id == id && (objectId == null || x.OggettoCustomId == objectId), ct),
            _ => false,
        };
    private static int SourceId(RelazioneOggetto x, string type) => type switch
    {
        "azienda" => x.SorgenteAziendaId ?? -1,
        "contatto" => x.SorgenteContattoId ?? -1,
        _ => x.SorgenteRecordId ?? -1,
    };
    private static int TargetId(RelazioneOggetto x, string type) => type switch
    {
        "azienda" => x.DestinazioneAziendaId ?? -1,
        "contatto" => x.DestinazioneContattoId ?? -1,
        _ => x.DestinazioneRecordId ?? -1,
    };
    private static async Task<string?> TitoloAsync(AppDbContext db, string tipo, int id, CancellationToken ct) => tipo switch
    {
        "azienda" => await db.Aziende.Where(x => x.Id == id).Select(x => x.RagioneSociale).FirstOrDefaultAsync(ct),
        "contatto" => await db.Contatti.Where(x => x.Id == id).Select(x => x.Nome + " " + (x.Cognome ?? "")).FirstOrDefaultAsync(ct),
        _ => await db.RecordOggetto.Where(x => x.Id == id).Select(x => x.Titolo).FirstOrDefaultAsync(ct),
    };
}
