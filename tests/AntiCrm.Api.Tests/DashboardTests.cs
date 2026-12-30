using System.Net;
using System.Text.Json;

namespace AntiCrm.Api.Tests;

/// <summary>Dati propri su un'app dedicata, così le aggregazioni sono deterministiche.</summary>
public sealed class DashboardFixture : IAsyncLifetime
{
    public TestApp App { get; } = new();
    public ApiClient C { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        C = await App.ClientAsync();
        var torino = await C.CreaAziendaAsync("Insoft Osra S.r.l.", new()
        {
            ["fatturato"] = "4044958", ["qualifica"] = "Contattato via email", ["custom.dipendenti"] = "30", ["provincia"] = "TO",
        });
        await C.CreaContattoAsync(torino, "Ugo Gallini", new() { ["ruolo"] = "Responsabile Commerciale" });
        var palermo = await C.CreaAziendaAsync("18Months S.r.l.", new()
        {
            ["fatturato"] = "2960454", ["qualifica"] = "Creata la bozza email", ["custom.dipendenti"] = "12", ["provincia"] = "PA",
        });
        await C.CreaContattoAsync(palermo, "Alberto De Gaspari", new() { ["ruolo"] = "Co-Founder & CTO" });
        // Senza dipendenti: SUM/AVG li ignorano (NULL), COUNT(*) conta comunque la riga.
        await C.CreaAziendaAsync("Società Perugina d'Informatica", new() { ["fatturato"] = "3749536", ["provincia"] = "TO" });
    }

    public Task DisposeAsync()
    {
        App.Dispose();
        return Task.CompletedTask;
    }
}

public class DashboardTests(DashboardFixture f) : IClassFixture<DashboardFixture>
{
    private Task<JsonElement> Anteprima(object spec) => f.C.PostJsonAsync("/api/dashboard/anteprima", spec);

    [Fact]
    public async Task SenzaDimensione_TornaUnaRigaDiKpi()
    {
        var r = await Anteprima(new
        {
            entita = "Azienda",
            misure = new object[]
            {
                new { funzione = "count" },
                new { colonna = "fatturato", funzione = "sum" },
                new { colonna = "fatturato", funzione = "avg" },
            },
        });
        var riga = Assert.Single(r.GetProperty("righe").EnumerateArray());
        Assert.Equal(3, riga.GetProperty("m0").GetDouble());
        Assert.Equal(4044958 + 2960454 + 3749536, riga.GetProperty("m1").GetDouble());
        Assert.Equal((4044958 + 2960454 + 3749536) / 3.0, riga.GetProperty("m2").GetDouble(), 3);
        Assert.False(riga.TryGetProperty("d0", out _));
        Assert.Equal("COUNT", r.GetProperty("misureLabel")[0].GetString());
    }

    [Fact]
    public async Task ConDimensione_RaggruppaEOrdinaPerLaPrimaMisura()
    {
        var r = await Anteprima(new
        {
            entita = "Azienda",
            dimensioni = new[] { "qualifica" },
            misure = new object[] { new { funzione = "count" }, new { colonna = "fatturato", funzione = "sum" } },
        });
        var righe = r.GetProperty("righe").EnumerateArray().ToList();
        var torino = Assert.Single(righe, x => x.GetProperty("d0").GetString() == "Contattato via email");
        Assert.Equal(1, torino.GetProperty("m0").GetDouble());
        Assert.Equal(4044958, torino.GetProperty("m1").GetDouble());
        Assert.Equal(3, righe.Sum(x => x.GetProperty("m0").GetDouble()));
        // Ordine decrescente per la prima misura.
        var primeMisure = righe.Select(x => x.GetProperty("m0").GetDouble()).ToList();
        Assert.Equal(primeMisure.OrderByDescending(x => x), primeMisure);
        Assert.Equal(["Qualifica"], r.GetProperty("dimensioniLabel").EnumerateArray().Select(x => x.GetString()));
    }

    [Fact]
    public async Task DueRaggruppamenti_DannoUnaRigaPerCombinazione()
    {
        var r = await Anteprima(new
        {
            entita = "Azienda",
            dimensioni = new[] { "qualifica", "provincia" },
            misure = new object[] { new { funzione = "count" }, new { colonna = "fatturato", funzione = "sum" } },
        });
        Assert.Equal(["Qualifica", "Provincia"], r.GetProperty("dimensioniLabel").EnumerateArray().Select(x => x.GetString()));
        var righe = r.GetProperty("righe").EnumerateArray().ToList();
        // Una riga per combinazione presente: Torino e Palermo hanno una qualifica diversa, la terza azienda è a TO con la qualifica predefinita.
        Assert.Equal(3, righe.Count);
        var torino = Assert.Single(righe, x => x.GetProperty("d0").GetString() == "Contattato via email");
        Assert.Equal("TO", torino.GetProperty("d1").GetString());
        Assert.Equal(1, torino.GetProperty("m0").GetDouble());
        Assert.Equal(4044958, torino.GetProperty("m1").GetDouble());
        Assert.Equal(3, righe.Sum(x => x.GetProperty("m0").GetDouble()));
    }

