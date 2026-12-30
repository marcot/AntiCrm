using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Arricchimento;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

/// <summary>Sorveglianza dell'engine dei job: ciò che non si vede (worker spento, fermo, item bloccati) finisce nel Log di sistema.</summary>
public class SorveglianzaEngineTests
{
    private static void AggiungiJob(TestApp app, StatoItem stato, DateTime? avviatoIl = null) => app.WithDb(db =>
    {
        var job = new Job { Tipo = "test.ok", Entita = EntitaTipo.Azienda, Stato = StatoJob.InCoda, Totale = 1, UtenteId = "u", CreatoIl = DateTime.UtcNow };
        job.Items.Add(new JobItem { EntitaId = 1, Stato = stato, AvviatoIl = avviatoIl });
        db.Jobs.Add(job);
        db.SaveChanges();
        return 0;
    });

    private static List<LogSistema> Log(TestApp app, string evento) =>
        app.WithDb(db => db.LogSistema.Where(l => l.Evento == evento).OrderBy(l => l.Id).ToList());

    [Fact]
    public async Task WorkerSpentoConCoda_SegnalaUnaVoltaESegnalaLaRipresa()
    {
        using var app = new TestApp();
        _ = await app.ClientAsync();
        var sorveglianza = app.Services.GetRequiredService<SorveglianzaEngine>();
        var ora = DateTime.UtcNow;

        Assert.Empty(await sorveglianza.GiroAsync(ora, default));

        AggiungiJob(app, StatoItem.InCoda);
        var anomalie = await sorveglianza.GiroAsync(ora, default);
        Assert.Contains(anomalie, a => a.Codice == "engine-disattivato");
        var riga = Assert.Single(Log(app, "arricchimento.engine-disattivato"));
        Assert.Equal("Avviso", riga.Livello);
        Assert.Contains("ANTICRM_WORKER_ENABLED", riga.Messaggio);

        // Stessa anomalia entro la mezz'ora: nessuna riga in più. Dopo la mezz'ora si ripete.
        await sorveglianza.GiroAsync(ora.AddMinutes(5), default);
        Assert.Single(Log(app, "arricchimento.engine-disattivato"));
        await sorveglianza.GiroAsync(ora.AddMinutes(31), default);
        Assert.Equal(2, Log(app, "arricchimento.engine-disattivato").Count);

        app.WithDb(db => db.JobItems.ExecuteDelete());
        await sorveglianza.GiroAsync(ora.AddMinutes(32), default);
        Assert.Equal("Informazione", Assert.Single(Log(app, "arricchimento.engine-disattivato-risolto")).Livello);
    }

    [Fact]
    public async Task ItemInCorsoDaTroppo_VieneSegnalato()
    {
        using var app = new TestApp();
        _ = await app.ClientAsync();
        var ora = DateTime.UtcNow;
        AggiungiJob(app, StatoItem.InCorso, ora.AddMinutes(-45));
        var anomalie = await app.Services.GetRequiredService<SorveglianzaEngine>().GiroAsync(ora, default);
        Assert.Contains(anomalie, a => a.Codice == "item-bloccati");
        Assert.Single(Log(app, "arricchimento.item-bloccati"));
    }

    [Fact]
    public async Task ItemInCorsoDaPoco_NonESegnalato()
    {
        using var app = new TestApp();
        _ = await app.ClientAsync();
        var ora = DateTime.UtcNow;
        AggiungiJob(app, StatoItem.InCorso, ora.AddMinutes(-2));
        Assert.DoesNotContain(await app.Services.GetRequiredService<SorveglianzaEngine>().GiroAsync(ora, default), a => a.Codice == "item-bloccati");
    }

    [Fact]
    public async Task WorkerAttivoSenzaBattito_EErroreNelLog()
    {
        using var app = new WorkerApp();
        _ = await app.ClientAsync();
        var sorveglianza = app.Services.GetRequiredService<SorveglianzaEngine>();
        // Il ciclo gira davvero: oggi non c'è nulla da segnalare. Fra un'ora senza battiti sì.
        Assert.DoesNotContain(await sorveglianza.GiroAsync(DateTime.UtcNow, default), a => a.Codice == "engine-fermo");
        var anomalie = await sorveglianza.GiroAsync(DateTime.UtcNow.AddHours(1), default);
        Assert.Contains(anomalie, a => a.Codice == "engine-fermo");
        Assert.Equal("Errore", Assert.Single(Log(app, "arricchimento.engine-fermo")).Livello);
    }

    [Fact]
    public async Task Riepilogo_DiceLoStatoDelWorker()
    {
        using var app = new WorkerApp();
        _ = await app.ClientAsync();
        // Il primo giro del worker avviene entro un paio di secondi.
        RiepilogoEngine? r = null;
        for (var i = 0; i < 100 && r?.UltimoBattito is null; i++)
        {
            r = await app.Services.GetRequiredService<SorveglianzaEngine>().RiepilogoAsync(DateTime.UtcNow, default);
            if (r.UltimoBattito is null) await Task.Delay(100);
        }
        Assert.True(r!.Attivo);
        Assert.Equal("Ok", r.Stato);
        Assert.NotNull(r.UltimoBattito);
    }

    [Fact]
    public void StatoEngine_ContaGliErroriConsecutiviELiAzzera()
    {
        var s = new StatoEngine();
        var t = DateTime.UtcNow;
        Assert.Equal(1, s.GiroFallito(t, new InvalidOperationException("db bloccato")));
        Assert.Equal(2, s.GiroFallito(t, new InvalidOperationException("db bloccato")));
        Assert.Equal("db bloccato", s.UltimoErrore);
        Assert.Equal(2, s.GiroRiuscito(t.AddSeconds(2)));
        Assert.Equal(0, s.ErroriConsecutivi);
        Assert.Equal(0, s.GiroRiuscito(t.AddSeconds(4)));
    }
}
