using System.Diagnostics;
using System.Text;
using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Entita;
using AntiCrm.Api.Features.Export;
using AntiCrm.Api.Features.Query;
using AntiCrm.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Import;

public sealed record AnteprimaRequest(string FileId, string? Foglio);
public sealed record ModelloRequest(string Nome, JsonElement Definizione);
public sealed record FormulaRequest(string FileId, string? Foglio, int Colonna, List<MappingColonna> Mapping, EntitaTipo Entita);

public static class ImportEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    /// <summary>Sinonimi di intestazioni noti (file reportaziende e simili) → destinazione.</summary>
    private static readonly Dictionary<string, string> Sinonimi = new()
    {
        ["partita iva"] = "azienda.partitaIva", ["piva"] = "azienda.partitaIva", ["p iva"] = "azienda.partitaIva", ["partita_iva"] = "azienda.partitaIva",
        ["nome azienda"] = "azienda.ragioneSociale", ["ragione sociale"] = "azienda.ragioneSociale", ["ragione_sociale"] = "azienda.ragioneSociale",
        ["ente nome azienda"] = "azienda.ragioneSociale", ["azienda"] = "azienda.ragioneSociale",
        ["qualifica"] = "azienda.qualifica", ["fatturato"] = "azienda.fatturato", ["sito"] = "azienda.sito", ["sito web"] = "azienda.sito",
        ["sito verificato"] = "azienda.sito", ["citta"] = "azienda.citta", ["localita"] = "azienda.citta", ["provincia"] = "azienda.provincia",
        ["regione"] = "azienda.regione", ["nazione"] = "azienda.nazione",
        ["paese"] = "azienda.paese", ["country"] = "azienda.paese", ["settore"] = "azienda.settore", ["industry"] = "azienda.settore",
        ["nome contatto target"] = "contatto.nomeCompleto", ["nome contatto"] = "contatto.nomeCompleto", ["contatto"] = "contatto.nomeCompleto",
        ["nome_contatto"] = "contatto.nomeCompleto", ["nome"] = "contatto.nome", ["cognome"] = "contatto.cognome",
        ["ruolo"] = "contatto.ruolo", ["email"] = "contatto.email", ["e mail"] = "contatto.email",
        ["check email reacher"] = "contatto.esitoVerificaEmail", ["telefono"] = "contatto.telefono", ["linkedin"] = "contatto.linkedIn",
        ["linkedin contatto"] = "contatto.linkedIn", ["linkedin_contatto"] = "contatto.linkedIn", ["tipo email"] = "contatto.tipoEmail",
        ["tipo_email"] = "contatto.tipoEmail", ["livello di confidenza"] = "azienda.confidenza", ["confidenza"] = "azienda.confidenza",
        ["fonte principale"] = "azienda.fontePrincipale", ["note"] = "azienda.note",
        ["pagina linkedin aziendale"] = "azienda.linkedInAzienda", ["pagina_linkedin_aziendale"] = "azienda.linkedInAzienda",
        ["stato verifica sito"] = "azienda.custom.stato_verifica_sito", ["ragione sociale verificata"] = "azienda.custom.ragione_sociale_verificata",
        ["siti candidati"] = "azienda.custom.siti_candidati",
        ["localita verificata"] = "azienda.custom.localita_verificata", ["descrizione servizi"] = "azienda.custom.descrizione_servizi",
        ["competenze data e database"] = "azienda.custom.competenze_data_database", ["partnership tecnologiche"] = "azienda.custom.partnership_tecnologiche",
        ["appartenenza gruppo"] = "azienda.custom.appartenenza_gruppo", ["fonti"] = "azienda.custom.fonti",
        ["email costruita"] = "contatto.custom.email_costruita", ["email candidata da verificare"] = "contatto.custom.email_candidata",
        ["account types"] = "azienda.custom.tipo_account", ["dipendenti"] = "azienda.custom.dipendenti", ["utile"] = "azienda.custom.utile",
        ["anno"] = "azienda.custom.anno_bilancio", ["link scheda"] = "azienda.chiave.reportaziende_url",
        ["chiave crm"] = "azienda.crmKey", ["crm key"] = "azienda.crmKey", ["chiave crm contatto"] = "contatto.crmKey",
    };

    public static void MapImport(this IEndpointRouteBuilder app)
    {
        // L'import è un'area dell'Amministrazione: solo gli Admin (menu Amministrazione › Import).
        var g = app.MapGroup("/api/import").RequireAuthorization(p => p.RequireRole(Ruoli.Admin));

        g.MapErroriInvio();

        g.MapGet("/target", async (AppDbContext db, CancellationToken ct) => Results.Ok(await TargetAsync(db, ct)));

        // Foglio Excel di partenza: intestazioni identiche ai campi di destinazione, riconosciute dalla mappatura automatica.
        g.MapGet("/template.xlsx", async (AppDbContext db, CancellationToken ct) =>
            Results.File(TemplateImport.Genera(await TargetAsync(db, ct)),
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "template-import-anticrm.xlsx"));

        g.MapPost("/upload", async (IFormFile file, AppSettings settings, CancellationToken ct) =>
        {
            var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
            if (ext is not (".xlsx" or ".xlsm" or ".csv" or ".txt")) return Errore.Bad("Formato non supportato: carica un file .xlsx o .csv");
            if (file.Length > settings.ImportMaxMb * 1024L * 1024L) return Errore.Bad($"File troppo grande (massimo {settings.ImportMaxMb} MB)");
            var id = Guid.NewGuid().ToString("N");
            var path = Path.Combine(settings.UploadPath, id + ext);
            await using (var fs = File.Create(path)) await file.CopyToAsync(fs, ct);
            try
            {
                var fogli = FileReader.Fogli(path);
                return Results.Ok(new { fileId = id + ext, nome = file.FileName, fogli });
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                File.Delete(path);
                return Errore.Bad("Impossibile leggere il file: " + ex.Message);
            }
        }).DisableAntiforgery().WithMetadata(new RequestSizeLimitAttributeShim());

        g.MapPost("/anteprima", async (AnteprimaRequest r, AppSettings settings, AppDbContext db, CancellationToken ct) =>
        {
            var path = PercorsoUpload(settings, r.FileId);
            if (path is null) return Errore.NotFound("File non trovato: caricalo di nuovo");
            var tab = FileReader.Leggi(path, r.Foglio);
            var target = await TargetAsync(db, ct);
            var perEtichetta = target.ToDictionary(t => KeyNormalizer.Intestazione(t.Label), t => t.Key);
            var usati = new HashSet<string>();
            var colonne = tab.Intestazioni.Select((h, i) =>
            {
                var esempi = tab.Righe.Select(x => i < x.Length ? x[i] : null).Where(x => x is not null).Distinct().Take(5).ToList();
                var norm = KeyNormalizer.Intestazione(h);
                string? suggerito = null;
                if (!tab.SoloFormule[i])
                {
                    suggerito = Sinonimi.GetValueOrDefault(norm) ?? perEtichetta.GetValueOrDefault(norm)
                        ?? target.FirstOrDefault(t => t.Key.EndsWith("." + norm.Replace(' ', '_')))?.Key;
                    if (suggerito is not null && !target.Any(t => t.Key == suggerito)) suggerito = null;
                    if (suggerito is not null && !usati.Add(suggerito)) suggerito = null;
                }
                return new { indice = i, nome = h, lettera = FormulaExcel.Colonna(i + 1), soloFormule = tab.SoloFormule[i], esempi, suggerito, formula = tab.FormulaA1[i] };
            }).ToList();
            return Results.Ok(new { righe = tab.Righe.Count, colonne });
        });

        // Traduce la formula di una colonna nell'espressione del campo calcolato, con il mapping corrente.
        g.MapPost("/formula", async (FormulaRequest r, AppSettings settings, CancellationToken ct) =>
        {
            var path = PercorsoUpload(settings, r.FileId);
            if (path is null) return Errore.NotFound("File non trovato: caricalo di nuovo");
            var tab = FileReader.Leggi(path, r.Foglio);
            if (r.Colonna < 0 || r.Colonna >= tab.Intestazioni.Count) return Errore.Bad("Colonna non valida");
            var perColonna = r.Mapping.GroupBy(m => m.Colonna).ToDictionary(g => g.Key, g => g.Last().Target);
            var tradotta = FormulaExcel.Traduci(tab.FormulaR1C1[r.Colonna], r.Colonna + 1, colonna =>
                perColonna.TryGetValue(colonna - 1, out var target)
                    ? FormulaExcel.ChiaveCatalogo(target, r.Entita.ToString())
                    : default);
            return Results.Ok(new
            {
                formula = tab.FormulaA1[r.Colonna],
                espressione = tradotta.Espressione,
                errore = tradotta.Errore,
                // Entità su cui il campo calcolato può davvero citare tutte le colonne mappate.
                entitaSuggerita = tradotta.EntitaSuggerita,
                colonne = tradotta.Colonne.Select(FormulaExcel.Colonna),
                nome = tab.Intestazioni[r.Colonna],
            });
        });

        g.MapPost("/analizza", async (ImportConfig cfg, HttpContext ctx, AppSettings settings, IServiceScopeFactory scopes, CancellationToken ct) =>
        {
            var path = PercorsoUpload(settings, cfg.FileId);
            if (path is null) return Errore.NotFound("File non trovato: caricalo di nuovo");
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            // L'analisi vede e tratta solo ciò che vede chi la richiede.
            scope.ServiceProvider.GetRequiredService<IVisibilitaContext>().ImpostaUtente(ctx.User.Id(), ctx.User.IsAdmin());
            var rif = await Riferimenti.LoadAsync(db, ct);
            if (ImportEngine.ValidaConfig(cfg, rif) is { } errore) return Errore.Bad(errore);
            if (await ImportEngine.ValidaPermessiAsync(db, scope.ServiceProvider.GetRequiredService<IVisibilitaContext>(), cfg, ct) is { } permesso)
                return Errore.Bad(permesso);
            if (cfg.CreaQualifiche && !ctx.User.IsAdmin()) return Errore.Forbidden("Solo un amministratore può creare nuove qualifiche");
            if (cfg.Calcolati is { Count: > 0 } calcolati)
            {
                if (!ctx.User.IsAdmin()) return Errore.Forbidden("Solo un amministratore può creare campi calcolati");
                if (await CampiCalcolatiEndpoints.ValidaDaImportAsync(db, scope.ServiceProvider.GetRequiredService<QueryService>(), calcolati, ct) is { } erroreCalcolati)
                    return Errore.Bad(erroreCalcolati);
            }
            var tab = FileReader.Leggi(path, cfg.Foglio);
            var res = await new ImportEngine(db, scope.ServiceProvider.GetRequiredService<IVisibilitaContext>(),
                scope.ServiceProvider.GetRequiredService<ChiaveBlackList>()).EseguiAsync(cfg, tab, rif,
                scope.ServiceProvider.GetRequiredService<DefaultCampiService>(), scope.ServiceProvider.GetRequiredService<RegoleValidazioneService>(), ct);

            await using var scope2 = scopes.CreateAsyncScope();
            var db2 = scope2.ServiceProvider.GetRequiredService<AppDbContext>();
            var lotto = new LottoImport
            {
                NomeFile = cfg.NomeFile, Foglio = cfg.Foglio, Configurazione = JsonSerializer.Serialize(cfg, Json), Modalita = cfg.Modalita,
                ChiaveCorrispondenza = cfg.Chiave, Stato = StatoLotto.Analizzato, UtenteId = ctx.User.Id(), CreatoIl = DateTime.UtcNow,
                PercorsoFile = cfg.FileId,
            };
            Conteggi(lotto, res);
            db2.LottiImport.Add(lotto);
            await db2.SaveChangesAsync(ct);
            db2.RigheImport.AddRange(ImportEngine.RigheDettaglio(lotto.Id, res));
            await db2.SaveChangesAsync(ct);
            return Results.Ok(LottoDto(lotto));
        });

        g.MapPost("/{id:int}/applica", async (int id, HttpContext ctx, AppSettings settings, IServiceScopeFactory scopes, ILoggerFactory loggerFactory, CancellationToken ct) =>
        {
            var tempi = Stopwatch.StartNew();
            var log = loggerFactory.CreateLogger("Import");
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var lotto = await db.LottiImport.FirstOrDefaultAsync(l => l.Id == id, ct);
            if (lotto is null) return Errore.NotFound();
            if (lotto.Stato != StatoLotto.Analizzato) return Errore.Conflict("Lotto già applicato o annullato");
            if (lotto.UtenteId != ctx.User.Id() && !ctx.User.IsAdmin()) return Errore.Forbidden();
            // L'applicazione agisce con la visibilità di chi ha caricato il lotto.
            scope.ServiceProvider.GetRequiredService<IVisibilitaContext>().ImpostaUtente(lotto.UtenteId, await VisibilitaContext.EAdminAsync(db, lotto.UtenteId, ct));
            var cfg = JsonSerializer.Deserialize<ImportConfig>(lotto.Configurazione, Json)!;
            var path = PercorsoUpload(settings, cfg.FileId);
            if (path is null) return Errore.NotFound("File non più disponibile: ripeti l'import");

            db.Audit.Imposta(ctx.User.Id(), Origine.Import, lotto.Id);
            var rif = await Riferimenti.LoadAsync(db, ct);
            if (await ImportEngine.ValidaPermessiAsync(db, scope.ServiceProvider.GetRequiredService<IVisibilitaContext>(), cfg, ct) is { } permesso)
                return Errore.Bad(permesso);
            var tab = FileReader.Leggi(path, cfg.Foglio);
            var msLettura = tempi.Elapsed.TotalMilliseconds;
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            // I campi calcolati del mapping nascono insieme all'import: se l'import fallisce, non restano a metà.
            if (cfg.Calcolati is { Count: > 0 } calcolati)
            {
                if (!ctx.User.IsAdmin()) return Errore.Forbidden("Solo un amministratore può creare campi calcolati");
                if (await CampiCalcolatiEndpoints.CreaDaImportAsync(db, scope.ServiceProvider.GetRequiredService<QueryService>(), calcolati, ct) is { } erroreCalcolati)
                    return Errore.Bad(erroreCalcolati);
            }
            var res = await new ImportEngine(db, scope.ServiceProvider.GetRequiredService<IVisibilitaContext>(),
                scope.ServiceProvider.GetRequiredService<ChiaveBlackList>()).EseguiAsync(cfg, tab, rif,
                scope.ServiceProvider.GetRequiredService<DefaultCampiService>(), scope.ServiceProvider.GetRequiredService<RegoleValidazioneService>(), ct);
            var msApplicazione = tempi.Elapsed.TotalMilliseconds;
            await db.SaveChangesAsync(ct);
            await db.RigheImport.Where(r => r.LottoImportId == lotto.Id).ExecuteDeleteAsync(ct);
            db.RigheImport.AddRange(ImportEngine.RigheDettaglio(lotto.Id, res));
            Conteggi(lotto, res);
            lotto.Stato = StatoLotto.Applicato;
            lotto.ApplicatoIl = DateTime.UtcNow;
            lotto.PercorsoFile = null;
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            File.Delete(path);
            var msSalvataggio = tempi.Elapsed.TotalMilliseconds;
            await OttimizzaStatisticheAsync(db, log, ct);
            var msTotale = tempi.Elapsed.TotalMilliseconds;
            log.LogInformation(
                "Import lotto {Id} applicato in {Totale:0} ms: lettura {Lettura:0} ms, applicazione {Applicazione:0} ms, salvataggio {Salvataggio:0} ms, statistiche {Statistiche:0} ms; {Righe} righe",
                lotto.Id, msTotale, msLettura, msApplicazione - msLettura, msSalvataggio - msApplicazione, msTotale - msSalvataggio, tab.Righe.Count);
            return Results.Ok(LottoDto(lotto));
        });

        g.MapPost("/{id:int}/annulla", async (int id, AppDbContext db, AppSettings settings, CancellationToken ct) =>
        {
            var lotto = await db.LottiImport.FirstOrDefaultAsync(l => l.Id == id, ct);
            if (lotto is null) return Errore.NotFound();
            if (lotto.Stato != StatoLotto.Analizzato) return Errore.Conflict("Il lotto non è più annullabile");
            lotto.Stato = StatoLotto.Annullato;
            if (lotto.PercorsoFile is not null && PercorsoUpload(settings, lotto.PercorsoFile) is { } p) File.Delete(p);
            lotto.PercorsoFile = null;
            await db.SaveChangesAsync(ct);
            return Results.Ok(LottoDto(lotto));
        });

        g.MapGet("/lotti", async (AppDbContext db, CancellationToken ct) =>
            Results.Ok((await db.LottiImport.OrderByDescending(l => l.Id).Take(200).ToListAsync(ct)).Select(LottoDto)));

        g.MapGet("/{id:int}", async (int id, AppDbContext db, CancellationToken ct) =>
            await db.LottiImport.FirstOrDefaultAsync(l => l.Id == id, ct) is { } l ? Results.Ok(LottoDto(l)) : Errore.NotFound());

        g.MapGet("/{id:int}/righe", async (int id, EsitoRiga? esito, bool? avvisi, string? q, int? page, AppDbContext db, CancellationToken ct) =>
        {
            var righe = db.RigheImport.Where(r => r.LottoImportId == id);
            if (esito is { } e) righe = righe.Where(r => r.Esito == e);
            if (avvisi is true) righe = righe.Where(r => r.Messaggio != null && (r.Esito == EsitoRiga.Nuovo || r.Esito == EsitoRiga.Aggiornato || r.Esito == EsitoRiga.Invariato));
            // Ricerca testuale su numero riga, chiave, messaggio, differenze (JSON) e ragione sociale dell'azienda collegata.
            // Le righe «Nuovo» non hanno differenze: il nome si cerca sull'azienda.
            if (q?.Trim().ToLower() is { Length: > 0 } testo)
            {
                var aziendeCercate = db.Aziende.Where(a => a.RagioneSociale.ToLower().Contains(testo)).Select(a => (int?)a.Id);
                righe = righe.Where(r => r.NumeroRiga.ToString() == testo || (r.Chiave != null && r.Chiave.ToLower().Contains(testo)) || (r.Messaggio != null && r.Messaggio.ToLower().Contains(testo)) || (r.Differenze != null && r.Differenze.ToLower().Contains(testo)) || aziendeCercate.Contains(r.AziendaId));
            }
            const int size = 100;
            var total = await righe.CountAsync(ct);
            var rows = await righe.OrderBy(r => r.NumeroRiga).Skip((Math.Max(page ?? 1, 1) - 1) * size).Take(size).ToListAsync(ct);
            return Results.Ok(new
            {
                total,
                rows = rows.Select(r => new
                {
                    r.NumeroRiga, r.Chiave, Esito = r.Esito.ToString(), r.Messaggio, r.AziendaId, r.ContattoId,
                    r.ConflittoEntita, r.ConflittoId, r.ConflittoEtichetta,
                    Differenze = r.Differenze is null ? null : JsonSerializer.Deserialize<List<Differenza>>(r.Differenze, JsonSerializerOptions.Web),
                }),
            });
        });

        // Record toccati da un lotto applicato: per lanciare subito verifiche e arricchimenti (issue 25).
        g.MapGet("/{id:int}/record", async (int id, AppDbContext db, CancellationToken ct) =>
        {
            var q = db.RigheImport.Where(r => r.LottoImportId == id && (r.Esito == EsitoRiga.Nuovo || r.Esito == EsitoRiga.Aggiornato));
            return Results.Ok(new
            {
                aziende = await q.Where(r => r.AziendaId != null).Select(r => r.AziendaId!.Value).Distinct().ToListAsync(ct),
                contatti = await q.Where(r => r.ContattoId != null).Select(r => r.ContattoId!.Value).Distinct().ToListAsync(ct),
            });
        });

        g.MapGet("/{id:int}/report.csv", async (int id, AppDbContext db, CancellationToken ct) =>
        {
            var lotto = await db.LottiImport.FirstOrDefaultAsync(l => l.Id == id, ct);
            if (lotto is null) return Errore.NotFound();
            var rows = await db.RigheImport.Where(r => r.LottoImportId == id).OrderBy(r => r.NumeroRiga).ToListAsync(ct);
            var sb = new StringBuilder();
            sb.Append("\"Riga\",\"Chiave\",\"Esito\",\"Messaggio\",\"Modifiche\"\r\n");
            foreach (var r in rows)
            {
                var diff = r.Differenze is null ? "" : string.Join("; ",
                    JsonSerializer.Deserialize<List<Differenza>>(r.Differenze, JsonSerializerOptions.Web)!.Select(d => $"{d.Campo}: {d.Vecchio} → {d.Nuovo}"));
                sb.Append(r.NumeroRiga).Append(',').Append(ExportEndpoints.Quote(r.Chiave ?? "")).Append(',')
                    .Append(ExportEndpoints.Quote(r.Esito.ToString())).Append(',')
                    .Append(ExportEndpoints.Quote(ExportEndpoints.AntiFormula(r.Messaggio ?? ""))).Append(',')
                    .Append(ExportEndpoints.Quote(ExportEndpoints.AntiFormula(diff))).Append("\r\n");
            }
            return Results.File([.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(sb.ToString())], "text/csv; charset=utf-8",
                $"report-import-{id}.csv");
        });

        // Confronto per Partita IVA fra il file del lotto e le Aziende in AntiCrm (Excel con più fogli).
        g.MapGet("/{id:int}/confronto.xlsx", async (int id, AppDbContext db, AppSettings settings, ConfrontoPartitaIva confronto, CancellationToken ct) =>
        {
            var lotto = await db.LottiImport.FirstOrDefaultAsync(l => l.Id == id, ct);
            if (lotto is null) return Errore.NotFound();
            if (lotto.PercorsoFile is null || PercorsoUpload(settings, lotto.PercorsoFile) is not { } percorso || !File.Exists(percorso))
                return Errore.Conflict("Il file del lotto non è più disponibile: il lotto è già stato applicato o annullato");
            var cfg = JsonSerializer.Deserialize<ImportConfig>(lotto.Configurazione, Json)!;
            try
            {
                var excel = await confronto.GeneraAsync(cfg, FileReader.Leggi(percorso, cfg.Foglio), ct);
                return Results.File(excel, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"confronto-import-{id}.xlsx");
            }
            catch (ConfrontoException ex)
            {
                return Errore.Bad(ex.Message);
            }
        });

        // Modelli di mapping
        g.MapGet("/modelli", async (AppDbContext db, CancellationToken ct) =>
            Results.Ok((await db.ModelliMapping.OrderBy(m => m.Nome).ToListAsync(ct))
                .Select(m => new { m.Id, m.Nome, Definizione = JsonDocument.Parse(m.Definizione).RootElement, m.CreatoIl })));
        g.MapPost("/modelli", async (ModelloRequest r, HttpContext ctx, AppDbContext db, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(r.Nome)) return Errore.Bad("Il nome del modello è obbligatorio");
            var esistente = await db.ModelliMapping.FirstOrDefaultAsync(m => m.Nome == r.Nome.Trim(), ct);
            var m = esistente ?? new ModelloMapping { Nome = r.Nome.Trim(), UtenteId = ctx.User.Id(), CreatoIl = DateTime.UtcNow };
            m.Definizione = r.Definizione.GetRawText();
            if (esistente is null) db.ModelliMapping.Add(m);
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { m.Id, m.Nome });
        });
        g.MapDelete("/modelli/{id:int}", async (int id, AppDbContext db, CancellationToken ct) =>
        {
            await db.ModelliMapping.Where(m => m.Id == id).ExecuteDeleteAsync(ct);
            return Results.NoContent();
        });
    }

    public sealed record TargetDto(string Key, string Label, string Gruppo);

    public static async Task<List<TargetDto>> TargetAsync(AppDbContext db, CancellationToken ct)
    {
        var list = new List<TargetDto>
        {
            new("azienda.crmKey", "Chiave CRM (azienda)", "Azienda"),
            new("azienda.partitaIva", "Partita IVA", "Azienda"),
            new("azienda.ragioneSociale", "Ragione sociale", "Azienda"),
            new("azienda.qualifica", "Qualifica", "Azienda"),
            new("azienda.fatturato", "Fatturato", "Azienda"),
            new("azienda.sito", "Sito", "Azienda"),
            new("azienda.telefono", "Telefono (azienda)", "Azienda"),
            new("azienda.citta", "Città", "Azienda"),
            new("azienda.provincia", "Provincia", "Azienda"),
            new("azienda.regione", "Regione", "Azienda"),
            new("azienda.nazione", "Nazione", "Azienda"),
            new("azienda.paese", "Paese", "Azienda"),
            new("azienda.settore", "Settore", "Azienda"),
            new("azienda.linkedInAzienda", "LinkedIn aziendale", "Azienda"),
            new("azienda.confidenza", "Confidenza", "Azienda"),
            new("azienda.fontePrincipale", "Fonte principale", "Azienda"),
            new("azienda.note", "Note (azienda)", "Azienda"),
            new("contatto.crmKey", "Chiave CRM (contatto)", "Contatto"),
            new("contatto.nomeCompleto", "Nome e cognome", "Contatto"),
            new("contatto.nome", "Nome", "Contatto"),
            new("contatto.cognome", "Cognome", "Contatto"),
            new("contatto.ruolo", "Ruolo", "Contatto"),
            new("contatto.email", "Email", "Contatto"),
            new("contatto.tipoEmail", "Tipo email", "Contatto"),
            new("contatto.telefono", "Telefono (contatto)", "Contatto"),
            new("contatto.linkedIn", "LinkedIn (contatto)", "Contatto"),
            new("contatto.esitoVerificaEmail", "Esito verifica email", "Contatto"),
            new("contatto.note", "Note (contatto)", "Contatto"),
        };
        foreach (var t in await db.TipiChiaveEsterna.OrderBy(t => t.Nome).ToListAsync(ct))
            list.Add(new($"azienda.chiave.{t.Codice}", $"Chiave esterna: {t.Nome}", "Chiavi esterne"));
        foreach (var c in await db.CampiCustom.Where(c => c.Attivo).OrderBy(c => c.Entita).ThenBy(c => c.Ordine).ToListAsync(ct))
            list.Add(c.Entita == EntitaTipo.Azienda
                ? new($"azienda.custom.{c.Chiave}", c.Etichetta, "Campi custom azienda")
                : new($"contatto.custom.{c.Chiave}", c.Etichetta, "Campi custom contatto"));
        return list;
    }

    /// <summary>
    /// Aggiorna le statistiche del planner dopo un import grosso (cambia molto la distribuzione dei dati).
    /// È solo un'ottimizzazione: un errore viene registrato e non fa fallire l'import già salvato.
    /// </summary>
    private static async Task OttimizzaStatisticheAsync(AppDbContext db, ILogger log, CancellationToken ct)
    {
        try
        {
            await db.Database.ExecuteSqlRawAsync("PRAGMA optimize;", ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "PRAGMA optimize dopo l'import non riuscito");
        }
    }

    private static string? PercorsoUpload(AppSettings settings, string fileId)
    {
        // fileId = <guid>.<ext>: niente percorsi arbitrari
        if (fileId.Length > 40 || fileId.Any(c => !(char.IsAsciiLetterOrDigit(c) || c == '.'))) return null;
        var p = Path.Combine(settings.UploadPath, fileId);
        return File.Exists(p) ? p : null;
    }

    private static void Conteggi(LottoImport l, RisultatoImport r)
    {
        l.Righe = r.Righe.Count;
        l.Nuovi = r.Conta(EsitoRiga.Nuovo);
        l.Aggiornati = r.Conta(EsitoRiga.Aggiornato);
        l.Invariati = r.Conta(EsitoRiga.Invariato);
        l.Saltati = r.Conta(EsitoRiga.Saltato);
        l.Errori = r.Conta(EsitoRiga.Errore) + r.Conta(EsitoRiga.Conflitto);
        l.Avvisi = r.Righe.Count(x => x.Esito is EsitoRiga.Nuovo or EsitoRiga.Aggiornato or EsitoRiga.Invariato && x.Messaggio is not null);
    }

    private static object LottoDto(LottoImport l) => new
    {
        l.Id, l.NomeFile, l.Foglio, Modalita = l.Modalita.ToString(), l.ChiaveCorrispondenza, Stato = l.Stato.ToString(),
        l.Righe, l.Nuovi, l.Aggiornati, l.Invariati, l.Saltati, l.Errori, l.Avvisi, l.UtenteId, l.CreatoIl, l.ApplicatoIl,
    };
}

/// <summary>Il limite reale lo impone ANTICRM_IMPORT_MAX_MB; qui si alza solo il limite di Kestrel sul corpo.</summary>
internal sealed class RequestSizeLimitAttributeShim : Microsoft.AspNetCore.Http.Metadata.IRequestSizeLimitMetadata
{
    public long? MaxRequestBodySize => 200L * 1024 * 1024;
}
