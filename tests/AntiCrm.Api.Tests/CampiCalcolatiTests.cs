using System.Net;
using System.Text;
using System.Text.Json;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Query;

namespace AntiCrm.Api.Tests;

/// <summary>
/// Campi calcolati: espressione in sintassi Excel compilata in SQL, sola lettura.
/// </summary>
public class CampiCalcolatiTests(TestApp app) : ApiTest(app)
{
    private static object Campo(EntitaTipo entita, string chiave, string etichetta, string tipo, string espressione,
        bool visibile = false, bool attivo = true) =>
        new { entita = entita.ToString(), name = chiave, etichetta, tipo, espressione, ordine = 0, visibileInLista = visibile, attivo };

    private static async Task<int> CreaAsync(ApiClient c, EntitaTipo entita, string chiave, string etichetta, string tipo, string espressione)
    {
        var r = await c.PostJsonAsync("/api/admin/campi-calcolati", Campo(entita, chiave, etichetta, tipo, espressione));
        Assert.Null(r.GetProperty("errore").GetString());
        return r.GetProperty("id").GetInt32();
    }

    private static async Task<string?> ValoreAsync(ApiClient c, EntitaTipo entita, int id, string chiave)
    {
        var r = await c.PostJsonAsync(entita == EntitaTipo.Azienda ? "/api/aziende/query" : "/api/contatti/query",
            new { ids = new[] { id }, columns = new[] { $"custom.{chiave}" }, pageSize = 1 });
        var riga = r.GetProperty("rows").EnumerateArray().First();
        var v = riga.GetProperty($"custom.{chiave}");
        return v.ValueKind == JsonValueKind.Null ? null : v.GetRawText().Trim('"');
    }

    [Fact]
    public async Task Espressione_TestoNumeriDateEConfronti()
    {
        var c = await app.ClientAsync();
        var id = await c.CreaAziendaAsync($"Calcoli {Guid.NewGuid():N}", new()
        {
            ["citta"] = "Torino",
            ["provincia"] = "TO",
            ["fatturato"] = "1000000",
            ["custom.dipendenti"] = "16",
            ["sito"] = "https://esempio.it",
        });
        await CreaAsync(c, EntitaTipo.Azienda, "referente", "Etichetta breve", "Testo", "UPPER(LEFT([citta]; 3)) & \"/\" & [provincia]");
        await CreaAsync(c, EntitaTipo.Azienda, "per_dipendente", "Fatturato per dipendente", "Numero", "[fatturato] / [custom.dipendenti]");
        await CreaAsync(c, EntitaTipo.Azienda, "senza_dipendenti", "Divisione protetta", "Numero",
            "IFERROR([fatturato] / [custom.dipendenti]; \"\")");
        await CreaAsync(c, EntitaTipo.Azienda, "anno_inserimento", "Anno di inserimento", "Numero", "YEAR([createdAt])");
        await CreaAsync(c, EntitaTipo.Azienda, "grande", "Grande", "Booleano", "[fatturato] > 500000");
        await CreaAsync(c, EntitaTipo.Azienda, "protocollo", "Sito con protocollo", "Testo",
            "IF(ISBLANK([sito]); \"\"; IF(LEFT([sito]; 4) = \"http\"; [sito]; \"https://\" & [sito]))");
        await CreaAsync(c, EntitaTipo.Azienda, "mesi", "Mesi", "Numero", "ROUND((TODAY() - [createdAt]) / 30; 0)");

        Assert.Equal("TOR/TO", await ValoreAsync(c, EntitaTipo.Azienda, id, "referente"));
        Assert.Equal("62500", await ValoreAsync(c, EntitaTipo.Azienda, id, "per_dipendente"));
        Assert.Equal("62500", await ValoreAsync(c, EntitaTipo.Azienda, id, "senza_dipendenti"));
        Assert.Equal(DateTime.UtcNow.Year.ToString(), await ValoreAsync(c, EntitaTipo.Azienda, id, "anno_inserimento"));
        Assert.Equal("true", await ValoreAsync(c, EntitaTipo.Azienda, id, "grande"));
        Assert.Equal("https://esempio.it", await ValoreAsync(c, EntitaTipo.Azienda, id, "protocollo"));
        Assert.Equal("0", await ValoreAsync(c, EntitaTipo.Azienda, id, "mesi"));
    }

