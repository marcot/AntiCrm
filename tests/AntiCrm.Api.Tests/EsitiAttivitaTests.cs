using System.Text.Json;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Arricchimento;

namespace AntiCrm.Api.Tests;

public class EsitiAttivitaTests(TestApp app) : ApiTest(app)
{
    [Fact]
    public async Task SchedaDelJob_ContaGliEsitiEFiltraLeRighe()
    {
        var c = await App.ClientAsync();
        var ids = new List<int>();
        for (var i = 0; i < 4; i++) ids.Add(await c.CreaAziendaAsync($"Esiti scheda {Guid.NewGuid():N}"));
        var creato = await c.PostJsonAsync("/api/jobs", new { tipo = "azienda.verifica-sito", selezione = new { ids } });
        var jobId = creato.GetProperty("job").GetProperty("id").GetInt32();
        App.WithDb(db =>
        {
            var items = db.JobItems.Where(i => i.JobId == jobId).OrderBy(i => i.Id).ToList();
            items[0].Stato = StatoItem.Completato;
            items[0].Esito = EsitiItem.Elaborato;
            items[0].Risultato = JsonSerializer.Serialize(new { riepilogo = "P.IVA confermata", livello = "info", esito = EsitiItem.Elaborato });
            items[1].Stato = StatoItem.Completato;
            items[1].Esito = EsitiItem.NonTrovato;
            items[1].Risultato = JsonSerializer.Serialize(new { riepilogo = "Nessuna pagina trovata", livello = "avviso", esito = EsitiItem.NonTrovato });
            items[2].Stato = StatoItem.Saltato;
            items[2].Esito = EsitiItem.PrerequisitoMancante;
            items[2].Errore = "Serve la Partita IVA";
            items[3].Stato = StatoItem.Completato;
            items[3].Esito = EsitiItem.NonTrovato;
            db.SaveChanges();
            return 0;
        });

        var dettaglio = await c.GetJsonAsync($"/api/jobs/{jobId}");
        var esiti = dettaglio.GetProperty("esiti").EnumerateArray().ToList();
        Assert.Equal(3, esiti.Count);
        var nonTrovato = esiti.Single(e => e.GetProperty("codice").GetString() == EsitiItem.NonTrovato);
        Assert.Equal(2, nonTrovato.GetProperty("numero").GetInt32());
        Assert.Equal("Non trovato", nonTrovato.GetProperty("etichetta").GetString());
        Assert.Equal("avviso", nonTrovato.GetProperty("livello").GetString());
        Assert.Equal(1, esiti.Single(e => e.GetProperty("codice").GetString() == EsitiItem.PrerequisitoMancante).GetProperty("numero").GetInt32());
        Assert.DoesNotContain(esiti, e => e.GetProperty("codice").GetString() is null);
        Assert.Equal("Non trovato", dettaglio.GetProperty("items").EnumerateArray().First(i => i.GetProperty("esito").GetString() == EsitiItem.NonTrovato).GetProperty("esitoEtichetta").GetString());

        var filtrato = await c.GetJsonAsync($"/api/jobs/{jobId}?esito={EsitiItem.NonTrovato}");
        Assert.Equal(2, filtrato.GetProperty("total").GetInt32());
        Assert.All(filtrato.GetProperty("items").EnumerateArray(), i => Assert.Equal(EsitiItem.NonTrovato, i.GetProperty("esito").GetString()));
        // Il riepilogo resta globale anche con il filtro attivo.
        Assert.Equal(3, filtrato.GetProperty("esiti").GetArrayLength());
    }

    [Fact]
    public async Task JobSuPiuRecord_MostraConteggiDegliEsitiNonUltimoErrore()
    {
        var c = await App.ClientAsync();
        var ids = new List<int>();
        for (var i = 0; i < 5; i++) ids.Add(await c.CreaAziendaAsync($"Esiti {Guid.NewGuid():N}"));
        var creato = await c.PostJsonAsync("/api/jobs", new { tipo = "azienda.verifica-sito", selezione = new { ids } });
        var jobId = creato.GetProperty("job").GetProperty("id").GetInt32();
        App.WithDb(db =>
        {
            var items = db.JobItems.Where(i => i.JobId == jobId).OrderBy(i => i.Id).ToList();
            items[0].Stato = StatoItem.Completato;
            items[0].Risultato = JsonSerializer.Serialize(new { riepilogo = "Sito verificato", livello = "info" });
            items[1].Stato = StatoItem.Fallito;
            items[1].Errore = "timeout individuale";
            items[2].Stato = StatoItem.Saltato;
            items[2].Errore = "Manca la partita IVA";
            items[3].Stato = StatoItem.Annullato;
            db.SaveChanges();
            return 0;
        });

        var job = (await c.GetJsonAsync("/api/jobs")).GetProperty("jobs").EnumerateArray().Single(j => j.GetProperty("id").GetInt32() == jobId);
        Assert.Equal("Completati: 1 · Non riusciti: 1 · Saltati: 1 · Annullati: 1", job.GetProperty("esito").GetString());
        Assert.Equal("errore", job.GetProperty("livello").GetString());
        var dettaglio = await c.GetJsonAsync($"/api/jobs/{jobId}");
        Assert.Contains(dettaglio.GetProperty("items").EnumerateArray(), i => i.GetProperty("errore").GetString() == "timeout individuale");
    }

