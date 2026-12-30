using System.Text.Json;
using AntiCrm.Api.Domain;

namespace AntiCrm.Api.Tests;

public class FeedTests(TestApp app) : ApiTest(app)
{
    [Fact]
    public async Task NessunaPianificazioneDiTracciamentoFeedSiCreaAutomaticamente()
    {
        // La pianificazione del tracciamento impieghi la crea l'Admin dalla Programmazione attività: l'avvio non
        // deve creare né attivare nulla da solo.
        var client = await App.ClientAsync();
        var pianificazioni = await client.GetJsonAsync("/api/pianificazioni");
        Assert.DoesNotContain(pianificazioni.EnumerateArray(), x => x.GetProperty("tipo").GetString() == "linkedin.traccia-impiego");
    }

    [Fact]
    public async Task Feed_PubblicaEventiPersistentiEStatistichePerDimensione()
    {
        var client = await App.ClientAsync();
        var aziendaId = await client.CreaAziendaAsync($"Feed {Guid.NewGuid():N}", new Dictionary<string, string?>
        {
            ["paese"] = "IT",
            ["settore"] = "Software",
        });
        var contattoId = await client.CreaContattoAsync(aziendaId, "Ada Lovelace");
        var rilevato = DateTime.UtcNow.AddDays(-2);
        var qualificaId = App.WithDb(db => db.Aziende.Single(a => a.Id == aziendaId).QualificaId);

        App.WithDb(db =>
        {
            db.EventiFeed.AddRange(
                new EventoFeed
                {
                    Tipo = TipiEventoFeed.CambioRuolo, Entita = EntitaTipo.Contatto, EntitaId = contattoId,
                    AziendaId = aziendaId, Stato = StatiEventoFeed.Confermato, Confidenza = 95,
                    ValoreVecchio = "Developer", ValoreNuovo = "Principal Developer", RilevatoIl = rilevato,
                    ChiaveDedup = Guid.NewGuid().ToString("N"), Paese = "IT", Settore = "Software", QualificaId = qualificaId,
                },
                new EventoFeed
                {
                    Tipo = TipiEventoFeed.EntratoInAzienda, Entita = EntitaTipo.Contatto, EntitaId = contattoId,
                    AziendaId = aziendaId, Stato = StatiEventoFeed.Informativo, Confidenza = 90,
                    ValoreNuovo = "Software", RilevatoIl = rilevato.AddHours(1),
                    ChiaveDedup = Guid.NewGuid().ToString("N"), Paese = "IT", Settore = "Software", QualificaId = qualificaId,
                });
            db.SnapshotImpieghi.Add(new SnapshotImpiegoLinkedIn
            {
                ContattoId = contattoId, Azienda = "Azienda precedente", Hash = "baseline",
                Stato = StatiImpiego.Confermato, OsservatoIl = rilevato.AddDays(-10),
            });
            db.SaveChanges();
            return 0;
        });

        var feed = await client.GetJsonAsync($"/api/feed?aziendaId={aziendaId}&pageSize=10");
        Assert.Equal(2, feed.GetProperty("total").GetInt32());
        Assert.Equal("Ada Lovelace", feed.GetProperty("rows")[0].GetProperty("contatto").GetString());
        Assert.Equal("IT", feed.GetProperty("rows")[0].GetProperty("azienda").GetProperty("paese").GetString());

        var statistiche = await client.GetJsonAsync($"/api/feed/statistiche?da={Uri.EscapeDataString(DateTime.UtcNow.AddDays(-3).ToString("O"))}&a={Uri.EscapeDataString(DateTime.UtcNow.ToString("O"))}&raggruppa=paese");
        var riga = statistiche.GetProperty("righe").EnumerateArray().Single();
        Assert.Equal("IT", riga.GetProperty("paese").GetString());
        Assert.Equal(1, riga.GetProperty("ingressi").GetInt32());
        Assert.Equal(1, riga.GetProperty("cambiRuolo").GetInt32());
        Assert.Equal(1, riga.GetProperty("stockIniziale").GetInt32());
    }
}
