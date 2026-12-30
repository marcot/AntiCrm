using System.Collections.Concurrent;
using System.Net;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Diagnostics;
using System.Text.Json;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Arricchimento;
using AntiCrm.Enrichment.Email;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

/// <summary>Arricchimenti finti per provare coda, retry, pausa e Proposte.</summary>
public sealed class FintoOk : IArricchimento
{
    public string Tipo => "test.ok";
    public EntitaTipo Entita => EntitaTipo.Azienda;
    public string Nome => "Test ok";
    public string Descrizione => "";
    public string Risorsa => Risorse.Web;
    public double SecondiStimati => 0.1;
    public Task<string?> NonDisponibileAsync(IServiceProvider sp, CancellationToken ct) => Task.FromResult<string?>(null);

    public Task<EsitoArricchimento> EseguiAsync(ContestoItem ctx, CancellationToken ct)
    {
        var e = new EsitoArricchimento { Riepilogo = "ok" };
        // Confidenza alta per id pari (applicata automaticamente), bassa per id dispari (resta in attesa)
        e.Proposte.Add(new PropostaNuova("custom.appartenenza_gruppo", $"Gruppo {ctx.EntitaId}", ctx.EntitaId % 2 == 0 ? 99 : 40));
        return Task.FromResult(e);
    }
}

public sealed class FintoInstabile : IArricchimento
{
    public static int Chiamate;
    public string Tipo => "test.instabile";
    public EntitaTipo Entita => EntitaTipo.Azienda;
    public string Nome => "Test instabile";
    public string Descrizione => "";
    public string Risorsa => Risorse.Web;
    public double SecondiStimati => 0.1;
    public Task<string?> NonDisponibileAsync(IServiceProvider sp, CancellationToken ct) => Task.FromResult<string?>(null);

    public Task<EsitoArricchimento> EseguiAsync(ContestoItem ctx, CancellationToken ct)
    {
        Interlocked.Increment(ref Chiamate);
        throw new ArricchimentoException(TipoErrore.Transitorio, "errore di rete simulato");
    }
}

public sealed class FintoBloccato : IArricchimento
{
    public string Tipo => "test.bloccato";
    public EntitaTipo Entita => EntitaTipo.Azienda;
    public string Nome => "Test bloccato";
    public string Descrizione => "";
    public string Risorsa => Risorse.LinkedIn;
    public double SecondiStimati => 0.1;
    public Task<string?> NonDisponibileAsync(IServiceProvider sp, CancellationToken ct) => Task.FromResult<string?>(null);
    public Task<EsitoArricchimento> EseguiAsync(ContestoItem ctx, CancellationToken ct) =>
        throw new ArricchimentoException(TipoErrore.BloccoRisorsa, "LinkedIn ha risposto 999: aggiornare il cookie li_at");
}

/// <summary>LinkedIn limita l'account (429): pausa graduata con ripresa automatica.</summary>
public sealed class FintoLimitato : IArricchimento
{
    public string Tipo => "test.limitato";
    public EntitaTipo Entita => EntitaTipo.Azienda;
    public string Nome => "Test limitato";
    public string Descrizione => "";
    public string Risorsa => Risorse.LinkedIn;
    public double SecondiStimati => 0.1;
    public Task<string?> NonDisponibileAsync(IServiceProvider sp, CancellationToken ct) => Task.FromResult<string?>(null);
    public Task<EsitoArricchimento> EseguiAsync(ContestoItem ctx, CancellationToken ct) =>
        throw new ArricchimentoException(TipoErrore.BloccoRisorsa, "LinkedIn returned HTTP 429",
            new AntiCrm.Enrichment.LinkedIn.LinkedInBlockedException("LinkedIn returned HTTP 429"));
}

/// <summary>
/// Misura il parallelismo del worker. Il test che lo usa non deve dipendere dal numero esatto di chiamate né da un
/// ritardo fisso: su un runner lento un errore transitorio di persistenza rimette l'item in coda (30 s di attesa) e
/// lo riesegue, quindi <see cref="Chiamate"/> può superare il numero di record. Per questo i record elaborati si
/// contano per id distinto (<see cref="Elaborati"/>) e la sovrapposizione dei primi due item è garantita da un
/// appuntamento invece che da un <c>Task.Delay</c> a durata fissa.
/// </summary>
public sealed class FintoParallelo : IArricchimento
{
    public static int Correnti;
    public static int Massimo;
    public static int Chiamate;
    /// <summary>Id dei record elaborati almeno una volta con successo (immune ai ritentativi).</summary>
    public static readonly ConcurrentDictionary<int, byte> Elaborati = new();
    private static TaskCompletionSource _sovrapposti = NuovoAppuntamento();
    private const int Parallelismo = 2;

    private static TaskCompletionSource NuovoAppuntamento() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    public static void Azzera()
    {
        Correnti = 0;
        Massimo = 0;
        Chiamate = 0;
        Elaborati.Clear();
        _sovrapposti = NuovoAppuntamento();
    }

    public string Tipo => "test.parallelo";
    public EntitaTipo Entita => EntitaTipo.Azienda;
    public string Nome => "Test parallelo";
    public string Descrizione => "";
    public string Risorsa => Risorse.Web;
    public double SecondiStimati => 0.2;
    public Task<string?> NonDisponibileAsync(IServiceProvider sp, CancellationToken ct) => Task.FromResult<string?>(null);

    public async Task<EsitoArricchimento> EseguiAsync(ContestoItem ctx, CancellationToken ct)
    {
        Interlocked.Increment(ref Chiamate);
        var correnti = Interlocked.Increment(ref Correnti);
        while (true)
        {
            var massimo = Volatile.Read(ref Massimo);
            if (correnti <= massimo || Interlocked.CompareExchange(ref Massimo, correnti, massimo) == massimo) break;
        }
        try
        {
            // I primi due item si aspettano a vicenda: la sovrapposizione è certa se il worker ne avvia due insieme.
            // L'appuntamento ha un tetto (se il worker ne avviasse uno solo, il test lo vedrebbe da Massimo e fallirebbe).
            if (correnti >= Parallelismo) _sovrapposti.TrySetResult();
            try { await _sovrapposti.Task.WaitAsync(TimeSpan.FromSeconds(10), ct); }
            catch (TimeoutException) { }
            // Gli item successivi restano un po' in esecuzione: se il limite non reggesse, se ne vedrebbero più di due insieme.
            await Task.Delay(150, ct);
            Elaborati[ctx.EntitaId] = 0;
            return new EsitoArricchimento { Riepilogo = "ok" };
        }
        finally { Interlocked.Decrement(ref Correnti); }
    }
}

public sealed class FintoErrore : IArricchimento
{
    public string Tipo => "test.errore";
    public EntitaTipo Entita => EntitaTipo.Azienda;
    public string Nome => "Test errore";
    public string Descrizione => "";
    public string Risorsa => Risorse.Web;
    public double SecondiStimati => 0.1;
    public Task<string?> NonDisponibileAsync(IServiceProvider sp, CancellationToken ct) => Task.FromResult<string?>(null);
    public Task<EsitoArricchimento> EseguiAsync(ContestoItem ctx, CancellationToken ct) =>
        throw new ArricchimentoException(TipoErrore.NonValido, "dati non validi simulati");
}

/// <summary>Un guasto vero: un'eccezione imprevista, non un esito negativo del risultato.</summary>
public sealed class FintoEccezione : IArricchimento
{
    public string Tipo => "test.eccezione";
    public EntitaTipo Entita => EntitaTipo.Azienda;
    public string Nome => "Test eccezione";
    public string Descrizione => "";
    public string Risorsa => Risorse.Web;
    public double SecondiStimati => 0.1;
    public Task<string?> NonDisponibileAsync(IServiceProvider sp, CancellationToken ct) => Task.FromResult<string?>(null);
    public Task<EsitoArricchimento> EseguiAsync(ContestoItem ctx, CancellationToken ct) =>
        throw new InvalidOperationException("guasto imprevisto simulato");
}

public sealed class FintoAnomalia : IArricchimento
{
    public string Tipo => "test.anomalia";
    public EntitaTipo Entita => EntitaTipo.Azienda;
    public string Nome => "Test anomalia";
    public string Descrizione => "";
    public string Risorsa => Risorse.Web;
    public double SecondiStimati => 0.1;
    public Task<string?> NonDisponibileAsync(IServiceProvider sp, CancellationToken ct) => Task.FromResult<string?>(null);
    public Task<EsitoArricchimento> EseguiAsync(ContestoItem ctx, CancellationToken ct) =>
        Task.FromResult(new EsitoArricchimento { Riepilogo = "controllato", Anomalia = "sito di un'altra azienda" });
}

public sealed class SmtpFinto : ISmtpTransport
{
    public Task<ISmtpConnection> ConnectAsync(string host, int port, TimeSpan timeout, CancellationToken ct) =>
        Task.FromResult<ISmtpConnection>(new Conn());

