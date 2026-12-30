using System.Diagnostics;
using System.Text;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Infrastructure;
using Microsoft.Data.Sqlite;

namespace AntiCrm.Api.Features.Admin;

public sealed record QuerypadRequest(string Sql);

/// <summary>Consultazione rapida dello schema SQLite per l'Admin, separata dai report degli utenti.</summary>
public static class QuerypadEndpoints
{
    private const int MaxRows = 500;
    private const int MaxSqlLength = 16_384;

    public static void MapQuerypad(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/admin/querypad").RequireAuthorization(p => p.RequireRole(Ruoli.Admin));
        g.MapGet("/schema", async (AppSettings settings, CancellationToken ct) =>
        {
            await using var db = await ApriAsync(settings, ct);
            var tables = new List<object>();
            await using var cmd = db.CreateCommand();
            cmd.CommandText = "SELECT name FROM sqlite_schema WHERE type IN ('table','view') AND name NOT LIKE 'sqlite_%' ORDER BY name";
            var names = new List<string>();
            await using (var reader = await cmd.ExecuteReaderAsync(ct))
                while (await reader.ReadAsync(ct)) names.Add(reader.GetString(0));
            foreach (var name in names)
            {
                await using var columnsCmd = db.CreateCommand();
                // Il nome proviene da sqlite_schema: resta comunque un identificatore SQL quotato.
                columnsCmd.CommandText = $"PRAGMA table_info(\"{name.Replace("\"", "\"\"")}\")";
                var columns = new List<object>();
                await using var reader = await columnsCmd.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                    columns.Add(new { nome = reader.GetString(1), tipo = reader.GetString(2) });
                tables.Add(new { nome = name, colonne = columns });
            }
            return Results.Ok(tables);
        });

        g.MapPost("/esegui", async (QuerypadRequest request, AppSettings settings, CancellationToken ct) =>
        {
            var sql = request.Sql?.Trim() ?? "";
            if (sql.Length is 0 or > MaxSqlLength || !UnaSelect(sql))
                return Errore.Bad("Scrivi una sola query SELECT (o WITH … SELECT) di massimo 16 KB");
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(15));
                var sw = Stopwatch.StartNew();
                await using var db = await ApriAsync(settings, timeout.Token);
                await using var cmd = db.CreateCommand();
                cmd.CommandText = sql;
                cmd.CommandTimeout = 15;
                await using var reader = await cmd.ExecuteReaderAsync(timeout.Token);
                if (reader.FieldCount == 0) return Errore.Bad("La query deve restituire colonne");
                var colonne = Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).ToArray();
                var righe = new List<object?[]>();
                while (righe.Count <= MaxRows && await reader.ReadAsync(timeout.Token))
                {
                    var riga = new object?[colonne.Length];
                    for (var i = 0; i < riga.Length; i++)
                    {
                        var value = reader.IsDBNull(i) ? null : reader.GetValue(i);
                        riga[i] = value is byte[] bytes ? $"[BLOB: {bytes.Length} byte]" : value;
                    }
                    righe.Add(riga);
                }
                var troncato = righe.Count > MaxRows;
                if (troncato) righe.RemoveAt(MaxRows);
                sw.Stop();
                return Results.Ok(new { colonne, righe, durataMs = sw.ElapsedMilliseconds, troncato });
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                return Errore.Bad("La query ha superato il tempo massimo di 15 secondi");
            }
            catch (SqliteException e)
            {
                return Errore.Bad($"Errore SQLite: {e.Message}");
            }
        });
    }

    private static async Task<SqliteConnection> ApriAsync(AppSettings settings, CancellationToken ct)
    {
        var conn = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = settings.DbPath, Mode = SqliteOpenMode.ReadOnly, Pooling = false,
        }.ToString());
        try
        {
            await conn.OpenAsync(ct);
            await SqlitePragmas.ApplicaAsync(conn, ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "PRAGMA query_only=ON";
            await cmd.ExecuteNonQueryAsync(ct);
            return conn;
        }
        catch
        {
            await conn.DisposeAsync();
            throw;
        }
    }

    /// <summary>Riconosce separatori di istruzione fuori da stringhe, identificatori e commenti.
    /// La connessione read-only è il presidio effettivo contro scritture accidentali.</summary>
    private static bool UnaSelect(string sql)
    {
        var token = new StringBuilder();
        var first = "";
        var statementEnded = false;
        char quoted = '\0';
        for (var i = 0; i < sql.Length; i++)
        {
            var c = sql[i];
            if (quoted != '\0')
            {
                if (c == quoted)
                {
                    if (i + 1 < sql.Length && sql[i + 1] == quoted) i++;
                    else quoted = '\0';
                }
                continue;
            }
            if (i + 1 < sql.Length && c == '-' && sql[i + 1] == '-')
            {
                while (i < sql.Length && sql[i] != '\n') i++;
                continue;
            }
            if (i + 1 < sql.Length && c == '/' && sql[i + 1] == '*')
            {
                var end = sql.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (end < 0) return false;
                i = end + 1;
                continue;
            }
            if (char.IsLetter(c) || c == '_' || (token.Length > 0 && char.IsDigit(c)))
            {
                if (statementEnded) return false;
                token.Append(c);
                continue;
            }
            if (token.Length > 0)
            {
                if (first == "") first = token.ToString().ToUpperInvariant();
                token.Clear();
            }
            if (c is '\'' or '"' or '`' or '[')
            {
                if (statementEnded) return false;
                quoted = c == '[' ? ']' : c;
            }
            else if (c == ';')
            {
                if (statementEnded) return false;
                statementEnded = true;
            }
            else if (!char.IsWhiteSpace(c) && statementEnded) return false;
        }
        if (first == "" && token.Length > 0) first = token.ToString().ToUpperInvariant();
        return quoted == '\0' && first is "SELECT" or "WITH";
    }
}
