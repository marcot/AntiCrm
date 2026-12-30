using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace AntiCrm.Api.Data;

/// <summary>
/// Applica a OGNI connessione SQLite i PRAGMA di performance che non sono persistiti nel file del database.
/// A differenza di <c>journal_mode=WAL</c> (scritto nell'header e quindi impostato una volta sola all'avvio),
/// questi sono per-connessione: vanno rieseguiti a ogni apertura, incluse le connessioni che EF apre per i job.
///
/// - <c>synchronous=NORMAL</c>: sicuro con WAL (un crash dell'applicazione non perde nulla; solo un crash di
///   sistema operativo o un'interruzione di corrente può perdere l'ultima transazione non ancora nel checkpoint),
///   e molto più rapido in scrittura — conta per il worker degli arricchimenti, che scrive storico e proposte a ogni record.
/// - <c>cache_size=-16384</c>: ~16 MB di cache delle pagine, meno letture da disco sulle liste e sui report.
/// - <c>mmap_size</c>: I/O mappato in memoria (256 MB), meno chiamate di sistema in lettura su un file unico.
///
/// <c>temp_store=MEMORY</c> NON va impostato: combinato con <c>cache_size</c> fa più che quadruplicare i tempi dell'import
/// di file grandi (file reale da 7,6 MB: ~25 s con uno solo dei due, oltre 100 s, cioè il timeout del test, con entrambi).
///
/// Il busy-timeout non viene toccato: si lascia il default del driver (~30s, derivato dal command timeout),
/// adeguato alle scritture concorrenti del worker.
/// </summary>
public sealed class SqlitePragmaInterceptor : DbConnectionInterceptor
{
    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData) =>
        SqlitePragmas.Applica(connection);

    public override Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData,
        CancellationToken cancellationToken = default) =>
        SqlitePragmas.ApplicaAsync(connection, cancellationToken);
}