    [Fact]
    public async Task Espressione_ValoriVuotiEDivisionePerZero()
    {
        var c = await app.ClientAsync();
        var id = await c.CreaAziendaAsync($"Vuoti {Guid.NewGuid():N}", new() { ["citta"] = "Roma" });
        await CreaAsync(c, EntitaTipo.Azienda, "citta_upper", "Città", "Testo", "UPPER([citta])");
        await CreaAsync(c, EntitaTipo.Azienda, "rapporto", "Rapporto", "Numero", "[fatturato] / [custom.dipendenti]");
        await CreaAsync(c, EntitaTipo.Azienda, "nota", "Nota", "Testo", "\"città: \" & [citta] & \" - \" & [provincia]");
        await CreaAsync(c, EntitaTipo.Azienda, "vuoto", "Vuoto", "Booleano", "ISBLANK([provincia])");

        Assert.Equal("ROMA", await ValoreAsync(c, EntitaTipo.Azienda, id, "citta_upper"));
        // Niente valori: nullo, non zero e non errore.
        Assert.Null(await ValoreAsync(c, EntitaTipo.Azienda, id, "rapporto"));
        Assert.Equal("città: Roma - ", await ValoreAsync(c, EntitaTipo.Azienda, id, "nota"));
        Assert.Equal("true", await ValoreAsync(c, EntitaTipo.Azienda, id, "vuoto"));
    }

    [Fact]
    public async Task CampoCalcolato_SiFiltraEOrdinaComeUnaColonnaNormale()
    {
        var c = await app.ClientAsync();
        var suffisso = Guid.NewGuid().ToString("N")[..8];
        var piccola = await c.CreaAziendaAsync($"Piccola {suffisso}", new() { ["fatturato"] = "1000", ["custom.dipendenti"] = "10" });
        var grande = await c.CreaAziendaAsync($"Grande {suffisso}", new() { ["fatturato"] = "100000", ["custom.dipendenti"] = "10" });
        await CreaAsync(c, EntitaTipo.Azienda, "per_dipendente_f", "Fatturato per dipendente", "Numero", "[fatturato] / [custom.dipendenti]");

        var filtrato = await c.PostJsonAsync("/api/aziende/query", new
        {
            filters = new[] { new { field = "custom.per_dipendente_f", op = "gte", value = 5000 } },
            columns = new[] { "ragioneSociale", "custom.per_dipendente_f" },
        });
        var righe = filtrato.GetProperty("rows").EnumerateArray().ToList();
        Assert.Contains(righe, r => r.GetProperty("ragioneSociale").GetString() == $"Grande {suffisso}");
        Assert.DoesNotContain(righe, r => r.GetProperty("ragioneSociale").GetString() == $"Piccola {suffisso}");

        var ordinato = await c.PostJsonAsync("/api/aziende/query", new
        {
            q = suffisso,
            sort = new[] { new { field = "custom.per_dipendente_f", desc = true } },
            columns = new[] { "ragioneSociale" },
        });
        Assert.Equal($"Grande {suffisso}", ordinato.GetProperty("rows")[0].GetProperty("ragioneSociale").GetString());
        Assert.NotEqual(0, piccola);
        Assert.NotEqual(0, grande);
    }

