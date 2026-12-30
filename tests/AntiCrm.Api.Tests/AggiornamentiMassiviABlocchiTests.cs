using System.Net;
using System.Text.Json;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.AggiornamentiMassivi;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Tests;

/// <summary>L'applicazione massiva scrive a blocchi, ciascuno in una propria transazione, e resta coerente se si interrompe.</summary>
public class AggiornamentiMassiviABlocchiTests(TestApp app) : ApiTest(app)
{
    private const string Anteprima = "/api/aggiornamenti-massivi/anteprima";

    private async Task<(ApiClient c, List<int> ids, int lotto)> AnteprimaAsync(int quanti)
    {
        var c = await App.ClientAsync();
        var ids = new List<int>();
        for (var i = 0; i < quanti; i++) ids.Add(await c.CreaAziendaAsync($"Blocchi {Guid.NewGuid():N}", new() { ["note"] = "originale" }));
        var r = await c.PostJsonAsync(Anteprima, new
        {
            entita = "azienda", selezione = new { ids },
            assegnazioni = new[] { new { campo = "note", modo = "costante", valore = "nuova" } },
        });
        return (c, ids, r.GetProperty("testata").GetProperty("id").GetInt32());
    }

    [Fact]
    public async Task Applica_ConPiuBlocchi_ScriveTuttiIRecordEConteggiaGliEsiti()
    {
        var quanti = AggiornamentoMassivoService.RecordPerBlocco * 2 + 50;
        var (c, ids, lotto) = await AnteprimaAsync(quanti);

        var r = await c.PostJsonAsync($"/api/aggiornamenti-massivi/{lotto}/applica", new { });

        Assert.Equal("Applicato", r.GetProperty("testata").GetProperty("stato").GetString());
        Assert.Equal(quanti, r.GetProperty("testata").GetProperty("modificate").GetInt32());
        Assert.Equal(0, r.GetProperty("testata").GetProperty("errori").GetInt32());
        App.WithDb(db =>
        {
            Assert.Equal(quanti, db.Aziende.Count(a => ids.Contains(a.Id) && a.Note == "nuova"));
            Assert.Equal(quanti, db.Storico.Count(s => s.Origine == Origine.Massivo && s.OrigineId == lotto));
            // Ogni riga porta il segno dell'elaborazione.
            Assert.Equal(quanti, db.RigheAggiornamento.Count(x => x.AggiornamentoMassivoId == lotto && x.ApplicataIl != null));
            return 0;
        });
    }

    [Fact]
    public async Task Applica_UnLottoGiaApplicato_NonSiApplicaDueVolte()
    {
        var (c, _, lotto) = await AnteprimaAsync(3);
        await c.PostJsonAsync($"/api/aggiornamenti-massivi/{lotto}/applica", new { });

        var seconda = await c.PostAsync($"/api/aggiornamenti-massivi/{lotto}/applica", new { });

        Assert.Equal(HttpStatusCode.Conflict, seconda.StatusCode);
    }

    [Fact]
    public async Task Applica_UnLottoInApplicazioneViva_RifiutaUnaSecondaApplicazione()
    {
        var (c, _, lotto) = await AnteprimaAsync(3);
        App.WithDb(db => db.Database.ExecuteSqlRaw(
            "UPDATE AggiornamentiMassivi SET Stato = {0}, ApplicatoIl = {1} WHERE Id = {2}", (int)StatoAggiornamento.InApplicazione, DateTime.UtcNow, lotto));

        var risposta = await c.PostAsync($"/api/aggiornamenti-massivi/{lotto}/applica", new { });

        Assert.Equal(HttpStatusCode.Conflict, risposta.StatusCode);
        // È ancora in corso: consultarlo non lo chiude.
        var dettaglio = await c.GetJsonAsync($"/api/aggiornamenti-massivi/{lotto}");
        Assert.Equal("InApplicazione", dettaglio.GetProperty("testata").GetProperty("stato").GetString());
    }

    [Fact]
    public async Task UnaApplicazioneAbbandonata_SiChiudeConLeRigheNonScritteComeErrore()
    {
        var (c, ids, lotto) = await AnteprimaAsync(4);
        // Simula un riavvio a metà: due righe elaborate (e scritte), due no; nessun segno di vita da 10 minuti.
        App.WithDb(db =>
        {
            var righe = db.RigheAggiornamento.Where(r => r.AggiornamentoMassivoId == lotto).OrderBy(r => r.Id).ToList();
            foreach (var r in righe.Take(2)) r.ApplicataIl = DateTime.UtcNow.AddMinutes(-10);
            db.SaveChanges();
            db.Database.ExecuteSqlRaw("UPDATE AggiornamentiMassivi SET Stato = {0}, ApplicatoIl = {1} WHERE Id = {2}",
                (int)StatoAggiornamento.InApplicazione, DateTime.UtcNow.AddMinutes(-10), lotto);
            return 0;
        });

        var dettaglio = await c.GetJsonAsync($"/api/aggiornamenti-massivi/{lotto}");

        var testata = dettaglio.GetProperty("testata");
        Assert.Equal("Applicato", testata.GetProperty("stato").GetString());
        Assert.Equal(2, testata.GetProperty("modificate").GetInt32());
        Assert.Equal(2, testata.GetProperty("errori").GetInt32());
        App.WithDb(db =>
        {
            var errori = db.RigheAggiornamento.Where(r => r.AggiornamentoMassivoId == lotto && r.Esito == EsitoAggiornamento.Errore).ToList();
            Assert.Equal(2, errori.Count);
            Assert.All(errori, r => Assert.Contains("interrotta", r.Messaggio));
            return 0;
        });
        Assert.Equal(4, ids.Count);
    }

    [Fact]
    public async Task Ripristina_ConPiuBlocchi_RiportaTuttiIRecord()
    {
        var quanti = AggiornamentoMassivoService.RecordPerBlocco + 30;
        var (c, ids, lotto) = await AnteprimaAsync(quanti);
        await c.PostJsonAsync($"/api/aggiornamenti-massivi/{lotto}/applica", new { });

        var r = await c.PostJsonAsync($"/api/aggiornamenti-massivi/{lotto}/ripristina", new { });

        Assert.Equal("Ripristinato", r.GetProperty("testata").GetProperty("stato").GetString());
        App.WithDb(db =>
        {
            Assert.Equal(quanti, db.Aziende.Count(a => ids.Contains(a.Id) && a.Note == "originale"));
            Assert.Equal(quanti, db.RigheAggiornamento.Count(x => x.AggiornamentoMassivoId == lotto && x.Esito == EsitoAggiornamento.Ripristinato));
            return 0;
        });
    }

    [Fact]
    public async Task Ripristina_UnLottoInCorso_RifiutaIlRipristino()
    {
        var (c, _, lotto) = await AnteprimaAsync(2);
        await c.PostJsonAsync($"/api/aggiornamenti-massivi/{lotto}/applica", new { });
        App.WithDb(db => db.Database.ExecuteSqlRaw(
            "UPDATE AggiornamentiMassivi SET Stato = {0}, ApplicatoIl = {1} WHERE Id = {2}", (int)StatoAggiornamento.InApplicazione, DateTime.UtcNow, lotto));

        var risposta = await c.PostAsync($"/api/aggiornamenti-massivi/{lotto}/ripristina", new { });

        Assert.Equal(HttpStatusCode.Conflict, risposta.StatusCode);
    }
}
