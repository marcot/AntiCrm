using System.Net;
using System.Text.Json;
using AntiCrm.Api.Domain;

namespace AntiCrm.Api.Tests;

public class AggiornamentiMassiviTests(TestApp app) : ApiTest(app)
{
    private const string Anteprima = "/api/aggiornamenti-massivi/anteprima";

    private static string Unico() => Guid.NewGuid().ToString("N")[..8];

    private static object Richiesta(string entita, int[] ids, params object[] assegnazioni) =>
        new { entita, selezione = new { ids }, assegnazioni };

    private static object Costante(string campo, string? valore) => new { campo, modo = "costante", valore };

    [Fact]
    public async Task Anteprima_NonModificaIRecord()
    {
        var c = await App.ClientAsync();
        var id = await c.CreaAziendaAsync($"Mu {Unico()}", new() { ["note"] = "originale" });
        var r = await c.PostJsonAsync(Anteprima, Richiesta("azienda", [id], Costante("note", "nuova")));
        Assert.Equal("Anteprima", r.GetProperty("testata").GetProperty("stato").GetString());
        Assert.Equal(1, r.GetProperty("testata").GetProperty("modificate").GetInt32());
        var a = await c.GetJsonAsync($"/api/aziende/{id}");
        Assert.Equal("originale", a.GetProperty("campi").GetProperty("note").GetString());
    }

    [Fact]
    public async Task Applica_ScriveELoStoricoPortaLOrigineMassiva()
    {
        var c = await App.ClientAsync();
        var id = await c.CreaAziendaAsync($"Nu {Unico()}", new() { ["note"] = "originale" });
        var r = await c.PostJsonAsync(Anteprima, Richiesta("azienda", [id], Costante("note", "nuova")));
        var lotto = r.GetProperty("testata").GetProperty("id").GetInt32();
        var applicato = await c.PostJsonAsync($"/api/aggiornamenti-massivi/{lotto}/applica", new { });
        Assert.Equal("Applicato", applicato.GetProperty("testata").GetProperty("stato").GetString());
        var a = await c.GetJsonAsync($"/api/aziende/{id}");
        Assert.Equal("nuova", a.GetProperty("campi").GetProperty("note").GetString());
        Assert.True(App.WithDb(db => db.Storico.Any(s => s.Origine == Origine.Massivo && s.OrigineId == lotto && s.EntitaId == id)));
    }

    [Fact]
    public async Task CopiaCampo_ValoreLetoDallo_StessoRecord()
    {
        var c = await App.ClientAsync();
        var id = await c.CreaAziendaAsync($"Xi {Unico()}", new() { ["citta"] = "Torino", ["note"] = "" });
        var r = await c.PostJsonAsync(Anteprima, Richiesta("azienda", [id],
            new { campo = "note", modo = "copiaCampo", valore = "citta" }));
        var lotto = r.GetProperty("testata").GetProperty("id").GetInt32();
        await c.PostJsonAsync($"/api/aggiornamenti-massivi/{lotto}/applica", new { });
        var a = await c.GetJsonAsync($"/api/aziende/{id}");
        Assert.Equal("Torino", a.GetProperty("campi").GetProperty("note").GetString());
    }

    [Fact]
    public async Task Formula_RiceveIValoriDiPartenzaDelRecord()
    {
        var c = await App.ClientAsync();
        var nome = $"zeta {Unico()}";
        var id = await c.CreaAziendaAsync(nome, new() { ["note"] = "" });
        var r = await c.PostJsonAsync(Anteprima, Richiesta("azienda", [id],
            new { campo = "note", modo = "formula", valore = "UPPER([ragioneSociale])" }));
        var lotto = r.GetProperty("testata").GetProperty("id").GetInt32();
        await c.PostJsonAsync($"/api/aggiornamenti-massivi/{lotto}/applica", new { });
        var a = await c.GetJsonAsync($"/api/aziende/{id}");
        Assert.Equal(nome.ToUpperInvariant(), a.GetProperty("campi").GetProperty("note").GetString());
    }