    private sealed class Conn : ISmtpConnection
    {
        private readonly Queue<string> _r = new(["220 ok"]);
        public Task SendAsync(string line, CancellationToken ct)
        {
            _r.Enqueue(line.StartsWith("RCPT TO:<")
                ? (line.Contains("ugo.gallini@") ? "250 OK"
                    : line.Contains("@temporaneo.") ? "451 4.3.2 Service temporarily unavailable" // risposta SMTP transitoria (4xx)
                    : "550 5.1.1 User unknown")
                : "250 OK");
            return Task.CompletedTask;
        }
        public Task<string?> ReadReplyAsync(CancellationToken ct) => Task.FromResult<string?>(_r.Count > 0 ? _r.Dequeue() : null);
        public Task<TlsCertInfo?> StartTlsAsync(string host, CancellationToken ct) => Task.FromResult<TlsCertInfo?>(null);
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

public sealed class MxFinto : IMxResolver
{
    public Task<List<string>> ResolveAsync(string domain, CancellationToken ct) => Task.FromResult(new List<string> { $"mx.{domain}" });
}

public sealed class WorkerApp : TestApp
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("ANTICRM_WORKER_ENABLED", "true");
        builder.ConfigureTestServices(s =>
        {
            s.AddSingleton<IArricchimento, FintoOk>();
            s.AddSingleton<IArricchimento, FintoInstabile>();
            s.AddSingleton<IArricchimento, FintoParallelo>();
            s.AddSingleton<IArricchimento, FintoBloccato>();
            s.AddSingleton<IArricchimento, FintoLimitato>();
            s.AddSingleton<IArricchimento, FintoErrore>();
            s.AddSingleton<IArricchimento, FintoAnomalia>();
            s.AddSingleton<IArricchimento, FintoEccezione>();
            s.AddSingleton<ISmtpTransport, SmtpFinto>();
            s.AddSingleton<IMxResolver, MxFinto>();
            s.AddSingleton(new EmailVerifierOptions { ConnectGap = TimeSpan.Zero });
        });
    }
}

public class JobTests(WorkerApp app) : IClassFixture<WorkerApp>
{
    [Fact]
    public void SoloGliArricchimentiDiRicercaInizialeRichiedonoDaValutare()
    {
        string[] attesi =
        [
            "azienda.verifica-sito",
            "azienda.trova-linkedin",
            "azienda.trova-sito-da-linkedin",
            "azienda.trova-referenti",
            TrovaReferentiLeggero.TipoJob,
            EmailPersonaleReferente.TipoJob,
            "azienda.profilo",
            "azienda.sito-e-contatto-reportaziende",
        ];
        Assert.Equal(attesi.Order(), PoliticaQualificaArricchimenti.RicercaInizialeAzienda.Order());
    }

    [Fact]
    public async Task RicercaIniziale_SaltaAziendaNonDaValutare_MaAltriJobProseguono()
    {
        var c = await app.ClientAsync();
        var azienda = await c.CreaAziendaAsync($"Gia contattata {Guid.NewGuid():N}",
            new() { ["qualifica"] = Qualifica.ContattatoViaEmail });

        var ricerca = await c.PostJsonAsync("/api/jobs", new { tipo = "azienda.verifica-sito", selezione = new { ids = new[] { azienda } } });
        var ricercaId = ricerca.GetProperty("job").GetProperty("id").GetInt32();
        var conclusa = await AttendiAsync(c, ricercaId, x => x.GetProperty("stato").GetString() == "Completato");
        var item = conclusa.GetProperty("items")[0];
        Assert.Equal("Saltato", item.GetProperty("stato").GetString());
        Assert.Equal(EsitiItem.PrerequisitoMancante, item.GetProperty("esito").GetString());
        Assert.Contains(Qualifica.DaValutare, item.GetProperty("riepilogo").GetString());

        var daValutare = await c.CreaAziendaAsync($"Da valutare {Guid.NewGuid():N}");
        var misto = await c.PostJsonAsync("/api/jobs", new
        {
            tipo = EmailPersonaleReferente.TipoJob,
            selezione = new { ids = new[] { azienda, daValutare } },
        });
        var mistoId = misto.GetProperty("job").GetProperty("id").GetInt32();
        var concluso = await AttendiAsync(c, mistoId, x => x.GetProperty("stato").GetString() == "Completato");
        var items = concluso.GetProperty("items").EnumerateArray().ToDictionary(x => x.GetProperty("entitaId").GetInt32());
        Assert.Contains(Qualifica.DaValutare, items[azienda].GetProperty("riepilogo").GetString());
        Assert.Contains("non ha contatti", items[daValutare].GetProperty("riepilogo").GetString());

        var altro = await c.PostJsonAsync("/api/jobs", new { tipo = "test.ok", selezione = new { ids = new[] { azienda } } });
        var altroId = altro.GetProperty("job").GetProperty("id").GetInt32();
        var completato = await AttendiAsync(c, altroId, x => x.GetProperty("stato").GetString() == "Completato");
        Assert.Equal("Completato", completato.GetProperty("items")[0].GetProperty("stato").GetString());
    }

