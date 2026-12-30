using System.Text.Json;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Arricchimento;
using AntiCrm.Enrichment.LinkedIn;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Tests;

/// <summary>
/// «Rivaluta Contatto Principale»: riassegna il principale secondo l'ordine dei Ruoli cercati fra i Contatti attivi e,
/// se cambia, porta la Qualifica a «Da rivalutare» solo dalle Qualifiche iniziali. Con l'ordine predefinito
/// «Partnership Manager» (Partnership e alleanze) ha priorità migliore di «CEO»; «Sviluppatore» non è fra i Ruoli.
/// </summary>
public class RivalutaContattoPrincipaleTests(FunzioniApp app) : IClassFixture<FunzioniApp>
{
    /// <summary>App con il worker attivo (e le reti esterne finte): i job girano davvero.</summary>
    private FunzioniApp App { get; } = app;
    private const string Tipo = RivalutaContattoPrincipale.TipoJob;

    private async Task<(ApiClient C, int Azienda, Dictionary<string, int> Contatti)> PreparaAsync(string qualifica,
        string? principale, params (string Nome, string Ruolo)[] contatti)
    {
        var c = await App.ClientAsync();
        var azienda = await c.CreaAziendaAsync($"Rivaluta {Guid.NewGuid():N}");
        var ids = new Dictionary<string, int>();
        foreach (var (nome, ruolo) in contatti)
            ids[nome] = await c.CreaContattoAsync(azienda, nome, new() { ["ruolo"] = ruolo });
        // Il primo Contatto creato diventa principale da solo: lo stato di partenza si fissa sul database.
        App.WithDb(db =>
        {
            foreach (var x in db.Contatti.Where(x => x.AziendaId == azienda)) x.Principale = principale is not null && x.Id == ids[principale];
            db.Aziende.Single(a => a.Id == azienda).QualificaId = db.Qualifiche.Single(q => q.Nome == qualifica).Id;
            return db.SaveChanges();
        });
        return (c, azienda, ids);
    }

    private int? Principale(int azienda) => App.WithDb(db =>
        db.Contatti.AsNoTracking().Where(x => x.AziendaId == azienda && x.Principale).Select(x => (int?)x.Id).SingleOrDefault());

    private string? Qualifica(int azienda) => App.WithDb(db =>
        db.Aziende.AsNoTracking().Where(a => a.Id == azienda).Select(a => a.Qualifica!.Nome).Single());

    private static async Task<JsonElement> ItemAsync(ApiClient c, JsonElement job) =>
        (await c.GetJsonAsync($"/api/jobs/{job.GetProperty("id").GetInt32()}")).GetProperty("items")[0];

    [Fact]
    public void LaQualificaDaRivalutare_ECreataDalSeed()
    {
        var q = App.WithDb(db => db.Qualifiche.AsNoTracking().SingleOrDefault(x => x.Nome == Domain.Qualifica.DaRivalutare));
        Assert.NotNull(q);
        Assert.True(q.Attiva);
    }

    [Fact]
    public async Task PrincipalePeggiore_VieneSostituito_ELaQualificaPassaADaRivalutare()
    {
        var (c, az, id) = await PreparaAsync(Domain.Qualifica.DaValutare, "Carla CEO",
            ("Carla CEO", "CEO"), ("Paolo Partner", "Partnership Manager"));

        var job = await ArricchimentiFunzioniTests.EseguiAsync(c, Tipo, az);

        ArricchimentiFunzioniTests.CompletatoSenzaErrori(job);
        Assert.Equal(id["Paolo Partner"], Principale(az));
        Assert.Equal(Domain.Qualifica.DaRivalutare, Qualifica(az));
        var item = await ItemAsync(c, job);
        Assert.Equal(EsitiItem.Elaborato, item.GetProperty("esito").GetString());
        Assert.Contains("Carla CEO → Paolo Partner", item.GetProperty("riepilogo").GetString());
        // Il cambio di Qualifica passa dallo Storico come ogni modifica dell'Azienda.
        Assert.True(App.WithDb(db => db.Storico.Any(s => s.Entita == nameof(Azienda) && s.EntitaId == az
            && s.Campo == "Qualifica" && s.ValoreNuovo == Domain.Qualifica.DaRivalutare)));
    }

    [Fact]
    public async Task QualificaNonRivalutabile_IlPrincipaleCambiaMaLaQualificaResta()
    {
        var (c, az, id) = await PreparaAsync("Già in contatto", "Carla CEO",
            ("Carla CEO", "CEO"), ("Paolo Partner", "Partnership Manager"));

        var job = await ArricchimentiFunzioniTests.EseguiAsync(c, Tipo, az);

        ArricchimentiFunzioniTests.CompletatoSenzaErrori(job);
        Assert.Equal(id["Paolo Partner"], Principale(az));
        Assert.Equal("Già in contatto", Qualifica(az));
        Assert.Contains("Qualifica invariata", (await ItemAsync(c, job)).GetProperty("riepilogo").GetString());
    }

