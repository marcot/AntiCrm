using System.Text.Json;
using AntiCrm.Api.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Tests;

/// <summary>Job «Classifica tipo azienda» e accodamento automatico a ogni salvataggio.</summary>
public sealed class ClassificaTipoAziendaTests(WorkerApp app) : IClassFixture<WorkerApp>
{
    private const string Descrizione = "Produttore di software verticali on-premise e cloud";

    private static async Task<JsonElement> AttendiAsync(ApiClient c, int jobId, int secondi = 60)
    {
        for (var i = 0; i < secondi * 10; i++)
        {
            var j = await c.GetJsonAsync($"/api/jobs/{jobId}");
            if (j.GetProperty("job").GetProperty("stato").GetString() is "Completato" or "Fallito") return j;
            await Task.Delay(100);
        }
        throw new TimeoutException($"Job {jobId} non concluso in {secondi} s");
    }

    private int NuovaAzienda(string nome, string? descrizione, TipoAzienda? tipo = null) => app.WithDb(db =>
    {
        var a = new Azienda
        {
            RagioneSociale = $"{nome} {Guid.NewGuid():N}", CrmKey = Guid.NewGuid().ToString("N")[..12], TipoAzienda = tipo,
            QualificaId = db.Qualifiche.OrderBy(q => q.Id).Select(q => q.Id).First(),
            CustomFields = descrizione is null ? "{}" : JsonSerializer.Serialize(new Dictionary<string, string> { ["descrizione_servizi"] = descrizione }),
        };
        db.Aziende.Add(a);
        db.SaveChanges();
        return a.Id;
    });

    private TipoAzienda? TipoDi(int id) => app.WithDb(db => db.Aziende.AsNoTracking().Where(a => a.Id == id).Select(a => a.TipoAzienda).Single());

    private int ItemAutomatici(int aziendaId) => app.WithDb(db => db.JobItems
        .Count(i => i.EntitaId == aziendaId && i.Job!.Tipo == OrigineJob.TipoClassificaTipoAzienda && i.Job.Parametri == OrigineJob.ClassificaTipoAutomatico));

    // ---- Job lanciato a mano

    [Fact]
    public async Task Job_ClassificaEScriveIlTipoNelloStorico()
    {
        app.AttivaClassificaTipoAutomatico(false);
        var c = await app.ClientAsync();
        var id = NuovaAzienda("Software", Descrizione);

        var r = await c.PostJsonAsync("/api/jobs", new { tipo = "azienda.classifica-tipo", selezione = new { ids = new[] { id } } });
        var j = await AttendiAsync(c, r.GetProperty("job").GetProperty("id").GetInt32());

        Assert.Equal("Completato", j.GetProperty("job").GetProperty("stato").GetString());
        Assert.Equal(TipoAzienda.SoftwareHouse, TipoDi(id));
        var storico = (await c.GetJsonAsync($"/api/aziende/{id}/storico")).GetProperty("rows").EnumerateArray()
            .Where(x => x.GetProperty("campo").GetString() == "TipoAzienda").ToList();
        Assert.Contains(storico, x => x.GetProperty("valoreNuovo").GetString() == "SoftwareHouse");
    }

    [Fact]
    public async Task Job_SenzaSegnaliNonScriveNulla_EnonSovrascriveUnTipoEsistente()
    {
        app.AttivaClassificaTipoAutomatico(false);
        var c = await app.ClientAsync();
        var senzaDati = NuovaAzienda("Vuota", null);
        var giaClassificata = NuovaAzienda("Gia", Descrizione, TipoAzienda.Agenzia);

        var r = await c.PostJsonAsync("/api/jobs", new { tipo = "azienda.classifica-tipo", selezione = new { ids = new[] { senzaDati, giaClassificata } } });
        var j = await AttendiAsync(c, r.GetProperty("job").GetProperty("id").GetInt32());

        Assert.Equal(2, j.GetProperty("job").GetProperty("saltati").GetInt32());
        Assert.Null(TipoDi(senzaDati));
        Assert.Equal(TipoAzienda.Agenzia, TipoDi(giaClassificata));
    }