    private static string RiepilogoItems(JsonElement risposta)
    {
        if (!risposta.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
            return "(non disponibili)";

        return string.Join(", ", items.EnumerateArray().Select(item =>
            $"#{item.GetProperty("id").GetInt64()}:{item.GetProperty("stato").GetString()} " +
            $"tentativi={item.GetProperty("tentativi").GetInt32()} " +
            $"avviato={item.GetProperty("avviatoIl").ToString()} finito={item.GetProperty("finitoIl").ToString()}"));
    }

    // 60 secondi: su un runner CI condiviso il worker può essere molto più lento che in locale.
    [Fact]
    public async Task JobCompletato_NonScriveIlRiepilogoNelFeed()
    {
        var c = await app.ClientAsync();
        var ids = new List<int>();
        for (var i = 0; i < 2; i++) ids.Add(await c.CreaAziendaAsync($"Riepilogo {Guid.NewGuid():N}"));
        var r = await c.PostJsonAsync("/api/jobs", new { tipo = "test.ok", selezione = new { ids } });
        var jobId = r.GetProperty("job").GetProperty("id").GetInt32();
        await AttendiAsync(c, jobId, x => x.GetProperty("stato").GetString() == "Completato", secondi: 120);

        var feed = await c.GetJsonAsync("/api/feed?tipo=riepilogo-job&pageSize=100");
        Assert.Equal(0, feed.GetProperty("total").GetInt32());
        Assert.Empty(feed.GetProperty("rows").EnumerateArray());
    }

    [Fact]
    public async Task AziendaNellaListaDiEsclusione_NonSiArricchisce_ComeUnContattoEscluso()
    {
        var c = await app.ClientAsync();
        var piva = Random.Shared.NextInt64(10_000_000_000, 99_999_999_999).ToString();
        var esclusa = await c.CreaAziendaAsync($"Esclusa {Guid.NewGuid():N}", new() { ["partitaIva"] = piva });
        var libera = await c.CreaAziendaAsync($"Libera {Guid.NewGuid():N}");
        app.WithDb(db =>
        {
            new AntiCrm.Api.Features.BlackList.BlackListService(db, app.BlackListKey)
                .AggiungiAsync(AntiCrm.Api.Domain.LivelloBlackList.Azienda, piva,
                    AntiCrm.Api.Domain.MotivoBlackList.Concorrente, AntiCrm.Api.Domain.OrigineBlackList.Manuale)
                .GetAwaiter().GetResult();
            return 0;
        });

        var r = await c.PostJsonAsync("/api/jobs", new { tipo = "test.ok", selezione = new { ids = new[] { esclusa, libera } } });
        var jobId = r.GetProperty("job").GetProperty("id").GetInt32();
        var j = await AttendiAsync(c, jobId, x => x.GetProperty("stato").GetString() is "Completato" or "Fallito");

        var items = j.GetProperty("items").EnumerateArray().ToDictionary(i => i.GetProperty("entitaId").GetInt32());
        Assert.Equal("prerequisito-mancante", items[esclusa].GetProperty("esito").GetString());
        Assert.Contains("Azienda bloccata", items[esclusa].GetProperty("riepilogo").GetString());
        Assert.NotEqual("prerequisito-mancante", items[libera].GetProperty("esito").GetString());
    }

    private static async Task<JsonElement> AttendiAsync(ApiClient c, int jobId, Func<JsonElement, bool> finito, int secondi = 60)
    {
        JsonElement ultimo = default;
        for (var i = 0; i < secondi * 10; i++)
        {
            var j = await c.GetJsonAsync($"/api/jobs/{jobId}");
            ultimo = j;
            if (finito(j.GetProperty("job"))) return j;
            await Task.Delay(100);
        }
        // Dice com'era il job quando è scaduta l'attesa: senza, un timeout in CI non lascia indizi.
        var dettaglio = ultimo.ValueKind == JsonValueKind.Undefined
            ? "(mai letto)"
            : $"{ultimo.GetProperty("job")} · item: {RiepilogoItems(ultimo)}";
        throw new TimeoutException($"Job {jobId} non concluso in {secondi} s. Ultimo stato: {dettaglio}");
    }

    [Fact]
    public async Task JobMassivo_ProposteSopraSogliaApplicate_SottoSogliaInAttesa()
    {
        var c = await app.ClientAsync();
        var ids = new List<int>();
        for (var i = 0; i < 6; i++) ids.Add(await c.CreaAziendaAsync($"Job {Guid.NewGuid():N}"));
        await ApiClient.Ok(await c.PutAsync("/api/admin/arricchimenti", new { soglie = new Dictionary<string, int?> { ["test.ok"] = 90 }, limiti = new { smtp = 4, linkedIn = 1, llm = 2, web = 2, linkedInGiornaliero = 400 }, cancellaCookie = false }));
        var r = await c.PostJsonAsync("/api/jobs", new { tipo = "test.ok", selezione = new { ids } });
        var jobId = r.GetProperty("job").GetProperty("id").GetInt32();
        // 120 s: su un runner CI condiviso il worker può essere molto più lento che in locale (vedi NumeroWorkers_LimitaIlParallelismo).
        var j = await AttendiAsync(c, jobId, x => x.GetProperty("stato").GetString() == "Completato" && x.GetProperty("completati").GetInt32() == 6, secondi: 120);
        Assert.Equal(6, j.GetProperty("job").GetProperty("completati").GetInt32());

        var pari = ids.Where(i => i % 2 == 0).ToList();
        foreach (var id in ids)
        {
            var a = await c.GetJsonAsync($"/api/aziende/{id}");
            var applicata = a.GetProperty("customFields").TryGetProperty("appartenenza_gruppo", out var g);
            Assert.Equal(pari.Contains(id), applicata);
            if (applicata)
            {
                Assert.Equal($"Gruppo {id}", g.GetString());
                var s = await c.GetJsonAsync($"/api/aziende/{id}/storico?campo=custom.appartenenza_gruppo");
                var row = s.GetProperty("rows")[0];
                Assert.Equal("Arricchimento", row.GetProperty("origine").GetString());
                Assert.Equal(jobId, row.GetProperty("origineId").GetInt32());
            }
        }
        var attesa = await c.GetJsonAsync($"/api/proposte?jobId={jobId}");
        Assert.Equal(ids.Count - pari.Count, attesa.GetProperty("total").GetInt32());
        var itemIds = j.GetProperty("items").EnumerateArray()
            .Select(x => x.GetProperty("id").GetInt64())
            .ToHashSet();
        Assert.All(j.GetProperty("items").EnumerateArray(), item =>
            Assert.NotEqual(JsonValueKind.Null, item.GetProperty("risultato").ValueKind));
        Assert.All(attesa.GetProperty("rows").EnumerateArray(), proposta =>
            Assert.Contains(proposta.GetProperty("jobItemId").GetInt64(), itemIds));

        // Accetta in blocco le restanti
        var pids = attesa.GetProperty("rows").EnumerateArray().Select(x => x.GetProperty("id").GetInt64()).ToList();
        var d = await c.PostJsonAsync("/api/proposte/decidi", new { ids = pids, azione = "applica" });
        Assert.Equal(pids.Count, d.GetProperty("ok").GetInt32());
        Assert.Equal(0, (await c.GetJsonAsync($"/api/proposte?jobId={jobId}")).GetProperty("total").GetInt32());

        // L'approvazione deve aggiornare anche il riepilogo già persistito del JobItem.
        var dispari = ids.Where(i => !pari.Contains(i)).ToHashSet();
        var riepiloghiAggiornati = (await c.GetJsonAsync($"/api/jobs/{jobId}"))
            .GetProperty("items").EnumerateArray()
            .Where(item => dispari.Contains(item.GetProperty("entitaId").GetInt32()))
            .Select(item => item.GetProperty("riepilogo").GetString())
            .ToList();
        Assert.Equal(dispari.Count, riepiloghiAggiornati.Count);
        Assert.All(riepiloghiAggiornati, riepilogo => Assert.Contains("1 proposte (1 applicate)", riepilogo));

        // Un secondo job identico non crea proposte (valori già uguali)
        var r2 = await c.PostJsonAsync("/api/jobs", new { tipo = "test.ok", selezione = new { ids } });
        var j2 = r2.GetProperty("job").GetProperty("id").GetInt32();
        await AttendiAsync(c, j2, x => x.GetProperty("stato").GetString() == "Completato");
        Assert.Equal(0, app.WithDb(db => db.Proposte.Count(p => p.JobId == j2)));
    }

    /// <summary>
    /// I contatori del job devono quadrare con gli item alla chiusura. Gli item finiscono in parallelo, ognuno
    /// nel proprio DbContext, e a chiudere il job può essere un item finito come il giro del worker: se chi chiude
    /// non riscrive i contatori, il job resta «Completato» con un item contato in meno (visto in CI il 2026-10-12:
    /// 12 item completati e contatore a 11, mentre il test gemello andava in timeout con completati a 1 su 6).
    /// Qui si aspetta solo la chiusura: i contatori devono essere già quadrati nel momento in cui il job si chiude.
    /// La corsa non si riproduce in locale (SQLite troppo veloce), quindi questo test è una rete: ha morso in CI,
    /// non qui.
    /// </summary>
    [Fact]
    public async Task JobMassivo_ContatoriQuadranoAllaChiusura()
    {
        var c = await app.ClientAsync();
        var ids = new List<int>();
        for (var i = 0; i < 12; i++) ids.Add(await c.CreaAziendaAsync($"Contatori {Guid.NewGuid():N}"));
        var jobId = (await c.PostJsonAsync("/api/jobs", new { tipo = "test.ok", selezione = new { ids } }))
            .GetProperty("job").GetProperty("id").GetInt32();

        var risposta = await AttendiAsync(c, jobId, x => x.GetProperty("stato").GetString() == "Completato", secondi: 120);

        var job = risposta.GetProperty("job");
        var items = risposta.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(ids.Count, job.GetProperty("totale").GetInt32());
        Assert.Equal(items.Count(x => x.GetProperty("stato").GetString() == "Completato"), job.GetProperty("completati").GetInt32());
        Assert.Equal(items.Count(x => x.GetProperty("stato").GetString() == "Fallito"), job.GetProperty("falliti").GetInt32());
        Assert.Equal(
            items.Count(x => x.GetProperty("stato").GetString() is "Saltato" or "Annullato"),
            job.GetProperty("saltati").GetInt32());
        // La somma dei contatori copre tutti gli item: era questo a non tornare con il contatore indietro.
        Assert.Equal(job.GetProperty("totale").GetInt32(),
            job.GetProperty("completati").GetInt32() + job.GetProperty("falliti").GetInt32() + job.GetProperty("saltati").GetInt32());
    }

    [Fact]
    public async Task NumeroWorkers_LimitaIlParallelismoMaAvviaPiuItem()
    {
        FintoParallelo.Azzera();
        var c = await app.ClientAsync();
        var ids = new List<int>();
        for (var i = 0; i < 6; i++) ids.Add(await c.CreaAziendaAsync($"Parallelo {Guid.NewGuid():N}"));
        await ApiClient.Ok(await c.PutAsync("/api/admin/arricchimenti", new
        {
            soglie = new Dictionary<string, int?>(),
            limiti = new { workers = 2, smtp = 4, linkedIn = 1, llm = 2, web = 10, linkedInGiornaliero = 400 },
        }));

        var r = await c.PostJsonAsync("/api/jobs", new { tipo = "test.parallelo", selezione = new { ids } });
        // Si attende lo stato del job, non un contatore di chiamate: un errore transitorio rimette l'item in coda e lo
        // riesegue (30 s di attesa), quindi le chiamate possono essere più di 6. 120 s: su un runner lento il worker
        // può essere molto più lento che in locale.
        // Il job passa a «Completato» un istante prima che il contatore dell'ultimo item sia aggiornato: si attendono entrambi.
        var j = await AttendiAsync(c, r.GetProperty("job").GetProperty("id").GetInt32(),
            x => x.GetProperty("stato").GetString() == "Completato" && x.GetProperty("completati").GetInt32() == 6, secondi: 120);

        Assert.Equal(6, j.GetProperty("job").GetProperty("completati").GetInt32());
        Assert.Equal(6, FintoParallelo.Elaborati.Count); // ogni record elaborato, anche se qualcuno è stato ritentato
        Assert.Equal(2, FintoParallelo.Massimo);         // mai più di 2 insieme (limite workers), ma 2 sì (più item avviati)
    }

    [Fact]
    public async Task JobCompletato_PuoEssereRifattoCreandoUnaNuovaAttivita()
    {
        var c = await app.ClientAsync();
        var id = await c.CreaAziendaAsync($"Rifai {Guid.NewGuid():N}");
        var r = await c.PostJsonAsync("/api/jobs", new { tipo = "test.ok", selezione = new { ids = new[] { id } } });
        var originaleId = r.GetProperty("job").GetProperty("id").GetInt32();
        await AttendiAsync(c, originaleId, x => x.GetProperty("stato").GetString() == "Completato");

        var rifatto = await c.PostJsonAsync($"/api/jobs/{originaleId}/rifai", new { });
        var nuovoId = rifatto.GetProperty("id").GetInt32();
        Assert.NotEqual(originaleId, nuovoId);
        Assert.Contains($"rifatto dal job #{originaleId}", rifatto.GetProperty("descrizione").GetString());
        await AttendiAsync(c, nuovoId, x => x.GetProperty("stato").GetString() == "Completato");
        Assert.Equal("Completato", (await c.GetJsonAsync($"/api/jobs/{originaleId}"))
            .GetProperty("job").GetProperty("stato").GetString());
    }

    [Fact]
    public async Task ErroreTransitorio_RitentatoConBackoff()
    {
        var c = await app.ClientAsync();
        var id = await c.CreaAziendaAsync($"Instabile {Guid.NewGuid():N}");
        var r = await c.PostJsonAsync("/api/jobs", new { tipo = "test.instabile", selezione = new { ids = new[] { id } } });
        var jobId = r.GetProperty("job").GetProperty("id").GetInt32();
        // Sul runner condiviso il primo tentativo può partire dopo più di 1,5 s: si aspetta il retry persistito,
        // non un ritardo fisso. Restano le verifiche su numero di tentativi, backoff ed errore.
        await AttendiAsync(c, jobId, _ => app.WithDb(db => db.JobItems.Any(i =>
            i.JobId == jobId && i.Stato == StatoItem.InCoda && i.Tentativi > 0 && i.ProssimoTentativo != null)));
        var item = app.WithDb(db => db.JobItems.Single(i => i.JobId == jobId));
        Assert.Equal(StatoItem.InCoda, item.Stato);
        Assert.Equal(1, item.Tentativi);
        Assert.NotNull(item.ProssimoTentativo);
        Assert.Equal("errore di rete simulato", item.Errore);
    }

    [Fact]
    public async Task ListaAttivita_MostraIlRecordDelJobSingolo()
    {
        var c = await app.ClientAsync();
        var nome = $"Record lista {Guid.NewGuid():N}";
        var id = await c.CreaAziendaAsync(nome);
        var r = await c.PostJsonAsync("/api/jobs", new { tipo = "test.ok", selezione = new { ids = new[] { id } } });
        var jobId = r.GetProperty("job").GetProperty("id").GetInt32();
        await AttendiAsync(c, jobId, x => x.GetProperty("stato").GetString() is "Completato" or "Fallito");

        var job = (await c.GetJsonAsync("/api/jobs")).GetProperty("jobs").EnumerateArray().First(x => x.GetProperty("id").GetInt32() == jobId);
        var record = job.GetProperty("record");
        Assert.Equal("Azienda", record.GetProperty("entita").GetString());
        Assert.Equal(id, record.GetProperty("id").GetInt32());
        Assert.Equal(nome, record.GetProperty("nome").GetString());
    }

    [Fact]
    public async Task BloccoRisorsa_MetteInPausa_ERiprende()
    {
        var c = await app.ClientAsync();
        var id = await c.CreaAziendaAsync($"Bloccato {Guid.NewGuid():N}");
        var r = await c.PostJsonAsync("/api/jobs", new { tipo = "test.bloccato", selezione = new { ids = new[] { id } } });
        var jobId = r.GetProperty("job").GetProperty("id").GetInt32();
        var j = await AttendiAsync(c, jobId, x => x.GetProperty("stato").GetString() == "InPausa");
        Assert.Contains("li_at", j.GetProperty("job").GetProperty("motivoPausa").GetString());
        Assert.Equal(StatoItem.InCoda, app.WithDb(db => db.JobItems.Single(i => i.JobId == jobId).Stato));
        // L'avviso LinkedIn è un'impostazione dell'utente (Impostazioni › Account).
        var sessione = await c.GetJsonAsync("/api/auth/linkedin");
        Assert.Contains("999", sessione.GetProperty("problema").GetString() ?? "");
        await c.PostJsonAsync($"/api/jobs/{jobId}/annulla", new { });
        Assert.Equal(StatoItem.Annullato, app.WithDb(db => db.JobItems.Single(i => i.JobId == jobId).Stato));
    }

    [Fact]
    public async Task VerificaEIndovinaEmail_ConSmtpSimulato()
    {
        var c = await app.ClientAsync();
        var az = await c.CreaAziendaAsync($"Insoft {Guid.NewGuid():N}", new() { ["sito"] = "https://www.insoftosra.it" });
        var u = await c.CreaContattoAsync(az, "Ugo Gallini");
        var m = await c.CreaContattoAsync(az, "Mario Bianchi", new() { ["email"] = $"mario.bianchi{Guid.NewGuid():N}@insoftosra.it" });

        var r = await c.PostJsonAsync("/api/jobs", new { tipo = "email.indovina", selezione = new { ids = new[] { u } } });
        await AttendiAsync(c, r.GetProperty("job").GetProperty("id").GetInt32(), x => x.GetProperty("stato").GetString() == "Completato");
        var cont = await c.GetJsonAsync($"/api/contatti/{u}");
        // Confidenza 50+20+10 = 80 < soglia 90: resta come proposta
        Assert.True(cont.GetProperty("campi").GetProperty("email").ValueKind == JsonValueKind.Null);
        var prop = (await c.GetJsonAsync($"/api/proposte?entita=Contatto&entitaId={u}")).GetProperty("rows")[0];
        Assert.Equal("ugo.gallini@insoftosra.it", prop.GetProperty("valoreProposto").GetString());
        Assert.Equal(80, prop.GetProperty("confidenza").GetInt32());

        r = await c.PostJsonAsync("/api/jobs", new { tipo = "email.verifica", selezione = new { ids = new[] { m } } });
        await AttendiAsync(c, r.GetProperty("job").GetProperty("id").GetInt32(), x => x.GetProperty("stato").GetString() == "Completato");
        cont = await c.GetJsonAsync($"/api/contatti/{m}");
        Assert.Equal("invalid", cont.GetProperty("campi").GetProperty("esitoVerificaEmail").GetString());
        Assert.True(cont.GetProperty("campi").GetProperty("emailVerificataIl").ValueKind == JsonValueKind.String);
    }

    [Fact]
    public async Task TipiDisponibili()
    {
        var c = await app.ClientAsync();
        var t = await c.GetJsonAsync("/api/arricchimenti/tipi");
        var tipi = t.EnumerateArray().Select(x => x.GetProperty("tipo").GetString()).ToList();
        Assert.Contains("email.verifica", tipi);
        Assert.Contains("email.indovina", tipi);
    }

    [Fact]
    public async Task EsitiNelloStoricoConLivello()
    {
        var c = await app.ClientAsync();
        var id = await c.CreaAziendaAsync($"Eventi {Guid.NewGuid():N}");
        foreach (var tipo in new[] { "test.ok", "test.errore", "test.anomalia" })
        {
            var r = await c.PostJsonAsync("/api/jobs", new { tipo, selezione = new { ids = new[] { id } } });
            await AttendiAsync(c, r.GetProperty("job").GetProperty("id").GetInt32(), x => x.GetProperty("stato").GetString() is "Completato" or "Fallito");
        }
        var eventi = (await c.GetJsonAsync($"/api/aziende/{id}/storico")).GetProperty("rows").EnumerateArray()
            .Where(x => x.GetProperty("operazione").GetString() == "Evento").ToList();
        string Livello(string nome) => eventi.Single(e => e.GetProperty("campo").GetString() == $"Arricchimento: {nome}").GetProperty("livello").GetString()!;
        Assert.Equal("info", Livello("Test ok"));
        Assert.Equal("errore", Livello("Test errore"));
        Assert.Equal("avviso", Livello("Test anomalia"));
        Assert.Contains("sito di un'altra azienda", eventi.Single(e => e.GetProperty("livello").GetString() == "avviso").GetProperty("valoreNuovo").GetString());
        Assert.All(eventi, e => Assert.Equal("Arricchimento", e.GetProperty("origine").GetString()));

        var operazioni = await c.GetJsonAsync($"/api/jobs/record?entita=Azienda&id={id}");
        Assert.Equal(3, operazioni.GetArrayLength());
        Assert.Contains(operazioni.EnumerateArray(), o => o.GetProperty("livello").GetString() == "errore");
    }

    [Fact]
    public async Task EsitiEspliciti_SalvatiDalWorker()
    {
        var c = await app.ClientAsync();
        var id = await c.CreaAziendaAsync($"Codici {Guid.NewGuid():N}");
        foreach (var tipo in new[] { "test.ok", "test.anomalia", "test.errore" })
        {
            var r = await c.PostJsonAsync("/api/jobs", new { tipo, selezione = new { ids = new[] { id } } });
            await AttendiAsync(c, r.GetProperty("job").GetProperty("id").GetInt32(), x => x.GetProperty("stato").GetString() is "Completato" or "Fallito");
        }
        var esiti = app.WithDb(db => db.JobItems.Where(i => i.EntitaId == id).Select(i => i.Esito).ToList());
        Assert.Contains(EsitiItem.Elaborato, esiti);
        Assert.Contains(EsitiItem.DatoIncerto, esiti);
        Assert.Contains(EsitiItem.NonValido, esiti);
    }

    [Fact]
    public async Task SoloLeEccezioni_FinisconoNelLogDiSistema()
    {
        // Nel log di sistema vanno i guasti (eccezioni vere), non gli esiti negativi dei risultati: un'anomalia o un
        // «dati non validi» restano nello storico del record e nella pagina Attività, come i «non trovato».
        var c = await app.ClientAsync();
        // Un'eccezione imprevista si ritenta: con due tentativi e un secondo d'attesa il guasto definitivo arriva subito.
        await ApiClient.Ok(await c.PutAsync("/api/admin/arricchimenti", new
        {
            soglie = new Dictionary<string, int?>(),
            limiti = new { workers = 4, smtp = 4, linkedIn = 1, llm = 2, web = 2, linkedInGiornaliero = 400, tentativi = 2, attesaRitentativoSecondi = 1 },
        }));
        var id = await c.CreaAziendaAsync($"LogArr {Guid.NewGuid():N}");
        foreach (var tipo in new[] { "test.ok", "test.anomalia", "test.errore", "test.eccezione" })
        {
            var r = await c.PostJsonAsync("/api/jobs", new { tipo, selezione = new { ids = new[] { id } } });
            await AttendiAsync(c, r.GetProperty("job").GetProperty("id").GetInt32(), x => x.GetProperty("stato").GetString() is "Completato" or "Fallito", secondi: 60);
        }

        // Il log di sistema viene scritto fuori dalla richiesta: attende la riga dell'eccezione (i ritentativi
        // transitori durano qualche secondo) e poi controlla che non ci sia altro.
        var marker = $"#{id}:";
        List<LogSistema> righe = [];
        for (var i = 0; i < 300; i++)
        {
            righe = app.WithDb(db => db.LogSistema.Where(l => l.Categoria == "Arricchimento" && l.Messaggio.Contains(marker)).ToList());
            if (righe.Count >= 1) break;
            await Task.Delay(100);
        }
        await Task.Delay(500);
        righe = app.WithDb(db => db.LogSistema.Where(l => l.Categoria == "Arricchimento" && l.Messaggio.Contains(marker)).ToList());

        var riga = Assert.Single(righe);
        Assert.Equal("Errore", riga.Livello);
        Assert.Contains("guasto imprevisto simulato", riga.Messaggio);
        Assert.DoesNotContain(righe, l => l.Messaggio.Contains("sito di un'altra azienda"));
        Assert.DoesNotContain(righe, l => l.Messaggio.Contains("dati non validi simulati"));
    }

    [Fact]
    public async Task VerificaEmail_RispostaTemporanea_VieneRitentata_NonDaConfermare()
    {
        // Un 4xx/timeout SMTP è transitorio: l'item dev'essere ritentato (InCoda, Tentativi>=1), non chiuso
        // come «Da confermare» (DatoIncerto). Si verifica lo stato intermedio di ritentativo, senza aspettare
        // il backoff completo. Vedi issue 27.
        var c = await app.ClientAsync();
        var az = await c.CreaAziendaAsync($"Temp {Guid.NewGuid():N}");
        var ct = await c.CreaContattoAsync(az, "Mario Bianchi", new() { ["email"] = $"mario.bianchi{Guid.NewGuid():N}@temporaneo.it" });
        var r = await c.PostJsonAsync("/api/jobs", new { tipo = "email.verifica", selezione = new { ids = new[] { ct } } });
        var jobId = r.GetProperty("job").GetProperty("id").GetInt32();

        JobItem? item = null;
        for (var i = 0; i < 300; i++) // ~30s: il worker preleva, fallisce il temporary e rimette in coda
        {
            item = app.WithDb(db => db.JobItems.AsNoTracking().FirstOrDefault(x => x.JobId == jobId));
            if (item is { Tentativi: >= 1 }) break;
            await Task.Delay(100);
        }
        await c.PostJsonAsync($"/api/jobs/{jobId}/annulla", new { }); // ferma il job in ritentativo

        Assert.NotNull(item);
        Assert.True(item!.Tentativi >= 1, "l'item avrebbe dovuto essere ritentato come transitorio");
        Assert.Equal(StatoItem.InCoda, item.Stato);
        Assert.NotEqual(EsitiItem.DatoIncerto, item.Esito);
    }

    [Fact]
    public async Task TuttiGliArricchimenti_CatenaRispettata()
    {
        var c = await app.ClientAsync();
        var az = await c.CreaAziendaAsync($"Tutti {Guid.NewGuid():N}", new() { ["sito"] = "https://www.insoftosra.it" });
        var ct = await c.CreaContattoAsync(az, "Ugo Gallini");
        var r = await c.PostJsonAsync("/api/jobs/tutti", new { entita = "Contatto", selezione = new { ids = new[] { ct } } });
        var jobs = r.GetProperty("jobs").EnumerateArray().ToList();
        var tipi = jobs.Select(j => j.GetProperty("tipo").GetString()).ToList();
        Assert.Equal(["email.indovina", "email.verifica"], tipi);
        // LinkedIn senza cookie: elencato come non disponibile, non lanciato («Traccia cambi di impiego» non fa più parte della catena)
        Assert.Equal(3, r.GetProperty("nonDisponibili").GetArrayLength());
        var indovina = jobs[0].GetProperty("id").GetInt32();
        var verifica = jobs[1].GetProperty("id").GetInt32();
        Assert.Equal(indovina, jobs[1].GetProperty("dopoJobId").GetInt32());
        await AttendiAsync(c, verifica, x => x.GetProperty("stato").GetString() is "Completato" or "Fallito");
        var (fineIndovina, inizioVerifica) = app.WithDb(db => (db.Jobs.Single(j => j.Id == indovina).FinitoIl, db.Jobs.Single(j => j.Id == verifica).AvviatoIl));
        Assert.True(inizioVerifica >= fineIndovina, $"verifica avviata {inizioVerifica:O} prima della fine di indovina {fineIndovina:O}");
    }
    [Fact]
    public async Task JobAnnullato_SiRiavviaEGliItemTornanoInCoda()
    {
        var c = await app.ClientAsync();
        var id = await c.CreaAziendaAsync($"Riavvio {Guid.NewGuid():N}");
        var r = await c.PostJsonAsync("/api/jobs", new { tipo = "test.bloccato", selezione = new { ids = new[] { id } } });
        var jobId = r.GetProperty("job").GetProperty("id").GetInt32();
        await AttendiAsync(c, jobId, x => x.GetProperty("stato").GetString() == "InPausa");

        // Un job non annullato non si può «riavviare»
        Assert.Equal(System.Net.HttpStatusCode.Conflict, (await c.PostAsync($"/api/jobs/{jobId}/riavvia", new { })).StatusCode);

        await c.PostJsonAsync($"/api/jobs/{jobId}/annulla", new { });
        var annullato = app.WithDb(db => (db.Jobs.Single(j => j.Id == jobId), db.JobItems.Single(i => i.JobId == jobId)));
        Assert.Equal(StatoJob.Annullato, annullato.Item1.Stato);
        Assert.Equal(1, annullato.Item1.Saltati);
        Assert.Equal(StatoItem.Annullato, annullato.Item2.Stato);

        var riavviato = await c.PostJsonAsync($"/api/jobs/{jobId}/riavvia", new { });
        Assert.NotEqual("Annullato", riavviato.GetProperty("stato").GetString());
        Assert.Equal(0, riavviato.GetProperty("saltati").GetInt32());
        Assert.Null(riavviato.GetProperty("finitoIl").GetString());
        // L'item è di nuovo in lavorazione: il blocco della risorsa rimette subito il job in pausa
        await AttendiAsync(c, jobId, x => x.GetProperty("stato").GetString() == "InPausa");
        Assert.Equal(StatoItem.InCoda, app.WithDb(db => db.JobItems.Single(i => i.JobId == jobId).Stato));
        await c.PostJsonAsync($"/api/jobs/{jobId}/annulla", new { });
    }

    [Fact]
    public async Task FermaTutti_AnnullaSoloIJobAttiviDelloUtente()
    {
        var email = $"ferma-{Guid.NewGuid():N}@test.local";
        const string password = "password-utente-123";
        using (var scope = app.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var user = new AppUser { UserName = email, Email = email, EmailConfirmed = true, NomeVisualizzato = "Utente" };
            Assert.True((await users.CreateAsync(user, password)).Succeeded);
            Assert.True((await users.AddToRoleAsync(user, Ruoli.User)).Succeeded);
        }
        var admin = await app.ClientAsync();
        var utente = await app.ClientAsync(email, password);
        var id = await admin.CreaAziendaAsync($"FermaTutti {Guid.NewGuid():N}");
        // L'utente lavora sulle proprie aziende: un id di un record che non vede non è una selezione valida.
        var suaAzienda = await utente.CreaAziendaAsync($"FermaTutti utente {Guid.NewGuid():N}");

        int Avvia(JsonElement r) => r.GetProperty("job").GetProperty("id").GetInt32();
        var suo1 = Avvia(await utente.PostJsonAsync("/api/jobs", new { tipo = "test.bloccato", selezione = new { ids = new[] { suaAzienda } } }));
        var suo2 = Avvia(await utente.PostJsonAsync("/api/jobs", new { tipo = "test.bloccato", selezione = new { ids = new[] { suaAzienda } } }));
        var dellAdmin = Avvia(await admin.PostJsonAsync("/api/jobs", new { tipo = "test.bloccato", selezione = new { ids = new[] { id } } }));
        foreach (var j in new[] { suo1, suo2, dellAdmin })
            await AttendiAsync(admin, j, x => x.GetProperty("stato").GetString() == "InPausa");

        var esito = await utente.PostJsonAsync("/api/jobs/ferma-tutti", new { });
        Assert.Equal(2, esito.GetProperty("fermati").GetInt32());
        // L'annullamento lo completa il worker in modo asincrono: si attende lo stato prima di leggere il database.
        await AttendiAsync(admin, suo1, x => x.GetProperty("stato").GetString() == "Annullato");
        await AttendiAsync(admin, suo2, x => x.GetProperty("stato").GetString() == "Annullato");
        Assert.Equal(StatoJob.Annullato, app.WithDb(db => db.Jobs.Single(j => j.Id == suo1).Stato));
        Assert.Equal(StatoJob.Annullato, app.WithDb(db => db.Jobs.Single(j => j.Id == suo2).Stato));
        Assert.Equal(StatoJob.InPausa, app.WithDb(db => db.Jobs.Single(j => j.Id == dellAdmin).Stato));

        // Senza job attivi non c'è nulla da fermare, e non è un errore
        Assert.Equal(0, (await utente.PostJsonAsync("/api/jobs/ferma-tutti", new { })).GetProperty("fermati").GetInt32());
        // L'amministratore ferma tutto, compresi i job degli altri
        Assert.True((await admin.PostJsonAsync("/api/jobs/ferma-tutti", new { })).GetProperty("fermati").GetInt32() >= 1);
        Assert.Equal(StatoJob.Annullato, app.WithDb(db => db.Jobs.Single(j => j.Id == dellAdmin).Stato));
    }

    [Fact]
    public async Task JobCompletato_AdminLoElimina_ELeProposteRestanoSenzaRiferimento()
    {
        var c = await app.ClientAsync();
        // Soglia di test.ok esplicitamente «mai automatica»: la proposta resta in attesa anche per id pari.
        await ApiClient.Ok(await c.PutAsync("/api/admin/arricchimenti", new
        {
            soglie = new Dictionary<string, int?> { ["test.ok"] = null },
            limiti = new { smtp = 4, linkedIn = 1, llm = 2, web = 2, linkedInGiornaliero = 400 },
        }));
        var id = await c.CreaAziendaAsync($"Elimina {Guid.NewGuid():N}");
        var jobId = (await c.PostJsonAsync("/api/jobs", new { tipo = "test.ok", selezione = new { ids = new[] { id } } }))
            .GetProperty("job").GetProperty("id").GetInt32();
        await AttendiAsync(c, jobId, x => x.GetProperty("stato").GetString() == "Completato");
        var proposta = (await c.GetJsonAsync($"/api/proposte?jobId={jobId}")).GetProperty("rows")[0];

        Assert.Equal(HttpStatusCode.OK, (await c.PostAsync($"/api/jobs/{jobId}/elimina", new { })).StatusCode);

        // Il job e i suoi elementi spariscono...
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/api/jobs/{jobId}")).StatusCode);
        Assert.Equal(0, app.WithDb(db => db.JobItems.Count(i => i.JobId == jobId)));
        // ...ma la proposta resta, senza più il riferimento al job di origine.
        var restanti = await c.GetJsonAsync($"/api/proposte?entita=Azienda&entitaId={id}");
        Assert.Equal(1, restanti.GetProperty("total").GetInt32());
        var ancora = restanti.GetProperty("rows")[0];
        Assert.Equal(proposta.GetProperty("id").GetInt64(), ancora.GetProperty("id").GetInt64());
        Assert.True(ancora.GetProperty("jobId").ValueKind == JsonValueKind.Null);
    }

    [Fact]
    public async Task JobAttivo_NonSiPuòEliminare()
    {
        var c = await app.ClientAsync();
        var id = await c.CreaAziendaAsync($"Elimina attivo {Guid.NewGuid():N}");
        var jobId = (await c.PostJsonAsync("/api/jobs", new { tipo = "test.bloccato", selezione = new { ids = new[] { id } } }))
            .GetProperty("job").GetProperty("id").GetInt32();
        await AttendiAsync(c, jobId, x => x.GetProperty("stato").GetString() == "InPausa");

        var esito = await c.PostAsync($"/api/jobs/{jobId}/elimina", new { });
        Assert.Equal(HttpStatusCode.Conflict, esito.StatusCode);
        Assert.Equal(StatoJob.InPausa, app.WithDb(db => db.Jobs.Single(j => j.Id == jobId).Stato));
        await c.PostJsonAsync($"/api/jobs/{jobId}/annulla", new { });
    }

    [Fact]
    public async Task JobCompletato_UnUtenteNonAdminNonPuòEliminarlo()
    {
        var email = $"elimina-{Guid.NewGuid():N}@test.local";
        const string password = "password-utente-123";
        using (var scope = app.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var user = new AppUser { UserName = email, Email = email, EmailConfirmed = true, NomeVisualizzato = "Utente" };
            Assert.True((await users.CreateAsync(user, password)).Succeeded);
            Assert.True((await users.AddToRoleAsync(user, Ruoli.User)).Succeeded);
        }
        var utente = await app.ClientAsync(email, password);
        var id = await utente.CreaAziendaAsync($"Elimina non admin {Guid.NewGuid():N}");
        var jobId = (await utente.PostJsonAsync("/api/jobs", new { tipo = "test.ok", selezione = new { ids = new[] { id } } }))
            .GetProperty("job").GetProperty("id").GetInt32();
        await AttendiAsync(utente, jobId, x => x.GetProperty("stato").GetString() == "Completato");

        var esito = await utente.PostAsync($"/api/jobs/{jobId}/elimina", new { });
        Assert.Equal(HttpStatusCode.Forbidden, esito.StatusCode);
        Assert.Equal(StatoJob.Completato, app.WithDb(db => db.Jobs.Single(j => j.Id == jobId).Stato));
    }

    [Fact]
    public async Task JobConclusi_AdminLiEliminaInBlocco_EQuelliInPausaRestano()
    {
        var c = await app.ClientAsync();
        // Soglia di test.ok esplicitamente «mai automatica»: la proposta resta in attesa anche per id pari.
        await ApiClient.Ok(await c.PutAsync("/api/admin/arricchimenti", new
        {
            soglie = new Dictionary<string, int?> { ["test.ok"] = null },
            limiti = new { smtp = 4, linkedIn = 1, llm = 2, web = 2, linkedInGiornaliero = 400 },
        }));
        var idConcluso = await c.CreaAziendaAsync($"Concluso {Guid.NewGuid():N}");
        var concluso = (await c.PostJsonAsync("/api/jobs", new { tipo = "test.ok", selezione = new { ids = new[] { idConcluso } } }))
            .GetProperty("job").GetProperty("id").GetInt32();
        await AttendiAsync(c, concluso, x => x.GetProperty("stato").GetString() == "Completato");
        var proposta = (await c.GetJsonAsync($"/api/proposte?jobId={concluso}")).GetProperty("rows")[0];
        // Un secondo job resta in pausa (risorsa LinkedIn bloccata): l'eliminazione in blocco non deve toccarlo.
        var idInPausa = await c.CreaAziendaAsync($"In pausa {Guid.NewGuid():N}");
        var inPausa = (await c.PostJsonAsync("/api/jobs", new { tipo = "test.bloccato", selezione = new { ids = new[] { idInPausa } } }))
            .GetProperty("job").GetProperty("id").GetInt32();
        await AttendiAsync(c, inPausa, x => x.GetProperty("stato").GetString() == "InPausa");

        var esito = await c.PostJsonAsync("/api/jobs/azzera-completati", new { });

        // Il job concluso sparisce con i suoi elementi...
        Assert.True(esito.GetProperty("job").GetInt32() >= 1);
        Assert.True(esito.GetProperty("jobItems").GetInt32() >= 1);
        Assert.Equal(0, app.WithDb(db => db.Jobs.Count(j => j.Id == concluso)));
        Assert.Equal(0, app.WithDb(db => db.JobItems.Count(i => i.JobId == concluso)));
        // ...ma quello in pausa resta, con i suoi elementi.
        Assert.Equal(StatoJob.InPausa, app.WithDb(db => db.Jobs.Single(j => j.Id == inPausa).Stato));
        Assert.True(app.WithDb(db => db.JobItems.Any(i => i.JobId == inPausa)));
        // La proposta nata dal job resta, senza più il riferimento al job di origine.
        var restanti = await c.GetJsonAsync($"/api/proposte?entita=Azienda&entitaId={idConcluso}");
        Assert.Equal(1, restanti.GetProperty("total").GetInt32());
        Assert.Equal(proposta.GetProperty("id").GetInt64(), restanti.GetProperty("rows")[0].GetProperty("id").GetInt64());
        Assert.True(restanti.GetProperty("rows")[0].GetProperty("jobId").ValueKind == JsonValueKind.Null);
        await c.PostJsonAsync($"/api/jobs/{inPausa}/annulla", new { });
    }

    [Fact]
    public async Task JobConclusi_UnUtenteNonAdminNonPuoEliminarliInBlocco()
    {
        var email = $"azzera-completati-{Guid.NewGuid():N}@test.local";
        const string password = "password-utente-123";
        using (var scope = app.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var user = new AppUser { UserName = email, Email = email, EmailConfirmed = true, NomeVisualizzato = "Utente" };
            Assert.True((await users.CreateAsync(user, password)).Succeeded);
            Assert.True((await users.AddToRoleAsync(user, Ruoli.User)).Succeeded);
        }
        var utente = await app.ClientAsync(email, password);
        var id = await utente.CreaAziendaAsync($"Blocco non admin {Guid.NewGuid():N}");
        var jobId = (await utente.PostJsonAsync("/api/jobs", new { tipo = "test.ok", selezione = new { ids = new[] { id } } }))
            .GetProperty("job").GetProperty("id").GetInt32();
        await AttendiAsync(utente, jobId, x => x.GetProperty("stato").GetString() == "Completato");

        var esito = await utente.PostAsync("/api/jobs/azzera-completati", new { });

        Assert.Equal(HttpStatusCode.Forbidden, esito.StatusCode);
        Assert.Equal(StatoJob.Completato, app.WithDb(db => db.Jobs.Single(j => j.Id == jobId).Stato));
    }

    [Fact]
    public async Task ListaAttivita_LiInPausaVengonoPrimaDegliAltri()
    {
        var c = await app.ClientAsync();
        var a = await c.CreaAziendaAsync($"Ordine {Guid.NewGuid():N}");
        var b = await c.CreaAziendaAsync($"Ordine {Guid.NewGuid():N}");
        var completatoId = (await c.PostJsonAsync("/api/jobs", new { tipo = "test.ok", selezione = new { ids = new[] { a } } }))
            .GetProperty("job").GetProperty("id").GetInt32();
        var inPausaId = (await c.PostJsonAsync("/api/jobs", new { tipo = "test.bloccato", selezione = new { ids = new[] { b } } }))
            .GetProperty("job").GetProperty("id").GetInt32();
        await AttendiAsync(c, completatoId, x => x.GetProperty("stato").GetString() == "Completato");
        await AttendiAsync(c, inPausaId, x => x.GetProperty("stato").GetString() == "InPausa");

        // Si percorrono le pagine finché non si trovano entrambi (l'elenco è paginato).
        var ids = new List<int>();
        for (var pagina = 1; pagina <= 5; pagina++)
        {
            var lista = (await c.GetJsonAsync($"/api/jobs?page={pagina}")).GetProperty("jobs");
            ids.AddRange(lista.EnumerateArray().Select(x => x.GetProperty("id").GetInt32()));
            if (ids.Contains(inPausaId) && ids.Contains(completatoId)) break;
        }
        Assert.Contains(inPausaId, ids);
        Assert.Contains(completatoId, ids);
        Assert.True(ids.IndexOf(inPausaId) < ids.IndexOf(completatoId),
            $"il job in pausa #{inPausaId} deve precedere il completato #{completatoId}: {string.Join(", ", ids)}");
        await c.PostJsonAsync($"/api/jobs/{inPausaId}/annulla", new { });
    }

    /// <summary>Simula richieste LinkedIn già partite oggi: è il conteggio su cui si basa il limite giornaliero.</summary>
    /// <summary>Elementi LinkedIn avviati oggi da un utente (l'admin dei test se non indicato): il budget è per account.</summary>
    private void SimulaRichiesteLinkedInOggi(int numero, string? utenteId = null)
    {
        var utente = utenteId ?? app.WithDb(db => db.Users.Single(x => x.Email == TestApp.AdminEmail).Id);
        app.WithDb(db =>
        {
            var job = new Job { Tipo = "linkedin.cerca-contatto", Entita = EntitaTipo.Contatto, Stato = StatoJob.Completato, Totale = numero, UtenteId = utente, CreatoIl = DateTime.UtcNow };
            db.Jobs.Add(job);
            db.SaveChanges();
            for (var i = 0; i < numero; i++)
                db.JobItems.Add(new JobItem { JobId = job.Id, EntitaId = i + 1, Stato = StatoItem.Completato, AvviatoIl = DateTime.UtcNow });
            return db.SaveChanges();
        });
    }

    private static async Task ImpostaLimiteLinkedInAsync(ApiClient c, int giornaliero)
    {
        await ApiClient.Ok(await c.PutAsync("/api/admin/arricchimenti", new
        {
            soglie = new Dictionary<string, int?>(),
            limiti = new { smtp = 4, linkedIn = 1, llm = 2, web = 2, linkedInGiornaliero = giornaliero },
        }));
    }

    [Fact]
    public async Task ConsumiLinkedIn_SiContanoPerUtenteETipo_EFannoScattareIlBudget()
    {
        var utente = $"consumi-{Guid.NewGuid():N}";
        var consumi = app.Services.GetRequiredService<IConsumiLinkedIn>();
        await consumi.RegistraAsync(utente, AntiCrm.Enrichment.LinkedIn.TipiRichiestaLinkedIn.Ricerca, default);
        await consumi.RegistraAsync(utente, AntiCrm.Enrichment.LinkedIn.TipiRichiestaLinkedIn.Ricerca, default);
        await consumi.RegistraAsync(utente, AntiCrm.Enrichment.LinkedIn.TipiRichiestaLinkedIn.Profilo, default);
        await consumi.RegistraAsync(utente, AntiCrm.Enrichment.LinkedIn.TipiRichiestaLinkedIn.Altra, default);

        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AntiCrm.Api.Data.AppDbContext>();
        // Una riga per ora: il giorno è la somma, l'ora corrente conta per il tetto orario.
        Assert.Equal(new BudgetLinkedIn.Uso(0, 2, 1, 1, 2, 1, 1), await BudgetLinkedIn.OggiAsync(db, utente, default));
        var limiti = new LimitiRisorse(LinkedInRicercheGiornaliere: 2);
        Assert.Equal(JobWorker.MotivoLimiteGiornalieroLinkedIn, await BudgetLinkedIn.MotivoSuperatoAsync(db, utente, limiti, default));
        Assert.Null(await BudgetLinkedIn.MotivoSuperatoAsync(db, "un-altro", limiti, default));
    }

    [Fact]
    public async Task TettoOrarioLinkedIn_MetteInPausaSoloIlJob_ERiprendeDaSoloAllOraDopo()
    {
        var c = await app.ClientAsync();
        await ImpostaLimiteLinkedInAsync(c, 400);
        // Un account a parte: il tetto è per utente. Le ricerche di quest'ora lasciano posto a una, non alle due che
        // «Trova referenti Light» può fare: il job non parte.
        var utente = $"orario-{Guid.NewGuid():N}";
        var adesso = DateTime.UtcNow;
        var tetto = LimitiRisorse.Predefiniti.LinkedInRicercheOrarie;
        app.WithDb(db =>
        {
            db.ConsumiLinkedIn.Add(new ConsumoLinkedIn { UtenteId = utente, Giorno = adesso.Date, Ora = adesso.Hour, Ricerche = tetto - 1 });
            return db.SaveChanges();
        });
        var az = await c.CreaAziendaAsync($"Orario {Guid.NewGuid():N}");
        var jobId = app.WithDb(db =>
        {
            var job = new Job { Tipo = TrovaReferentiLeggero.TipoJob, Entita = EntitaTipo.Azienda, Stato = StatoJob.InCoda, Totale = 1, UtenteId = utente, CreatoIl = DateTime.UtcNow };
            db.Jobs.Add(job);
            db.SaveChanges();
            db.JobItems.Add(new JobItem { JobId = job.Id, EntitaId = az, Stato = StatoItem.InCoda });
            db.SaveChanges();
            return job.Id;
        });
        try
        {
            var j = await AttendiAsync(c, jobId, x => x.GetProperty("stato").GetString() == "InPausa");
            var motivo = j.GetProperty("job").GetProperty("motivoPausa").GetString()!;
            Assert.StartsWith(BudgetLinkedIn.PrefissoMotivoOrario, motivo);
            Assert.Contains($"{adesso.Date.AddHours(adesso.Hour + 1):HH:mm} UTC", motivo);
            Assert.Equal(StatoItem.InCoda, app.WithDb(db => db.JobItems.Single(i => i.JobId == jobId).Stato));

            // Arriva l'ora dopo: i consumi passano all'ora precedente e il job riprende da solo. Senza il cookie dell'utente
            // l'elemento si ferma poi per il cookie mancante, con un motivo diverso dal tetto orario.
            app.WithDb(db =>
            {
                var riga = db.ConsumiLinkedIn.Single(x => x.UtenteId == utente);
                db.ConsumiLinkedIn.Remove(riga);
                var prima = adesso.AddHours(-1);
                db.ConsumiLinkedIn.Add(new ConsumoLinkedIn { UtenteId = utente, Giorno = prima.Date, Ora = prima.Hour, Ricerche = riga.Ricerche });
                return db.SaveChanges();
            });
            await AttendiAsync(c, jobId, x => x.GetProperty("motivoPausa").GetString() is not { } m || !m.StartsWith(BudgetLinkedIn.PrefissoMotivoOrario));
        }
        finally
        {
            // Dopo la ripresa il job può essere già concluso: l'annullamento serve solo se è rimasto aperto.
            await c.PostAsync($"/api/jobs/{jobId}/annulla", new { });
        }
    }

    [Fact]
    public async Task BloccoLinkedIn_FermaSoloIJobDellUtenteDelCookie()
    {
        var c = await app.ClientAsync();
        await ImpostaLimiteLinkedInAsync(c, 400);
        // Job LinkedIn di un altro account, in coda dietro un passo in pausa: il worker non lo avvia, ma una pausa della
        // risorsa estesa a tutti gli utenti lo metterebbe in pausa.
        var altroId = app.WithDb(db =>
        {
            var prima = new Job { Tipo = "test.bloccato", Entita = EntitaTipo.Azienda, Stato = StatoJob.InPausa, MotivoPausa = "Messo in pausa da un utente",
                UtenteId = "altro-account", CreatoIl = DateTime.UtcNow };
            db.Jobs.Add(prima);
            db.SaveChanges();
            var dopo = new Job { Tipo = "test.bloccato", Entita = EntitaTipo.Azienda, Stato = StatoJob.InCoda, UtenteId = "altro-account",
                CreatoIl = DateTime.UtcNow, DopoJobId = prima.Id };
            db.Jobs.Add(dopo);
            db.SaveChanges();
            return dopo.Id;
        });
        var id = await c.CreaAziendaAsync($"Blocco {Guid.NewGuid():N}");
        var jobId = (await c.PostJsonAsync("/api/jobs", new { tipo = "test.bloccato", selezione = new { ids = new[] { id } } }))
            .GetProperty("job").GetProperty("id").GetInt32();

        await AttendiAsync(c, jobId, x => x.GetProperty("stato").GetString() == "InPausa");

        Assert.Equal(StatoJob.InCoda, app.WithDb(db => db.Jobs.Single(j => j.Id == altroId).Stato));
    }

    [Fact]
    public async Task BloccoLinkedIn_PausaGraduata_RiprendeDaSola_EPoiCresce()
    {
        var c = await app.ClientAsync();
        await ImpostaLimiteLinkedInAsync(c, 400);
        // Un account a parte: la pausa è per utente e non deve fermare i job LinkedIn dell'admin negli altri test.
        var utente = $"limitato-{Guid.NewGuid():N}";
        var az = await c.CreaAziendaAsync($"Limitato {Guid.NewGuid():N}");
        var jobId = app.WithDb(db =>
        {
            var job = new Job { Tipo = "test.limitato", Entita = EntitaTipo.Azienda, Stato = StatoJob.InCoda, Totale = 1, UtenteId = utente, CreatoIl = DateTime.UtcNow };
            db.Jobs.Add(job);
            db.SaveChanges();
            db.JobItems.Add(new JobItem { JobId = job.Id, EntitaId = az, Stato = StatoItem.InCoda });
            db.SaveChanges();
            return job.Id;
        });
        try
        {
            var j = await AttendiAsync(c, jobId, x => x.GetProperty("stato").GetString() == "InPausa");
            var motivo = j.GetProperty("job").GetProperty("motivoPausa").GetString()!;
            Assert.StartsWith(FermoLinkedIn.PrefissoMotivo, motivo);
            Assert.Contains("primo blocco", motivo);
            Assert.Contains("30 minuti", motivo);

            // Ripresa a mano durante la pausa: rifiutata, è il cookie dell'utente che verrebbe usato.
            var riprendi = await c.PostAsync($"/api/jobs/{jobId}/riprendi", new { });
            Assert.Equal(HttpStatusCode.Conflict, riprendi.StatusCode);

            // Pausa finita: il job riprende da solo, LinkedIn blocca di nuovo e la pausa sale di un gradino.
            app.WithDb(db =>
            {
                var riga = db.Impostazioni.Single(i => i.Chiave == $"linkedin.fermo:{utente}");
                var stato = FermoLinkedIn.Leggi(riga.Valore)!;
                riga.Valore = FermoLinkedIn.Serializza(stato with { RiprendeIl = DateTime.UtcNow.AddMinutes(-1) });
                return db.SaveChanges();
            });
            j = await AttendiAsync(c, jobId, x => x.GetProperty("motivoPausa").GetString()?.Contains("2° blocco") == true);
            Assert.Contains("2 ore", j.GetProperty("job").GetProperty("motivoPausa").GetString());
        }
        finally
        {
            await c.PostJsonAsync($"/api/jobs/{jobId}/annulla", new { });
        }
    }

    [Fact]
    public async Task JobLinkedIn_LimiteRaggiuntoDaUnAltroUtente_NonBlocca()
    {
        var c = await app.ClientAsync();
        await ImpostaLimiteLinkedInAsync(c, 400);
        // Un altro account ha consumato tutto il suo budget: quello dell'admin è intatto.
        SimulaRichiesteLinkedInOggi(5, "altro-account");
        // Con un limite globale questi elementi più i 5 dell'altro account supererebbero il tetto.
        var mieiOggi = app.WithDb(db => db.JobItems.Count(i => i.AvviatoIl >= DateTime.UtcNow.Date && i.Job!.UtenteId != "altro-account"
            && BudgetLinkedIn.TipiLinkedIn.Contains(i.Job.Tipo)));
        await ImpostaLimiteLinkedInAsync(c, mieiOggi + 1);
        try
        {
            var id = await c.CreaAziendaAsync($"Altro account {Guid.NewGuid():N}");
            var esito = await c.PostAsync("/api/jobs", new { tipo = "test.bloccato", selezione = new { ids = new[] { id } } });
            Assert.Equal(HttpStatusCode.OK, esito.StatusCode);
        }
        finally
        {
            await ImpostaLimiteLinkedInAsync(c, 400);
        }
    }

    [Fact]
    public async Task JobLinkedIn_LimiteGiornalieroRaggiunto_LaCreazioneVieneRifiutata()
    {
        var c = await app.ClientAsync();
        SimulaRichiesteLinkedInOggi(1);
        await ImpostaLimiteLinkedInAsync(c, 1);
        try
        {
            var nome = $"Limite {Guid.NewGuid():N}";
            var id = await c.CreaAziendaAsync(nome);
            var prima = app.WithDb(db => db.Jobs.Count());
            var esito = await c.PostAsync("/api/jobs", new { tipo = "test.bloccato", selezione = new { ids = new[] { id } } });
            Assert.Equal(HttpStatusCode.Conflict, esito.StatusCode);
            Assert.Contains("Limite giornaliero", await esito.Content.ReadAsStringAsync());
            Assert.Equal(prima, app.WithDb(db => db.Jobs.Count())); // nessun job creato
        }
        finally
        {
            await ImpostaLimiteLinkedInAsync(c, 400);
        }
    }

    [Fact]
    public async Task JobLinkedInInPausa_LimiteGiornalieroRaggiunto_RiprendiVieneRifiutato()
    {
        var c = await app.ClientAsync();
        await ImpostaLimiteLinkedInAsync(c, 400);
        var id = await c.CreaAziendaAsync($"Riprendi {Guid.NewGuid():N}");
        var jobId = (await c.PostJsonAsync("/api/jobs", new { tipo = "test.bloccato", selezione = new { ids = new[] { id } } }))
            .GetProperty("job").GetProperty("id").GetInt32();
        await AttendiAsync(c, jobId, x => x.GetProperty("stato").GetString() == "InPausa");

        SimulaRichiesteLinkedInOggi(1);
        await ImpostaLimiteLinkedInAsync(c, 1);
        try
        {
            var esito = await c.PostAsync($"/api/jobs/{jobId}/riprendi", new { });
            Assert.Equal(HttpStatusCode.Conflict, esito.StatusCode);
            Assert.Contains("Limite giornaliero", await esito.Content.ReadAsStringAsync());
            Assert.Equal(StatoJob.InPausa, app.WithDb(db => db.Jobs.Single(j => j.Id == jobId).Stato));
        }
        finally
        {
            await ImpostaLimiteLinkedInAsync(c, 400);
            await c.PostJsonAsync($"/api/jobs/{jobId}/annulla", new { });
        }
    }

    [Fact]
    public async Task PianificazioneLinkedIn_LimiteGiornalieroRaggiunto_LAvvioManualeVieneRifiutato()
    {
        var c = await app.ClientAsync();
        SimulaRichiesteLinkedInOggi(1);
        await ImpostaLimiteLinkedInAsync(c, 1);
        // Il controllo del limite deve arrivare prima del check del cookie: qui il cookie c'è.
        await ApiClient.Ok(await c.PutAsync("/api/auth/linkedin", new { cookieLinkedIn = "li_at=finto", cancellaCookie = false }));
        try
        {
            var nomeVista = $"Vista limite {Guid.NewGuid():N}";
            var az = await c.CreaAziendaAsync(nomeVista);
            var vista = await c.PostJsonAsync("/api/viste", new
            {
                entita = "Azienda", nome = nomeVista, condivisa = false,
                definizione = new { filters = new[] { new { field = "ragioneSociale", op = "eq", value = nomeVista } }, columns = new[] { "ragioneSociale" } },
            });
            var p = await c.PostJsonAsync("/api/admin/pianificazioni", new
            { nome = $"Limite {Guid.NewGuid():N}", tipo = "test.bloccato", vistaId = vista.GetProperty("id").GetInt32(), frequenzaGiorni = 30, attiva = false });
            var id = p.GetProperty("id").GetInt32();

            var esito = await c.PostAsync($"/api/admin/pianificazioni/{id}/avvia", new { });
            Assert.Equal(HttpStatusCode.Conflict, esito.StatusCode);
            Assert.Contains("Limite giornaliero", await esito.Content.ReadAsStringAsync());
            // Non si è creato nessun job, e la pianificazione non ha consumato l'esecuzione.
            Assert.Equal(0, app.WithDb(db => db.Jobs.Count(j => j.PianificazioneId == id)));
            Assert.Null(app.WithDb(db => db.Pianificazioni.Single(x => x.Id == id).UltimaEsecuzione));
            await ApiClient.Ok(await c.DeleteAsync($"/api/admin/pianificazioni/{id}"));
        }
        finally
        {
            await ApiClient.Ok(await c.PutAsync("/api/auth/linkedin", new { cancellaCookie = true }));
            await ImpostaLimiteLinkedInAsync(c, 400);
        }
    }
}

/// <summary>Dopo ogni salvataggio guarda, da una seconda connessione, se esiste un job «in coda» senza elementi.</summary>
internal sealed class OsservatoreJobSenzaElementi(string percorsoDb) : SaveChangesInterceptor
{
    public int VolteVisto { get; private set; }

