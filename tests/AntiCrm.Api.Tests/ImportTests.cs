using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using AntiCrm.Api.Domain;
using Xunit.Abstractions;

namespace AntiCrm.Api.Tests;

public class ImportTests(TestApp app, ITestOutputHelper output) : ApiTest(app)
{
    internal static async Task<JsonElement> UploadAsync(ApiClient c, byte[] bytes, string nome)
    {
        using var form = new MultipartFormDataContent();
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(content, "file", nome);
        var r = await c.Http.PostAsync("/api/import/upload", form);
        await ApiClient.Ok(r);
        return JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;
    }

    internal static async Task<JsonElement> AnalizzaEApplicaAsync(ApiClient c, object cfg, bool applica = true)
    {
        var lotto = await c.PostJsonAsync("/api/import/analizza", cfg);
        if (!applica) return lotto;
        return await c.PostJsonAsync($"/api/import/{lotto.GetProperty("id").GetInt32()}/applica", new { });
    }

    [Fact]
    public async Task Template_ScaricatoELettoDallImport_MappaTuttiICampiDaSolo()
    {
        var c = await App.ClientAsync();
        var r = await c.GetAsync("/api/import/template.xlsx");
        await ApiClient.Ok(r);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", r.Content.Headers.ContentType?.MediaType);
        var up = await UploadAsync(c, await r.Content.ReadAsByteArrayAsync(), "template.xlsx");
        // Il foglio dati viene per primo; «Istruzioni» è solo una guida.
        Assert.Equal("Import", up.GetProperty("fogli")[0].GetProperty("nome").GetString());
        var ant = await c.PostJsonAsync("/api/import/anteprima", new { fileId = up.GetProperty("fileId").GetString(), foglio = "Import" });
        var colonne = ant.GetProperty("colonne").EnumerateArray().ToList();
        Assert.NotEmpty(colonne);
        Assert.All(colonne, x => Assert.True(x.GetProperty("suggerito").ValueKind == JsonValueKind.String, x.GetProperty("nome").GetString()));
        Assert.Equal(0, ant.GetProperty("righe").GetInt32());
    }

    [Fact]
    public async Task Template_RestaRiservatoAgliAdmin()
    {
        var anonimo = App.CreateClient();
        Assert.True((await anonimo.GetAsync("/api/import/template.xlsx")).StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden);
    }

    private static byte[] Csv(string s) => Encoding.UTF8.GetBytes(s);

