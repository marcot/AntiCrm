using System.Text.Json;
using AntiCrm.Api.Features.Arricchimento;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace AntiCrm.Api.Tests;

/// <summary>
/// «Trova referenti» importa tutti i referenti, ordina per Ruoli cercati e sceglie il principale solo se manca.
/// Classe separata da ArricchimentiFunzioniTests: cambia impostazioni globali (ordine dei ruoli, limite).
/// </summary>
public class TrovaReferentiTests(FunzioniApp app) : IClassFixture<FunzioniApp>
{
    private const string Ceo = "CEO, fondatore, proprietario";

    private static async Task<List<JsonElement>> ContattiAsync(ApiClient c, int az) =>
        (await c.GetJsonAsync($"/api/aziende/{az}")).GetProperty("contatti").EnumerateArray().ToList();

    private static Task<int> AziendaAsync(ApiClient c, string? nome = null) => c.CreaAziendaAsync(nome ?? $"Acme Referenti {Guid.NewGuid():N}", new()
    {
        ["linkedInAzienda"] = "https://www.linkedin.com/company/acme-funzioni/",
    });

    [Fact]
    public async Task Senza_principale_promuove_il_primo_per_priorita_e_il_riordino_cambia_la_classifica()
    {
        var c = await app.ClientAsync();
        var nome = $"Acme Referenti {Guid.NewGuid():N}";
        var az = await AziendaAsync(c, nome);
        ArricchimentiFunzioniTests.CompletatoSenzaErrori(await ArricchimentiFunzioniTests.EseguiAsync(c, "azienda.trova-referenti", az));

        var contatti = await ContattiAsync(c, az);
        Assert.Equal(3, contatti.Count);
        // Ordine di default: le categorie di partnership vengono prima di CEO.
        Assert.Equal("Anna", contatti[0].GetProperty("nome").GetString());
        Assert.True(contatti[0].GetProperty("principale").GetBoolean());
        Assert.Equal(Ceo, contatti[1].GetProperty("ruoloCercato").GetString());
        Assert.Equal("Luca", contatti[2].GetProperty("nome").GetString());

        // Riordinando i Ruoli cercati cambia la priorità (catalogo e scheda), non il principale già scelto.
        var ruoli = (await c.GetJsonAsync("/api/arricchimenti/ruoli")).GetProperty("ruoli").EnumerateArray()
            .Select(x => x.GetProperty("nome").GetString()!).ToList();
        await ApiClient.Ok(await c.PutAsync("/api/admin/ruoli", new { ordine = ruoli.Where(x => x == Ceo).Concat(ruoli.Where(x => x != Ceo)) }));
        var dopo = await ContattiAsync(c, az);
        Assert.Equal("Anna", dopo[0].GetProperty("nome").GetString()); // principale, resta in cima
        Assert.Equal(1, dopo[1].GetProperty("prioritaRuolo").GetInt32());
        var lista = await c.PostJsonAsync("/api/contatti/query", new
        {
            columns = new[] { "nomeCompleto", "ruoloCercato", "prioritaRuolo" },
            filters = new[] { new { field = "azienda.ragioneSociale", op = "eq", value = JsonSerializer.SerializeToElement(nome) } },
            sort = new[] { new { field = "prioritaRuolo", desc = false } },
        });
        Assert.Equal("Paola Blu", lista.GetProperty("rows")[0].GetProperty("nomeCompleto").GetString());
        await ApiClient.Ok(await c.PutAsync("/api/admin/ruoli", new { ordine = ruoli }));
    }