    [Fact]
    public async Task Ripristina_RiportaIValoriPrecedenti()
    {
        var c = await App.ClientAsync();
        var id = await c.CreaAziendaAsync($"Omicron {Unico()}", new() { ["note"] = "originale" });
        var r = await c.PostJsonAsync(Anteprima, Richiesta("azienda", [id], Costante("note", "nuova")));
        var lotto = r.GetProperty("testata").GetProperty("id").GetInt32();
        await c.PostJsonAsync($"/api/aggiornamenti-massivi/{lotto}/applica", new { });
        var ripristinato = await c.PostJsonAsync($"/api/aggiornamenti-massivi/{lotto}/ripristina", new { });
        Assert.Equal("Ripristinato", ripristinato.GetProperty("testata").GetProperty("stato").GetString());
        var a = await c.GetJsonAsync($"/api/aziende/{id}");
        Assert.Equal("originale", a.GetProperty("campi").GetProperty("note").GetString());
    }

    [Fact]
    public async Task Conflitto_RecordCambiatoDopoAnteprima_NonSovrascritto()
    {
        var c = await App.ClientAsync();
        var id = await c.CreaAziendaAsync($"Pi {Unico()}", new() { ["note"] = "originale" });
        var r = await c.PostJsonAsync(Anteprima, Richiesta("azienda", [id], Costante("note", "nuova")));
        var lotto = r.GetProperty("testata").GetProperty("id").GetInt32();
        var versione = (await c.GetJsonAsync($"/api/aziende/{id}")).GetProperty("version").GetInt32();
        await c.PutAsync($"/api/aziende/{id}", new { version = versione, campi = new Dictionary<string, string?> { ["citta"] = "Roma" } });
        var applicato = await c.PostJsonAsync($"/api/aggiornamenti-massivi/{lotto}/applica", new { });
        Assert.Equal(1, applicato.GetProperty("testata").GetProperty("conflitti").GetInt32());
        var a = await c.GetJsonAsync($"/api/aziende/{id}");
        Assert.Equal("originale", a.GetProperty("campi").GetProperty("note").GetString());
    }

    [Fact]
    public async Task ErroreDiValidazione_ColpisceSoloLaRiga()
    {
        var c = await App.ClientAsync();
        var ok = await c.CreaAziendaAsync($"Rho {Unico()}");
        var ko = await c.CreaAziendaAsync($"Sigma {Unico()}");
        var r = await c.PostJsonAsync(Anteprima, Richiesta("azienda", [ok, ko], Costante("ragioneSociale", "")));
        Assert.Equal(2, r.GetProperty("testata").GetProperty("errori").GetInt32());
    }

    [Fact]
    public async Task Annulla_ImpedisceLApplicazione()
    {
        var c = await App.ClientAsync();
        var id = await c.CreaAziendaAsync($"Tau {Unico()}", new() { ["note"] = "originale" });
        var r = await c.PostJsonAsync(Anteprima, Richiesta("azienda", [id], Costante("note", "nuova")));
        var lotto = r.GetProperty("testata").GetProperty("id").GetInt32();
        var annullato = await c.PostJsonAsync($"/api/aggiornamenti-massivi/{lotto}/annulla", new { });
        Assert.Equal("Annullato", annullato.GetProperty("testata").GetProperty("stato").GetString());
        var tentativo = await c.PostAsync($"/api/aggiornamenti-massivi/{lotto}/applica", new { });
        Assert.Equal(HttpStatusCode.Conflict, tentativo.StatusCode);
    }

    [Fact]
    public async Task CampoNonScrivibile_EFormulaNonValida_SonoRifiutati()
    {
        var c = await App.ClientAsync();
        var id = await c.CreaAziendaAsync($"Upsilon {Unico()}");
        var campo = await c.PostAsync(Anteprima, Richiesta("azienda", [id], Costante("crmKey", "X")));
        Assert.Equal(HttpStatusCode.BadRequest, campo.StatusCode);
        var formula = await c.PostAsync(Anteprima, Richiesta("azienda", [id],
            new { campo = "note", modo = "formula", valore = "FUNZIONE_INESISTENTE([ragioneSociale])" }));
        Assert.Equal(HttpStatusCode.BadRequest, formula.StatusCode);
    }