    [Fact]
    public async Task Csv_Upsert_PerPartitaIva_ConContatti()
    {
        var c = await App.ClientAsync();
        var csv = """
            Partita IVA;Nome azienda;Qualifica;fatturato;Citta;Provincia;Nome contatto target;Ruolo;Email
            IT01156360479;01 INFORMATICA S.R.L.;;1.784.999;PESCIA;PT;Roberto Maltagliati;Amministratore Delegato;info@info01.it
            6851241007;@CULT S.R.L.;Non Contattabile;1272286;ROMA;RM;;;
            ;Senza Piva Srl;Poco probabile;;Torino;TO;Anna Neri;CEO;
            """;
        var up = await UploadAsync(c, Csv(csv), "test.csv");
        var fileId = up.GetProperty("fileId").GetString()!;
        var ant = await c.PostJsonAsync("/api/import/anteprima", new { fileId });
        // Ogni colonna porta la lettera del foglio, per ritrovarla in Excel.
        var colonne = ant.GetProperty("colonne").EnumerateArray().ToList();
        Assert.Equal(["A", "B", "C", "D", "E"], colonne.Take(5).Select(x => x.GetProperty("lettera").GetString()));
        Assert.Equal("I", colonne[8].GetProperty("lettera").GetString());
        var mapping = ant.GetProperty("colonne").EnumerateArray()
            .Where(x => x.GetProperty("suggerito").ValueKind == JsonValueKind.String)
            .Select(x => new { colonna = x.GetProperty("indice").GetInt32(), target = x.GetProperty("suggerito").GetString() }).ToList();
        Assert.Equal(9, mapping.Count);

        var cfg = new { fileId, nomeFile = "test.csv", foglio = (string?)null, mapping, chiave = "partitaIva", modalita = "Upsert", svuotaCelleVuote = false, creaQualifiche = false };
        var dry = await AnalizzaEApplicaAsync(c, cfg, applica: false);
        Assert.Equal(3, dry.GetProperty("nuovi").GetInt32());
        Assert.Equal(0, (await c.PostJsonAsync("/api/aziende/query", new { q = "informatica" })).GetProperty("total").GetInt64());

        var lotto = await c.PostJsonAsync($"/api/import/{dry.GetProperty("id").GetInt32()}/applica", new { });
        Assert.Equal("Applicato", lotto.GetProperty("stato").GetString());
        var r = await c.PostJsonAsync("/api/aziende/query", new
        {
            q = "informatica", columns = new[] { "partitaIva", "qualifica", "fatturato", "contattoPrincipale", "contattoEmail" },
        });
        var row = r.GetProperty("rows").EnumerateArray().Single();
        Assert.Equal("01156360479", row.GetProperty("partitaIva").GetString());
        Assert.Equal("Da valutare", row.GetProperty("qualifica").GetString());
        Assert.Equal(1784999d, row.GetProperty("fatturato").GetDouble());
        Assert.Equal("Roberto Maltagliati", row.GetProperty("contattoPrincipale").GetString());

        var cult = (await c.PostJsonAsync("/api/aziende/query", new { q = "06851241007", columns = new[] { "qualifica", "numeroContatti" } }))
            .GetProperty("rows").EnumerateArray().Single();
        Assert.Equal("Non contattabile", cult.GetProperty("qualifica").GetString());
        Assert.Equal(0d, cult.GetProperty("numeroContatti").GetDouble());

        // Storico marcato con il lotto
        var id = row.GetProperty("id").GetInt32();
        var storico = await c.GetJsonAsync($"/api/aziende/{id}/storico");
        Assert.All(storico.GetProperty("rows").EnumerateArray(), s =>
        {
            Assert.Equal("Import", s.GetProperty("origine").GetString());
            Assert.Equal(lotto.GetProperty("id").GetInt32(), s.GetProperty("origineId").GetInt32());
        });

        // Secondo file: aggiorna email, aggiunge un secondo contatto, riga duplicata e P.IVA non valida
        var csv2 = """
            partita_iva,ragione_sociale,nome_contatto,ruolo,email
            01156360479,01 INFORMATICA S.R.L.,Roberto Maltagliati,Amministratore Delegato,roberto.maltagliati@info01.it
            01156360479,01 INFORMATICA S.R.L.,Duplicato,X,
            01156360479X,Errata,,,
            99999999999,Nuova Srl,,,
            """;
        var up2 = await UploadAsync(c, Csv(csv2), "test2.csv");
        var fid2 = up2.GetProperty("fileId").GetString()!;
        var mapping2 = new[]
        {
            new { colonna = 0, target = "azienda.partitaIva" }, new { colonna = 1, target = "azienda.ragioneSociale" },
            new { colonna = 2, target = "contatto.nomeCompleto" }, new { colonna = 3, target = "contatto.ruolo" }, new { colonna = 4, target = "contatto.email" },
        };
        var l2 = await AnalizzaEApplicaAsync(c, new { fileId = fid2, nomeFile = "test2.csv", mapping = mapping2, chiave = "partitaIva", modalita = "SoloAggiornamento", svuotaCelleVuote = false, creaQualifiche = false });
        Assert.Equal(1, l2.GetProperty("aggiornati").GetInt32());
        Assert.Equal(2, l2.GetProperty("errori").GetInt32()); // duplicato + P.IVA errata
        Assert.Equal(1, l2.GetProperty("saltati").GetInt32()); // nessuna corrispondenza
        var righe = await c.GetJsonAsync($"/api/import/{l2.GetProperty("id").GetInt32()}/righe");
        var agg = righe.GetProperty("rows").EnumerateArray().Single(x => x.GetProperty("esito").GetString() == "Aggiornato");
        var d = agg.GetProperty("differenze").EnumerateArray().Single();
        Assert.Equal("contatto.email", d.GetProperty("campo").GetString());
        Assert.Equal("info@info01.it", d.GetProperty("vecchio").GetString());
        var report = await c.Http.GetStringAsync($"/api/import/{l2.GetProperty("id").GetInt32()}/report.csv");
        Assert.Contains("Chiave duplicata nel file", report);
    }

