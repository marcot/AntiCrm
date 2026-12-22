using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using AntiCrm.Api.Domain;
using Xunit;

namespace AntiCrm.Api.Tests;

/// <summary>Criteri di accettazione dei report non coperti da ReportTests.</summary>
public class ReportCoperturaTests(TestApp app) : ApiTest(app)
{
    private static object Join(string id, string da, int? relazioneId = null, string? core = null, bool inversa = false, bool opzionale = false) =>
        new { id, da, relazioneId, core, inversa, opzionale };

    private static object Campo(string istanza, string campo) => new { istanza, campo };

    private static object Filtro(string istanza, string campo, string op, object? valore) => new { istanza, campo, op, valore };

    private static async Task<int> OggettoAsync(ApiClient c, string nome) =>
        (await c.PostJsonAsync("/api/admin/oggetti", new { name = $"o_{Guid.NewGuid():N}"[..20], nome, plurale = nome + "i", attivo = true }))
            .GetProperty("id").GetInt32();

    private static async Task<int> RelazioneAsync(ApiClient c, string sorgenteTipo, int? sorgenteOggettoId, string destinazioneTipo, int? destinazioneOggettoId) =>
        (await c.PostJsonAsync("/api/admin/relazioni", new
        {
            sorgenteTipo, sorgenteOggettoId, destinazioneTipo, destinazioneOggettoId,
            name = $"r_{Guid.NewGuid():N}"[..12], etichetta = "Collegato", etichettaInversa = "Collegati", obbligatoria = false, attiva = true,
        })).GetProperty("id").GetInt32();

    private static async Task<int> SalvaAsync(ApiClient c, object spec) =>
        (await c.PostJsonAsync("/api/report", new { nome = $"Report {Guid.NewGuid():N}", condiviso = false, definizione = spec }))
            .GetProperty("id").GetInt32();

    private static Task<HttpResponseMessage> ExportAsync(ApiClient c, int id, string format) =>
        c.PostAsync($"/api/report/{id}/export?format={format}", new { });

    [Fact]
    public async Task Filtro_sul_collegato_esclude_le_righe_senza_collegamento_anche_con_join_opzionale()
    {
        var c = await App.ClientAsync();
        var prefisso = $"Filtrocoll {Guid.NewGuid():N}";
        var conContatto = await c.CreaAziendaAsync(prefisso + " A");
        await c.CreaAziendaAsync(prefisso + " B");
        await c.CreaContattoAsync(conContatto, "Ugo Cercato");
        object Spec(params object[] filtri) => new
        {
            radice = new { tipo = "azienda", oggettoId = (int?)null },
            join = new[] { Join("contatti", "radice", core: "contatti", inversa: true, opzionale: true) },
            colonne = new[] { Campo("radice", "ragioneSociale"), Campo("contatti", "nomeCompleto") },
            filtri, ordinamento = Array.Empty<object>(),
        };

        var tutte = await c.PostJsonAsync("/api/report/anteprima", new { definizione = Spec(Filtro("radice", "ragioneSociale", "startsWith", prefisso)) });
        Assert.Equal(2, tutte.GetProperty("total").GetInt64());
        var filtrate = await c.PostJsonAsync("/api/report/anteprima", new
        {
            definizione = Spec(Filtro("radice", "ragioneSociale", "startsWith", prefisso), Filtro("contatti", "nomeCompleto", "contains", "Cercato")),
        });
        Assert.Equal(1, filtrate.GetProperty("total").GetInt64());
        Assert.Equal(prefisso + " A", filtrate.GetProperty("righe")[0][0].GetString());
    }