    [Fact]
    public async Task Rispetta_il_limite_per_azienda_e_tiene_prima_i_ruoli_cercati()
    {
        var c = await app.ClientAsync();
        var impostazioni = await c.GetJsonAsync("/api/admin/arricchimenti");
        var limiti = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(impostazioni.GetProperty("limiti").GetRawText())!;
        object Con(int referenti) => new
        {
            soglie = JsonSerializer.Deserialize<Dictionary<string, int?>>(impostazioni.GetProperty("soglie").GetRawText()),
            limiti = limiti.ToDictionary(x => x.Key, x => x.Key == "referentiPerAzienda" ? JsonSerializer.SerializeToElement(referenti) : x.Value),
        };
        await ApiClient.Ok(await c.PutAsync("/api/admin/arricchimenti", Con(2)));
        try
        {
            var az = await AziendaAsync(c);
            ArricchimentiFunzioniTests.CompletatoSenzaErrori(await ArricchimentiFunzioniTests.EseguiAsync(c, "azienda.trova-referenti", az));
            var contatti = await ContattiAsync(c, az);
            Assert.Equal(2, contatti.Count);
            Assert.All(contatti, x => Assert.Equal(JsonValueKind.String, x.GetProperty("ruoloCercato").ValueKind));
        }
        finally
        {
            await ApiClient.Ok(await c.PutAsync("/api/admin/arricchimenti", Con(50)));
        }
    }

    [Fact]
    public async Task Trova_referenti_importa_il_ceo_quando_l_headline_mostra_solo_il_marchio()
    {
        var c = await app.ClientAsync();
        var az = await c.CreaAziendaAsync($"Quadrata Caso {Guid.NewGuid():N}", new()
        {
            ["linkedInAzienda"] = "https://www.linkedin.com/company/quadrata/",
        });

        var job = await ArricchimentiFunzioniTests.EseguiAsync(c, "azienda.trova-referenti", az);
        ArricchimentiFunzioniTests.CompletatoSenzaErrori(job);

        var dimitri = Assert.Single(await ContattiAsync(c, az));
        Assert.Equal("Dimitri", dimitri.GetProperty("nome").GetString());
        Assert.Equal("Interim Chief Executive Officer", dimitri.GetProperty("ruolo").GetString());
        Assert.Equal(Ceo, dimitri.GetProperty("ruoloCercato").GetString());
        Assert.True(dimitri.GetProperty("principale").GetBoolean());
    }

    [Fact]
    public async Task Trova_referenti_esclude_chi_risulta_presso_un_altra_azienda()
    {
        // Issue richiesta utente: una persona arrivata per assonanza dai cluster accessori della ricerca, che però
        // lavora in un'altra azienda (profilo con esperienza attuale presso un'altra pagina LinkedIn), non va importata.
        var c = await app.ClientAsync();
        var az = await AziendaAsync(c);
        var job = await ArricchimentiFunzioniTests.EseguiAsync(c, "azienda.trova-referenti", az);
        Assert.Equal("Completato", job.GetProperty("stato").GetString());

        var contatti = await ContattiAsync(c, az);
        Assert.DoesNotContain(contatti, x => x.GetProperty("nome").GetString() == "Jonathan");
        Assert.All(contatti, x => Assert.Contains(x.GetProperty("nome").GetString(), new[] { "Anna", "Luca", "Paola" }));
    }

    [Fact]
    public async Task Trova_referenti_registra_una_sola_riga_di_creazione_del_contatto()
    {
        // Issue richiesta utente: un contatto creato da «Trova referenti» deve avere nello storico una sola
        // riga «Contatto [Nome] creato.», non l'elenco di tutti i campi impostati (Nome, Ruolo, LinkedIn, CrmKey…).
        var c = await app.ClientAsync();
        var az = await AziendaAsync(c);
        ArricchimentiFunzioniTests.CompletatoSenzaErrori(await ArricchimentiFunzioniTests.EseguiAsync(c, "azienda.trova-referenti", az));
        var contatti = await ContattiAsync(c, az);
        var id = contatti[0].GetProperty("id").GetInt32();

        var rows = (await c.GetJsonAsync($"/api/contatti/{id}/storico")).GetProperty("rows").EnumerateArray().ToList();
        var creazioni = rows.Where(r => r.GetProperty("operazione").GetString() == "Insert").ToList();
        Assert.Single(creazioni);
        Assert.Equal("Creazione", creazioni[0].GetProperty("campo").GetString());
        Assert.Contains("creato.", creazioni[0].GetProperty("valoreNuovo").GetString()!);
        Assert.DoesNotContain(rows, r => r.GetProperty("operazione").GetString() == "Insert"
            && r.GetProperty("campo").GetString() is "Nome" or "Cognome" or "Ruolo" or "LinkedIn" or "CrmKey");
    }