    [Fact]
    public async Task CampoCalcolato_NonSiScriveENonSiImporta()
    {
        var c = await app.ClientAsync();
        await CreaAsync(c, EntitaTipo.Azienda, "solo_lettura", "Solo lettura", "Testo", "UPPER([citta])");

        var scrittura = await c.PostAsync("/api/aziende", new { campi = new Dictionary<string, string?> { ["ragioneSociale"] = "X", ["custom.solo_lettura"] = "no" } });
        Assert.Equal(HttpStatusCode.BadRequest, scrittura.StatusCode);

        var target = await c.GetJsonAsync("/api/import/target");
        Assert.DoesNotContain(target.EnumerateArray(), t => t.GetProperty("key").GetString() == "azienda.custom.solo_lettura");
    }

    [Fact]
    public async Task CampiIncatenati_Ecicli()
    {
        var c = await app.ClientAsync();
        var id = await c.CreaAziendaAsync($"Incatenati {Guid.NewGuid():N}", new() { ["fatturato"] = "1000" });
        await CreaAsync(c, EntitaTipo.Azienda, "livello1_cc", "Livello 1", "Numero", "[fatturato] / 10");
        await CreaAsync(c, EntitaTipo.Azienda, "livello2_cc", "Livello 2", "Numero", "[custom.livello1_cc] * 2");
        await CreaAsync(c, EntitaTipo.Azienda, "livello3_cc", "Livello 3", "Numero", "[custom.livello2_cc] + 1");
        Assert.Equal("201", await ValoreAsync(c, EntitaTipo.Azienda, id, "livello3_cc"));

        // Il quarto livello supera il tetto: rifiutato con un messaggio, non salvato a metà.
        var troppo = await c.PostAsync("/api/admin/campi-calcolati", Campo(EntitaTipo.Azienda, "livello4_cc", "Livello 4", "Numero", "[custom.livello3_cc] + 1"));
        Assert.Equal(HttpStatusCode.BadRequest, troppo.StatusCode);

        // Ciclo: il riferimento incrociato viene intercettato al salvataggio.
        var ciclo = await c.PostAsync("/api/admin/campi-calcolati", Campo(EntitaTipo.Azienda, "ciclo_cc", "Ciclo", "Numero", "[custom.ciclo_cc] + 1"));
        Assert.Equal(HttpStatusCode.BadRequest, ciclo.StatusCode);
    }

    [Fact]
    public async Task VlookupENote_SpiegatiNellErrore()
    {
        var c = await app.ClientAsync();
        var errore = await c.PostAsync("/api/admin/campi-calcolati", Campo(EntitaTipo.Azienda, "vlookup_cc", "VLOOKUP", "Testo", "VLOOKUP([citta]; A:B; 2; FALSE)"));
        Assert.Equal(HttpStatusCode.BadRequest, errore.StatusCode);
        Assert.Contains("VLOOKUP", await errore.Content.ReadAsStringAsync());

        var chiave = await c.PostAsync("/api/admin/campi-calcolati", Campo(EntitaTipo.Azienda, "Chiave Brutta", "X", "Testo", "1"));
        Assert.Equal(HttpStatusCode.BadRequest, chiave.StatusCode);

        // Una chiave che esiste già come campo custom non è utilizzabile: due colonne con lo stesso nome romperebbero il catalogo.
        var doppione = await c.PostAsync("/api/admin/campi-calcolati", Campo(EntitaTipo.Azienda, "dipendenti", "Dipendenti", "Testo", "1"));
        Assert.Equal(HttpStatusCode.Conflict, doppione.StatusCode);
    }

    [Fact]
    public async Task Validazione_MostraIlValoreSuUnRecord()
    {
        var c = await app.ClientAsync();
        var id = await c.CreaAziendaAsync($"Anteprima {Guid.NewGuid():N}", new() { ["citta"] = "Bologna" });
        var ok = await c.PostJsonAsync("/api/admin/campi-calcolati/valida", new
        {
            entita = "Azienda", name = "prova_cc", etichetta = "Prova", tipo = "Testo", espressione = "UPPER([citta]) & \"!\"",
            ordine = 0, visibileInLista = false, attivo = true, id = (int?)null,
        });
        Assert.Equal("BOLOGNA!", ok.GetProperty("anteprima").GetProperty("valore").GetString());

        // Espressione non valida: l'errore arriva come messaggio dell'API, l'editor lo mostra e basta.
        var ko = await c.PostAsync("/api/admin/campi-calcolati/valida", new
        {
            entita = "Azienda", name = "prova_cc", etichetta = "Prova", tipo = "Testo", espressione = "[campo_inesistente]",
            ordine = 0, visibileInLista = false, attivo = true, id = (int?)null,
        });
        Assert.Equal(HttpStatusCode.BadRequest, ko.StatusCode);
        Assert.Contains("Campo sconosciuto", await ko.Content.ReadAsStringAsync());
        Assert.NotEqual(0, id);
    }

