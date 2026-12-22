using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Enrichment.LinkedIn;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Arricchimento;

/// <summary>
/// Cache persistente LinkedIn su database. Il corpo è compresso con Brotli: una pagina profilo pesa centinaia
/// di KB e si comprime di circa dieci volte. Le righe scadute si cancellano ogni <see cref="ScrittureFraPulizie"/> scritture.
/// </summary>
public sealed class CacheLinkedInDb(IServiceScopeFactory scopes, ILogger<CacheLinkedInDb> logger) : ILinkedInCacheStore
{
    private const int ScrittureFraPulizie = 200;
    private int _scritture;

    public static string Hash(string chiave) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(chiave)));

    public async Task<string?> LeggiAsync(string chiave, CancellationToken ct)
    {
        var hash = Hash(chiave);
        var ora = DateTime.UtcNow;
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var corpo = await db.CacheLinkedIn.AsNoTracking().Where(x => x.Chiave == hash && x.ScadeIl > ora).Select(x => x.Corpo).FirstOrDefaultAsync(ct);
        return corpo is null ? null : Decomprimi(corpo);
    }

    public async Task ScriviAsync(string chiave, string url, string corpo, TimeSpan validita, CancellationToken ct)
    {
        var hash = Hash(chiave);
        var ora = DateTime.UtcNow;
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var riga = await db.CacheLinkedIn.FirstOrDefaultAsync(x => x.Chiave == hash, ct);
        if (riga is null) db.CacheLinkedIn.Add(riga = new CacheLinkedIn { Chiave = hash });
        riga.Url = url.Length > 2000 ? url[..2000] : url;
        riga.Corpo = Comprimi(corpo);
        riga.LettoIl = ora;
        riga.ScadeIl = ora + validita;
        try { await db.SaveChangesAsync(ct); }
        // Due letture dello stesso URL in parallelo (sessioni di utenti diversi): vince la prima, la cache resta valida.
        catch (DbUpdateException ex) { logger.LogDebug(ex, "Cache LinkedIn: scrittura concorrente di {Url}", url); }

        if (Interlocked.Increment(ref _scritture) % ScrittureFraPulizie == 0)
            await PulisciAsync(db, ct);
    }

    /// <summary>Cancella le righe scadute. Restituisce quante.</summary>
    public static Task<int> PulisciAsync(AppDbContext db, CancellationToken ct)
    {
        var ora = DateTime.UtcNow;
        return db.CacheLinkedIn.Where(x => x.ScadeIl <= ora).ExecuteDeleteAsync(ct);
    }

    /// <summary>
    /// Toglie dalla cache le risposte dei profili indicati (pagina HTML e API Voyager), per esempio quando si cancella un
    /// Contatto. Restano le ricerche e le schede «Persone» delle aziende che lo citavano: scadono da sole (3 e 7
    /// giorni). Restituisce quante righe ha tolto.
    /// </summary>
    public static async Task<int> DimenticaProfiliAsync(AppDbContext db, IEnumerable<string?> urlProfili, CancellationToken ct)
    {
        var tolte = 0;
        foreach (var id in urlProfili.Select(PersonFinder.ProfileIdDaUrl).OfType<string>().Where(x => x.Length > 0).Distinct())
        {
            var html = PersonFinder.NormalizzaUrlProfilo($"{LinkedInSession.Base}/in/{Uri.EscapeDataString(id)}/");
            var voyager = $"memberIdentity={Uri.EscapeDataString(id)}&";
            tolte += await db.CacheLinkedIn.Where(x => x.Url == html || x.Url.Contains(voyager)).ExecuteDeleteAsync(ct);
        }
        return tolte;
    }

    private static byte[] Comprimi(string testo)
    {
        using var output = new MemoryStream();
        using (var brotli = new BrotliStream(output, CompressionLevel.Fastest, leaveOpen: true))
            brotli.Write(Encoding.UTF8.GetBytes(testo));
        return output.ToArray();
    }

    private static string Decomprimi(byte[] dati)
    {
        using var input = new MemoryStream(dati);
        using var brotli = new BrotliStream(input, CompressionMode.Decompress);
        using var reader = new StreamReader(brotli, Encoding.UTF8);
        return reader.ReadToEnd();
    }
}