    [Fact]
    public async Task La_categoria_segue_il_ruolo_anche_per_i_contatti_inseriti_a_mano()
    {
        var c = await app.ClientAsync();
        var az = await AziendaAsync(c);
        var id = await c.CreaContattoAsync(az, "Gino Verdi", new() { ["ruolo"] = "Sviluppatore" });
        Assert.Equal(JsonValueKind.Null, (await ContattiAsync(c, az))[0].GetProperty("ruoloCercato").ValueKind);
        var v = (await c.GetJsonAsync($"/api/contatti/{id}")).GetProperty("version").GetInt32();
        await c.PutJsonAsync($"/api/contatti/{id}", new { version = v, campi = new Dictionary<string, string?> { ["ruolo"] = "Chief Executive Officer" } });
        Assert.Equal(Ceo, (await ContattiAsync(c, az))[0].GetProperty("ruoloCercato").GetString());
        // La categoria è una derivazione: lo Storico registra il Ruolo, non la categoria.
        var storico = await c.GetJsonAsync($"/api/contatti/{id}/storico");
        Assert.DoesNotContain(storico.GetProperty("rows").EnumerateArray(), r => r.GetProperty("campo").GetString() is "CategoriaRuolo" or "RuoloCercato");
    }

    [Fact]
    public async Task Classificazione_dei_contatti_esistenti_gira_una_volta_per_impronta()
    {
        var c = await app.ClientAsync();
        var az = await AziendaAsync(c);
        var id = await c.CreaContattoAsync(az, "Rita Gialli", new() { ["ruolo"] = "CEO" });
        // Come un contatto di prima della migrazione: ruolo presente, categoria mai calcolata.
        app.WithDb(db => db.Contatti.Where(x => x.Id == id).ExecuteUpdate(u => u.SetProperty(x => x.RuoloCercato, (string?)null)));
        app.WithDb(db => db.Impostazioni.Where(x => x.Chiave == "ruoli.classificazione.versione").ExecuteDelete());

        string? Categoria() => app.WithDb(db => db.Contatti.Where(x => x.Id == id).Select(x => x.RuoloCercato).Single());
        async Task ClassificaAsync()
        {
            using var scope = app.Services.CreateScope();
            await RuoliCercati.ClassificaContattiAsync(scope.ServiceProvider.GetRequiredService<AntiCrm.Api.Data.AppDbContext>(), NullLogger.Instance, default);
        }
        await ClassificaAsync();
        Assert.Equal(Ceo, Categoria());

        // Con la stessa impronta non si rifà: un valore cambiato a mano nel DB resta com'è.
        app.WithDb(db => db.Contatti.Where(x => x.Id == id).ExecuteUpdate(u => u.SetProperty(x => x.RuoloCercato, (string?)null)));
        await ClassificaAsync();
        Assert.Null(Categoria());
    }

    private static async Task<List<JsonElement>> ProposteAperteAsync(ApiClient c, int az) =>
        (await c.GetJsonAsync($"/api/proposte?stato=InAttesa&aziendaId={az}")).GetProperty("rows").EnumerateArray()
            .Where(p => p.GetProperty("campo").GetString() == "principale").ToList();

