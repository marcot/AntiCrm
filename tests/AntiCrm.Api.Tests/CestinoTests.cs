using System.Net;
using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Features.Admin;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

/// <summary>Cestino di oggetti e campi: eliminazione soft, ripristino e purge dopo 15 giorni.</summary>
public class CestinoTests(TestApp app) : ApiTest(app)
{
    private static async Task<(string Codice, int Id)> OggettoConRecordAsync(ApiClient c)
    {
        var codice = "ce_" + Guid.NewGuid().ToString("N")[..10];
        await c.PostJsonAsync("/api/admin/oggetti", new { name = codice, nome = "Pratica", plurale = "Pratiche", attivo = true });
        var id = (await c.GetJsonAsync("/api/admin/oggetti")).EnumerateArray().Single(x => x.GetProperty("name").GetString() == codice).GetProperty("id").GetInt32();
        await c.PostJsonAsync($"/api/admin/oggetti/{id}/campi", new
        {
            name = "nota", etichetta = "Nota", tipo = "Testo", opzioni = (string[]?)null, obbligatorio = false, ordine = 10,
            attivo = true, visibileInLista = true, unico = false, @default = (string?)null,
        });
        await c.PostJsonAsync($"/api/oggetti/{id}/records", new { campi = new { nome = "Alfa", nota = "importante" } });
        return (codice, id);
    }

    private static async Task<JsonElement> CestinoAsync(ApiClient c) => await c.GetJsonAsync("/api/admin/object-manager/cestino");

    private static bool NelCestino(JsonElement cestino, string tipo, string name) =>
        cestino.EnumerateArray().Any(v => v.GetProperty("tipo").GetString() == tipo && v.GetProperty("name").GetString() == name);

    [Fact]
    public async Task EliminaOggetto_VaNelCestinoEConservaITuoiRecord()
    {
        var c = await App.ClientAsync();
        var (codice, id) = await OggettoConRecordAsync(c);
        var r = await c.Http.DeleteAsync($"/api/admin/object-manager/oggetti/{codice}?conferma={codice}");
        Assert.Equal(HttpStatusCode.NoContent, r.StatusCode);

        var voce = (await CestinoAsync(c)).EnumerateArray().Single(v => v.GetProperty("name").GetString() == codice);
        Assert.Equal("oggetto", voce.GetProperty("tipo").GetString());
        Assert.Equal(1, voce.GetProperty("record").GetInt32());
        Assert.True(voce.GetProperty("scadeIl").GetDateTime() > DateTime.UtcNow.AddDays(14));
        var attivi = await c.GetJsonAsync("/api/admin/object-manager/oggetti");
        Assert.DoesNotContain(attivi.EnumerateArray(), x => x.GetProperty("name").GetString() == codice);
        Assert.Equal(1, App.WithDb(db => db.RecordOggetto.IgnoreQueryFilters().Count(x => x.OggettoCustomId == id)));
    }

    [Fact]
    public async Task RipristinaOggetto_RiportaOggettoCampiERecord()
    {
        var c = await App.ClientAsync();
        var (codice, id) = await OggettoConRecordAsync(c);
        await c.Http.DeleteAsync($"/api/admin/object-manager/oggetti/{codice}?conferma={codice}");

        var r = await c.PostAsync($"/api/admin/object-manager/cestino/oggetti/{id}/ripristina", new { });
        Assert.Equal(HttpStatusCode.NoContent, r.StatusCode);
        var attivi = await c.GetJsonAsync("/api/admin/object-manager/oggetti");
        Assert.Contains(attivi.EnumerateArray(), x => x.GetProperty("name").GetString() == codice);
        var campi = await c.GetJsonAsync($"/api/admin/object-manager/oggetti/{codice}/campi");
        Assert.Contains(campi.EnumerateArray(), x => x.GetProperty("name").GetString() == "nota");
        Assert.False(NelCestino(await CestinoAsync(c), "oggetto", codice));
    }