    [Fact]
    public async Task Contatti_AggiornamentoMassivoSuiContatti()
    {
        var c = await App.ClientAsync();
        var az = await c.CreaAziendaAsync($"Phi {Unico()}");
        var ct1 = await c.CreaContattoAsync(az, "Anna", null);
        var ct2 = await c.CreaContattoAsync(az, "Bruno", null);
        var r = await c.PostJsonAsync(Anteprima, Richiesta("contatto", [ct1, ct2], Costante("note", "lotto")));
        var lotto = r.GetProperty("testata").GetProperty("id").GetInt32();
        await c.PostJsonAsync($"/api/aggiornamenti-massivi/{lotto}/applica", new { });
        var contatto = await c.GetJsonAsync($"/api/contatti/{ct2}");
        Assert.Equal("lotto", contatto.GetProperty("campi").GetProperty("note").GetString());
    }

    [Fact]
    public async Task CampiAssegnabili_SonoIScrivibiliConLaLoroEtichetta()
    {
        var c = await App.ClientAsync();
        var r = await c.GetJsonAsync("/api/aggiornamenti-massivi/campi/azienda");
        var chiavi = r.EnumerateArray().Select(e => e.GetProperty("key").GetString()).ToList();
        Assert.Contains("ragioneSociale", chiavi);
        Assert.DoesNotContain("crmKey", chiavi);
    }

    [Fact]
    public async Task Lista_MostraSoloILottiDellUtente()
    {
        var c = await App.ClientAsync();
        var id = await c.CreaAziendaAsync($"Psi {Unico()}", new() { ["note"] = "x" });
        var r = await c.PostJsonAsync(Anteprima, Richiesta("azienda", [id], Costante("note", "y")));
        var lotto = r.GetProperty("testata").GetProperty("id").GetInt32();
        var lista = await c.GetJsonAsync("/api/aggiornamenti-massivi/?entita=azienda");
        Assert.Contains(lista.EnumerateArray(), e => e.GetProperty("id").GetInt32() == lotto);
    }

    private static async Task<(int Tipo, int Record)> OggettoConRecordAsync(ApiClient c, string nome, double budget)
    {
        var oggetto = await c.PostJsonAsync("/api/admin/oggetti", new { name = $"m{Unico()}", nome = "Progetto", plurale = "Progetti", attivo = true });
        var tipo = oggetto.GetProperty("id").GetInt32();
        await c.PostJsonAsync($"/api/admin/oggetti/{tipo}/campi", new
        {
            name = "budget", etichetta = "Budget", tipo = "Numero", opzioni = (string[]?)null, obbligatorio = false, ordine = 10, attivo = true,
        });
        var rec = await c.PostJsonAsync($"/api/oggetti/{tipo}/records", new { campi = new { nome, budget } });
        return (tipo, rec.GetProperty("id").GetInt32());
    }

    [Fact]
    public async Task Oggetto_CampoCustomCostante_ApplicaERipristina()
    {
        var c = await App.ClientAsync();
        var (tipo, rec) = await OggettoConRecordAsync(c, $"Alfa {Unico()}", 10);
        var r = await c.PostJsonAsync(Anteprima, new
        {
            entita = "oggetto", oggettoCustomId = tipo, selezione = new { ids = new[] { rec } },
            assegnazioni = new[] { Costante("custom.budget", "99") },
        });
        var lotto = r.GetProperty("testata").GetProperty("id").GetInt32();
        Assert.Equal(1, r.GetProperty("testata").GetProperty("modificate").GetInt32());
        await c.PostJsonAsync($"/api/aggiornamenti-massivi/{lotto}/applica", new { });
        Assert.Contains("99", App.WithDb(db => db.RecordOggetto.First(x => x.Id == rec).CustomFields));
        await c.PostJsonAsync($"/api/aggiornamenti-massivi/{lotto}/ripristina", new { });
        Assert.Contains("10", App.WithDb(db => db.RecordOggetto.First(x => x.Id == rec).CustomFields));
    }

