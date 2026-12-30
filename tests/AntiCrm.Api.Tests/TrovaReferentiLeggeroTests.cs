using System.Text.Json;
using AntiCrm.Api.Features.Arricchimento;

namespace AntiCrm.Api.Tests;

/// <summary>
/// «Trova referenti Light»: fino a 3 persone nei Ruoli cercati, poche richieste LinkedIn, profili letti solo
/// per i candidati da importare che l'headline non conferma. Reti finte di <see cref="FunzioniApp"/>.
/// </summary>
public class TrovaReferentiLeggeroTests(FunzioniApp app) : IClassFixture<FunzioniApp>
{
    private static async Task<List<JsonElement>> ContattiAsync(ApiClient c, int az) =>
        (await c.GetJsonAsync($"/api/aziende/{az}")).GetProperty("contatti").EnumerateArray().ToList();

    private string Riepilogo(JsonElement job) =>
        JsonDocument.Parse(app.WithDb(db => db.JobItems.Single(i => i.JobId == job.GetProperty("id").GetInt32()).Risultato)!)
            .RootElement.GetProperty("riepilogo").GetString()!;

    [Fact]
    public async Task Dalla_ricerca_mirata_importa_chi_ha_l_azienda_nell_headline_senza_leggere_profili()
    {
        var c = await app.ClientAsync();
        // La ragione sociale non è quella di LinkedIn: l'headline cita «Acme Funzioni», il nome della pagina aziendale.
        var az = await c.CreaAziendaAsync($"Acme Leggero {Guid.NewGuid():N}", new()
        {
            ["linkedInAzienda"] = "https://www.linkedin.com/company/acme-funzioni/",
        });

        var job = await ArricchimentiFunzioniTests.EseguiAsync(c, TrovaReferentiLeggero.TipoJob, az);
        ArricchimentiFunzioniTests.CompletatoSenzaErrori(job);

        var contatto = Assert.Single(await ContattiAsync(c, az));
        Assert.Equal("Mario", contatto.GetProperty("nome").GetString());
        Assert.True(contatto.GetProperty("principale").GetBoolean());
        // Il web dei test non dà profili: una sola ricerca LinkedIn, la mirata, e nessun profilo letto.
        var riepilogo = Riepilogo(job);
        Assert.Contains("1 ricerche LinkedIn, 0 profili letti", riepilogo);
    }

    [Fact]
    public async Task Dal_web_importa_solo_chi_il_profilo_conferma_entro_il_tetto_di_letture()
    {
        var c = await app.ClientAsync();
        // Il SearXNG finto: per «acme web» risponde con due CEO (vedi FetcherFunzioni).
        await ApiClient.Ok(await c.PutAsync("/api/admin/impostazioni", new { searxngUrl = FunzioniApp.Searxng }));
        var az = await c.CreaAziendaAsync($"Acme Web {Guid.NewGuid():N}", new()
        {
            ["linkedInAzienda"] = "https://www.linkedin.com/company/acme-web/",
        });

        var job = await ArricchimentiFunzioniTests.EseguiAsync(c, TrovaReferentiLeggero.TipoJob, az);
        ArricchimentiFunzioniTests.CompletatoSenzaErrori(job);

        // Candidati: Mario Rossi (ricerca LinkedIn, headline di un'altra azienda), poi i due CEO trovati sul web. Si leggono
        // tutti e tre i profili, il tetto: Mario Rossi lavora altrove, Mario Fantasma ha il profilo illeggibile, Sara Web è
        // confermata e diventa la principale.
        var contatti = await ContattiAsync(c, az);
        var sara = Assert.Single(contatti);
        Assert.Equal("Sara", sara.GetProperty("nome").GetString());
        Assert.True(sara.GetProperty("principale").GetBoolean());
        var riepilogo = Riepilogo(job);
        Assert.Contains($"{TrovaReferentiLeggero.LettureProfiloMassime} profili letti", riepilogo);
        Assert.Contains("2 esclusi", riepilogo);
    }

