using System.Data.Common;

namespace AntiCrm.Api.Data;

/// <summary>
/// Unico punto che applica i PRAGMA di performance per-connessione. Usato dall'interceptor EF
/// (<see cref="SqlitePragmaInterceptor"/>) e da ogni connessione aperta a mano (report, query rapide),
/// così che nessuna connessione SQLite resti con i default di SQLite.
/// per i valori e per il motivo di non impostare <c>temp_store=MEMORY</c>.
/// </summary>
public static class SqlitePragmas
{
    private const string Pragmas =
        "PRAGMA synchronous=NORMAL;" +
        "PRAGMA cache_size=-16384;" +
        "PRAGMA mmap_size=268435456;";

    /// <summary>Applica i PRAGMA a una connessione già aperta (sincrono).</summary>
    public static void Applica(DbConnection connection)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = Pragmas;
        cmd.ExecuteNonQuery();
    }

    /// <summary>Applica i PRAGMA a una connessione già aperta (asincrono).</summary>
    public static async Task ApplicaAsync(DbConnection connection, CancellationToken cancellationToken = default)
    {
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = Pragmas;
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }
}