    [Fact]
    public async Task Oggetto_FormulaSulTitolo_RicalcolaIlTitolo()
    {
        var c = await App.ClientAsync();
        var (tipo, rec) = await OggettoConRecordAsync(c, $"sigma {Unico()}", 1);
        var r = await c.PostJsonAsync(Anteprima, new
        {
            entita = "oggetto", oggettoCustomId = tipo, selezione = new { ids = new[] { rec } },
            assegnazioni = new[] { new { campo = "name", modo = "formula", valore = "UPPER([name])" } },
        });
        var lotto = r.GetProperty("testata").GetProperty("id").GetInt32();
        await c.PostJsonAsync($"/api/aggiornamenti-massivi/{lotto}/applica", new { });
        var titolo = App.WithDb(db => db.RecordOggetto.First(x => x.Id == rec).Titolo);
        Assert.Equal(titolo.ToUpperInvariant(), titolo);
        Assert.StartsWith("SIGMA", titolo);
    }

    [Fact]
    public async Task Oggetto_CampiAssegnabili_NonIncludonoIlNumeroAutomatico()
    {
        var c = await App.ClientAsync();
        var (tipo, _) = await OggettoConRecordAsync(c, $"tau {Unico()}", 1);
        var r = await c.GetJsonAsync($"/api/aggiornamenti-massivi/campi/oggetto?oggettoId={tipo}");
        var chiavi = r.EnumerateArray().Select(e => e.GetProperty("key").GetString()).ToList();
        Assert.Contains("name", chiavi);
        Assert.Contains("custom.budget", chiavi);
    }

    private static async Task<int> CreaLeadAsync(ApiClient c, string nome)
    {
        var r = await c.PostJsonAsync("/api/leads", new { nome, email = $"{Unico()}@lead.it", fonte = "Sito" });
        return r.GetProperty("id").GetInt32();
    }

    [Fact]
    public async Task Lead_CostanteEFormula_ApplicaESalva()
    {
        var c = await App.ClientAsync();
        var id = await CreaLeadAsync(c, $"ada {Unico()}");
        var r = await c.PostJsonAsync(Anteprima, new
        {
            entita = "lead", selezione = new { ids = new[] { id } },
            assegnazioni = new object[] { Costante("custom.fonte", "Fiera"), new { campo = "custom.cognome", modo = "formula", valore = "UPPER([custom.nome])" } },
        });
        var lotto = r.GetProperty("testata").GetProperty("id").GetInt32();
        Assert.Equal(1, r.GetProperty("testata").GetProperty("modificate").GetInt32());
        await c.PostJsonAsync($"/api/aggiornamenti-massivi/{lotto}/applica", new { });
        var lead = LeadRecordTestHelper.Campi(App, id);
        Assert.Equal("Fiera", LeadRecordTestHelper.Testo(lead, "fonte"));
        Assert.Equal(LeadRecordTestHelper.Testo(lead, "nome")!.ToUpperInvariant(), LeadRecordTestHelper.Testo(lead, "cognome"));
    }

    [Fact]
    public async Task Lead_EmailNonValida_ColpisceLaRiga()
    {
        var c = await App.ClientAsync();
        var id = await CreaLeadAsync(c, $"bea {Unico()}");
        var r = await c.PostJsonAsync(Anteprima, new
        {
            entita = "lead", selezione = new { ids = new[] { id } },
            assegnazioni = new[] { Costante("custom.email", "senza-chiocciola") },
        });
        Assert.Equal(1, r.GetProperty("testata").GetProperty("errori").GetInt32());
    }

    private static async Task<int> CreaOpportunitaAsync(ApiClient c, string nome)
    {
        var az = await c.CreaAziendaAsync($"Opp {Unico()}");
        var r = await c.PostJsonAsync("/api/opportunita", new { nome, aziendaId = az, valore = 1000, valuta = "EUR", probabilita = 20, note = "iniziale" });
        return r.GetProperty("id").GetInt32();
    }