    public override async ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken ct = default)
    {
        await using var c = new SqliteConnection($"Data Source={percorsoDb};Mode=ReadOnly");
        await c.OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT count(*) FROM Jobs j WHERE j.Descrizione = 'osservato' AND j.Totale > 0 AND NOT EXISTS (SELECT 1 FROM JobItems i WHERE i.JobId = j.Id)";
        if (Convert.ToInt32(await cmd.ExecuteScalarAsync(ct)) > 0) VolteVisto++;
        return result;
    }
}

public class CreazioneJobAtomicaTests(TestApp app) : ApiTest(app)
{
    /// <summary>
    /// Il worker non deve poter vedere un job prima dei suoi elementi: altrimenti lo chiude come «Completato» con 0 fatti e gli elementi
    /// restano in coda per sempre (visto in CI). Qui si osserva, da un'altra connessione, cosa si vede durante la creazione.
    /// </summary>
    [Fact]
    public async Task Un_job_non_e_visibile_agli_altri_finche_non_ha_i_suoi_elementi()
    {
        var c = await App.ClientAsync();
        var ids = new List<int>();
        for (var i = 0; i < 3; i++) ids.Add(await c.CreaAziendaAsync($"Atomico {Guid.NewGuid():N}"));
        var osservatore = new OsservatoreJobSenzaElementi(App.DbPath);
        var opzioni = new DbContextOptionsBuilder<AntiCrm.Api.Data.AppDbContext>()
            .UseSqlite($"Data Source={App.DbPath};Foreign Keys=True").AddInterceptors(new AntiCrm.Api.Data.SqlitePragmaInterceptor(), osservatore).Options;
        using var scope = App.Services.CreateScope();
        await using var db = new AntiCrm.Api.Data.AppDbContext(opzioni, scope.ServiceProvider.GetRequiredService<AntiCrm.Api.Data.IAuditContext>(), new AntiCrm.Api.Data.SistemaVisibilitaContext());
        var arr = scope.ServiceProvider.GetRequiredService<AntiCrm.Api.Features.Arricchimento.RegistroArricchimenti>().Trova("azienda.verifica-sito")!;

        var job = await AntiCrm.Api.Features.Arricchimento.ArricchimentoEndpoints.CreaJobAsync(db, arr, ids, "utente", "osservato", null, null, CancellationToken.None);

        Assert.Equal(0, osservatore.VolteVisto);                       // durante la creazione nessuno ha visto il job senza elementi
        Assert.Equal(3, App.WithDb(x => x.JobItems.Count(i => i.JobId == job.Id)));   // e dopo il job c'è, con tutti i suoi elementi
    }
}
