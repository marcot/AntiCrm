using System.Net;
using AntiCrm.Api.Domain;

namespace AntiCrm.Api.Tests;

/// <summary>«Esegui ora»: anticipa gli item rimandati di un job attivo. Il worker è spento, così gli item restano dove li mette il test.</summary>
public sealed class JobEseguiOraTests(TestApp app) : IClassFixture<TestApp>
{
    private (int JobId, long RimandatoId, long ProntoId) JobConItemRimandato(DateTime prossimoTentativo) => app.WithDb(db =>
    {
        var userId = db.Users.Single(x => x.Email == TestApp.AdminEmail).Id;
        var job = new Job
        {
            Tipo = OrigineJob.TipoMonitorConsegnaOutlook, Entita = EntitaTipo.Contatto, Stato = StatoJob.InCorso, Totale = 2,
            UtenteId = userId, CreatoIl = DateTime.UtcNow, AvviatoIl = DateTime.UtcNow,
        };
        db.Jobs.Add(job);
        db.SaveChanges();
        var rimandato = new JobItem { JobId = job.Id, EntitaId = 1, Stato = StatoItem.InCoda, ProssimoTentativo = prossimoTentativo };
        var finito = new JobItem { JobId = job.Id, EntitaId = 2, Stato = StatoItem.Completato, FinitoIl = DateTime.UtcNow };
        db.JobItems.AddRange(rimandato, finito);
        db.SaveChanges();
        return (job.Id, rimandato.Id, finito.Id);
    });

    [Fact]
    public async Task esegui_ora_anticipa_gli_item_rimandati_e_poi_non_ha_piu_nulla_da_anticipare()
    {
        var c = await app.ClientAsync();
        var quando = DateTime.UtcNow.AddMinutes(12);
        var (jobId, rimandatoId, _) = JobConItemRimandato(quando);

        var dettaglio = await c.GetJsonAsync($"/api/jobs/{jobId}");
        var inAttesa = dettaglio.GetProperty("job").GetProperty("inAttesaFino").GetDateTime();
        Assert.True(Math.Abs((inAttesa - quando).TotalSeconds) < 1);
        var elenco = await c.GetJsonAsync("/api/jobs?stato=attivi");
        var nellElenco = elenco.GetProperty("jobs").EnumerateArray().Single(j => j.GetProperty("id").GetInt32() == jobId);
        Assert.NotEqual(System.Text.Json.JsonValueKind.Null, nellElenco.GetProperty("inAttesaFino").ValueKind);

        Assert.Equal(HttpStatusCode.OK, (await c.PostAsync($"/api/jobs/{jobId}/esegui-ora", new { })).StatusCode);

        Assert.Null(app.WithDb(db => db.JobItems.Single(i => i.Id == rimandatoId).ProssimoTentativo));
        var dopo = await c.GetJsonAsync($"/api/jobs/{jobId}");
        Assert.Equal(System.Text.Json.JsonValueKind.Null, dopo.GetProperty("job").GetProperty("inAttesaFino").ValueKind);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsync($"/api/jobs/{jobId}/esegui-ora", new { })).StatusCode);
    }

    [Fact]
    public async Task esegui_ora_non_vale_per_un_job_in_pausa()
    {
        var c = await app.ClientAsync();
        var (jobId, rimandatoId, _) = JobConItemRimandato(DateTime.UtcNow.AddMinutes(5));
        app.WithDb(db => { db.Jobs.Single(j => j.Id == jobId).Stato = StatoJob.InPausa; return db.SaveChanges(); });

        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsync($"/api/jobs/{jobId}/esegui-ora", new { })).StatusCode);
        Assert.NotNull(app.WithDb(db => db.JobItems.Single(i => i.Id == rimandatoId).ProssimoTentativo));
    }
}