    [Fact]
    public async Task Import_PartitaIvaInConflitto_Porta_Il_Record_Esistente()
    {
        var c = await App.ClientAsync();
        // L'Azienda A possiede la P.IVA; l'Azienda B viene aggiornata via crmKey con la stessa P.IVA: conflitto.
        var piva = "8" + Random.Shared.NextInt64(0, 10_000_000_000).ToString("D10");
        var aId = await c.CreaAziendaAsync($"Conflitto A {Guid.NewGuid():N}", new() { ["partitaIva"] = piva });
        var aCrm = (await c.GetJsonAsync($"/api/aziende/{aId}")).GetProperty("crmKey").GetString();
        var bId = await c.CreaAziendaAsync($"Conflitto B {Guid.NewGuid():N}");
        var bCrm = (await c.GetJsonAsync($"/api/aziende/{bId}")).GetProperty("crmKey").GetString();

        var up = await UploadAsync(c, Csv($"Chiave CRM,Partita IVA\n{bCrm},{piva}\n"), "conflitto.csv");
        var fid = up.GetProperty("fileId").GetString()!;
        var mapping = new[] { new { colonna = 0, target = "azienda.crmKey" }, new { colonna = 1, target = "azienda.partitaIva" } };
        var l = await AnalizzaEApplicaAsync(c, new { fileId = fid, nomeFile = "conflitto.csv", mapping, chiave = "crmKey", modalita = "Upsert", svuotaCelleVuote = false, creaQualifiche = false }, applica: false);

        var righe = await c.GetJsonAsync($"/api/import/{l.GetProperty("id").GetInt32()}/righe");
        var riga = righe.GetProperty("rows").EnumerateArray().Single();
        Assert.Equal("Conflitto", riga.GetProperty("esito").GetString());
        // Il report porta il record esistente che ha bloccato la riga, così l'interfaccia può linkarne la scheda.
        Assert.Equal("Azienda", riga.GetProperty("conflittoEntita").GetString());
        Assert.Equal(aId, riga.GetProperty("conflittoId").GetInt32());
        Assert.Equal(aCrm, riga.GetProperty("conflittoEtichetta").GetString());
    }

    [Fact]
    public async Task Import_EmailInConflitto_Porta_Il_Contatto_Esistente()
    {
        var c = await App.ClientAsync();
        var email = $"duplicato-{Guid.NewGuid():N}@example.com";
        var aId = await c.CreaAziendaAsync($"Email A {Guid.NewGuid():N}");
        var contattoId = await c.CreaContattoAsync(aId, "Contatto esistente", new() { ["email"] = email });
        var contattoCrm = (await c.GetJsonAsync($"/api/contatti/{contattoId}")).GetProperty("crmKey").GetString();
        var bId = await c.CreaAziendaAsync($"Email B {Guid.NewGuid():N}");
        var bCrm = (await c.GetJsonAsync($"/api/aziende/{bId}")).GetProperty("crmKey").GetString();

        var up = await UploadAsync(c, Csv($"Chiave CRM,Nome contatto,Email\n{bCrm},Altro contatto,{email}\n"), "email-conflitto.csv");
        var fid = up.GetProperty("fileId").GetString()!;
        var mapping = new[]
        {
            new { colonna = 0, target = "azienda.crmKey" },
            new { colonna = 1, target = "contatto.nomeCompleto" },
            new { colonna = 2, target = "contatto.email" },
        };
        var l = await AnalizzaEApplicaAsync(c, new { fileId = fid, nomeFile = "email-conflitto.csv", mapping, chiave = "crmKey", modalita = "Upsert", svuotaCelleVuote = false, creaQualifiche = false }, applica: false);

        var righe = await c.GetJsonAsync($"/api/import/{l.GetProperty("id").GetInt32()}/righe");
        var riga = righe.GetProperty("rows").EnumerateArray().Single();
        Assert.Contains("Email", riga.GetProperty("messaggio").GetString());
        Assert.Equal("Contatto", riga.GetProperty("conflittoEntita").GetString());
        Assert.Equal(contattoId, riga.GetProperty("conflittoId").GetInt32());
        Assert.Equal(contattoCrm, riga.GetProperty("conflittoEtichetta").GetString());
    }