    [Fact]
    public async Task Con_un_principale_peggiore_propone_la_sostituzione_e_non_la_applica()
    {
        var c = await app.ClientAsync();
        var az = await AziendaAsync(c);
        var gino = await c.CreaContattoAsync(az, "Gino Bianchi", new() { ["ruolo"] = "Sviluppatore" }); // principale, fuori dai ruoli
        ArricchimentiFunzioniTests.CompletatoSenzaErrori(await ArricchimentiFunzioniTests.EseguiAsync(c, "azienda.trova-referenti", az));

        var contatti = await ContattiAsync(c, az);
        Assert.Equal(gino, contatti.Single(x => x.GetProperty("principale").GetBoolean()).GetProperty("id").GetInt32());
        var proposta = Assert.Single(await ProposteAperteAsync(c, az));
        var anna = contatti.Single(x => x.GetProperty("nome").GetString() == "Anna").GetProperty("id").GetInt32();
        Assert.Equal(anna, proposta.GetProperty("entitaId").GetInt32());
        Assert.Contains("al posto di Gino Bianchi", proposta.GetProperty("evidenze").GetString());

        // Un secondo giro non duplica la proposta: la sostituisce.
        ArricchimentiFunzioniTests.CompletatoSenzaErrori(await ArricchimentiFunzioniTests.EseguiAsync(c, "azienda.trova-referenti", az));
        proposta = Assert.Single(await ProposteAperteAsync(c, az));

        // Accettata: Anna diventa principale al posto di Gino.
        await ApiClient.Ok(await c.PostAsync("/api/proposte/decidi", new { ids = new[] { proposta.GetProperty("id").GetInt64() }, azione = "applica" }));
        var dopo = await ContattiAsync(c, az);
        Assert.Equal(anna, dopo.Single(x => x.GetProperty("principale").GetBoolean()).GetProperty("id").GetInt32());

        // Ora il principale è il migliore: un nuovo giro non propone nulla.
        ArricchimentiFunzioniTests.CompletatoSenzaErrori(await ArricchimentiFunzioniTests.EseguiAsync(c, "azienda.trova-referenti", az));
        Assert.Empty(await ProposteAperteAsync(c, az));
    }

    [Fact]
    public async Task Scegliere_il_principale_a_mano_chiude_la_proposta_aperta()
    {
        var c = await app.ClientAsync();
        var az = await AziendaAsync(c);
        var gino = await c.CreaContattoAsync(az, "Gino Bianchi", new() { ["ruolo"] = "Sviluppatore" });
        ArricchimentiFunzioniTests.CompletatoSenzaErrori(await ArricchimentiFunzioniTests.EseguiAsync(c, "azienda.trova-referenti", az));
        Assert.Single(await ProposteAperteAsync(c, az));

        var luca = (await ContattiAsync(c, az)).Single(x => x.GetProperty("nome").GetString() == "Luca").GetProperty("id").GetInt32();
        await ApiClient.Ok(await c.PostAsync($"/api/contatti/{luca}/principale", new { }));
        Assert.Empty(await ProposteAperteAsync(c, az));
        Assert.NotEqual(gino, luca);
    }

    [Fact]
    public async Task Il_ceo_con_un_altro_incarico_in_corso_viene_importato_e_gli_errori_tollerati_vanno_nel_log()
    {
        // Caso reale: il CEO siede anche nel board della holding e quell'incarico è il primo del profilo. Non va escluso
        // come «presso un'altra azienda»: basta un incarico in corso nell'azienda valutata.
        var c = await app.ClientAsync();
        var az = await AziendaAsync(c);
        var job = await ArricchimentiFunzioniTests.EseguiAsync(c, "azienda.trova-referenti", az);
        ArricchimentiFunzioniTests.CompletatoSenzaErrori(job);

        var paola = (await ContattiAsync(c, az)).Single(x => x.GetProperty("nome").GetString() == "Paola");
        Assert.Equal(Ceo, paola.GetProperty("ruoloCercato").GetString());

        // I profili che l'API Voyager non restituisce (qui tutti tranne Paola) si leggono dall'HTML: l'errore è tollerato,
        // ma deve finire nel log di sistema con il riferimento al job.
        var jobId = job.GetProperty("id").GetInt32();
        var log = (await c.GetJsonAsync("/api/admin/log-sistema?q=errore-interno")).GetProperty("righe").EnumerateArray()
            .Where(r => r.GetProperty("traceId").GetString() == $"job:{jobId}").ToList();
        Assert.NotEmpty(log);
        Assert.All(log, r => Assert.Equal("Arricchimento", r.GetProperty("categoria").GetString()));
        Assert.Contains(log, r => r.GetProperty("messaggio").GetString()!.Contains("Voyager"));
    }
}
