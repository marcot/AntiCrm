using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Export;
using AntiCrm.Api.Features.BlackList;
using AntiCrm.Api.Features.Query;
using AntiCrm.Api.Features.SharePoint;
using AntiCrm.Api.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Admin;

public sealed record RipristinaRequest(string Nome, string Conferma);
public sealed record AzzeraRequest(string Conferma);

/// <summary>
/// Danger Zone: backup, ripristino e azzeramento del database, riservati all'Admin.
/// Le operazioni che sostituiscono o svuotano il database fanno prima un backup di sicurezza, rifiutano
/// di partire se ci sono attività in corso e pretendono una conferma scritta.
/// </summary>
public static class DangerZoneEndpoints
{
    public const string ConfermaRipristino = "RIPRISTINA";
    public const string ConfermaAzzeramento = "AZZERA";
    /// <summary>Cartella dei backup, accanto al database (dentro il volume persistente).</summary>
    public const string CartellaBackup = "backup";

    public static void MapDangerZone(this IEndpointRouteBuilder app)
    {
        var admin = app.MapGroup("/api/admin/danger").RequireAuthorization(p => p.RequireRole(Ruoli.Admin));

        admin.MapGet("/", async (AppSettings settings, AppDbContext db, CancellationToken ct) =>
        {
            var stato = await StatoAsync(settings, db, ct);
            return Results.Ok(stato);
        });

        admin.MapPost("/backup", async (AppSettings settings, AppDbContext db, ILoggerFactory log, CancellationToken ct) =>
        {
            var nome = await CreaBackupAsync(settings, db, log, ct);
            return Results.Ok(new { nome, stato = await StatoAsync(settings, db, ct) });
        });

        /// <summary>Esporta il foglio aziende nello stesso formato accettato dal wizard di import.</summary>
        admin.MapGet("/export", async (AppDbContext db, ChiaveBlackList hasher, QueryService qs, CancellationToken ct) =>
        {
            var foglio = await FoglioAziende.GeneraAsync(
                db,
                hasher,
                qs,
                escluse: null,
                DateTime.UtcNow,
                "Esportato dalla Danger Zone: puoi riutilizzare questo file nel wizard di import.",
                ct);
            var nome = $"AntiCRM-export-{TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, ExportEndpoints.Roma):yyyyMMdd-HHmmss}.xlsx";
            return Results.File(foglio.Contenuto, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", nome);
        });

        // Scarica un backup (o un .db presente nella cartella dei dati) per tenerne copia fuori dal server.
        admin.MapGet("/file/{nome}", (string nome, AppSettings settings) =>
        {
            var percorso = PercorsoFile(settings, nome);
            return percorso is null ? Errore.NotFound("File non trovato") : Results.File(percorso, "application/octet-stream", nome);
        });

        admin.MapPost("/ripristina", async (RipristinaRequest r, AppSettings settings, AppDbContext db,
            IServiceScopeFactory scopes, ILoggerFactory log, CancellationToken ct) =>
        {
            if (r.Conferma != ConfermaRipristino) return Errore.Bad($"Scrivi {ConfermaRipristino} per confermare il ripristino");
            var percorso = PercorsoFile(settings, r.Nome);
            if (percorso is null) return Errore.NotFound("File non trovato nella cartella dei dati");
            if (Path.GetFullPath(percorso) == Path.GetFullPath(settings.DbPath))
                return Errore.Bad("È il database in uso: scegli un backup");
            if (await AttivitaInCorsoAsync(db, ct) is { } motivo) return Errore.Conflict(motivo);
            if (await EsaminaAsync(percorso) is not { } esame) return Errore.Bad("Il file non è un database SQLite leggibile");
            if (!esame.AntiCrm) return Errore.Bad("Il file non contiene un database di AntiCRM (mancano le tabelle delle Aziende)");

            var sicurezza = await CreaBackupAsync(settings, db, log, ct, "pre-ripristino");
            Sostituisci(settings, percorso);
            using (var scope = scopes.CreateScope())
            {
                var db2 = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                // Un backup vecchio può avere uno schema più indietro: si allinea al codice corrente.
                await db2.Database.MigrateAsync(ct);
            }
            log.CreateLogger("DangerZone").LogWarning("Ripristinato il database da {File}; backup di sicurezza {Backup}", r.Nome, sicurezza);
            return Results.Ok(new { ok = true, backupDiSicurezza = sicurezza, da = r.Nome, migrazioni = esame.Migrazione });
        });

        admin.MapPost("/azzera", async (AzzeraRequest r, AppSettings settings, AppDbContext db, ILoggerFactory log, CancellationToken ct) =>
        {
            if (r.Conferma != ConfermaAzzeramento) return Errore.Bad($"Scrivi {ConfermaAzzeramento} per confermare l'azzeramento");
            if (await AttivitaInCorsoAsync(db, ct) is { } motivo) return Errore.Conflict(motivo);
            var sicurezza = await CreaBackupAsync(settings, db, log, ct, "pre-azzeramento");

            // Ordine delle dipendenze: prima i figli, poi i padri (le chiavi esterne restano attive).
            // IgnoreQueryFilters: si azzera tutto, anche quello che le viste normali non mostrano (cestino,
            // record di altri proprietari). Restano utenti, configurazione e le prove GDPR.
            var conti = new Dictionary<string, int>();
            await using (var tx = await db.Database.BeginTransactionAsync(ct))
            {
                conti["righeImport"] = await db.RigheImport.ExecuteDeleteAsync(ct);
                conti["lottiImport"] = await db.LottiImport.ExecuteDeleteAsync(ct);
                conti["righeAggiornamento"] = await db.RigheAggiornamento.ExecuteDeleteAsync(ct);
                conti["aggiornamentiMassivi"] = await db.AggiornamentiMassivi.ExecuteDeleteAsync(ct);
                conti["proposte"] = await db.Proposte.ExecuteDeleteAsync(ct);
                conti["attivita"] = await db.JobItems.ExecuteDeleteAsync(ct);
                conti["job"] = await db.Jobs.ExecuteDeleteAsync(ct);
                conti["eventiFeed"] = await db.EventiFeed.ExecuteDeleteAsync(ct);
                conti["snapshotImpieghi"] = await db.SnapshotImpieghi.ExecuteDeleteAsync(ct);
                conti["visualizzazioniRecenti"] = await db.VisualizzazioniRecenti.ExecuteDeleteAsync(ct);
                // I record custom sono dati come Aziende e Contatti; definizioni, viste e report restano.
                conti["relazioni"] = await db.RelazioniOggetto.ExecuteDeleteAsync(ct);
                conti["recordCustom"] = await db.RecordOggetto.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
                conti["esperienze"] = await db.Esperienze.ExecuteDeleteAsync(ct);
                conti["contatti"] = await db.Contatti.ExecuteDeleteAsync(ct);
                conti["chiaviEsterne"] = await db.ChiaviEsterne.ExecuteDeleteAsync(ct);
                conti["aziende"] = await db.Aziende.ExecuteDeleteAsync(ct);
                conti["storico"] = await db.Storico.ExecuteDeleteAsync(ct);
                // Le istantanee del cestino sono dati come i record: un azzeramento non deve lasciarle.
                conti["cestinoRecord"] = await db.RecordNelCestino.ExecuteDeleteAsync(ct);
                // Le chiavi CRM ripartono da A-000001; il resto della configurazione resta.
                foreach (var c in await db.Contatori.ToListAsync(ct)) c.Valore = 0;
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            }
            // Il file resta grande finché non si compatta: VACUUM non può stare in transazione.
            try { await db.Database.ExecuteSqlRawAsync("VACUUM;", ct); } catch (SqliteException) { /* lock o spazio: non è bloccante */ }
            log.CreateLogger("DangerZone").LogWarning("Database azzerato; backup di sicurezza {Backup}; righe cancellate: {@Conti}", sicurezza, conti);
            return Results.Ok(new { ok = true, backupDiSicurezza = sicurezza, cancellati = conti });
        });
    }

    private static async Task<object> StatoAsync(AppSettings settings, AppDbContext db, CancellationToken ct)
    {
        var cartella = Cartella(settings);
        return new
        {
            database = Path.GetFileName(settings.DbPath),
            dimensione = Dimensione(settings.DbPath),
            cartellaDati = Path.GetDirectoryName(settings.DbPath),
            attivitaInCorso = await AttivitaInCorsoAsync(db, ct) is not null,
            conferme = new { ripristino = ConfermaRipristino, azzeramento = ConfermaAzzeramento },
            conteggi = new
            {
                aziende = await db.Aziende.CountAsync(ct),
                contatti = await db.Contatti.CountAsync(ct),
                attivita = await db.Jobs.CountAsync(ct),
                proposte = await db.Proposte.CountAsync(ct),
                storico = await db.Storico.CountAsync(ct),
                lottiImport = await db.LottiImport.CountAsync(ct),
            },
            file = await FileAsync(settings, ct),
            backupCreati = Directory.Exists(cartella) ? Directory.GetFiles(cartella, "*.db").Length : 0,
        };
    }

    /// <summary>I .db che si possono ripristinare: quelli nella cartella dei dati e quelli dei backup.</summary>
    private static async Task<List<object>> FileAsync(AppSettings settings, CancellationToken ct)
    {
        var cartelle = new[] { Path.GetDirectoryName(settings.DbPath)!, Cartella(settings) }
            .Where(Directory.Exists).Distinct().ToList();
        var file = new List<object>();
        foreach (var cartella in cartelle)
        {
            foreach (var percorso in Directory.GetFiles(cartella, "*.db").OrderByDescending(File.GetLastWriteTimeUtc))
            {
                var esame = await EsaminaAsync(percorso);
                file.Add(new
                {
                    nome = Path.GetFileName(percorso),
                    cartella = Path.GetFileName(cartella),
                    dimensione = Dimensione(percorso),
                    modificatoIl = File.GetLastWriteTimeUtc(percorso),
                    inUso = Path.GetFullPath(percorso) == Path.GetFullPath(settings.DbPath),
                    valido = esame?.AntiCrm ?? false,
                    migrazione = esame?.Migrazione,
                    aziende = esame?.Aziende,
                    errore = esame is null ? "Non è un database SQLite leggibile" : esame.AntiCrm ? null : "Non sembra un database di AntiCRM",
                });
            }
        }
        return file;
    }

    private sealed record Esame(bool AntiCrm, string? Migrazione, long? Aziende);

    /// <summary>Apre il file in sola lettura e dice se è un database di AntiCRM, con l'ultima migrazione applicata.</summary>
    private static async Task<Esame?> EsaminaAsync(string percorso)
    {
        // Sola lettura per non toccare il file; se ha un WAL accanto la sola lettura può non bastare,
        // e allora si apre in lettura/scrittura (siamo comunque nella cartella dei dati).
        foreach (var modo in new[] { SqliteOpenMode.ReadOnly, SqliteOpenMode.ReadWrite })
        {
            try
            {
                return await EsaminaConAsync(percorso, modo);
            }
            catch (SqliteException)
            {
                // si prova il modo successivo
            }
        }
        return null;
    }

    private static async Task<Esame?> EsaminaConAsync(string percorso, SqliteOpenMode modo)
    {
        var cs = new SqliteConnectionStringBuilder { DataSource = percorso, Mode = modo, Pooling = false }.ToString();
        await using var conn = new SqliteConnection(cs);
        await conn.OpenAsync();
        var tabelle = new List<string>();
        string? migrazione = null;
        long? aziende = null;
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' ORDER BY name";
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync()) tabelle.Add(r.GetString(0));
        }
        if (!tabelle.Contains("Aziende")) return new Esame(false, null, null);
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT MigrationId FROM __EFMigrationsHistory ORDER BY MigrationId DESC LIMIT 1";
            try { migrazione = (string?)await cmd.ExecuteScalarAsync(); } catch (SqliteException) { }
        }
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT count(*) FROM Aziende";
            aziende = Convert.ToInt64(await cmd.ExecuteScalarAsync());
        }
        return new Esame(true, migrazione, aziende);
    }

    /// <summary>Backup consistente con l'API di SQLite (funziona anche con il WAL attivo).</summary>
    private static async Task<string> CreaBackupAsync(AppSettings settings, AppDbContext db, ILoggerFactory log,
        CancellationToken ct, string? prefisso = null)
    {
        Directory.CreateDirectory(Cartella(settings));
        var nome = $"{prefisso ?? "backup"}-{TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, ExportEndpoints.Roma):yyyyMMdd-HHmmss}.db";
        var destinazione = Path.Combine(Cartella(settings), nome);
        int byte_;
        using (var origine = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = settings.DbPath, Mode = SqliteOpenMode.ReadOnly }.ToString()))
        using (var copia = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = destinazione }.ToString()))
        {
            origine.Open();
            copia.Open();
            origine.BackupDatabase(copia);
            // Il backup eredita il WAL: si scrive nel file e si toglie il giornale, così resta un file solo da copiare.
            using var cmd = copia.CreateCommand();
            cmd.CommandText = "PRAGMA wal_checkpoint(TRUNCATE)";
            cmd.ExecuteNonQuery();
        }
        foreach (var suffisso in new[] { "-wal", "-shm" })
            if (File.Exists(destinazione + suffisso)) File.Delete(destinazione + suffisso);
        byte_ = (int)new FileInfo(destinazione).Length;
        log.CreateLogger("DangerZone").LogInformation("Backup creato: {File} ({Byte} byte)", nome, byte_);
        return await Task.FromResult(nome);
    }

    /// <summary>
    /// Sostituisce il database in uso con una copia consistente del file scelto. Il WAL del database in uso va
    /// tolto, altrimenti SQLite mischierebbe il giornale vecchio con il nuovo file.
    /// </summary>
    private static void Sostituisci(AppSettings settings, string percorso)
    {
        var temporaneo = settings.DbPath + ".ripristino";
        // Copia consistente anche se il file scelto ha un WAL accanto.
        using (var origine = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = percorso, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString()))
        using (var copia = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = temporaneo, Pooling = false }.ToString()))
        {
            origine.Open();
            copia.Open();
            origine.BackupDatabase(copia);
        }
        SqliteConnection.ClearAllPools();
        foreach (var suffisso in new[] { "-wal", "-shm" })
            if (File.Exists(settings.DbPath + suffisso)) File.Delete(settings.DbPath + suffisso);
        File.Move(temporaneo, settings.DbPath, overwrite: true);
        SqliteConnection.ClearAllPools();
    }

    private static string Cartella(AppSettings settings) => Path.Combine(Path.GetDirectoryName(settings.DbPath)!, CartellaBackup);

    /// <summary>Solo file .db dentro la cartella dei dati o dei backup: niente percorsi arbitrari.</summary>
    private static string? PercorsoFile(AppSettings settings, string nome)
    {
        if (string.IsNullOrWhiteSpace(nome) || nome.Length > 120) return null;
        if (nome.Contains('/') || nome.Contains('\\') || nome.Contains("..")) return null;
        if (!nome.EndsWith(".db", StringComparison.OrdinalIgnoreCase)) return null;
        var cartelle = new[] { Path.GetDirectoryName(settings.DbPath)!, Cartella(settings) };
        return cartelle.Select(c => Path.Combine(c, nome)).FirstOrDefault(File.Exists);
    }

    private static long Dimensione(string percorso) => File.Exists(percorso) ? new FileInfo(percorso).Length : 0;

    private static async Task<string?> AttivitaInCorsoAsync(AppDbContext db, CancellationToken ct) =>
        await db.Jobs.AnyAsync(j => j.Stato == StatoJob.InCoda || j.Stato == StatoJob.InCorso, ct)
            ? "Ci sono attività in corso: attendi che finiscano (o annullale) prima di toccare il database"
            : null;
}