    [Fact]
    public async Task RipristinaOggetto_ConNomeGiaUsato_RispondeConflitto()
    {
        var c = await App.ClientAsync();
        var (codice, id) = await OggettoConRecordAsync(c);
        await c.Http.DeleteAsync($"/api/admin/object-manager/oggetti/{codice}?conferma={codice}");
        // Il Developer Name è libero: se viene riusato, il vecchio oggetto non si può più ripristinare.
        await c.PostJsonAsync("/api/admin/oggetti", new { name = codice, nome = "Nuova", plurale = "Nuove", attivo = true });

        var r = await c.PostAsync($"/api/admin/object-manager/cestino/oggetti/{id}/ripristina", new { });
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }

    [Fact]
    public async Task EliminaCampoStandard_VaNelCestinoERipristinaConIlValore()
    {
        var c = await App.ClientAsync();
        var nome = "tmp_" + Guid.NewGuid().ToString("N")[..8];
        await c.PostAsync("/api/admin/campi-custom", new
        {
            entita = "Azienda", name = nome, etichetta = "Temporaneo", tipo = "Testo", opzioni = (string[]?)null,
            ordine = 0, visibileInLista = false, attivo = true, @default = (string?)null,
        });
        var campoId = (await c.GetJsonAsync("/api/campi-custom")).EnumerateArray().Single(x => x.GetProperty("name").GetString() == nome).GetProperty("id").GetInt32();

        var del = await c.Http.DeleteAsync($"/api/admin/object-manager/oggetti/azienda/campi/{nome}?conferma={nome}");
        Assert.Equal(HttpStatusCode.NoContent, del.StatusCode);
        Assert.True(NelCestino(await CestinoAsync(c), "campo-custom", nome));

        var ripristino = await c.PostAsync($"/api/admin/object-manager/cestino/campi-custom/{campoId}/ripristina", new { });
        Assert.Equal(HttpStatusCode.NoContent, ripristino.StatusCode);
        var campi = await c.GetJsonAsync("/api/admin/object-manager/oggetti/azienda/campi");
        Assert.Contains(campi.EnumerateArray(), x => x.GetProperty("name").GetString() == nome);
    }