    [Fact]
    public async Task TreRaggruppamenti_ESoloUnoPerProvincia_SommanoGliStessiTotali()
    {
        var tre = await Anteprima(new
        {
            entita = "Azienda",
            dimensioni = new[] { "provincia", "qualifica", "ragioneSociale" },
            misure = new object[] { new { colonna = "fatturato", funzione = "sum" } },
        });
        var righeTre = tre.GetProperty("righe").EnumerateArray().ToList();
        Assert.Equal(3, tre.GetProperty("dimensioniLabel").GetArrayLength());
        Assert.Equal(3, righeTre.Count); // ogni azienda è un gruppo a sé
        var perProvincia = await Anteprima(new
        {
            entita = "Azienda",
            dimensioni = new[] { "provincia" },
            misure = new object[] { new { colonna = "fatturato", funzione = "sum" } },
        });
        var toTre = righeTre.Where(x => x.GetProperty("d0").GetString() == "TO").Sum(x => x.GetProperty("m0").GetDouble());
        var toUno = perProvincia.GetProperty("righe").EnumerateArray().Single(x => x.GetProperty("d0").GetString() == "TO").GetProperty("m0").GetDouble();
        Assert.Equal(toUno, toTre); // raggruppare più finemente non cambia il totale
        Assert.Equal(4044958 + 3749536, toTre);
    }

    [Fact]
    public async Task OrdinamentoPerUnCampoRaggruppato_PrevaleSullaPrimaMisura()
    {
        var misure = new object[] { new { funzione = "count" } };
        // Predefinito: TO (2 aziende) prima di PA (1).
        var predefinito = await Anteprima(new { entita = "Azienda", dimensioni = new[] { "provincia" }, misure });
        Assert.Equal(["TO", "PA"], predefinito.GetProperty("righe").EnumerateArray().Select(x => x.GetProperty("d0").GetString() ?? ""));
        var crescente = await Anteprima(new
        {
            entita = "Azienda", dimensioni = new[] { "provincia" }, misure, ordinamento = new { campo = "provincia", direzione = "asc" },
        });
        Assert.Equal(["PA", "TO"], crescente.GetProperty("righe").EnumerateArray().Select(x => x.GetProperty("d0").GetString() ?? ""));

        // Anche sul secondo raggruppamento, senza distinguere maiuscole e minuscole.
        string[] Nomi(JsonElement r) => r.GetProperty("righe").EnumerateArray().Select(x => x.GetProperty("d1").GetString() ?? "").ToArray();
        var perNome = new { entita = "Azienda", dimensioni = new[] { "provincia", "ragioneSociale" }, misure };
        var asc = await Anteprima(new { perNome.entita, perNome.dimensioni, perNome.misure, ordinamento = new { campo = "ragioneSociale", direzione = "asc" } });
        Assert.Equal(["18Months S.r.l.", "Insoft Osra S.r.l.", "Società Perugina d'Informatica"], Nomi(asc));
        var desc = await Anteprima(new { perNome.entita, perNome.dimensioni, perNome.misure, ordinamento = new { campo = "ragioneSociale", direzione = "DESC" } });
        Assert.Equal(Nomi(asc).Reverse(), Nomi(desc));
    }

    [Fact]
    public async Task OrdinamentoNonValido_ERifiutato()
    {
        var misure = new object[] { new { funzione = "count" } };
        Assert.Equal(HttpStatusCode.BadRequest, (await f.C.PostAsync("/api/dashboard/anteprima", new
        {
            entita = "Azienda", dimensioni = new[] { "provincia" }, misure, ordinamento = new { campo = "qualifica", direzione = "asc" },
        })).StatusCode); // non è tra i raggruppamenti
        Assert.Equal(HttpStatusCode.BadRequest, (await f.C.PostAsync("/api/dashboard/anteprima", new
        {
            entita = "Azienda", dimensioni = new[] { "provincia" }, misure, ordinamento = new { campo = "provincia", direzione = "random()" },
        })).StatusCode); // direzione fuori whitelist
    }

