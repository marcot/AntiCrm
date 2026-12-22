using System.Data.Common;
using AntiCrm.Api.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Tests;

/// <summary>I PRAGMA di performance per-connessione (SqlitePragmaInterceptor) sono applicati a ogni apertura.</summary>
public class DatabaseTuningTests(TestApp app) : ApiTest(app)
{
    [Fact]
    public void PragmaDiPerformance_ApplicatiAOgniConnessione()
    {
        App.WithDb(db =>
        {
            db.Database.OpenConnection(); // EF apre la connessione: l'interceptor applica i PRAGMA
            try
            {
                var conn = db.Database.GetDbConnection();
                Assert.Equal(1, Pragma(conn, "synchronous"));     // NORMAL
                // temp_store=MEMORY + cache_size grande rallentano di almeno 4x l'import di file grandi: non reintrodurlo.
                Assert.NotEqual(2, Pragma(conn, "temp_store"));
                Assert.Equal(-16384, Pragma(conn, "cache_size"));
                Assert.True(Pragma(conn, "mmap_size") > 0, "mmap_size dovrebbe essere attivo");
                Assert.Equal("wal", Testo(conn, "journal_mode"));  // persistito nel file dallo startup
            }
            finally { db.Database.CloseConnection(); }
            return 0;
        });
    }

    [Fact]
    public async Task PragmaDiPerformance_ApplicatiAConnessioniDirette()
    {
        // Le connessioni aperte a mano (report, query rapide) non passano dall'interceptor: usano SqlitePragmas.
        await using var conn = new SqliteConnection("Data Source=:memory:");
        await conn.OpenAsync();
        await SqlitePragmas.ApplicaAsync(conn);
        Assert.Equal(-16384, Pragma(conn, "cache_size"));
        Assert.Equal(1, Pragma(conn, "synchronous"));  // mmap_size non si applica a :memory:, qui non si verifica
    }

    private static long Pragma(DbConnection conn, string nome)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"PRAGMA {nome};";
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    private static string Testo(DbConnection conn, string nome)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"PRAGMA {nome};";
        return Convert.ToString(cmd.ExecuteScalar())!.ToLowerInvariant();
    }
}