    [Fact]
    public async Task JobSuUnRecord_ConservaIlRiepilogoIndividuale()
    {
        var c = await App.ClientAsync();
        var id = await c.CreaAziendaAsync($"Esito singolo {Guid.NewGuid():N}");
        var creato = await c.PostJsonAsync("/api/jobs", new { tipo = "azienda.verifica-sito", selezione = new { ids = new[] { id } } });
        var jobId = creato.GetProperty("job").GetProperty("id").GetInt32();
        App.WithDb(db =>
        {
            var item = db.JobItems.Single(i => i.JobId == jobId);
            item.Stato = StatoItem.Completato;
            item.FinitoIl = DateTime.UtcNow;
            item.Risultato = JsonSerializer.Serialize(new { riepilogo = "Sito verificato", livello = "info" });
            db.SaveChanges();
            return 0;
        });
        var job = (await c.GetJsonAsync("/api/jobs")).GetProperty("jobs").EnumerateArray().Single(j => j.GetProperty("id").GetInt32() == jobId);
        Assert.Equal("Sito verificato", job.GetProperty("esito").GetString());
    }

    [Fact]
    public async Task ListaAttivita_JobInCorsoPrima_DalPiuRecenteDentroOgniGruppo()
    {
        var c = await App.ClientAsync();
        var ids = App.WithDb(db =>
        {
            foreach (var esistente in db.Jobs) esistente.Stato = StatoJob.Completato;
            db.SaveChanges();

            var inCorsoVecchio = new Job
            {
                Tipo = "test.ok", Entita = EntitaTipo.Azienda, Stato = StatoJob.InCorso, Totale = 1,
                UtenteId = "system", CreatoIl = DateTime.UtcNow.AddMinutes(-3),
            };
            db.Jobs.Add(inCorsoVecchio);
            db.SaveChanges();
            var completatoNuovo = new Job
            {
                Tipo = "test.ok", Entita = EntitaTipo.Azienda, Stato = StatoJob.Completato, Totale = 1,
                UtenteId = "system", CreatoIl = DateTime.UtcNow,
            };
            var inCorsoNuovo = new Job
            {
                Tipo = "test.ok", Entita = EntitaTipo.Azienda, Stato = StatoJob.InCorso, Totale = 1,
                UtenteId = "system", CreatoIl = DateTime.UtcNow,
            };
            db.Jobs.AddRange(completatoNuovo, inCorsoNuovo);
            db.SaveChanges();
            return new { Vecchio = inCorsoVecchio.Id, Nuovo = inCorsoNuovo.Id, Completato = completatoNuovo.Id };
        });

        var righe = (await c.GetJsonAsync("/api/jobs")).GetProperty("jobs").EnumerateArray().ToList();
        Assert.Equal(ids.Nuovo, righe[0].GetProperty("id").GetInt32());
        Assert.Equal(ids.Vecchio, righe[1].GetProperty("id").GetInt32());
        Assert.Equal("InCorso", righe[0].GetProperty("stato").GetString());
        Assert.Equal("InCorso", righe[1].GetProperty("stato").GetString());
        Assert.True(righe.FindIndex(j => j.GetProperty("id").GetInt32() == ids.Completato) > 1);
    }

    [Fact]
    public async Task ListaAttivita_Pagina50RigheDalPiuRecente()
    {
        var c = await App.ClientAsync();
        var ids = App.WithDb(db =>
        {
            foreach (var esistente in db.Jobs) esistente.Stato = StatoJob.Completato;
            db.SaveChanges();
            var nuovi = Enumerable.Range(0, 51).Select(_ => new Job
            {
                Tipo = "test.ok", Entita = EntitaTipo.Azienda, Stato = StatoJob.Completato, Totale = 1,
                UtenteId = "system", CreatoIl = DateTime.UtcNow,
            }).ToList();
            db.Jobs.AddRange(nuovi);
            db.SaveChanges();
            return nuovi.Select(j => j.Id).ToList();
        });

        var prima = await c.GetJsonAsync("/api/jobs");
        var totale = prima.GetProperty("total").GetInt32();
        var righe = prima.GetProperty("jobs").EnumerateArray().ToList();
        Assert.True(totale >= 51);
        Assert.Equal(50, righe.Count);
        // Dal più recente: in prima pagina il job appena inserito con l'id più alto.
        Assert.Equal(ids.Max(), righe[0].GetProperty("id").GetInt32());

        var seconda = await c.GetJsonAsync("/api/jobs?page=2");
        var altre = seconda.GetProperty("jobs").EnumerateArray().ToList();
        Assert.Equal(totale - 50, altre.Count);
        Assert.True(altre.Count >= 1);
        Assert.All(altre, j => Assert.True(j.GetProperty("id").GetInt32() < righe.Min(x => x.GetProperty("id").GetInt32())));
    }
}
