using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using AntiCrm.Enrichment.Http;

namespace AntiCrm.Enrichment.Tests;

/// <summary>
/// Diagnostica della Fase 0: un server che accetta la connessione e non risponde mai (tarpit).
/// Misura se la cancellazione del token interrompe la richiesta o se il chiamante resta bloccato.
/// </summary>
public class TarpitTests
{
    [Fact]
    public async Task Tarpit_LaCancellazioneInterrompeLaRichiesta()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var porta = ((IPEndPoint)listener.LocalEndpoint).Port;
        // Accetta le connessioni e le tiene aperte senza inviare nulla.
        var accettate = new List<TcpClient>();
        var accettatore = Task.Run(async () =>
        {
            while (true)
            {
                try { accettate.Add(await listener.AcceptTcpClientAsync()); }
                catch { return; }
            }
        });

        try
        {
            using var fetcher = new CurlWebFetcher();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            var sw = Stopwatch.StartNew();
            // Deve fallire per cancellazione (non per un errore di configurazione) e non prima della scadenza.
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                fetcher.GetAsync($"http://127.0.0.1:{porta}/", timeout: TimeSpan.FromSeconds(30), ct: cts.Token));
            sw.Stop();

            Assert.True(sw.Elapsed >= TimeSpan.FromSeconds(2.5),
                $"la chiamata è terminata in {sw.Elapsed.TotalSeconds:F1}s, prima della cancellazione a 3s");
            // Se la cancellazione fosse ignorata, la chiamata resterebbe appesa fino al timeout di 30 s.
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(15),
                $"La richiesta è rimasta appesa per {sw.Elapsed.TotalSeconds:F1}s dopo la cancellazione");
        }
        finally
        {
            listener.Stop();
            foreach (var c in accettate) c.Dispose();
        }
    }
}
