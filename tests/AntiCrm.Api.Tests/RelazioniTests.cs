using System.Net;
using Xunit;

namespace AntiCrm.Api.Tests;

public class RelazioniTests(TestApp app) : ApiTest(app)
{
    [Fact]
    public async Task Campo_relazione_obbligatorio_collega_progetto_ad_azienda_e_mostra_entrambi_i_versi()
    {
        var c = await App.ClientAsync();
        var azienda = await c.CreaAziendaAsync("Cliente Alfa");
        var oggetto = await c.PostJsonAsync("/api/admin/oggetti", new { name = "progetto", nome = "Progetto", plurale = "Progetti", attivo = true });
        var tipo = oggetto.GetProperty("id").GetInt32();
        var def = await c.PostJsonAsync("/api/admin/relazioni", new
        {
            sorgenteTipo = "oggetto", sorgenteOggettoId = tipo, destinazioneTipo = "azienda", destinazioneOggettoId = (int?)null,
            name = "azienda", etichetta = "Azienda", etichettaInversa = "Progetti", obbligatoria = true, attiva = true,
        });
        var fieldId = def.GetProperty("id").GetInt32();
        var senza = await c.PostAsync($"/api/oggetti/{tipo}/records", new { campi = new { nome = "Senza azienda" } });
        Assert.Equal(HttpStatusCode.BadRequest, senza.StatusCode);
        var rec = await c.PostJsonAsync($"/api/oggetti/{tipo}/records", new { campi = new { nome = "Con azienda" }, relazioni = new Dictionary<int, int?> { [fieldId] = azienda } });
        var id = rec.GetProperty("id").GetInt32();
        var inverse = await c.GetJsonAsync($"/api/relazioni/azienda/{azienda}/links");
        Assert.Contains(inverse.EnumerateArray(), l => l.GetProperty("direzione").GetString() == "entrata" && l.GetProperty("recordId").GetInt32() == id);
        var link = await c.GetJsonAsync($"/api/relazioni/oggetto/{id}/links");
        Assert.Contains(link.EnumerateArray(), l => l.GetProperty("direzione").GetString() == "uscita" && l.GetProperty("recordId").GetInt32() == azienda);
        // I link in uscita non bloccano: anche con la relazione obbligatoria il record si elimina.
        await ApiClient.Ok(await c.DeleteAsync($"/api/oggetti/{tipo}/records/{id}"));
        Assert.DoesNotContain((await c.GetJsonAsync($"/api/relazioni/azienda/{azienda}/links")).EnumerateArray(),
            l => l.GetProperty("recordId").GetInt32() == id);
        var storico = await c.GetJsonAsync($"/api/aziende/{azienda}/storico?campo=relazione-inversa.azienda");
        Assert.Contains("Con azienda", storico.GetProperty("rows")[0].GetProperty("valoreVecchio").GetString());
    }

    [Fact]
    public async Task Lookup_relazione_cerca_nome_completo_e_mostra_il_contesto_del_record()
    {
        var c = await App.ClientAsync();
        var nomeAzienda = $"Lookup azienda {Guid.NewGuid():N}";
        var azienda = await c.CreaAziendaAsync(nomeAzienda);
        var contatto = await c.CreaContattoAsync(azienda, "Anna Bianchi");

        var risultati = await c.GetJsonAsync("/api/relazioni/lookup/contatto?q=Anna%20Bianchi");
        var trovato = Assert.Single(risultati.EnumerateArray());
        Assert.Equal(contatto, trovato.GetProperty("id").GetInt32());
        Assert.Equal("Anna Bianchi", trovato.GetProperty("titolo").GetString());
        Assert.Equal(nomeAzienda, trovato.GetProperty("sottotitolo").GetString());
    }

    private static async Task<(int Tipo, int Def)> ProgettoVersoAsync(ApiClient c, string destinazioneTipo, int? destinazioneOggettoId = null)
    {
        var tipo = (await c.PostJsonAsync("/api/admin/oggetti", new { name = $"p_{Guid.NewGuid():N}", nome = "Progetto", plurale = "Progetti", attivo = true }))
            .GetProperty("id").GetInt32();
        var def = (await c.PostJsonAsync("/api/admin/relazioni", new
        {
            sorgenteTipo = "oggetto", sorgenteOggettoId = tipo, destinazioneTipo, destinazioneOggettoId,
            name = "rif", etichetta = "Riferimento", etichettaInversa = "Progetti collegati", obbligatoria = false, attiva = true,
        })).GetProperty("id").GetInt32();
        return (tipo, def);
    }