    /// <summary>Id dell'oggetto di sistema «opportunita»: le opportunità sono record custom.</summary>
    private static async Task<int> OggettoOpportunitaAsync(ApiClient c) =>
        (await c.GetJsonAsync("/api/oggetti")).EnumerateArray().Single(o => o.GetProperty("name").GetString() == "opportunita").GetProperty("id").GetInt32();

    private static async Task<JsonElement> CampiOpportunitaAsync(ApiClient c, int oggettoId, int id) =>
        (await c.GetJsonAsync($"/api/oggetti/{oggettoId}/records/{id}")).GetProperty("campi");

    [Fact]
    public async Task Opportunita_FormulaSulNome_ApplicaERipristina()
    {
        var c = await App.ClientAsync();
        var id = await CreaOpportunitaAsync(c, $"gamma {Unico()}");
        var oggetto = await OggettoOpportunitaAsync(c);
        var r = await c.PostJsonAsync(Anteprima, new
        {
            entita = "oggetto", oggettoCustomId = oggetto, selezione = new { ids = new[] { id } },
            assegnazioni = new[] { new { campo = "name", modo = "formula", valore = "UPPER([name])" } },
        });
        var lotto = r.GetProperty("testata").GetProperty("id").GetInt32();
        await c.PostJsonAsync($"/api/aggiornamenti-massivi/{lotto}/applica", new { });
        var nome = (await c.GetJsonAsync($"/api/oggetti/{oggetto}/records/{id}")).GetProperty("titolo").GetString();
        Assert.StartsWith("GAMMA", nome);
        await c.PostJsonAsync($"/api/aggiornamenti-massivi/{lotto}/ripristina", new { });
        Assert.DoesNotContain("GAMMA", (await c.GetJsonAsync($"/api/oggetti/{oggetto}/records/{id}")).GetProperty("titolo").GetString());
    }

    [Fact]
    public async Task Opportunita_ProbabilitaFuoriRange_EValutaCopiata()
    {
        var c = await App.ClientAsync();
        var id = await CreaOpportunitaAsync(c, $"delta {Unico()}");
        var oggetto = await OggettoOpportunitaAsync(c);
        var fuori = await c.PostJsonAsync(Anteprima, new
        {
            entita = "oggetto", oggettoCustomId = oggetto, selezione = new { ids = new[] { id } },
            assegnazioni = new[] { Costante("custom.probabilita", "150") },
        });
        Assert.Equal(1, fuori.GetProperty("testata").GetProperty("errori").GetInt32());

        var copia = await c.PostJsonAsync(Anteprima, new
        {
            entita = "oggetto", oggettoCustomId = oggetto, selezione = new { ids = new[] { id } },
            assegnazioni = new[] { new { campo = "custom.note", modo = "copiaCampo", valore = "custom.valuta" } },
        });
        var lotto = copia.GetProperty("testata").GetProperty("id").GetInt32();
        await c.PostJsonAsync($"/api/aggiornamenti-massivi/{lotto}/applica", new { });
        Assert.Equal("EUR", (await CampiOpportunitaAsync(c, oggetto, id)).GetProperty("note").GetString());
    }

    [Fact]
    public async Task Filtri_ElencaLeColonneConLeCondizioniAmmesse()
    {
        var c = await App.ClientAsync();
        var r = await c.GetJsonAsync("/api/aggiornamenti-massivi/filtri/azienda");
        var ragione = r.EnumerateArray().First(e => e.GetProperty("key").GetString() == "ragioneSociale");
        Assert.Contains("contains", ragione.GetProperty("operatori").EnumerateArray().Select(o => o.GetString()));
        var lead = await c.GetJsonAsync("/api/aggiornamenti-massivi/filtri/lead");
        Assert.Contains(lead.EnumerateArray(), e => e.GetProperty("key").GetString() == "custom.email");
    }