    [Fact]
    public async Task CrmKey_AggiornaEsportazionePrecedente()
    {
        var c = await App.ClientAsync();
        var id = await c.CreaAziendaAsync("Export Reimport Srl", new() { ["citta"] = "Asti" });
        var crm = (await c.GetJsonAsync($"/api/aziende/{id}")).GetProperty("crmKey").GetString();
        var up = await UploadAsync(c, Csv($"Chiave CRM,Ragione sociale,Città,Partita IVA\n{crm},Export Reimport Srl,Alba,07207120010\nA-999999,Fantasma,,\n"), "x.csv");
        var fid = up.GetProperty("fileId").GetString()!;
        var mapping = new[] { new { colonna = 0, target = "azienda.crmKey" }, new { colonna = 1, target = "azienda.ragioneSociale" }, new { colonna = 2, target = "azienda.citta" }, new { colonna = 3, target = "azienda.partitaIva" } };
        var l = await AnalizzaEApplicaAsync(c, new { fileId = fid, nomeFile = "x.csv", mapping, chiave = "crmKey", modalita = "Upsert", svuotaCelleVuote = false, creaQualifiche = false });
        Assert.Equal(1, l.GetProperty("aggiornati").GetInt32());
        Assert.Equal(1, l.GetProperty("errori").GetInt32());
        var a = await c.GetJsonAsync($"/api/aziende/{id}");
        Assert.Equal("Alba", a.GetProperty("campi").GetProperty("citta").GetString());
        Assert.Equal("07207120010", a.GetProperty("campi").GetProperty("partitaIva").GetString());
    }