    [Fact]
    public async Task ValoriDelRecord_PerLaScheda()
    {
        var c = await app.ClientAsync();
        var id = await c.CreaAziendaAsync($"Scheda {Guid.NewGuid():N}", new() { ["citta"] = "Napoli" });
        await CreaAsync(c, EntitaTipo.Azienda, "scheda_cc", "Città in maiuscolo", "Testo", "UPPER([citta])");

        var valori = await c.GetJsonAsync($"/api/aziende/{id}/campi-calcolati");
        var riga = valori.GetProperty("righe").EnumerateArray().Single(r => r.GetProperty("chiave").GetString() == "custom.scheda_cc");
        Assert.Equal("Città in maiuscolo", riga.GetProperty("etichetta").GetString());
        Assert.Equal("Testo", riga.GetProperty("tipo").GetString());
        Assert.Equal("NAPOLI", riga.GetProperty("valore").GetString());
    }

    [Fact]
    public async Task CampiCalcolati_SulContattoEPuoLeggereLAzienda()
    {
        var c = await app.ClientAsync();
        var az = await c.CreaAziendaAsync($"ConAzienda {Guid.NewGuid():N}", new() { ["citta"] = "Milano" });
        var co = await c.CreaContattoAsync(az, "Anna Verdi", new() { ["ruolo"] = "CTO" });
        await CreaAsync(c, EntitaTipo.Contatto, "presentazione", "Presentazione", "Testo",
            "[nomeCompleto] & \" (\" & [ruolo] & \") - \" & [azienda.ragioneSociale]");

        var valore = await ValoreAsync(c, EntitaTipo.Contatto, co, "presentazione");
        Assert.StartsWith("Anna Verdi (CTO) - ConAzienda", valore);
    }

    [Fact]
    public async Task Compilatore_ErroriComprensibili()
    {
        var catalogo = new Catalogo([new Colonna("citta", "Città", TipoColonna.Testo, "a.Citta", "Azienda")]);
        Assert.Contains("Campo sconosciuto", Messaggio("UPPER([nope])", catalogo));
        Assert.Contains("non è supportata", Messaggio("SUMIF([citta]; \"x\")", catalogo));
        Assert.Contains("Funzione sconosciuta", Messaggio("PIPPO([citta])", catalogo));
        Assert.Contains("non chiusa", Messaggio("UPPER([citta]", catalogo));
        Assert.Contains("argomenti", Messaggio("LEFT([citta])", catalogo));
        Assert.Contains("punto", Messaggio("1,5", catalogo));
        Assert.Contains("Virgolette non chiuse", Messaggio("\"ciao", catalogo));
    }