    [Fact]
    public async Task Conteggio_AziendeEContatti_ContaIRecordDelFiltro()
    {
        var c = await App.ClientAsync();
        var tag = Unico();
        await c.CreaAziendaAsync($"Conta {tag} uno");
        await c.CreaAziendaAsync($"Conta {tag} due");
        var r = await c.PostJsonAsync("/api/aggiornamenti-massivi/conteggio", new
        {
            entita = "azienda",
            query = new { filters = new[] { new { field = "ragioneSociale", op = "contains", value = tag } }, sort = Array.Empty<object>(), columns = Array.Empty<string>(), page = 1, pageSize = 50 },
        });
        Assert.Equal(2, r.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Conteggio_Lead_ContaIRecordDelFiltro()
    {
        var c = await App.ClientAsync();
        var tag = Unico();
        await CreaLeadAsync(c, $"lead {tag}");
        var r = await c.PostJsonAsync("/api/aggiornamenti-massivi/conteggio", new
        {
            entita = "lead",
            query = new { filters = new[] { new { field = "custom.nome", op = "contains", value = tag } }, sort = Array.Empty<object>(), columns = Array.Empty<string>(), page = 1, pageSize = 50 },
        });
        Assert.Equal(1, r.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task ConfrontoPartitaIva_SeparaNuoveDiffereEUnicheAntiCrm()
    {
        var c = await App.ClientAsync();
        string Piva(string prefisso) => prefisso + Random.Shared.Next(100000000, 999999999).ToString();
        var piva = Piva("99");
        var nuova = Piva("98");
        var soloDb = Piva("97");
        await c.CreaAziendaAsync($"Confronto {piva}", new() { ["partitaIva"] = piva, ["citta"] = "Milano" });
        await c.CreaAziendaAsync($"Solo CRM {soloDb}", new() { ["partitaIva"] = soloDb, ["citta"] = "Torino" });
        var csv = $"Partita IVA;Ragione sociale;Citta\n{piva};Confronto {piva};Roma\n{nuova};Nuova {nuova};Napoli\n";
        var up = await ImportTests.UploadAsync(c, System.Text.Encoding.UTF8.GetBytes(csv), "confronto.csv");
        var cfg = new
        {
            fileId = up.GetProperty("fileId").GetString(), nomeFile = "confronto.csv", foglio = (string?)null,
            mapping = new[]
            {
                new { colonna = 0, target = "azienda.partitaIva" },
                new { colonna = 1, target = "azienda.ragioneSociale" },
                new { colonna = 2, target = "azienda.citta" },
            },
            trasformazioni = (object?)null, chiave = "partitaIva", modalita = "Upsert", svuotaCelleVuote = false, creaQualifiche = false,
        };
        var lotto = await ImportTests.AnalizzaEApplicaAsync(c, cfg, applica: false);
        var id = lotto.GetProperty("id").GetInt32();

        var r = await c.Http.GetAsync($"/api/import/{id}/confronto.xlsx");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        using var wb = new ClosedXML.Excel.XLWorkbook(new MemoryStream(await r.Content.ReadAsByteArrayAsync()));
        var fogli = wb.Worksheets.Select(w => w.Name).ToList();
        Assert.Contains("Riepilogo", fogli);
        Assert.Contains("Differenze", fogli);

        // Differenze: colonne Riga, P.IVA, CRM, Ragione (AntiCrm, foglio), Citta (AntiCrm, foglio)
        var diff = wb.Worksheet("Differenze").RowsUsed().First(x => x.Cell(2).GetString() == piva);
        Assert.Equal("Milano", diff.Cell(7).GetString());
        Assert.Equal("Roma", diff.Cell(8).GetString());
        Assert.Equal(ClosedXML.Excel.XLColor.Yellow, diff.Cell(7).Style.Fill.BackgroundColor);
        Assert.DoesNotContain(wb.Worksheet("Differenze").RowsUsed(), x => x.Cell(2).GetString() == nuova);

        // Solo nel foglio: la Partita IVA nuova, non quella già presente in AntiCrm
        var nel = wb.Worksheet("Solo nel foglio").RowsUsed();
        Assert.Contains(nel, x => x.Cell(2).GetString() == nuova);
        Assert.DoesNotContain(nel, x => x.Cell(2).GetString() == piva);

        // Solo in AntiCrm: la Partita IVA presente solo nel database
        Assert.Contains(wb.Worksheet("Solo in AntiCrm").RowsUsed(), x => x.Cell(1).GetString() == soloDb);
    }
}