    [Fact]
    public async Task IlRaggruppamentoSingoloDelleVecchieVersioni_ContinuaAFunzionare()
    {
        var r = await Anteprima(new { entita = "Azienda", dimensione = "provincia", misure = new object[] { new { funzione = "count" } } });
        Assert.Equal(["Provincia"], r.GetProperty("dimensioniLabel").EnumerateArray().Select(x => x.GetString()));
        Assert.Equal(2, r.GetProperty("righe").GetArrayLength()); // TO e PA
    }

    [Fact]
    public async Task RaggruppamentiNonValidi_SonoRifiutati()
    {
        var misure = new object[] { new { funzione = "count" } };
        Assert.Equal(HttpStatusCode.BadRequest, (await f.C.PostAsync("/api/dashboard/anteprima",
            new { entita = "Azienda", dimensioni = new[] { "provincia", "qualifica", "ragioneSociale", "citta" }, misure })).StatusCode); // più di 3
        Assert.Equal(HttpStatusCode.BadRequest, (await f.C.PostAsync("/api/dashboard/anteprima",
            new { entita = "Azienda", dimensioni = new[] { "provincia", "provincia" }, misure })).StatusCode); // ripetuto
        Assert.Equal(HttpStatusCode.BadRequest, (await f.C.PostAsync("/api/dashboard/anteprima",
            new { entita = "Azienda", dimensioni = new[] { "provincia", "x'; DROP TABLE Aziende;--" }, misure })).StatusCode); // non nel catalogo
    }

    [Fact]
    public async Task CampoCustomNumerico_SommaIgnorandoINull()
    {
        var r = await Anteprima(new
        {
            entita = "Azienda",
            misure = new object[]
            {
                new { colonna = "custom.dipendenti", funzione = "sum" },
                new { colonna = "custom.dipendenti", funzione = "max" },
                new { colonna = "custom.dipendenti", funzione = "count" },
            },
        });
        var riga = Assert.Single(r.GetProperty("righe").EnumerateArray());
        Assert.Equal(42, riga.GetProperty("m0").GetDouble());
        Assert.Equal(30, riga.GetProperty("m1").GetDouble());
        Assert.Equal(2, riga.GetProperty("m2").GetDouble()); // COUNT(col) non conta i NULL
    }

    [Fact]
    public async Task IlFiltroRestringeLeRighe()
    {
        var r = await Anteprima(new
        {
            entita = "Azienda",
            filtro = new { filters = new[] { new { field = "fatturato", op = "gt", value = 3000000 } } },
            misure = new object[] { new { funzione = "count" } },
        });
        Assert.Equal(2, Assert.Single(r.GetProperty("righe").EnumerateArray()).GetProperty("m0").GetDouble());
    }

    [Fact]
    public async Task FunzionaAncheSuiContatti()
    {
        var r = await Anteprima(new { entita = "Contatto", misure = new object[] { new { funzione = "count" } } });
        Assert.Equal(2, Assert.Single(r.GetProperty("righe").EnumerateArray()).GetProperty("m0").GetDouble());
    }

    [Theory]
    [InlineData("sum", "ragioneSociale")]  // SUM su una colonna di testo
    [InlineData("avg", "qualifica")]       // AVG su una lista
    [InlineData("sum", null)]              // SUM senza colonna
    [InlineData("median", "fatturato")]    // funzione sconosciuta
    [InlineData("count", "campoInesistente")]
    public async Task MisureNonValide_SonoRifiutate(string funzione, string? colonna)
    {
        var r = await f.C.PostAsync("/api/dashboard/anteprima", new { entita = "Azienda", misure = new object[] { new { colonna, funzione } } });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task MisureFuoriLimite_EDimensioneSconosciuta_SonoRifiutate()
    {
        var quattro = Enumerable.Repeat(new { funzione = "count" }, 4).ToArray();
        Assert.Equal(HttpStatusCode.BadRequest, (await f.C.PostAsync("/api/dashboard/anteprima", new { entita = "Azienda", misure = quattro })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await f.C.PostAsync("/api/dashboard/anteprima", new { entita = "Azienda", misure = Array.Empty<object>() })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await f.C.PostAsync("/api/dashboard/anteprima",
            new { entita = "Azienda", dimensione = "x'; DROP TABLE Aziende;--", misure = new object[] { new { funzione = "count" } } })).StatusCode);
    }

    [Fact]
    public async Task SenzaAccesso_NonSiAggrega()
    {
        var anon = await f.App.ClientAsync(email: null);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await anon.PostAsync("/api/dashboard/anteprima", new { entita = "Azienda", misure = new object[] { new { funzione = "count" } } })).StatusCode);
    }
}