    [Fact]
    public async Task Import_ColonnaConFormulaDiventaCampoCalcolato()
    {
        var c = await app.ClientAsync();
        var percorso = Path.Combine(Path.GetTempPath(), $"campi-calcolati-{Guid.NewGuid():N}.xlsx");
        var ragione = $"Formula {Guid.NewGuid():N}";
        try
        {
            using (var wb = new ClosedXML.Excel.XLWorkbook())
            {
                var ws = wb.AddWorksheet("Aziende");
                ws.Cell(1, 1).Value = "Ragione sociale";
                ws.Cell(1, 2).Value = "Partita IVA";
                ws.Cell(1, 3).Value = "Fatturato";
                ws.Cell(1, 4).Value = "Dipendenti";
                ws.Cell(1, 5).Value = "Fatturato per dipendente";
                ws.Cell(1, 6).Value = "Doppio";
                ws.Cell(2, 1).Value = ragione;
                ws.Cell(2, 2).Value = "01234567890";
                ws.Cell(2, 3).Value = 100000;
                ws.Cell(2, 4).Value = 8;
                ws.Cell(2, 5).FormulaA1 = "=IFERROR(C2/D2,\"\")";
                ws.Cell(2, 6).FormulaA1 = "=E2*2";
                wb.SaveAs(percorso);
            }

            var up = await ImportTests.UploadAsync(c, await File.ReadAllBytesAsync(percorso), Path.GetFileName(percorso));
            var fileId = up.GetProperty("fileId").GetString()!;
            var anteprima = await c.PostJsonAsync("/api/import/anteprima", new { fileId });
            var colonnaFormula = anteprima.GetProperty("colonne").EnumerateArray().Single(x => x.GetProperty("indice").GetInt32() == 4);
            // La colonna di sole formule non si importa, ma mostra la sua formula.
            Assert.True(colonnaFormula.GetProperty("soloFormule").GetBoolean());
            Assert.Contains("IFERROR", colonnaFormula.GetProperty("formula").GetString());

            var mapping = new object[]
            {
                new { colonna = 0, target = "azienda.ragioneSociale" },
                new { colonna = 1, target = "azienda.partitaIva" },
                new { colonna = 2, target = "azienda.fatturato" },
                new { colonna = 3, target = "azienda.custom.dipendenti" },
            };
            var senzaDipendenti = await c.PostJsonAsync("/api/import/formula", new { fileId, colonna = 4, mapping = mapping.Take(3).ToArray(), entita = "Azienda" });
            Assert.Null(senzaDipendenti.GetProperty("espressione").GetString());
            Assert.Contains("colonna D", senzaDipendenti.GetProperty("errore").GetString());

            // Dopo aver associato la colonna mancante, la stessa formula viene tradotta nei riferimenti CRM.
            var tradotta = await c.PostJsonAsync("/api/import/formula", new { fileId, colonna = 4, mapping, entita = "Azienda" });
            Assert.Null(tradotta.GetProperty("errore").GetString());
            var espressione = tradotta.GetProperty("espressione").GetString()!;
            Assert.Equal("IFERROR([fatturato]/[custom.dipendenti],\"\")", espressione);

            // Le altre colonne calcolate si passano al traduttore come riferimenti virtuali,
            // non come destinazioni di import: anche una formula che legge una formula si converte.
            var mappingFormula = mapping.Concat([new { colonna = 4, target = "azienda.custom.fatturato_per_dipendente" }]).ToArray();
            var dipendente = await c.PostJsonAsync("/api/import/formula", new { fileId, colonna = 5, mapping = mappingFormula, entita = "Azienda" });
            Assert.Null(dipendente.GetProperty("errore").GetString());
            Assert.Equal("[custom.fatturato_per_dipendente]*2", dipendente.GetProperty("espressione").GetString());

            var cfg = new
            {
                fileId, nomeFile = "prova.xlsx", foglio = "Aziende", mapping, chiave = "partitaIva",
                modalita = "Upsert", svuotaCelleVuote = false, creaQualifiche = false,
                calcolati = new[]
                {
                    new { colonna = 4, entita = "Azienda", chiave = "fatturato_per_dipendente", etichetta = "Fatturato per dipendente",
                        tipo = "Numero", espressione, visibileInLista = true },
                },
            };
            var lotto = await ImportTests.AnalizzaEApplicaAsync(c, cfg);
            Assert.Equal(1, lotto.GetProperty("nuovi").GetInt32());

            // Il campo esiste, è in elenco grazie al mapping, e non è una destinazione di import né un campo scrivibile.
            var azienda = (await c.PostJsonAsync("/api/aziende/query", new { q = ragione, columns = new[] { "custom.fatturato_per_dipendente" } }))
                .GetProperty("rows")[0];
            Assert.Equal("12500", azienda.GetProperty("custom.fatturato_per_dipendente").GetRawText());
            var target = await c.GetJsonAsync("/api/import/target");
            Assert.DoesNotContain(target.EnumerateArray(), t => t.GetProperty("key").GetString() == "azienda.custom.fatturato_per_dipendente");
        }
        finally
        {
            File.Delete(percorso);
        }
    }