    [Fact]
    public async Task Senza_l_id_linkedin_l_esito_non_e_non_trovato_e_l_anomalia_dice_perche()
    {
        var c = await app.ClientAsync();
        var az = await c.CreaAziendaAsync($"Acme Redirect {Guid.NewGuid():N}", new()
        {
            ["linkedInAzienda"] = "https://www.linkedin.com/company/acme-redirect/",
        });

        var job = await ArricchimentiFunzioniTests.EseguiAsync(c, TrovaReferentiLeggero.TipoJob, az);
        ArricchimentiFunzioniTests.CompletatoSenzaErrori(job);

        var item = JsonDocument.Parse(app.WithDb(db => db.JobItems.Single(i => i.JobId == job.GetProperty("id").GetInt32()).Risultato)!).RootElement;
        // La ricerca è stata solo sul web: «non trovato» non sarebbe vero. L'esito è riprovabile e dice il perché.
        Assert.Equal("ricerca-non-disponibile", item.GetProperty("esito").GetString());
        Assert.Contains("cookie li_at", item.GetProperty("anomalia").GetString());
    }

    [Fact]
    public async Task Importa_il_ceo_quando_l_headline_mostra_solo_il_marchio()
    {
        var c = await app.ClientAsync();
        var az = await c.CreaAziendaAsync($"Quadrata Caso Light {Guid.NewGuid():N}", new()
        {
            ["linkedInAzienda"] = "https://www.linkedin.com/company/quadrata/",
        });

        var job = await ArricchimentiFunzioniTests.EseguiAsync(c, TrovaReferentiLeggero.TipoJob, az);
        ArricchimentiFunzioniTests.CompletatoSenzaErrori(job);

        var dimitri = Assert.Single(await ContattiAsync(c, az));
        Assert.Equal("Dimitri", dimitri.GetProperty("nome").GetString());
        Assert.Equal("Interim Chief Executive Officer", dimitri.GetProperty("ruolo").GetString());
        Assert.Equal("CEO, fondatore, proprietario", dimitri.GetProperty("ruoloCercato").GetString());
        Assert.True(dimitri.GetProperty("principale").GetBoolean());
        Assert.Contains("1 profili letti", Riepilogo(job));
    }

    [Fact]
    public async Task Non_duplica_i_referenti_gia_presenti_e_non_ne_legge_il_profilo()
    {
        var c = await app.ClientAsync();
        var az = await c.CreaAziendaAsync($"Acme Leggero {Guid.NewGuid():N}", new()
        {
            ["linkedInAzienda"] = "https://www.linkedin.com/company/acme-funzioni/",
        });
        await c.CreaContattoAsync(az, "Mario Rossi", new() { ["ruolo"] = "Direttore Commerciale", ["linkedIn"] = "https://www.linkedin.com/in/mario-rossi-123/" });

        var job = await ArricchimentiFunzioniTests.EseguiAsync(c, TrovaReferentiLeggero.TipoJob, az);
        ArricchimentiFunzioniTests.CompletatoSenzaErrori(job);

        // Mario, l'unico della mirata, c'è già: si legge una pagina della generica, che porta Anna e Paola nei Ruoli cercati
        // con l'azienda nell'headline. Luca e Jonathan non hanno un ruolo cercato. Nessun profilo letto, due ricerche.
        var nomi = (await ContattiAsync(c, az)).Select(x => x.GetProperty("nome").GetString()).Order().ToList();
        Assert.Equal(["Anna", "Mario", "Paola"], nomi);
        Assert.Contains("2 ricerche LinkedIn, 0 profili letti", Riepilogo(job));
    }

    [Fact]
    public async Task E_pianificabile()
    {
        var c = await app.ClientAsync();
        var tipo = (await c.GetJsonAsync("/api/arricchimenti/tipi")).EnumerateArray()
            .Single(x => x.GetProperty("tipo").GetString() == TrovaReferentiLeggero.TipoJob);
        Assert.True(tipo.GetProperty("pianificabile").GetBoolean());
        Assert.Equal("Trova referenti Light", tipo.GetProperty("nome").GetString());
    }
}