    [Fact]
    public async Task Relazione_con_sorgente_azienda_si_attraversa_in_verso_inverso()
    {
        var c = await App.ClientAsync();
        var commessa = await OggettoAsync(c, "Commessa");
        var def = await RelazioneAsync(c, "azienda", null, "oggetto", commessa);
        var rec = (await c.PostJsonAsync($"/api/oggetti/{commessa}/records", new { campi = new { nome = $"Commessa {Guid.NewGuid():N}" } }))
            .GetProperty("id").GetInt32();
        foreach (var nome in new[] { "Inversa Uno", "Inversa Due" })
        {
            var az = await c.CreaAziendaAsync($"{nome} {Guid.NewGuid():N}");
            await ApiClient.Ok(await c.PutAsync($"/api/relazioni/{def}/record/{az}", new { destinazioneId = rec }));
        }
        var spec = new
        {
            radice = new { tipo = "oggetto", oggettoId = commessa },
            join = new[] { Join("aziende", "radice", relazioneId: def, inversa: true) },
            colonne = new[] { Campo("radice", "titolo"), Campo("aziende", "ragioneSociale") },
            filtri = Array.Empty<object>(),
            ordinamento = new[] { new { istanza = "aziende", campo = "ragioneSociale", desc = false } },
        };
        var r = await c.PostJsonAsync("/api/report/anteprima", new { definizione = spec });
        Assert.Equal(2, r.GetProperty("total").GetInt64());
        Assert.StartsWith("Inversa Due", r.GetProperty("righe")[0][1].GetString());
        Assert.StartsWith("Inversa Uno", r.GetProperty("righe")[1][1].GetString());

        // Due espansioni restano vietate anche quando la prima è una relazione configurata.
        var doppia = new
        {
            spec.radice,
            join = new[] { Join("aziende", "radice", relazioneId: def, inversa: true), Join("contatti", "aziende", core: "contatti", inversa: true) },
            spec.colonne, spec.filtri, spec.ordinamento,
        };
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsync("/api/report/anteprima", new { definizione = doppia })).StatusCode);
    }

    [Fact]
    public async Task Report_salvato_con_campo_o_relazione_disattivati_da_errore_che_li_nomina()
    {
        var c = await App.ClientAsync();
        var tipo = await OggettoAsync(c, "Pratica");
        var campo = new { name = "fase", etichetta = "Fase", tipo = "Testo", opzioni = (string[]?)null, obbligatorio = false, ordine = 20, attivo = true };
        var campoId = (await c.PostJsonAsync($"/api/admin/oggetti/{tipo}/campi", campo)).GetProperty("id").GetInt32();
        await c.PostJsonAsync($"/api/oggetti/{tipo}/records", new { campi = new { nome = "Pratica 1", fase = "Avvio" } });
        var conCampo = await SalvaAsync(c, new
        {
            radice = new { tipo = "oggetto", oggettoId = tipo },
            join = Array.Empty<object>(),
            colonne = new[] { Campo("radice", "titolo"), Campo("radice", "custom.fase") },
            filtri = Array.Empty<object>(), ordinamento = Array.Empty<object>(),
        });
        await ApiClient.Ok(await ExportAsync(c, conCampo, "csv"));
        // Il campo è usato dal report: la disattivazione va confermata (issue 01), poi il report dà un errore chiaro.
        Assert.Equal(HttpStatusCode.Conflict, (await c.PutAsync($"/api/admin/oggetti/{tipo}/campi/{campoId}", campo with { attivo = false })).StatusCode);
        await c.PutJsonAsync($"/api/admin/oggetti/{tipo}/campi/{campoId}?conferma=true", campo with { attivo = false });
        var rotto = await ExportAsync(c, conCampo, "csv");
        Assert.Equal(HttpStatusCode.BadRequest, rotto.StatusCode);
        Assert.Contains("custom.fase", await rotto.Content.ReadAsStringAsync());

        var def = await RelazioneAsync(c, "oggetto", tipo, "azienda", null);
        var conRelazione = await SalvaAsync(c, new
        {
            radice = new { tipo = "oggetto", oggettoId = tipo },
            join = new[] { Join("azienda", "radice", relazioneId: def, opzionale: true) },
            colonne = new[] { Campo("radice", "titolo"), Campo("azienda", "ragioneSociale") },
            filtri = Array.Empty<object>(), ordinamento = Array.Empty<object>(),
        });
        var definizione = (await c.GetJsonAsync("/api/admin/relazioni")).EnumerateArray().Single(x => x.GetProperty("id").GetInt32() == def);
        await c.PutJsonAsync($"/api/admin/relazioni/{def}?conferma=true", new
        {
            sorgenteTipo = "oggetto", sorgenteOggettoId = tipo, destinazioneTipo = "azienda", destinazioneOggettoId = (int?)null,
            name = definizione.GetProperty("name").GetString(), etichetta = "Collegato", etichettaInversa = "Collegati", obbligatoria = false, attiva = false,
        });
        var senzaRelazione = await ExportAsync(c, conRelazione, "xlsx");
        Assert.Equal(HttpStatusCode.BadRequest, senzaRelazione.StatusCode);
        Assert.Contains("non è più attiva", await senzaRelazione.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Export_csv_ha_colonne_righe_e_ordine_dell_anteprima_e_neutralizza_le_formule()
    {
        var c = await App.ClientAsync();
        var prefisso = $"Csv{Guid.NewGuid():N}"[..14];
        var az = await c.CreaAziendaAsync($"=SUM(1) {prefisso}");
        foreach (var nome in new[] { "Bruno Primo", "Anna Seconda", "+Carla Terza" })
            await c.CreaContattoAsync(az, nome);
        var spec = new
        {
            radice = new { tipo = "azienda", oggettoId = (int?)null },
            join = new[] { Join("contatti", "radice", core: "contatti", inversa: true) },
            colonne = new[] { Campo("radice", "ragioneSociale"), Campo("contatti", "nomeCompleto") },
            filtri = new[] { Filtro("radice", "ragioneSociale", "contains", prefisso) },
            ordinamento = new[] { new { istanza = "contatti", campo = "nomeCompleto", desc = false } },
        };
        var anteprima = await c.PostJsonAsync("/api/report/anteprima", new { definizione = spec });
        var attese = anteprima.GetProperty("righe").EnumerateArray().Select(r => r[1].GetString()!).ToList();
        Assert.Equal(3, attese.Count);

        var risposta = await ExportAsync(c, await SalvaAsync(c, spec), "csv");
        await ApiClient.Ok(risposta);
        var righe = Encoding.UTF8.GetString(await risposta.Content.ReadAsByteArrayAsync()).TrimStart('﻿')
            .Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(4, righe.Length);
        Assert.Equal(2, righe[0].Split(',').Length);
        var celle = righe.Skip(1).Select(r => Regex.Matches(r, "\"((?:[^\"]|\"\")*)\"").Select(m => m.Groups[1].Value).ToList()).ToList();
        Assert.All(celle, x => Assert.StartsWith("'=SUM(1)", x[0]));
        Assert.Equal(attese.Select(x => x.StartsWith('+') ? "'" + x : x), celle.Select(x => x[1]));
    }

    [Fact]
    public async Task Anteprima_ultima_pagina_e_pdf_su_piu_pagine()
    {
        var c = await App.ClientAsync();
        var tipo = await OggettoAsync(c, "Riga");
        App.WithDb(db =>
        {
            for (var i = 1; i <= 60; i++)
                db.RecordOggetto.Add(new RecordOggetto { OggettoCustomId = tipo, Titolo = $"Riga {i:00}", CustomFields = $"{{\"nome\":\"Riga {i:00}\"}}" });
            return db.SaveChanges();
        });
        var spec = new
        {
            radice = new { tipo = "oggetto", oggettoId = tipo },
            join = Array.Empty<object>(),
            colonne = new[] { Campo("radice", "titolo") },
            filtri = Array.Empty<object>(),
            ordinamento = new[] { new { istanza = "radice", campo = "titolo", desc = false } },
        };
        var ultima = await c.PostJsonAsync("/api/report/anteprima", new { definizione = spec, pagina = 2 });
        Assert.Equal(60, ultima.GetProperty("total").GetInt64());
        Assert.Equal(10, ultima.GetProperty("righe").GetArrayLength());
        Assert.Equal("Riga 51", ultima.GetProperty("righe")[0][0].GetString());
        Assert.Equal(0, (await c.PostJsonAsync("/api/report/anteprima", new { definizione = spec, pagina = 3 })).GetProperty("righe").GetArrayLength());

        var paginaPersonalizzata = await c.PostJsonAsync("/api/report/anteprima", new { definizione = spec, pagina = 2, perPagina = 25 });
        Assert.Equal(25, paginaPersonalizzata.GetProperty("righe").GetArrayLength());
        Assert.Equal("Riga 26", paginaPersonalizzata.GetProperty("righe")[0][0].GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsync("/api/report/anteprima", new { definizione = spec, perPagina = 30 })).StatusCode);

        var pdf = await ExportAsync(c, await SalvaAsync(c, spec), "pdf");
        await ApiClient.Ok(pdf);
        var testo = Encoding.Latin1.GetString(await pdf.Content.ReadAsByteArrayAsync());
        Assert.Equal(3, Regex.Matches(testo, @"/Type /Page\b(?!s)").Count); // 27 righe per pagina
        Assert.Contains("(3 / 3)", testo);
        Assert.Contains("(Riga 60)", testo);
    }

    [Fact]
    public async Task Pdf_rende_i_caratteri_WinAnsi_e_segna_quelli_fuori_repertorio()
    {
        var c = await App.ClientAsync();
        var tipo = await OggettoAsync(c, "Testo");
        foreach (var nome in new[] { "€ 100", "L’Aquila", "“citazione” – fine…", "Łódź" })
            await c.PostJsonAsync($"/api/oggetti/{tipo}/records", new { campi = new { nome } });
        var spec = new
        {
            radice = new { tipo = "oggetto", oggettoId = tipo },
            join = Array.Empty<object>(),
            colonne = new[] { Campo("radice", "titolo") },
            filtri = Array.Empty<object>(), ordinamento = Array.Empty<object>(),
        };
        var pdf = await ExportAsync(c, await SalvaAsync(c, spec), "pdf");
        await ApiClient.Ok(pdf);
        var testo = Encoding.Latin1.GetString(await pdf.Content.ReadAsByteArrayAsync());
        Assert.Contains("(\u0080 100)", testo);
        Assert.Contains("(L\u0092Aquila)", testo);
        Assert.Contains("(\u0093citazione\u0094 \u0096 fine\u0085)", testo);
        Assert.Contains("(?\u00F3d?)", testo); // ó è in WinAnsi, Ł e ź no
    }

    [Fact]
    public async Task Export_oltre_il_limite_del_formato_da_errore_e_non_un_file_parziale()
    {
        var c = await App.ClientAsync();
        var tipo = await OggettoAsync(c, "Massa");
        App.WithDb(db =>
        {
            for (var i = 0; i < 301; i++)
                db.RecordOggetto.Add(new RecordOggetto { OggettoCustomId = tipo, Titolo = $"M{i}", CustomFields = $"{{\"nome\":\"M{i}\"}}" });
            return db.SaveChanges();
        });
        var spec = new
        {
            radice = new { tipo = "oggetto", oggettoId = tipo },
            join = Array.Empty<object>(),
            colonne = new[] { Campo("radice", "titolo") },
            filtri = Array.Empty<object>(), ordinamento = Array.Empty<object>(),
        };
        var id = await SalvaAsync(c, spec);
        var pdf = await ExportAsync(c, id, "pdf");
        Assert.Equal(HttpStatusCode.BadRequest, pdf.StatusCode);
        Assert.Contains("301 righe", await pdf.Content.ReadAsStringAsync());
        await ApiClient.Ok(await ExportAsync(c, id, "csv")); // il limite tabellare è più alto

        var nove = await SalvaAsync(c, new
        {
            spec.radice, spec.join,
            colonne = Enumerable.Range(0, 9).Select(_ => Campo("radice", "titolo")).ToArray(),
            spec.filtri, spec.ordinamento,
        });
        var largo = await ExportAsync(c, nove, "pdf");
        Assert.Equal(HttpStatusCode.BadRequest, largo.StatusCode);
        Assert.Contains("8 colonne", await largo.Content.ReadAsStringAsync());
    }
}