    [Fact]
    public async Task Import_FormulaCheLeggeCampiDelContatto_SuggerisceLEntitaGiusta()
    {
        var c = await app.ClientAsync();
        var percorso = Path.Combine(Path.GetTempPath(), $"prompt-contatto-{Guid.NewGuid():N}.xlsx");
        var suffisso = Guid.NewGuid().ToString("N")[..8];
        var nome = $"Ugo {suffisso}";
        var sito = $"https://esempio-{suffisso}.it";
        var piva = Random.Shared.NextInt64(10_000_000_000, 99_999_999_999).ToString();
        try
        {
            using (var wb = new ClosedXML.Excel.XLWorkbook())
            {
                var ws = wb.AddWorksheet("Aziende");
                ws.Cell(1, 1).Value = "Ragione sociale";
                ws.Cell(1, 2).Value = "Partita IVA";
                ws.Cell(1, 3).Value = "Sito";
                ws.Cell(1, 4).Value = "Nome contatto target";
                ws.Cell(1, 5).Value = "Ruolo";
                ws.Cell(1, 6).Value = "LinkedIn";
                ws.Cell(1, 7).Value = "Prompt";
                ws.Cell(2, 1).Value = $"Prompt {suffisso}";
                ws.Cell(2, 2).Value = piva;
                ws.Cell(2, 3).Value = sito;
                ws.Cell(2, 4).Value = nome;
                ws.Cell(2, 5).Value = "CTO";
                ws.Cell(2, 6).Value = "https://www.linkedin.com/in/ugo";
                ws.Cell(2, 7).FormulaA1 = $"=\"Trova l'email di \" & D2 & \" dell'azienda \" & C2 & \" con il ruolo \" & E2 & \" e profilo Linkedin \" & F2";
                wb.SaveAs(percorso);
            }

            var up = await ImportTests.UploadAsync(c, await File.ReadAllBytesAsync(percorso), Path.GetFileName(percorso));
            var fileId = up.GetProperty("fileId").GetString()!;
            var mapping = new object[]
            {
                new { colonna = 0, target = "azienda.ragioneSociale" },
                new { colonna = 1, target = "azienda.partitaIva" },
                new { colonna = 2, target = "azienda.sito" },
                new { colonna = 3, target = "contatto.nomeCompleto" },
                new { colonna = 4, target = "contatto.ruolo" },
                new { colonna = 5, target = "contatto.linkedIn" },
            };

            // Entità Azienda (il default del wizard): la formula cita colonne del Contatto, quindi il
            // campo calcolato può esistere solo sul Contatto: il messaggio lo dice e l'entità arriva suggerita.
            var azienda = await c.PostJsonAsync("/api/import/formula", new { fileId, colonna = 6, mapping, entita = "Azienda" });
            Assert.Null(azienda.GetProperty("espressione").GetString());
            Assert.Contains("campo del Contatto", azienda.GetProperty("errore").GetString());
            Assert.Equal("Contatto", azienda.GetProperty("entitaSuggerita").GetString());

            // Sul Contatto la stessa formula si traduce nei riferimenti ai campi mappati.
            var contatto = await c.PostJsonAsync("/api/import/formula", new { fileId, colonna = 6, mapping, entita = "Contatto" });
            Assert.Null(contatto.GetProperty("errore").GetString());
            var espressione = contatto.GetProperty("espressione").GetString()!;
            Assert.Equal("\"Trova l'email di \" & [nomeCompleto] & \" dell'azienda \" & [azienda.sito] & \" con il ruolo \" & [ruolo] & \" e profilo Linkedin \" & [linkedIn]", espressione);
            Assert.Equal(JsonValueKind.Null, contatto.GetProperty("entitaSuggerita").ValueKind);

            // End-to-end: l'import crea il campo calcolato e il valore è ricalcolato dai campi del record.
            var cfg = new
            {
                fileId, nomeFile = "prompt.xlsx", foglio = "Aziende", mapping, chiave = "partitaIva",
                modalita = "Upsert", svuotaCelleVuote = false, creaQualifiche = false,
                calcolati = new[]
                {
                    new { colonna = 6, entita = "Contatto", chiave = "prompt_email", etichetta = "Prompt email",
                        tipo = "TestoLungo", espressione, visibileInLista = false },
                },
            };
            var lotto = await ImportTests.AnalizzaEApplicaAsync(c, cfg);
            Assert.Equal(1, lotto.GetProperty("nuovi").GetInt32());

            var riga = (await c.PostJsonAsync("/api/contatti/query", new { q = nome, columns = new[] { "nomeCompleto", "custom.prompt_email" } }))
                .GetProperty("rows")[0];
            Assert.Equal(nome, riga.GetProperty("nomeCompleto").GetString());
            Assert.Equal($"Trova l'email di {nome} dell'azienda {sito} con il ruolo CTO e profilo Linkedin https://www.linkedin.com/in/ugo",
                riga.GetProperty("custom.prompt_email").GetString());
        }
        finally
        {
            File.Delete(percorso);
        }
    }