    [Fact]
    public async Task RigheLotto_RicercaTestuale_FiltraPerChiaveMessaggioENumeroRiga()
    {
        var c = await App.ClientAsync();
        var up = await UploadAsync(c, Csv("Partita IVA,Ragione sociale\n90000000001,Ricerca Alfa Srl\n90000000002,Ricerca Beta Srl\n90000000003,Quokka Srl\n"), "ricerca.csv");
        var fid = up.GetProperty("fileId").GetString()!;
        var mapping = new[] { new { colonna = 0, target = "azienda.partitaIva" }, new { colonna = 1, target = "azienda.ragioneSociale" } };
        var l = await AnalizzaEApplicaAsync(c, new { fileId = fid, nomeFile = "ricerca.csv", mapping, chiave = "partitaIva", modalita = "Upsert", svuotaCelleVuote = false, creaQualifiche = false });
        var url = $"/api/import/{l.GetProperty("id").GetInt32()}/righe";
        Assert.Equal(3, (await c.GetJsonAsync(url)).GetProperty("total").GetInt32());
        Assert.Equal(1, (await c.GetJsonAsync($"{url}?q=90000000002")).GetProperty("total").GetInt32());
        Assert.Equal(1, (await c.GetJsonAsync($"{url}?q=quokka")).GetProperty("total").GetInt32());
        Assert.Equal(2, (await c.GetJsonAsync($"{url}?q=ricerca")).GetProperty("total").GetInt32());
        Assert.Equal(1, (await c.GetJsonAsync($"{url}?q=4")).GetProperty("total").GetInt32());
        Assert.Equal(0, (await c.GetJsonAsync($"{url}?q=inesistente")).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task ChiaveEsterna_ComeChiaveDiCorrispondenza()
    {
        var c = await App.ClientAsync();
        var id = await c.CreaAziendaAsync("Chiave Esterna Srl", new() { ["chiave.reportaziende_url"] = "https://www.reportaziende.it/chiave_esterna_srl_to_1" });
        var up = await UploadAsync(c, Csv("link_scheda,dipendenti\nhttp://reportaziende.it/chiave_esterna_srl_to_1/,42\n"), "k.csv");
        var fid = up.GetProperty("fileId").GetString()!;
        var mapping = new[] { new { colonna = 0, target = "azienda.chiave.reportaziende_url" }, new { colonna = 1, target = "azienda.custom.dipendenti" } };
        var l = await AnalizzaEApplicaAsync(c, new { fileId = fid, nomeFile = "k.csv", mapping, chiave = "chiave.reportaziende_url", modalita = "SoloAggiornamento", svuotaCelleVuote = false, creaQualifiche = false });
        Assert.Equal(1, l.GetProperty("aggiornati").GetInt32());
        Assert.Equal(42, (await c.GetJsonAsync($"/api/aziende/{id}")).GetProperty("customFields").GetProperty("dipendenti").GetDecimal());
    }

    [Fact]
    public async Task FileNonSupportato_400()
    {
        var c = await App.ClientAsync();
        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent([1, 2, 3]), "file", "x.exe");
        var r = await c.Http.PostAsync("/api/import/upload", form);
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task CelleVuote_SvuotanoSoloLeColonneImpostate()
    {
        var c = await App.ClientAsync();
        var piva = Random.Shared.NextInt64(10_000_000_000, 99_999_999_999).ToString();
        var nome = $"Celle vuote {Guid.NewGuid():N}";
        var mapping = new[]
        {
            new { colonna = 0, target = "azienda.partitaIva" }, new { colonna = 1, target = "azienda.ragioneSociale" },
            new { colonna = 2, target = "azienda.citta" }, new { colonna = 3, target = "azienda.sito" },
        };
        // Il primo file crea l'Azienda con città e sito.
        var up1 = await UploadAsync(c, Csv($"Partita IVA;Ragione sociale;Citta;Sito\n{piva};{nome};Pescia;www.celle-vuote.it\n"), "celle-1.csv");
        await AnalizzaEApplicaAsync(c, new { fileId = up1.GetProperty("fileId").GetString(), nomeFile = "celle-1.csv", mapping, chiave = "partitaIva", modalita = "Upsert", svuotaCelleVuote = false, creaQualifiche = false });

        // Nel secondo file città e sito sono vuoti: la città si svuota, il sito resta com'era.
        var up2 = await UploadAsync(c, Csv($"Partita IVA;Ragione sociale;Citta;Sito\n{piva};{nome};;\n"), "celle-2.csv");
        var cfg = new
        {
            fileId = up2.GetProperty("fileId").GetString(), nomeFile = "celle-2.csv", mapping, chiave = "partitaIva", modalita = "Upsert",
            // Opzione generale attiva: il sito fa eccezione per la sua colonna.
            svuotaCelleVuote = true, creaQualifiche = false,
            svuotaVuotiPerColonna = new Dictionary<int, bool> { [2] = true, [3] = false },
        };
        var l = await AnalizzaEApplicaAsync(c, cfg);
        Assert.Equal(1, l.GetProperty("aggiornati").GetInt32());

        var righe = await c.GetJsonAsync($"/api/import/{l.GetProperty("id").GetInt32()}/righe");
        var diff = righe.GetProperty("rows").EnumerateArray().Single().GetProperty("differenze").EnumerateArray().ToList();
        Assert.Single(diff);
        Assert.Equal("citta", diff[0].GetProperty("campo").GetString());
        Assert.Equal("Pescia", diff[0].GetProperty("vecchio").GetString());
        Assert.Equal(JsonValueKind.Null, diff[0].GetProperty("nuovo").ValueKind);

        var row = (await c.PostJsonAsync("/api/aziende/query", new { q = piva, columns = new[] { "citta", "sito" } }))
            .GetProperty("rows").EnumerateArray().Single();
        Assert.Equal(JsonValueKind.Null, row.GetProperty("citta").ValueKind);
        Assert.Contains("celle-vuote", row.GetProperty("sito").GetString());
    }

    [Fact]
    public async Task Import_CampoGiaValorizzato_PuoEssereLasciatoInvariato()
    {
        var c = await App.ClientAsync();
        var aziendaId = await c.CreaAziendaAsync($"Sovrascrittura {Guid.NewGuid():N}", new() { ["citta"] = "Roma" });
        var crmKey = (await c.GetJsonAsync($"/api/aziende/{aziendaId}")).GetProperty("crmKey").GetString()!;
        var up = await UploadAsync(c, Csv($"Chiave CRM,Città\n{crmKey},Milano\n"), "sovrascrittura.csv");

        var mapping = new[]
        {
            new { colonna = 0, target = "azienda.crmKey" },
            new { colonna = 1, target = "azienda.citta" },
        };
        var cfg = new
        {
            fileId = up.GetProperty("fileId").GetString(),
            nomeFile = "sovrascrittura.csv",
            mapping,
            chiave = "crmKey",
            modalita = "SoloAggiornamento",
            svuotaCelleVuote = false,
            creaQualifiche = false,
            sovrascriviSeValorizzatoPerColonna = new Dictionary<int, bool> { [1] = false },
        };

        var lotto = await AnalizzaEApplicaAsync(c, cfg);
        Assert.Equal(0, lotto.GetProperty("aggiornati").GetInt32());
        Assert.Equal(1, lotto.GetProperty("invariati").GetInt32());

        var azienda = await c.GetJsonAsync($"/api/aziende/{aziendaId}");
        Assert.Equal("Roma", azienda.GetProperty("campi").GetProperty("citta").GetString());
    }

    [Fact]
    public async Task Import_PaeseESettore_SonoDestinazioniValide()
    {
        var c = await App.ClientAsync();
        var piva = Random.Shared.NextInt64(10_000_000_000, 99_999_999_999).ToString();
        var nome = $"Paese settore {Guid.NewGuid():N}";
        var mapping = new[]
        {
            new { colonna = 0, target = "azienda.partitaIva" }, new { colonna = 1, target = "azienda.ragioneSociale" },
            new { colonna = 2, target = "azienda.paese" }, new { colonna = 3, target = "azienda.settore" },
        };
        var up = await UploadAsync(c, Csv($"Partita IVA;Ragione sociale;Paese;Settore\n{piva};{nome};IT;Software\n"), "paese-settore.csv");
        var l = await AnalizzaEApplicaAsync(c, new { fileId = up.GetProperty("fileId").GetString(), nomeFile = "paese-settore.csv", mapping, chiave = "partitaIva", modalita = "Upsert", svuotaCelleVuote = false, creaQualifiche = false });
        Assert.Equal(1, l.GetProperty("nuovi").GetInt32());
        Assert.Equal(0, l.GetProperty("errori").GetInt32());

        var row = (await c.PostJsonAsync("/api/aziende/query", new { q = piva, columns = new[] { "paese", "settore" } }))
            .GetProperty("rows").EnumerateArray().Single();
        Assert.Equal("IT", row.GetProperty("paese").GetString());
        Assert.Equal("Software", row.GetProperty("settore").GetString());
    }

    internal static string? TrovaFileReale()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var f = dir.GetFiles("FINALE-*.xlsx").FirstOrDefault();
            if (f is not null) return f.FullName;
            dir = dir.Parent;
        }
        return null;
    }
}

