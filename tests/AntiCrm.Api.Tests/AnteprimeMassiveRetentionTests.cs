using AntiCrm.Api.Features.AggiornamentiMassivi;

namespace AntiCrm.Api.Tests;

public class AnteprimeMassiveRetentionTests(TestApp app) : ApiTest(app)
{
    private const string Anteprima = "/api/aggiornamenti-massivi/anteprima";
    private const string Conservazione = "/api/admin/aggiornamenti-massivi/conservazione";

    private static string Unico() => Guid.NewGuid().ToString("N")[..8];

    private static object Richiesta(int id) =>
        new { entita = "azienda", selezione = new { ids = new[] { id } }, assegnazioni = new[] { new { campo = "note", modo = "costante", valore = "nuova" } } };

    private static async Task<int> CreaAnteprimaAsync(ApiClient c, int aziendaId)
    {
        var r = await c.PostJsonAsync(Anteprima, Richiesta(aziendaId));
        return r.GetProperty("testata").GetProperty("id").GetInt32();
    }

    private void DataIndietro(int lotto, DateTime quando) =>
        App.WithDb(db =>
        {
            foreach (var l in db.AggiornamentiMassivi.Where(x => x.Id == lotto).ToList())
            {
                l.CreatoIl = quando;
                l.ApplicatoIl = quando;
            }
            db.SaveChanges();
            return 0;
        });

    private void Pulisci() =>
        App.WithDb(db => AnteprimeMassiveRetention.PulisciAsync(db, DateTime.UtcNow, CancellationToken.None).GetAwaiter().GetResult());

    private bool Esiste(int lotto) => App.WithDb(db => db.AggiornamentiMassivi.Any(x => x.Id == lotto));

    [Fact]
    public async Task Pulizia_AnteprimeENonApplicate_ConservazioneDeiLottiApplicatiConfigurabile()
    {
        var c = await App.ClientAsync();
        var id = await c.CreaAziendaAsync($"Ret {Unico()}", new() { ["note"] = "originale" });

        var vecchia = await CreaAnteprimaAsync(c, id);
        var recente = await CreaAnteprimaAsync(c, id);
        var applicata = await CreaAnteprimaAsync(c, id);
        await c.PostJsonAsync($"/api/aggiornamenti-massivi/{applicata}/applica", new { });

        // Anteprima non applicata oltre 90 giorni: eliminata con le sue righe.
        DataIndietro(vecchia, DateTime.UtcNow.AddDays(-91));
        // Lotto applicato da 40 giorni: con il predefinito di 90 giorni resta.
        DataIndietro(applicata, DateTime.UtcNow.AddDays(-40));
        Pulisci();
        Assert.False(Esiste(vecchia), "L'anteprima non applicata oltre 90 giorni deve essere eliminata");
        Assert.False(App.WithDb(db => db.RigheAggiornamento.Any(x => x.AggiornamentoMassivoId == vecchia)));
        Assert.True(Esiste(recente), "Un'anteprima recente resta");
        Assert.True(Esiste(applicata), "Un lotto applicato da 40 giorni resta con il predefinito di 90");

        // L'Admin riduce la conservazione a 30 giorni: il lotto da 40 giorni esce.
        var letta = await c.GetJsonAsync(Conservazione);
        Assert.Equal(90, letta.GetProperty("giorniApplicati").GetInt32());
        await ApiClient.Ok(await c.PutAsync(Conservazione, new { giorniApplicati = 30 }));
        Pulisci();
        Assert.False(Esiste(applicata), "Con 30 giorni il lotto applicato da 40 giorni deve essere eliminato");

        // Valori fuori intervallo rifiutati.
        var r = await c.PutAsync(Conservazione, new { giorniApplicati = 0 });
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, r.StatusCode);
    }
}