    [Fact]
    public async Task Import_FormulaNonSupportata_SpiegataNelMapping()
    {
        var c = await app.ClientAsync();
        var percorso = Path.Combine(Path.GetTempPath(), $"formula-ko-{Guid.NewGuid():N}.xlsx");
        try
        {
            using (var wb = new ClosedXML.Excel.XLWorkbook())
            {
                var ws = wb.AddWorksheet("Aziende");
                ws.Cell(1, 1).Value = "Ragione sociale";
                ws.Cell(1, 2).Value = "Partita IVA";
                ws.Cell(1, 3).Value = "Citta";
                ws.Cell(1, 4).Value = "Citta copiata";
                ws.Cell(2, 1).Value = $"Formula KO {Guid.NewGuid():N}";
                ws.Cell(2, 2).Value = "09876543210";
                ws.Cell(2, 3).Value = "Torino";
                ws.Cell(2, 4).FormulaA1 = "=VLOOKUP(C2,C2:C9,1,FALSE)";
                wb.SaveAs(percorso);
            }

            var up = await ImportTests.UploadAsync(c, await File.ReadAllBytesAsync(percorso), Path.GetFileName(percorso));
            var fileId = up.GetProperty("fileId").GetString()!;
            var mapping = new object[]
            {
                new { colonna = 0, target = "azienda.ragioneSociale" },
                new { colonna = 1, target = "azienda.partitaIva" },
                new { colonna = 2, target = "azienda.citta" },
            };
            var tradotta = await c.PostJsonAsync("/api/import/formula", new { fileId, colonna = 3, mapping, entita = "Azienda" });
            var espressione = tradotta.GetProperty("espressione").GetString();
            if (espressione is null)
            {
                // L'intervallo di celle viene rifiutato già in traduzione.
                Assert.Contains("intervall", tradotta.GetProperty("errore").GetString());
                return;
            }

            // La formula si traduce, ma VLOOKUP non è supportata: si scopre prima di applicare l'import.
            var cfg = new
            {
                fileId, nomeFile = "ko.xlsx", foglio = "Aziende", mapping, chiave = "partitaIva",
                modalita = "Upsert", svuotaCelleVuote = false, creaQualifiche = false,
                calcolati = new[]
                {
                    new { colonna = 3, entita = "Azienda", chiave = "vlookup_cc", etichetta = "VLOOKUP", tipo = "Testo",
                        espressione, visibileInLista = false },
                },
            };
            var analisi = await c.PostAsync("/api/import/analizza", cfg);
            Assert.Equal(HttpStatusCode.BadRequest, analisi.StatusCode);
            Assert.Contains("VLOOKUP", await analisi.Content.ReadAsStringAsync());
        }
        finally
        {
            File.Delete(percorso);
        }
    }