    [Fact]
    public async Task SenzaPrincipale_AssegnaIlMigliore_ELaQualificaPassaADaRivalutare()
    {
        var (c, az, id) = await PreparaAsync(Domain.Qualifica.ContattatoViaEmail, null,
            ("Carla CEO", "CEO"), ("Paolo Partner", "Partnership Manager"));

        var job = await ArricchimentiFunzioniTests.EseguiAsync(c, Tipo, az);

        ArricchimentiFunzioniTests.CompletatoSenzaErrori(job);
        Assert.Equal(id["Paolo Partner"], Principale(az));
        Assert.Equal(Domain.Qualifica.DaRivalutare, Qualifica(az));
    }

    [Fact]
    public async Task UnSoloContattoAttivo_SiSalta()
    {
        var (c, az, id) = await PreparaAsync(Domain.Qualifica.DaValutare, "Carla CEO",
            ("Carla CEO", "CEO"), ("Paolo Partner", "Partnership Manager"));
        App.WithDb(db => { db.Contatti.Single(x => x.Id == id["Paolo Partner"]).Attivo = false; return db.SaveChanges(); });

        var job = await ArricchimentiFunzioniTests.EseguiAsync(c, Tipo, az);

        Assert.Equal(1, job.GetProperty("saltati").GetInt32());
        Assert.Equal(EsitiItem.NessunaModifica, (await ItemAsync(c, job)).GetProperty("esito").GetString());
        Assert.Equal(id["Carla CEO"], Principale(az));
        Assert.Equal(Domain.Qualifica.DaValutare, Qualifica(az));
    }

    [Fact]
    public async Task IlMiglioreUscitoDallAzienda_NonVieneScelto()
    {
        var (c, az, id) = await PreparaAsync(Domain.Qualifica.DaValutare, "Sara Sviluppo",
            ("Sara Sviluppo", "Sviluppatore"), ("Carla CEO", "CEO"), ("Paolo Partner", "Partnership Manager"));
        App.WithDb(db => { db.Contatti.Single(x => x.Id == id["Paolo Partner"]).StatoImpiego = StatiImpiego.Cambiato; return db.SaveChanges(); });

        var job = await ArricchimentiFunzioniTests.EseguiAsync(c, Tipo, az);

        ArricchimentiFunzioniTests.CompletatoSenzaErrori(job);
        Assert.Equal(id["Carla CEO"], Principale(az));
    }

    [Fact]
    public async Task ParitaDiPriorita_IlPrincipaleResta()
    {
        var (c, az, id) = await PreparaAsync(Domain.Qualifica.DaValutare, "Zeno CEO",
            ("Zeno CEO", "CEO"), ("Anna Founder", "Founder"));

        var job = await ArricchimentiFunzioniTests.EseguiAsync(c, Tipo, az);

        Assert.Equal(EsitiItem.GiaAggiornato, (await ItemAsync(c, job)).GetProperty("esito").GetString());
        Assert.Equal(id["Zeno CEO"], Principale(az));
        Assert.Equal(Domain.Qualifica.DaValutare, Qualifica(az));
    }

    [Fact]
    public async Task UnNuovoOrdineDeiRuoli_CambiaIlPrincipale()
    {
        var (c, az, id) = await PreparaAsync(Domain.Qualifica.DaValutare, "Paolo Partner",
            ("Carla CEO", "CEO"), ("Paolo Partner", "Partnership Manager"));
        var ceo = People.CategorieRuoliDescrizioni[People.CategoriaDi("CEO")!.Value].Nome;
        var ordine = People.CategorieRuoliDescrizioni.Select(x => x.Nome).OrderBy(n => n == ceo ? 0 : 1).ToList();
        try
        {
            await ApiClient.Ok(await c.PutAsync("/api/admin/ruoli", new { ordine }));

            var job = await ArricchimentiFunzioniTests.EseguiAsync(c, Tipo, az);

            ArricchimentiFunzioniTests.CompletatoSenzaErrori(job);
            Assert.Equal(id["Carla CEO"], Principale(az));
            Assert.Equal(Domain.Qualifica.DaRivalutare, Qualifica(az));
        }
        finally
        {
            await ApiClient.Ok(await c.PutAsync("/api/admin/ruoli", new { ordine = People.CategorieRuoliDescrizioni.Select(x => x.Nome).ToList() }));
        }
    }
}