/// <summary>Criteri di accettazione sul file reale, su un database dedicato.</summary>
public class ImportFileRealeTests(TestApp app, ITestOutputHelper output) : ApiTest(app)
{
    /// <summary>Criteri di accettazione PRD §8, punti 1–3, sul file reale (se presente nella radice del repository).</summary>
    [Fact]
    public async Task FileReale_FINALE()
    {
        var path = ImportTests.TrovaFileReale();
        if (path is null)
        {
            output.WriteLine("File FINALE-*.xlsx assente: test saltato");
            return;
        }
        var c = await App.ClientAsync();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var up = await ImportTests.UploadAsync(c, await File.ReadAllBytesAsync(path), Path.GetFileName(path));
        var fileId = up.GetProperty("fileId").GetString()!;
        var fogli = up.GetProperty("fogli").EnumerateArray().Select(f => f.GetProperty("nome").GetString()).ToList();
        Assert.Contains("Tutte le aziende", fogli);

        var ant = await c.PostJsonAsync("/api/import/anteprima", new { fileId, foglio = "Tutte le aziende" });
        var colonne = ant.GetProperty("colonne").EnumerateArray().ToList();
        var suggeriti = colonne.Where(x => x.GetProperty("suggerito").ValueKind == JsonValueKind.String).ToList();
        foreach (var x in colonne)
            output.WriteLine($"{x.GetProperty("indice")} {x.GetProperty("nome")} → {x.GetProperty("suggerito")} {(x.GetProperty("soloFormule").GetBoolean() ? "(formule)" : "")}");
        Assert.True(suggeriti.Count >= 25, $"Suggerite solo {suggeriti.Count} colonne");
        var mapping = suggeriti.Select(x => new { colonna = x.GetProperty("indice").GetInt32(), target = x.GetProperty("suggerito").GetString() }).ToList();

        var cfg = new { fileId, nomeFile = up.GetProperty("nome").GetString(), foglio = "Tutte le aziende", mapping, chiave = "partitaIva", modalita = "Upsert", svuotaCelleVuote = false, creaQualifiche = false };
        var dry = await ImportTests.AnalizzaEApplicaAsync(c, cfg, applica: false);
        output.WriteLine($"Dry-run: {dry} in {sw.Elapsed}");
        var lotto = await c.PostJsonAsync($"/api/import/{dry.GetProperty("id").GetInt32()}/applica", new { });
        output.WriteLine($"Applicato: {lotto} in {sw.Elapsed}");
        var errori = await c.GetJsonAsync($"/api/import/{lotto.GetProperty("id").GetInt32()}/righe?esito=Errore");
        foreach (var e in errori.GetProperty("rows").EnumerateArray().Take(20)) output.WriteLine($"Errore: {e}");
        var conflitti = await c.GetJsonAsync($"/api/import/{lotto.GetProperty("id").GetInt32()}/righe?esito=Conflitto");
        foreach (var e in conflitti.GetProperty("rows").EnumerateArray().Take(20)) output.WriteLine($"Conflitto: {e}");

        var totale = (await c.PostJsonAsync("/api/aziende/query", new { pageSize = 1 })).GetProperty("total").GetInt64();
        foreach (var e in (await c.GetJsonAsync($"/api/import/{lotto.GetProperty("id").GetInt32()}/righe?avvisi=true")).GetProperty("rows").EnumerateArray().Take(15))
            output.WriteLine($"Avviso: {e}");
        // 3.501 righe: una ha una P.IVA di 12 cifre (023605520270) ed è segnalata come errore.
        Assert.Equal(1, lotto.GetProperty("errori").GetInt32());
        Assert.Equal(3500, totale);
        var conteggi = App.WithDb(db => db.Aziende.GroupBy(a => a.Qualifica!.Nome).Select(g => new { g.Key, N = g.Count() }).ToDictionary(x => x.Key, x => x.N));
        foreach (var (k, n) in conteggi) output.WriteLine($"{k}: {n}");
        Assert.Equal(3000, conteggi[Qualifica.DaValutare]);
        Assert.Equal(309, conteggi["Poco probabile"]);
        Assert.Equal(127, conteggi["Creata la bozza email"]);
        Assert.Equal(55, conteggi["Contattato via email"]);
        Assert.Equal(8, conteggi[Qualifica.NonContattabile]);
        Assert.Equal(1, conteggi["Già in contatto"]);
        Assert.Equal(0, App.WithDb(db => db.Aziende.Count(a => a.PartitaIva == null)));
        Assert.Equal(0, App.WithDb(db => db.Aziende.Count(a => a.PartitaIva != null && a.PartitaIva.Length != 11)));

        // Ri-import identico: nessuna modifica e nessuna riga di storico
        var storicoPrima = App.WithDb(db => db.Storico.Count());
        var up2 = await ImportTests.UploadAsync(c, await File.ReadAllBytesAsync(path), Path.GetFileName(path));
        var l2 = await ImportTests.AnalizzaEApplicaAsync(c, new { fileId = up2.GetProperty("fileId").GetString(), cfg.nomeFile, cfg.foglio, mapping, cfg.chiave, cfg.modalita, cfg.svuotaCelleVuote, cfg.creaQualifiche });
        output.WriteLine($"Re-import: {l2}");
        Assert.Equal(0, l2.GetProperty("aggiornati").GetInt32());
        Assert.Equal(0, l2.GetProperty("nuovi").GetInt32());
        Assert.Equal(1, l2.GetProperty("errori").GetInt32());
        Assert.Equal(storicoPrima, App.WithDb(db => db.Storico.Count()));

        // Aziende da non contattare: solo aggiornamento, NO → Non contattabile
        var up3 = await ImportTests.UploadAsync(c, await File.ReadAllBytesAsync(path), Path.GetFileName(path));
        var mapping3 = new[] { new { colonna = 0, target = "azienda.partitaIva" }, new { colonna = 2, target = "azienda.qualifica" }, new { colonna = 3, target = "azienda.custom.tipo_account" } };
        var trasformazioni = new[] { new { colonna = 2, mappa = new Dictionary<string, string?> { ["NO"] = "Non contattabile" }, altriVuoti = true } };
        var l3 = await ImportTests.AnalizzaEApplicaAsync(c, new { fileId = up3.GetProperty("fileId").GetString(), nomeFile = "x", foglio = "Aziende da non contattare", mapping = mapping3, trasformazioni, chiave = "partitaIva", modalita = "SoloAggiornamento", svuotaCelleVuote = false, creaQualifiche = false });
        output.WriteLine($"Da non contattare: {l3}");
        Assert.Equal(259, l3.GetProperty("righe").GetInt32());
        Assert.Equal(l3.GetProperty("righe").GetInt32(), l3.GetProperty("aggiornati").GetInt32() + l3.GetProperty("saltati").GetInt32() + l3.GetProperty("invariati").GetInt32());
    }

}