    [Fact]
    public async Task Catalogo_IlTipoEPianificabile()
    {
        var c = await app.ClientAsync();
        var tipi = (await c.GetJsonAsync("/api/arricchimenti/tipi")).EnumerateArray();
        var t = tipi.Single(x => x.GetProperty("tipo").GetString() == "azienda.classifica-tipo");
        Assert.True(t.GetProperty("pianificabile").GetBoolean());
        Assert.False(t.TryGetProperty("soloDialog", out var solo) && solo.GetBoolean());
    }

    // ---- Accodamento automatico a ogni salvataggio

    [Fact]
    public async Task SalvataggioSenzaTipo_AccodaIlJobAutomatico_ElOWorkerLoClassifica()
    {
        app.AttivaClassificaTipoAutomatico(true);
        var c = await app.ClientAsync();
        var id = NuovaAzienda("Auto", Descrizione);
        Assert.Equal(1, ItemAutomatici(id));

        for (var i = 0; i < 300 && TipoDi(id) is null; i++) await Task.Delay(100);
        Assert.Equal(TipoAzienda.SoftwareHouse, TipoDi(id));
        // Classificata: un nuovo salvataggio non accoda più nulla e non c'è alcun rientro.
        app.WithDb(db => { db.Aziende.Single(a => a.Id == id).Note = "aggiornata"; db.SaveChanges(); return 0; });
        Assert.Equal(1, ItemAutomatici(id));
        _ = c;
    }

    [Fact]
    public void SalvataggioConTipo_NonAccoda()
    {
        app.AttivaClassificaTipoAutomatico(true);
        var id = NuovaAzienda("ConTipo", Descrizione, TipoAzienda.Consulenza);
        Assert.Equal(0, ItemAutomatici(id));
    }

    [Fact]
    public void ModificaSenzaTipo_AccodaMaSenzaDuplicareUnItemInCoda()
    {
        // Il worker è attivo: per verificare il dedup si ferma il motore, così l'item resta in coda.
        app.WithDb(db => { db.Impostazioni.Add(new Impostazione { Chiave = "arricchimento.engine-attivo", Valore = "false" }); db.SaveChanges(); return 0; });
        try
        {
            app.AttivaClassificaTipoAutomatico(true);
            var id = NuovaAzienda("Dedup", null);
            Assert.Equal(1, ItemAutomatici(id));
            app.WithDb(db => { db.Aziende.Single(a => a.Id == id).Note = "uno"; db.SaveChanges(); return 0; });
            app.WithDb(db => { db.Aziende.Single(a => a.Id == id).Note = "due"; db.SaveChanges(); return 0; });
            Assert.Equal(1, ItemAutomatici(id));
        }
        finally
        {
            app.WithDb(db => { db.Impostazioni.RemoveRange(db.Impostazioni.Where(i => i.Chiave == "arricchimento.engine-attivo")); db.SaveChanges(); return 0; });
        }
    }

    [Fact]
    public void InterruttoreSpento_NonAccoda()
    {
        app.AttivaClassificaTipoAutomatico(false);
        var id = NuovaAzienda("Spento", Descrizione);
        Assert.Equal(0, ItemAutomatici(id));
    }

    [Fact]
    public async Task Impostazioni_L_interruttoreSiLeggeESiSalva()
    {
        var c = await app.ClientAsync();
        var cfg = await c.GetJsonAsync("/api/admin/arricchimenti");
        Assert.True(cfg.TryGetProperty("classificaTipoAutomatico", out var attuale) && attuale.ValueKind is JsonValueKind.True or JsonValueKind.False);
        var soglie = cfg.GetProperty("soglie");
        var limiti = cfg.GetProperty("limiti");
        try
        {
            var spento = await c.PutAsync("/api/admin/arricchimenti", new { soglie, limiti, classificaTipoAutomatico = false });
            Assert.Equal(System.Net.HttpStatusCode.NoContent, spento.StatusCode);
            Assert.False((await c.GetJsonAsync("/api/admin/arricchimenti")).GetProperty("classificaTipoAutomatico").GetBoolean());
            var acceso = await c.PutAsync("/api/admin/arricchimenti", new { soglie, limiti, classificaTipoAutomatico = true });
            Assert.Equal(System.Net.HttpStatusCode.NoContent, acceso.StatusCode);
            Assert.True((await c.GetJsonAsync("/api/admin/arricchimenti")).GetProperty("classificaTipoAutomatico").GetBoolean());
        }
        finally { app.AttivaClassificaTipoAutomatico(false); }
    }
}