    private static async Task<int> ProgettoAsync(ApiClient c, (int Tipo, int Def) p, string nome, int destinazione) =>
        (await c.PostJsonAsync($"/api/oggetti/{p.Tipo}/records", new
        {
            campi = new { nome }, relazioni = new Dictionary<int, int?> { [p.Def] = destinazione },
        })).GetProperty("id").GetInt32();

    [Fact]
    public async Task Record_puntato_da_altri_non_si_elimina_e_il_messaggio_spiega_perche()
    {
        var c = await App.ClientAsync();
        var commessa = (await c.PostJsonAsync("/api/admin/oggetti", new { name = $"c_{Guid.NewGuid():N}", nome = "Commessa", plurale = "Commesse", attivo = true }))
            .GetProperty("id").GetInt32();
        var target = (await c.PostJsonAsync($"/api/oggetti/{commessa}/records", new { campi = new { nome = "Commessa 1" } })).GetProperty("id").GetInt32();
        var p = await ProgettoVersoAsync(c, "oggetto", commessa);
        await ProgettoAsync(c, p, "Progetto", target);

        var r = await c.DeleteAsync($"/api/oggetti/{commessa}/records/{target}");
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Contains("Progetti collegati: 1", await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Azienda_e_Contatto_collegati_danno_409_leggibile_invece_di_errore_del_database()
    {
        var c = await App.ClientAsync();
        var p = await ProgettoVersoAsync(c, "contatto");
        var az = await c.CreaAziendaAsync($"Collegata {Guid.NewGuid():N}");
        var contatto = await c.CreaContattoAsync(az, "Anna Bianchi");
        var progetto = await ProgettoAsync(c, p, "Progetto contatto", contatto);

        // L'Azienda trascinerebbe a cascata il Contatto collegato.
        var a = await c.DeleteAsync($"/api/aziende/{az}");
        Assert.Equal(HttpStatusCode.Conflict, a.StatusCode);
        Assert.Contains("Progetti collegati", await a.Content.ReadAsStringAsync());

        // Il Contatto invece si cancella insieme ai record che puntano a lui (il Progetto); poi l'Azienda è libera.
        Assert.Equal(HttpStatusCode.NoContent, (await c.DeleteAsync($"/api/contatti/{contatto}")).StatusCode);
        Assert.False(App.WithDb(db => db.RecordOggetto.Any(r => r.Id == progetto)));
        await ApiClient.Ok(await c.DeleteAsync($"/api/aziende/{az}"));
    }

    [Fact]
    public async Task Azienda_con_collegamenti_in_uscita_si_elimina_e_li_rimuove()
    {
        var c = await App.ClientAsync();
        var commessa = (await c.PostJsonAsync("/api/admin/oggetti", new { name = $"c_{Guid.NewGuid():N}", nome = "Commessa", plurale = "Commesse", attivo = true }))
            .GetProperty("id").GetInt32();
        var def = (await c.PostJsonAsync("/api/admin/relazioni", new
        {
            sorgenteTipo = "azienda", sorgenteOggettoId = (int?)null, destinazioneTipo = "oggetto", destinazioneOggettoId = commessa,
            name = $"comm_{Guid.NewGuid():N}"[..12], etichetta = "Commessa", etichettaInversa = "Aziende", obbligatoria = false, attiva = true,
        })).GetProperty("id").GetInt32();
        var rec = (await c.PostJsonAsync($"/api/oggetti/{commessa}/records", new { campi = new { nome = "Commessa X" } })).GetProperty("id").GetInt32();
        var az = await c.CreaAziendaAsync($"Sorgente {Guid.NewGuid():N}");
        await ApiClient.Ok(await c.PutAsync($"/api/relazioni/{def}/record/{az}", new { destinazioneId = rec }));

        await ApiClient.Ok(await c.DeleteAsync($"/api/aziende/{az}"));
        Assert.Empty((await c.GetJsonAsync($"/api/relazioni/oggetto/{rec}/links")).EnumerateArray());
        // Ora la Commessa non è più puntata da nessuno e si può eliminare.
        await ApiClient.Ok(await c.DeleteAsync($"/api/oggetti/{commessa}/records/{rec}"));
    }

    [Fact]
    public async Task Cancellazione_gdpr_non_tocca_i_collegamenti_perche_il_record_resta()
    {
        var c = await App.ClientAsync();
        var p = await ProgettoVersoAsync(c, "contatto");
        var az = await c.CreaAziendaAsync($"Gdpr {Guid.NewGuid():N}");
        var contatto = await c.CreaContattoAsync(az, "Zeno Riservato");
        var progetto = await ProgettoAsync(c, p, "Progetto gdpr", contatto);

        await ApiClient.Ok(await c.PostAsync($"/api/contatti/{contatto}/cancella-gdpr", new { }));
        // Il record non viene eliminato: il collegamento resta e lo storico non viene oscurato per nome.
        Assert.Single((await c.GetJsonAsync($"/api/relazioni/oggetto/{progetto}/links")).EnumerateArray());
        var storico = await c.GetJsonAsync($"/api/oggetti/{p.Tipo}/records/{progetto}/storico?campo=relazione.rif");
        Assert.Contains("Zeno", storico.GetRawText());
    }

    [Fact]
    public async Task Storico_relazioni_registra_collegamento_cambio_e_rimozione_anche_sul_lato_inverso()
    {
        var c = await App.ClientAsync();
        var cliente1 = await c.CreaAziendaAsync($"Cliente storico A {Guid.NewGuid():N}");
        var cliente2 = await c.CreaAziendaAsync($"Cliente storico B {Guid.NewGuid():N}");
        var obj = await c.PostJsonAsync("/api/admin/oggetti", new { name = $"storico_{Guid.NewGuid():N}", nome = "Progetto", plurale = "Progetti", attivo = true });
        var tipo = obj.GetProperty("id").GetInt32();
        var def = await c.PostJsonAsync("/api/admin/relazioni", new
        {
            sorgenteTipo = "oggetto", sorgenteOggettoId = tipo, destinazioneTipo = "azienda", destinazioneOggettoId = (int?)null,
            name = "cliente", etichetta = "Cliente", etichettaInversa = "Progetti", obbligatoria = false, attiva = true,
        });
        var defId = def.GetProperty("id").GetInt32();
        var rec = await c.PostJsonAsync($"/api/oggetti/{tipo}/records", new
        {
            campi = new { nome = "Progetto storico" }, relazioni = new Dictionary<int, int?> { [defId] = cliente1 },
        });
        var id = rec.GetProperty("id").GetInt32();
        var url = $"/api/oggetti/{tipo}/records/{id}/storico?campo=relazione.cliente";
        var iniziale = await c.GetJsonAsync(url);
        Assert.Equal(1, iniziale.GetProperty("total").GetInt32());
        Assert.Null(iniziale.GetProperty("rows")[0].GetProperty("valoreVecchio").GetString());
        Assert.Contains($"#{cliente1}", iniziale.GetProperty("rows")[0].GetProperty("valoreNuovo").GetString());
        Assert.Equal("Update", iniziale.GetProperty("rows")[0].GetProperty("operazione").GetString());
        Assert.Equal(1, (await c.GetJsonAsync($"/api/aziende/{cliente1}/storico?campo=relazione-inversa.cliente")).GetProperty("total").GetInt32());

        await ApiClient.Ok(await c.PutAsync($"/api/relazioni/{defId}/record/{id}", new { destinazioneId = cliente1 }));
        Assert.Equal(1, (await c.GetJsonAsync(url)).GetProperty("total").GetInt32());
        await ApiClient.Ok(await c.PutAsync($"/api/relazioni/{defId}/record/{id}", new { destinazioneId = cliente2 }));
        var aggiornato = await c.GetJsonAsync(url);
        Assert.Equal(2, aggiornato.GetProperty("total").GetInt32());
        Assert.Contains($"#{cliente1}", aggiornato.GetProperty("rows")[0].GetProperty("valoreVecchio").GetString());
        Assert.Contains($"#{cliente2}", aggiornato.GetProperty("rows")[0].GetProperty("valoreNuovo").GetString());
        Assert.Equal(2, (await c.GetJsonAsync($"/api/aziende/{cliente1}/storico?campo=relazione-inversa.cliente")).GetProperty("total").GetInt32());
        Assert.Equal(1, (await c.GetJsonAsync($"/api/aziende/{cliente2}/storico?campo=relazione-inversa.cliente")).GetProperty("total").GetInt32());

        await ApiClient.Ok(await c.PutAsync($"/api/relazioni/{defId}/record/{id}", new { destinazioneId = (int?)null }));
        var rimosso = await c.GetJsonAsync(url);
        Assert.Equal(3, rimosso.GetProperty("total").GetInt32());
        Assert.Contains($"#{cliente2}", rimosso.GetProperty("rows")[0].GetProperty("valoreVecchio").GetString());
        Assert.Null(rimosso.GetProperty("rows")[0].GetProperty("valoreNuovo").GetString());
        Assert.Equal(2, (await c.GetJsonAsync($"/api/aziende/{cliente2}/storico?campo=relazione-inversa.cliente")).GetProperty("total").GetInt32());

        // Anche il salvataggio della scheda del record usa lo stesso percorso di audit della relazione.
        var corrente = await c.GetJsonAsync($"/api/oggetti/{tipo}/records/{id}");
        await c.PutJsonAsync($"/api/oggetti/{tipo}/records/{id}", new
        {
            campi = new { nome = "Progetto storico" }, version = corrente.GetProperty("version").GetInt32(),
            relazioni = new Dictionary<int, int?> { [defId] = cliente1 },
        });
        Assert.Equal(4, (await c.GetJsonAsync(url)).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Query_relazioni_entranti_pagina_e_cerca_sul_tipo_sorgente()
    {
        var c = await App.ClientAsync();
        var azienda = await c.CreaAziendaAsync($"Target lista {Guid.NewGuid():N}");
        var p = await ProgettoVersoAsync(c, "azienda");
        for (var i = 0; i < 12; i++)
            await ProgettoAsync(c, p, $"Progetto lista {i:00}", azienda);

        static object Query(int page, string? q = null) => new
        {
            q,
            filters = Array.Empty<object>(),
            sort = new[] { new { field = "titolo", desc = false } },
            columns = new[] { "titolo" },
            page,
            pageSize = 50,
        };

        var prima = await c.PostJsonAsync($"/api/relazioni/azienda/{azienda}/incoming/query", new
        {
            sorgenteTipo = "oggetto", sorgenteOggettoId = p.Tipo, query = Query(1),
        });
        Assert.Equal(12, prima.GetProperty("total").GetInt32());
        Assert.Equal(10, prima.GetProperty("rows").GetArrayLength());

        var seconda = await c.PostJsonAsync($"/api/relazioni/azienda/{azienda}/incoming/query", new
        {
            sorgenteTipo = "oggetto", sorgenteOggettoId = p.Tipo, query = Query(2),
        });
        Assert.Equal(2, seconda.GetProperty("rows").GetArrayLength());

        var cercato = await c.PostJsonAsync($"/api/relazioni/azienda/{azienda}/incoming/query", new
        {
            sorgenteTipo = "oggetto", sorgenteOggettoId = p.Tipo, query = Query(1, "Progetto lista 07"),
        });
        Assert.Equal(1, cercato.GetProperty("total").GetInt32());
        Assert.Equal("Progetto lista 07", cercato.GetProperty("rows")[0].GetProperty("titolo").GetString());
    }

    [Fact]
    public async Task Relazioni_tra_core_e_oggetto_riconoscono_tipo_destinazione()
    {
        var c = await App.ClientAsync();
        var azienda = await c.CreaAziendaAsync("Cliente Beta");
        var o1 = await c.PostJsonAsync("/api/admin/oggetti", new { name = "commessa", nome = "Commessa", plurale = "Commesse", attivo = true });
        var o2 = await c.PostJsonAsync("/api/admin/oggetti", new { name = "evento", nome = "Evento", plurale = "Eventi", attivo = true });
        var commessa = o1.GetProperty("id").GetInt32();
        var evento = o2.GetProperty("id").GetInt32();
        var def = await c.PostJsonAsync("/api/admin/relazioni", new
        {
            sorgenteTipo = "azienda", sorgenteOggettoId = (int?)null, destinazioneTipo = "oggetto", destinazioneOggettoId = commessa,
            name = "commessa", etichetta = "Commessa", etichettaInversa = "Azienda", obbligatoria = false, attiva = true,
        });
        var defId = def.GetProperty("id").GetInt32();
        var wrong = await c.PostJsonAsync($"/api/oggetti/{evento}/records", new { campi = new { nome = "Evento" } });
        var response = await c.PutAsync($"/api/relazioni/{defId}/record/{azienda}", new { destinazioneId = wrong.GetProperty("id").GetInt32() });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var good = await c.PostJsonAsync($"/api/oggetti/{commessa}/records", new { campi = new { nome = "Commessa" } });
        var goodId = good.GetProperty("id").GetInt32();
        await ApiClient.Ok(await c.PutAsync($"/api/relazioni/{defId}/record/{azienda}", new { destinazioneId = goodId }));
        Assert.Equal(1, (await c.GetJsonAsync($"/api/aziende/{azienda}/storico?campo=relazione.commessa")).GetProperty("total").GetInt32());
        Assert.Equal(1, (await c.GetJsonAsync($"/api/oggetti/{commessa}/records/{goodId}/storico?campo=relazione-inversa.commessa")).GetProperty("total").GetInt32());
    }
}