    [Fact]
    public async Task Import_CampoCalcolatoSenzaEspressione_SpiegaComeRimediare()
    {
        var c = await app.ClientAsync();
        // Una bozza senza espressione resta nella griglia quando la traduzione della formula fallisce: l'analisi
        // deve spiegare dove rimediare, non restituire il messaggio generico dell'analizzatore.
        var csv = "Ragione sociale;Partita IVA;Fatturato\nBozza senza formula;01114620134;1000\n";
        var up = await ImportTests.UploadAsync(c, Encoding.UTF8.GetBytes(csv), "bozza.csv");
        var fileId = up.GetProperty("fileId").GetString()!;
        var mapping = new object[]
        {
            new { colonna = 0, target = "azienda.ragioneSociale" },
            new { colonna = 1, target = "azienda.partitaIva" },
            new { colonna = 2, target = "azienda.fatturato" },
        };
        var cfg = new
        {
            fileId, nomeFile = "bozza.csv", foglio = (string?)null, mapping, chiave = "partitaIva",
            modalita = "Upsert", svuotaCelleVuote = false, creaQualifiche = false,
            calcolati = new[]
            {
                new { colonna = 2, entita = "Azienda", chiave = "utile_per_dipendente", etichetta = "Utile per dipendente",
                    tipo = "Numero", espressione = "   ", visibileInLista = false },
            },
        };
        var analisi = await c.PostAsync("/api/import/analizza", cfg);
        Assert.Equal(HttpStatusCode.BadRequest, analisi.StatusCode);
        var messaggio = await analisi.Content.ReadAsStringAsync();
        Assert.DoesNotContain("vuota", messaggio);
        Assert.Contains("Utile per dipendente", messaggio);
        Assert.Contains("Espressione mancante", messaggio);
    }

    [Fact]
    public async Task Compila_BozzaDellImport_ValoreERifiuti()
    {
        var c = await app.ClientAsync();
        await c.CreaAziendaAsync($"Compila {Guid.NewGuid():N}", new() { ["fatturato"] = "1000", ["custom.dipendenti"] = "4" });
        // Espressione valida: mostra il valore sul record più recente, senza controlli di chiave.
        var ok = await c.PostJsonAsync("/api/campi-calcolati/compila", new { entita = "Azienda", tipo = "Numero", espressione = "[fatturato] / [custom.dipendenti]" });
        Assert.Equal(250, ok.GetProperty("anteprima").GetProperty("valore").GetDouble());

        // Campo sconosciuto: il messaggio nomina il campo mancante, così si corregge la formula.
        var ko = await c.PostAsync("/api/campi-calcolati/compila", new { entita = "Azienda", tipo = "Numero", espressione = "[custom.inesistente] + 1" });
        Assert.Equal(HttpStatusCode.BadRequest, ko.StatusCode);
        Assert.Contains("Campo sconosciuto", await ko.Content.ReadAsStringAsync());

        // Espressione vuota: rifiutata con messaggio chiaro.
        var vuota = await c.PostAsync("/api/campi-calcolati/compila", new { entita = "Azienda", tipo = "Numero", espressione = "  " });
        Assert.Equal(HttpStatusCode.BadRequest, vuota.StatusCode);
        Assert.Contains("obbligatoria", await vuota.Content.ReadAsStringAsync());
    }

    private static string Messaggio(string espressione, Catalogo catalogo)
    {
        try
        {
            Espressione.Compila(espressione, catalogo, TipoCampoCalcolato.Testo);
            return "";
        }
        catch (EspressioneException ex)
        {
            return ex.Message;
        }
    }
}
