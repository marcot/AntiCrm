using System.Net;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AntiCrm.Api.Tests;

public class ReportTests(TestApp app) : ApiTest(app)
{
    [Fact]
    public async Task Report_azienda_il_contatto_principale_e_un_link_alla_scheda_del_contatto()
    {
        var c = await App.ClientAsync();
        var marker = Guid.NewGuid().ToString("N");
        var azienda = await c.CreaAziendaAsync($"Principale {marker}");
        await c.CreaContattoAsync(azienda, "Altro Contatto");
        var principale = await c.CreaContattoAsync(azienda, "Paola Principale");
        App.WithDb(db =>
        {
            // Uno solo per azienda (indice unico): il primo contatto può esserlo già.
            db.Contatti.Where(x => x.AziendaId == azienda).ExecuteUpdate(u => u.SetProperty(x => x.Principale, false));
            return db.Contatti.Where(x => x.Id == principale).ExecuteUpdate(u => u.SetProperty(x => x.Principale, true));
        });
        var senza = await c.CreaAziendaAsync($"Senza principale {marker}");

        var preview = await c.PostJsonAsync("/api/report/anteprima", new
        {
            definizione = new
            {
                radice = new { tipo = "azienda", oggettoId = (int?)null },
                join = Array.Empty<object>(),
                colonne = new[] { new { istanza = "radice", campo = "ragioneSociale" }, new { istanza = "radice", campo = "contattoPrincipale" } },
                filtri = new[] { new { istanza = "radice", campo = "ragioneSociale", op = "contains", valore = marker } },
                ordinamento = new[] { new { istanza = "radice", campo = "ragioneSociale", desc = false } },
            },
        });

        var colonna = preview.GetProperty("colonne")[1];
        Assert.Equal("Contatto", colonna.GetProperty("ancora").GetString());
        var chiave = colonna.GetProperty("chiaveAncora").GetString()!;
        Assert.Equal("Azienda", preview.GetProperty("colonne")[0].GetProperty("ancora").GetString());
        Assert.True(preview.GetProperty("colonne")[0].GetProperty("chiaveAncora").ValueKind == System.Text.Json.JsonValueKind.Null);
        var righe = preview.GetProperty("righe");
        var ids = preview.GetProperty("idRighe");
        Assert.Equal("Principale " + marker, righe[0][0].GetString());
        Assert.Equal("Paola Principale", righe[0][1].GetString());
        Assert.Equal(principale, ids[0].GetProperty(chiave).GetInt32());
        // Senza un principale la cella è vuota e non c'è nessun id da linkare.
        Assert.True(righe[1][1].ValueKind == System.Text.Json.JsonValueKind.Null);
        Assert.False(ids[1].TryGetProperty(chiave, out _));
    }