    [Fact]
    public async Task Purge_DopoQuindiciGiorni_CancellaDefinitivamente()
    {
        var c = await App.ClientAsync();
        var (codice, id) = await OggettoConRecordAsync(c);
        await c.Http.DeleteAsync($"/api/admin/object-manager/oggetti/{codice}?conferma={codice}");
        App.WithDb(db =>
        {
            foreach (var o in db.OggettiCustom.IgnoreQueryFilters().Where(x => x.Id == id)) o.EliminatoIl = DateTime.UtcNow.AddDays(-16);
            db.SaveChanges();
            return 0;
        });

        using (var scope = App.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<CestinoPurgeService>().PurgaScadutiAsync(DateTime.UtcNow, CancellationToken.None);

        Assert.Equal(0, App.WithDb(db => db.OggettiCustom.IgnoreQueryFilters().Count(x => x.Id == id)));
        Assert.Equal(0, App.WithDb(db => db.RecordOggetto.IgnoreQueryFilters().Count(x => x.OggettoCustomId == id)));
        Assert.False(NelCestino(await CestinoAsync(c), "oggetto", codice));
    }

    [Fact]
    public async Task Purge_PrimaDiQuindiciGiorni_NonCancellaNulla()
    {
        var c = await App.ClientAsync();
        var (codice, id) = await OggettoConRecordAsync(c);
        await c.Http.DeleteAsync($"/api/admin/object-manager/oggetti/{codice}?conferma={codice}");
        App.WithDb(db =>
        {
            foreach (var o in db.OggettiCustom.IgnoreQueryFilters().Where(x => x.Id == id)) o.EliminatoIl = DateTime.UtcNow.AddDays(-14);
            db.SaveChanges();
            return 0;
        });

        using (var scope = App.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<CestinoPurgeService>().PurgaScadutiAsync(DateTime.UtcNow, CancellationToken.None);

        Assert.Equal(1, App.WithDb(db => db.OggettiCustom.IgnoreQueryFilters().Count(x => x.Id == id)));
        Assert.True(NelCestino(await CestinoAsync(c), "oggetto", codice));
    }

    [Fact]
    public async Task Purge_CampoAziendaNonTocca_LoStessoNomeSuiContatti()
    {
        var c = await App.ClientAsync();
        var chiave = "fx_" + Guid.NewGuid().ToString("N")[..8];
        await c.PostAsync("/api/admin/campi-custom", new
        {
            entita = "Azienda", name = chiave, etichetta = "Solo azienda", tipo = "Testo", opzioni = (string[]?)null,
            ordine = 0, visibileInLista = false, attivo = true, @default = (string?)null,
        });
        await c.PostAsync("/api/admin/campi-custom", new
        {
            entita = "Contatto", name = chiave, etichetta = "Solo contatto", tipo = "Testo", opzioni = (string[]?)null,
            ordine = 0, visibileInLista = false, attivo = true, @default = (string?)null,
        });
        var aziendaId = await c.CreaAziendaAsync("Purge " + Guid.NewGuid().ToString("N")[..8]);
        var contattoId = await c.CreaContattoAsync(aziendaId, "Mario Rossi", new() { ["email"] = $"p-{Guid.NewGuid():N}@example.com" });
        App.WithDb(db =>
        {
            foreach (var k in db.Contatti.IgnoreQueryFilters().Where(x => x.Id == contattoId)) k.CustomFields = "{\"" + chiave + "\":\"valore-contatto\"}";
            db.SaveChanges();
            return 0;
        });

        await c.Http.DeleteAsync($"/api/admin/object-manager/oggetti/azienda/campi/{chiave}?conferma={chiave}");
        App.WithDb(db =>
        {
            foreach (var f in db.CampiCustom.IgnoreQueryFilters().Where(x => x.Chiave == chiave && x.Entita == AntiCrm.Api.Domain.EntitaTipo.Azienda)) f.EliminatoIl = DateTime.UtcNow.AddDays(-16);
            db.SaveChanges();
            return 0;
        });
        using (var scope = App.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<CestinoPurgeService>().PurgaScadutiAsync(DateTime.UtcNow, CancellationToken.None);

        var json = App.WithDb(db => db.Contatti.IgnoreQueryFilters().Where(x => x.Id == contattoId).Select(x => x.CustomFields).First());
        Assert.Contains("valore-contatto", json);
    }

    [Fact]
    public async Task CampoOggettoEliminato_NonCompareNelDettaglioDelRecord_FinoAlRipristino()
    {
        var c = await App.ClientAsync();
        var (codice, id) = await OggettoConRecordAsync(c);
        var rid = (await c.GetJsonAsync($"/api/oggetti/{id}/records")).GetProperty("rows").EnumerateArray().First().GetProperty("id").GetInt32();
        await c.Http.DeleteAsync($"/api/admin/object-manager/oggetti/{codice}/campi/nota?conferma=nota");

        var dettaglio = await c.GetJsonAsync($"/api/oggetti/{id}/records/{rid}");
        Assert.False(dettaglio.GetProperty("campi").TryGetProperty("nota", out _));

        var campoId = App.WithDb(db => db.CampiOggetto.IgnoreQueryFilters().Where(x => x.OggettoCustomId == id && x.Chiave == "nota").Select(x => x.Id).First());
        await c.PostAsync($"/api/admin/object-manager/cestino/campi-oggetto/{campoId}/ripristina", new { });
        var ripristinato = await c.GetJsonAsync($"/api/oggetti/{id}/records/{rid}");
        Assert.Equal("importante", ripristinato.GetProperty("campi").GetProperty("nota").GetString());
    }

    [Fact]
    public async Task CampoAziendaEliminato_ValoreFuoriDalRecord_E_RitornaAlRipristino()
    {
        var c = await App.ClientAsync();
        var chiave = "rip_" + Guid.NewGuid().ToString("N")[..8];
        await c.PostAsync("/api/admin/campi-custom", new
        {
            entita = "Azienda", name = chiave, etichetta = "Ripristino", tipo = "Testo", opzioni = (string[]?)null,
            ordine = 0, visibileInLista = false, attivo = true, @default = (string?)null,
        });
        var aziendaId = await c.CreaAziendaAsync("Rip " + Guid.NewGuid().ToString("N")[..8]);
        App.WithDb(db =>
        {
            foreach (var a in db.Aziende.IgnoreQueryFilters().Where(x => x.Id == aziendaId)) a.CustomFields = "{\"" + chiave + "\":\"valore-azienda\"}";
            db.SaveChanges();
            return 0;
        });
        await c.Http.DeleteAsync($"/api/admin/object-manager/oggetti/azienda/campi/{chiave}?conferma={chiave}");
        Assert.DoesNotContain("valore-azienda", App.WithDb(db => db.Aziende.IgnoreQueryFilters().Where(x => x.Id == aziendaId).Select(x => x.CustomFields).First()));

        var campoId = App.WithDb(db => db.CampiCustom.IgnoreQueryFilters().Where(x => x.Chiave == chiave).Select(x => x.Id).First());
        await c.PostAsync($"/api/admin/object-manager/cestino/campi-custom/{campoId}/ripristina", new { });
        Assert.Contains("valore-azienda", App.WithDb(db => db.Aziende.IgnoreQueryFilters().Where(x => x.Id == aziendaId).Select(x => x.CustomFields).First()));
    }

    private const string Base = "/api/admin/object-manager/cestino";

    private static async Task<int> OggettoAsync(ApiClient c)
    {
        var codice = "ce_" + Guid.NewGuid().ToString("N")[..10];
        await c.PostJsonAsync("/api/admin/oggetti", new { name = codice, nome = "Pratica", plurale = "Pratiche", attivo = true });
        return (await c.GetJsonAsync("/api/admin/oggetti")).EnumerateArray().Single(x => x.GetProperty("name").GetString() == codice).GetProperty("id").GetInt32();
    }

    private static async Task<int> CalcolatoAsync(ApiClient c, string chiave)
    {
        var r = await c.PostJsonAsync("/api/admin/campi-calcolati", new
        {
            entita = "Azienda", name = chiave, etichetta = "Calc " + chiave, tipo = "Numero", espressione = "1 + 1",
            ordine = 0, visibileInLista = false, attivo = true,
        });
        return r.GetProperty("id").GetInt32();
    }

    private static async Task<(int Id, string Nome)> RegolaAsync(ApiClient c, int oggettoId)
    {
        var nome = "Regola " + Guid.NewGuid().ToString("N")[..8];
        var r = await c.PostAsync("/api/admin/regole-validazione", new
        {
            entita = "Azienda", oggettoCustomId = oggettoId, nome, messaggio = "No", espressione = "[name] = \"vietato\"",
            posizioneMessaggio = "Pagina", campoMessaggio = (string?)null, ordine = 1, attiva = true,
        });
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        var id = (await c.GetJsonAsync("/api/admin/regole-validazione")).EnumerateArray().Single(x => x.GetProperty("nome").GetString() == nome).GetProperty("id").GetInt32();
        return (id, nome);
    }

    [Fact]
    public async Task EliminaRegola_VaNelCestino_ERitornaAlRipristino()
    {
        var c = await App.ClientAsync();
        var oggetto = await OggettoAsync(c);
        var (id, nome) = await RegolaAsync(c, oggetto);

        Assert.Equal(HttpStatusCode.NoContent, (await c.DeleteAsync($"/api/admin/regole-validazione/{id}")).StatusCode);
        Assert.DoesNotContain((await c.GetJsonAsync("/api/admin/regole-validazione")).EnumerateArray(), x => x.GetProperty("id").GetInt32() == id);
        Assert.True(NelCestino(await CestinoAsync(c), "regola", nome));

        Assert.Equal(HttpStatusCode.NoContent, (await c.PostAsync($"{Base}/regole/{id}/ripristina", new { })).StatusCode);
        Assert.Contains((await c.GetJsonAsync("/api/admin/regole-validazione")).EnumerateArray(), x => x.GetProperty("id").GetInt32() == id);
        Assert.False(NelCestino(await CestinoAsync(c), "regola", nome));
    }

    [Fact]
    public async Task EliminaCampoCalcolato_VaNelCestino_ERitornaAlRipristino()
    {
        var c = await App.ClientAsync();
        var chiave = "cc_" + Guid.NewGuid().ToString("N")[..8];
        var id = await CalcolatoAsync(c, chiave);

        Assert.Equal(HttpStatusCode.NoContent, (await c.DeleteAsync($"/api/admin/campi-calcolati/{id}")).StatusCode);
        Assert.True(NelCestino(await CestinoAsync(c), "campo-calcolato", chiave));
        Assert.Equal(1, App.WithDb(db => db.CampiCalcolati.IgnoreQueryFilters().Count(x => x.Id == id && x.EliminatoIl != null)));

        Assert.Equal(HttpStatusCode.NoContent, (await c.PostAsync($"{Base}/campi-calcolati/{id}/ripristina", new { })).StatusCode);
        Assert.Equal(1, App.WithDb(db => db.CampiCalcolati.Count(x => x.Id == id)));
    }

    [Fact]
    public async Task RipristinaCampoCalcolato_ConNomeRiusato_ChiedeUnNuovoNome()
    {
        var c = await App.ClientAsync();
        var chiave = "cc_" + Guid.NewGuid().ToString("N")[..8];
        var id = await CalcolatoAsync(c, chiave);
        await c.DeleteAsync($"/api/admin/campi-calcolati/{id}");
        await CalcolatoAsync(c, chiave);

        var conflitto = await c.PostAsync($"{Base}/campi-calcolati/{id}/ripristina", new { });
        Assert.Equal(HttpStatusCode.Conflict, conflitto.StatusCode);
        Assert.Equal("nomeInUso", JsonDocument.Parse(await conflitto.Content.ReadAsStringAsync()).RootElement.GetProperty("codice").GetString());

        var ancoraInUso = await c.PostAsync($"{Base}/campi-calcolati/{id}/ripristina", new { nuovoNome = chiave });
        Assert.Equal(HttpStatusCode.Conflict, ancoraInUso.StatusCode);
        var nonValido = await c.PostAsync($"{Base}/campi-calcolati/{id}/ripristina", new { nuovoNome = "Nome Sbagliato!" });
        Assert.Equal(HttpStatusCode.BadRequest, nonValido.StatusCode);

        var nuovo = chiave + "_bis";
        Assert.Equal(HttpStatusCode.NoContent, (await c.PostAsync($"{Base}/campi-calcolati/{id}/ripristina", new { nuovoNome = nuovo })).StatusCode);
        Assert.Equal(nuovo, App.WithDb(db => db.CampiCalcolati.Where(x => x.Id == id).Select(x => x.Chiave).Single()));
    }

    [Fact]
    public async Task RipristinaOggetto_ConNomeRiusato_ConNuovoNome_RiportaOggettoERecord()
    {
        var c = await App.ClientAsync();
        var (codice, id) = await OggettoConRecordAsync(c);
        await c.Http.DeleteAsync($"/api/admin/object-manager/oggetti/{codice}?conferma={codice}");
        await c.PostJsonAsync("/api/admin/oggetti", new { name = codice, nome = "Altra", plurale = "Altre", attivo = true });

        var conflitto = await c.PostAsync($"{Base}/oggetti/{id}/ripristina", new { });
        Assert.Equal(HttpStatusCode.Conflict, conflitto.StatusCode);
        Assert.Equal("nomeInUso", JsonDocument.Parse(await conflitto.Content.ReadAsStringAsync()).RootElement.GetProperty("codice").GetString());

        var nuovo = codice + "_2";
        Assert.Equal(HttpStatusCode.NoContent, (await c.PostAsync($"{Base}/oggetti/{id}/ripristina", new { nuovoNome = nuovo })).StatusCode);
        Assert.Equal(nuovo, App.WithDb(db => db.OggettiCustom.Where(x => x.Id == id).Select(x => x.Codice).Single()));
        Assert.Equal(1, App.WithDb(db => db.RecordOggetto.Count(x => x.OggettoCustomId == id)));
    }

    [Fact]
    public async Task EliminaVistaDiOggetto_VaNelCestino_ERitornaAlRipristino()
    {
        var c = await App.ClientAsync();
        var oggetto = await OggettoAsync(c);
        var definizione = new { q = (string?)null, page = 1, pageSize = 10, columns = new[] { "custom.nome" } };
        var vista = await c.PostJsonAsync($"/api/oggetti/{oggetto}/viste", new { nome = "Mia vista", condivisa = false, definizione });
        var id = vista.GetProperty("id").GetInt32();

        Assert.Equal(HttpStatusCode.NoContent, (await c.DeleteAsync($"/api/oggetti/{oggetto}/viste/{id}")).StatusCode);
        Assert.True(NelCestino(await CestinoAsync(c), "vista-oggetto", "Mia vista"));

        Assert.Equal(HttpStatusCode.NoContent, (await c.PostAsync($"{Base}/viste-oggetto/{id}/ripristina", new { })).StatusCode);
        Assert.Contains((await c.GetJsonAsync($"/api/oggetti/{oggetto}/viste")).EnumerateArray(), v => v.GetProperty("id").GetInt32() == id);
    }

    [Fact]
    public async Task VociDiUnOggettoNelCestino_SeguonoLOggetto_ENonSiRipristinanoDaSole()
    {
        var c = await App.ClientAsync();
        var (codice, id) = await OggettoConRecordAsync(c);
        var (regolaId, nome) = await RegolaAsync(c, id);
        await c.Http.DeleteAsync($"/api/admin/object-manager/oggetti/{codice}?conferma={codice}");

        Assert.False(NelCestino(await CestinoAsync(c), "regola", nome));
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsync($"{Base}/regole/{regolaId}/ripristina", new { })).StatusCode);

        await c.PostAsync($"{Base}/oggetti/{id}/ripristina", new { });
        Assert.Contains((await c.GetJsonAsync("/api/admin/regole-validazione")).EnumerateArray(), x => x.GetProperty("id").GetInt32() == regolaId);
    }

    [Fact]
    public async Task Purge_CancellaLeVociSingoleScadute_NonQuelleRecenti()
    {
        var c = await App.ClientAsync();
        var oggetto = await OggettoAsync(c);
        var (scaduta, _) = await RegolaAsync(c, oggetto);
        var (recente, _) = await RegolaAsync(c, oggetto);
        var calcolato = await CalcolatoAsync(c, "cc_" + Guid.NewGuid().ToString("N")[..8]);
        foreach (var id in new[] { scaduta, recente }) await c.DeleteAsync($"/api/admin/regole-validazione/{id}");
        await c.DeleteAsync($"/api/admin/campi-calcolati/{calcolato}");
        App.WithDb(db =>
        {
            foreach (var r in db.RegoleValidazione.IgnoreQueryFilters().Where(x => x.Id == scaduta)) r.EliminatoIl = DateTime.UtcNow.AddDays(-16);
            foreach (var r in db.RegoleValidazione.IgnoreQueryFilters().Where(x => x.Id == recente)) r.EliminatoIl = DateTime.UtcNow.AddDays(-14);
            foreach (var r in db.CampiCalcolati.IgnoreQueryFilters().Where(x => x.Id == calcolato)) r.EliminatoIl = DateTime.UtcNow.AddDays(-16);
            db.SaveChanges();
            return 0;
        });

        using (var scope = App.Services.CreateScope())
        {
            var (_, _, altri) = await scope.ServiceProvider.GetRequiredService<CestinoPurgeService>().PurgaScadutiAsync(DateTime.UtcNow, CancellationToken.None);
            Assert.True(altri >= 2);
        }

        Assert.Equal(0, App.WithDb(db => db.RegoleValidazione.IgnoreQueryFilters().Count(x => x.Id == scaduta)));
        Assert.Equal(1, App.WithDb(db => db.RegoleValidazione.IgnoreQueryFilters().Count(x => x.Id == recente)));
        Assert.Equal(0, App.WithDb(db => db.CampiCalcolati.IgnoreQueryFilters().Count(x => x.Id == calcolato)));
    }
}