    [Fact]
    public async Task Report_tra_progetto_azienda_e_contatti_ripete_la_radice_per_ogni_contatto()
    {
        var c = await App.ClientAsync();
        var azienda = await c.CreaAziendaAsync("Azienda Uno");
        await c.CreaContattoAsync(azienda, "Mario Rossi");
        await c.CreaContattoAsync(azienda, "Giulia Verdi");
        var o = await c.PostJsonAsync("/api/admin/oggetti", new { name = "progetto", nome = "Progetto", plurale = "Progetti", attivo = true });
        var tipo = o.GetProperty("id").GetInt32();
        var def = await c.PostJsonAsync("/api/admin/relazioni", new
        {
            sorgenteTipo = "oggetto", sorgenteOggettoId = tipo, destinazioneTipo = "azienda", destinazioneOggettoId = (int?)null,
            name = "azienda", etichetta = "Azienda", etichettaInversa = "Progetti", obbligatoria = false, attiva = true,
        });
        var defId = def.GetProperty("id").GetInt32();
        await c.PostJsonAsync($"/api/oggetti/{tipo}/records", new { campi = new { nome = "Sito" }, relazioni = new Dictionary<int, int?> { [defId] = azienda } });
        var spec = new
        {
            radice = new { tipo = "oggetto", oggettoId = tipo },
            join = new object[]
            {
                new { id = "azienda", da = "radice", relazioneId = (int?)defId, core = (string?)null, inversa = false, opzionale = false },
                new { id = "contatti", da = "azienda", relazioneId = (int?)null, core = "contatti", inversa = true, opzionale = true },
            },
            colonne = new[] { new { istanza = "radice", campo = "custom.nome" }, new { istanza = "azienda", campo = "ragioneSociale" }, new { istanza = "contatti", campo = "nome" } },
            filtri = Array.Empty<object>(), ordinamento = Array.Empty<object>(),
        };
        var preview = await c.PostJsonAsync("/api/report/anteprima", new { definizione = spec });
        Assert.Equal(2, preview.GetProperty("total").GetInt64());
        Assert.Equal("Sito", preview.GetProperty("righe")[0][0].GetString());
        Assert.Equal("Azienda Uno", preview.GetProperty("righe")[0][1].GetString());

        var saved = await c.PostJsonAsync("/api/report", new { nome = "Progetti e contatti", condiviso = true, definizione = spec });
        var reportId = saved.GetProperty("id").GetInt32();
        foreach (var format in new[] { "csv", "xlsx", "pdf" })
        {
            var response = await c.PostAsync($"/api/report/{reportId}/export?format={format}", new { });
            await ApiClient.Ok(response);
            var bytes = await response.Content.ReadAsByteArrayAsync();
            Assert.True(bytes.Length > 30);
            if (format == "pdf") Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(bytes, 0, 4));
            if (format == "csv") Assert.Contains("Azienda Uno", System.Text.Encoding.UTF8.GetString(bytes));
        }
    }

    [Fact]
    public async Task Report_calcolato_su_relazione_richiede_che_la_relazione_sia_nel_percorso()
    {
        var c = await App.ClientAsync();
        var azienda = await c.CreaAziendaAsync($"Fatturato {Guid.NewGuid():N}", new() { ["fatturato"] = "120" });
        var o = await c.PostJsonAsync("/api/admin/oggetti", new { name = "pratica_rel_report", nome = "Pratica", plurale = "Pratiche", attivo = true });
        var tipo = o.GetProperty("id").GetInt32();
        var rel = await c.PostJsonAsync("/api/admin/relazioni", new
        {
            sorgenteTipo = "oggetto", sorgenteOggettoId = tipo, destinazioneTipo = "azienda", destinazioneOggettoId = (int?)null,
            name = "azienda", etichetta = "Azienda", etichettaInversa = "Pratiche", obbligatoria = false, attiva = true,
        });
        var defId = rel.GetProperty("id").GetInt32();
        await c.PostJsonAsync($"/api/oggetti/{tipo}/records", new { campi = new { nome = "Pratica prova" }, relazioni = new Dictionary<int, int?> { [defId] = azienda } });
        await c.PostJsonAsync("/api/admin/campi-calcolati", new
        {
            entita = "Azienda", oggettoCustomId = tipo, name = "meta", etichetta = "Metà fatturato", tipo = "Numero",
            espressione = "[azienda.fatturato] / 2", ordine = 10, visibileInLista = true, attivo = true,
        });
        var root = new { tipo = "oggetto", oggettoId = tipo };
        var columns = new[] { new { istanza = "radice", campo = "custom.meta" } };
        var without = await c.PostAsync("/api/report/anteprima", new { definizione = new { radice = root, join = Array.Empty<object>(), colonne = columns, filtri = Array.Empty<object>(), ordinamento = Array.Empty<object>() } });
        Assert.Equal(HttpStatusCode.BadRequest, without.StatusCode);
        var with = await c.PostJsonAsync("/api/report/anteprima", new { definizione = new
        {
            radice = root,
            join = new[] { new { id = "azienda", da = "radice", relazioneId = (int?)defId, core = (string?)null, inversa = false, opzionale = false } },
            colonne = columns, filtri = Array.Empty<object>(), ordinamento = Array.Empty<object>(),
        } });
        Assert.Equal(1, with.GetProperty("total").GetInt32());
        Assert.Equal(60d, with.GetProperty("righe")[0][0].GetDouble());
    }

    [Fact]
    public async Task Report_formula_contatto_su_azienda_usa_alias_della_relazione_core()
    {
        var c = await App.ClientAsync();
        var nome = $"Test alias {Guid.NewGuid():N}";
        var azienda = await c.CreaAziendaAsync(nome);
        await c.CreaContattoAsync(azienda, "Alias Test");
        await c.PostJsonAsync("/api/admin/campi-calcolati", new
        {
            entita = "Contatto", name = "etichetta_report", etichetta = "Etichetta", tipo = "Testo",
            espressione = "[azienda.ragioneSociale] & \"!\"", ordine = 10, visibileInLista = true, attivo = true,
        });
        var spec = new
        {
            radice = new { tipo = "contatto", oggettoId = (int?)null },
            join = new[] { new { id = "azienda", da = "radice", relazioneId = (int?)null, core = "azienda", inversa = false, opzionale = false } },
            colonne = new[] { new { istanza = "radice", campo = "custom.etichetta_report" }, new { istanza = "azienda", campo = "ragioneSociale" } },
            filtri = new[] { new { istanza = "azienda", campo = "ragioneSociale", op = "eq", valore = nome } },
            ordinamento = Array.Empty<object>(),
        };
        var result = await c.PostJsonAsync("/api/report/anteprima", new { definizione = spec });
        Assert.Equal(1, result.GetProperty("total").GetInt32());
        Assert.Equal(nome + "!", result.GetProperty("righe")[0][0].GetString());
    }

    [Fact]
    public async Task Report_applica_filtri_ordinamento_e_join_opzionale()
    {
        var c = await App.ClientAsync();
        var nome = $"Filtro {Guid.NewGuid():N}";
        var azienda = await c.CreaAziendaAsync(nome);
        await c.CreaContattoAsync(azienda, "Alfa Test");
        await c.CreaContattoAsync(azienda, "Zeta Test");
        var spec = new
        {
            radice = new { tipo = "azienda", oggettoId = (int?)null },
            join = new[] { new { id = "contatti", da = "radice", relazioneId = (int?)null, core = "contatti", inversa = true, opzionale = true } },
            colonne = new[] { new { istanza = "radice", campo = "ragioneSociale" }, new { istanza = "contatti", campo = "nomeCompleto" } },
            filtri = new[] { new { istanza = "radice", campo = "ragioneSociale", op = "eq", valore = nome.ToUpperInvariant() } },
            ordinamento = new[] { new { istanza = "contatti", campo = "nomeCompleto", desc = true } },
        };
        var result = await c.PostJsonAsync("/api/report/anteprima", new { definizione = spec });
        Assert.Equal(2, result.GetProperty("total").GetInt32());
        Assert.Equal("Zeta Test", result.GetProperty("righe")[0][1].GetString());
        Assert.Equal("Alfa Test", result.GetProperty("righe")[1][1].GetString());

        var senzaContatti = $"Senza contatti {Guid.NewGuid():N}";
        await c.CreaAziendaAsync(senzaContatti);
        var emptySpec = new
        {
            spec.radice, spec.join, spec.colonne,
            filtri = new[] { new { istanza = "radice", campo = "ragioneSociale", op = "eq", valore = senzaContatti } },
            spec.ordinamento,
        };
        var empty = await c.PostJsonAsync("/api/report/anteprima", new { definizione = emptySpec });
        Assert.Equal(1, empty.GetProperty("total").GetInt32());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, empty.GetProperty("righe")[0][1].ValueKind);
    }

    [Fact]
    public async Task Report_filtro_data_supporta_date_literal_relativi()
    {
        var c = await App.ClientAsync();
        var marker = $"Literal {Guid.NewGuid():N}";
        await c.CreaAziendaAsync(marker);
        var result = await c.PostJsonAsync("/api/report/anteprima", new
        {
            definizione = new
            {
                radice = new { tipo = "azienda", oggettoId = (int?)null },
                join = Array.Empty<object>(),
                colonne = new[] { new { istanza = "radice", campo = "ragioneSociale" } },
                filtri = new object[]
                {
                    new { istanza = "radice", campo = "ragioneSociale", op = "eq", valore = marker },
                    new { istanza = "radice", campo = "createdAt", op = "eq", valore = "TODAY" },
                },
                ordinamento = Array.Empty<object>(),
            },
        });
        Assert.Equal(1, result.GetProperty("total").GetInt64());
        Assert.Equal(marker, result.GetProperty("righe")[0][0].GetString());
    }

    [Fact]
    public async Task Report_rifiuta_due_espansioni_e_non_esegue_sql_arbitrario()
    {
        var c = await App.ClientAsync();
        var spec = new
        {
            radice = new { tipo = "azienda", oggettoId = (int?)null },
            join = new[]
            {
                new { id = "primi", da = "radice", relazioneId = (int?)null, core = "contatti", inversa = true, opzionale = true },
                new { id = "secondi", da = "radice", relazioneId = (int?)null, core = "contatti", inversa = true, opzionale = true },
            },
            colonne = new[] { new { istanza = "radice", campo = "ragioneSociale" } },
            filtri = Array.Empty<object>(), ordinamento = Array.Empty<object>(),
        };
        var response = await c.PostAsync("/api/report/anteprima", new { definizione = spec });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private static object SpecConFiltri(params object[] filtri) => new
    {
        radice = new { tipo = "azienda", oggettoId = (int?)null },
        join = Array.Empty<object>(),
        colonne = new[] { new { istanza = "radice", campo = "ragioneSociale" } },
        filtri,
        ordinamento = new[] { new { istanza = "radice", campo = "ragioneSociale", desc = false } },
    };

    private static object Contiene(string testo, string? logica = null) =>
        new { istanza = "radice", campo = "ragioneSociale", op = "contains", valore = testo, logica };

    private static List<string> Nomi(System.Text.Json.JsonElement preview) =>
        preview.GetProperty("righe").EnumerateArray().Select(r => r[0].GetString()!).ToList();

    [Fact]
    public async Task Report_filtri_in_OR_tengono_i_record_che_soddisfano_almeno_una_condizione()
    {
        var c = await App.ClientAsync();
        var m = Guid.NewGuid().ToString("N")[..12];
        await c.CreaAziendaAsync($"Or-{m}-alfa");
        await c.CreaAziendaAsync($"Or-{m}-beta");
        await c.CreaAziendaAsync($"Or-{m}-gamma");

        var preview = await c.PostJsonAsync("/api/report/anteprima",
            new { definizione = SpecConFiltri(Contiene($"{m}-alfa"), Contiene($"{m}-beta", "or")) });

        Assert.Equal([$"Or-{m}-alfa", $"Or-{m}-beta"], Nomi(preview));
    }

    [Fact]
    public async Task Report_filtri_AND_si_valuta_prima_di_OR()
    {
        var c = await App.ClientAsync();
        var m = Guid.NewGuid().ToString("N")[..12];
        await c.CreaAziendaAsync($"Prec-{m}-alfa");
        await c.CreaAziendaAsync($"Prec-{m}-beta");
        await c.CreaAziendaAsync($"Prec-{m}-gamma");

        // alfa OR marker AND gamma = alfa OR (marker AND gamma): da sinistra a destra sarebbe solo gamma.
        var preview = await c.PostJsonAsync("/api/report/anteprima", new
        {
            definizione = SpecConFiltri(Contiene($"{m}-alfa"), Contiene($"-{m}-", "or"), Contiene("gamma", "and")),
        });

        Assert.Equal([$"Prec-{m}-alfa", $"Prec-{m}-gamma"], Nomi(preview));
    }

    [Fact]
    public async Task Report_filtri_logica_assente_vale_AND_e_valore_non_valido_e_rifiutato()
    {
        var c = await App.ClientAsync();
        var m = Guid.NewGuid().ToString("N")[..12];
        await c.CreaAziendaAsync($"And-{m}-alfa");
        await c.CreaAziendaAsync($"And-{m}-beta");

        var preview = await c.PostJsonAsync("/api/report/anteprima",
            new { definizione = SpecConFiltri(Contiene($"-{m}-"), Contiene("alfa")) });
        Assert.Equal([$"And-{m}-alfa"], Nomi(preview));

        var errato = await c.PostAsync("/api/report/anteprima",
            new { definizione = SpecConFiltri(Contiene($"-{m}-"), Contiene("alfa", "xor")) });
        Assert.Equal(HttpStatusCode.BadRequest, errato.StatusCode);
    }
}
