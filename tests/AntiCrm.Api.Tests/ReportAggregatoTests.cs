using System.Net;
using System.Text.Json;

namespace AntiCrm.Api.Tests;

public class ReportAggregatoTests(TestApp app) : ApiTest(app)
{
    [Fact]
    public async Task Raggruppamento_UnaRigaPerGruppo_ConLeMisure()
    {
        var c = await App.ClientAsync();
        var citta = $"Città agg {Guid.NewGuid():N}";
        await c.CreaAziendaAsync($"Agg uno {Guid.NewGuid():N}", new() { ["citta"] = citta, ["fatturato"] = "100" });
        await c.CreaAziendaAsync($"Agg due {Guid.NewGuid():N}", new() { ["citta"] = citta, ["fatturato"] = "50" });

        var risultato = await Anteprima(c, new
        {
            radice = new { tipo = "azienda" },
            raggruppamento = new[] { new { istanza = "radice", campo = "citta" } },
            misure = new object[] { new { funzione = "count" }, new { istanza = "radice", campo = "fatturato", funzione = "sum" } },
            filtri = new[] { new { istanza = "radice", campo = "citta", op = "eq", valore = citta } },
        });

        var riga = Assert.Single(risultato.GetProperty("righe").EnumerateArray());
        Assert.Equal(citta, riga[0].GetString());
        Assert.Equal(2, riga[1].GetInt64());
        Assert.Equal(150, riga[2].GetDouble());
        Assert.Equal(1, risultato.GetProperty("total").GetInt64());
    }

    [Fact]
    public async Task Raggruppamento_SuUnTesto_NonDistingueMaiuscoleEMinuscole()
    {
        var c = await App.ClientAsync();
        var prefisso = $"Nocase{Guid.NewGuid():N}"[..14];
        await c.CreaAziendaAsync($"Nocase uno {Guid.NewGuid():N}", new() { ["citta"] = $"{prefisso} milano", ["fatturato"] = "10" });
        await c.CreaAziendaAsync($"Nocase due {Guid.NewGuid():N}", new() { ["citta"] = $"{prefisso} MILANO", ["fatturato"] = "20" });
        await c.CreaAziendaAsync($"Nocase tre {Guid.NewGuid():N}", new() { ["citta"] = $"{prefisso} Milano", ["fatturato"] = "30" });
        await c.CreaAziendaAsync($"Nocase quattro {Guid.NewGuid():N}", new() { ["citta"] = $"{prefisso} Torino", ["fatturato"] = "5" });

        var risultato = await Anteprima(c, new
        {
            radice = new { tipo = "azienda" },
            raggruppamento = new[] { new { istanza = "radice", campo = "citta" } },
            misure = new object[] { new { funzione = "count" }, new { istanza = "radice", campo = "fatturato", funzione = "sum" } },
            filtri = new[] { new { istanza = "radice", campo = "citta", op = "startsWith", valore = prefisso } },
        });

        var righe = risultato.GetProperty("righe").EnumerateArray().ToList();
        Assert.Equal(2, righe.Count);
        var milano = Assert.Single(righe, r => r[0].GetString()!.Equals($"{prefisso} milano", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(3, milano[1].GetInt64());
        Assert.Equal(60, milano[2].GetDouble());

        // Le dashboard raggruppano allo stesso modo.
        var dashboard = await c.PostJsonAsync("/api/dashboard/anteprima", new
        {
            entita = "Azienda",
            filtro = new { filters = new[] { new { field = "citta", op = "startsWith", value = prefisso } } },
            dimensioni = new[] { "citta" },
            misure = new object[] { new { funzione = "count" } },
        });
        var gruppi = dashboard.GetProperty("righe").EnumerateArray().ToList();
        Assert.Equal(2, gruppi.Count);
        Assert.Equal(3, gruppi[0].GetProperty("m0").GetDouble());
        Assert.Equal($"{prefisso} milano", gruppi[0].GetProperty("d0").GetString(), ignoreCase: true);
    }

    [Fact]
    public async Task SenzaRaggruppamento_UnSoloTotale()
    {
        var c = await App.ClientAsync();
        var citta = $"Totale {Guid.NewGuid():N}";
        await c.CreaAziendaAsync($"Tot uno {Guid.NewGuid():N}", new() { ["citta"] = citta, ["fatturato"] = "10" });
        await c.CreaAziendaAsync($"Tot due {Guid.NewGuid():N}", new() { ["citta"] = citta, ["fatturato"] = "20" });

        var risultato = await Anteprima(c, new
        {
            radice = new { tipo = "azienda" },
            misure = new object[] { new { funzione = "count" }, new { istanza = "radice", campo = "fatturato", funzione = "max" } },
            filtri = new[] { new { istanza = "radice", campo = "citta", op = "eq", valore = citta } },
        });

        var riga = Assert.Single(risultato.GetProperty("righe").EnumerateArray());
        Assert.Equal(2, riga[0].GetInt64());
        Assert.Equal(20, riga[1].GetDouble());
    }

    [Fact]
    public async Task Ordinamento_SuUnaMisura_OrdinaLeRighe()
    {
        var c = await App.ClientAsync();
        var prefisso = $"OrdMis {Guid.NewGuid():N}";
        await c.CreaAziendaAsync($"Ordine piccola {Guid.NewGuid():N}", new() { ["citta"] = $"{prefisso} piccola", ["fatturato"] = "10" });
        await c.CreaAziendaAsync($"Ordine grande {Guid.NewGuid():N}", new() { ["citta"] = $"{prefisso} grande", ["fatturato"] = "500" });
        var filtri = new[] { new { istanza = "radice", campo = "citta", op = "startsWith", valore = prefisso } };
        var raggruppamento = new[] { new { istanza = "radice", campo = "citta" } };
        var misure = new object[] { new { funzione = "count" }, new { istanza = "radice", campo = "fatturato", funzione = "sum" } };

        var discendente = await Anteprima(c, new
        {
            radice = new { tipo = "azienda" },
            raggruppamento,
            misure,
            filtri,
            ordinamento = new[] { new { misura = 1, desc = true } },
        });
        var righe = discendente.GetProperty("righe").EnumerateArray().ToList();
        Assert.Equal(2, righe.Count);
        Assert.Equal($"{prefisso} grande", righe[0][0].GetString());
        Assert.Equal($"{prefisso} piccola", righe[1][0].GetString());

        var crescente = await Anteprima(c, new
        {
            radice = new { tipo = "azienda" },
            raggruppamento,
            misure,
            filtri,
            ordinamento = new[] { new { misura = 1, desc = false } },
        });
        Assert.Equal($"{prefisso} piccola", crescente.GetProperty("righe")[0][0].GetString());
    }

    [Fact]
    public async Task Configurazioni_NonValide_RispondonoBadRequest()
    {
        var c = await App.ClientAsync();
        var raggruppata = new { istanza = "radice", campo = "citta" };

        // Colonne e raggruppamento insieme.
        var conColonne = await c.PostAsync("/api/report/anteprima", new
        {
            definizione = new
            {
                radice = new { tipo = "azienda" },
                colonne = new[] { new { istanza = "radice", campo = "ragioneSociale" } },
                raggruppamento = new[] { raggruppata },
            },
        });
        Assert.Equal(HttpStatusCode.BadRequest, conColonne.StatusCode);

        // Ordinamento su un campo che non è raggruppato.
        var ordineNonRaggruppato = await c.PostAsync("/api/report/anteprima", new
        {
            definizione = new
            {
                radice = new { tipo = "azienda" },
                raggruppamento = new[] { raggruppata },
                misure = new[] { new { funzione = "count" } },
                ordinamento = new[] { new { istanza = "radice", campo = "ragioneSociale", desc = false } },
            },
        });
        Assert.Equal(HttpStatusCode.BadRequest, ordineNonRaggruppato.StatusCode);

        // SUM su un campo non numerico.
        var sommaTesto = await c.PostAsync("/api/report/anteprima", new
        {
            definizione = new
            {
                radice = new { tipo = "azienda" },
                misure = new[] { new { istanza = "radice", campo = "citta", funzione = "sum" } },
            },
        });
        Assert.Equal(HttpStatusCode.BadRequest, sommaTesto.StatusCode);
    }

    [Fact]
    public async Task Condizioni_SuUnaMisura_TengonoSoloIGruppiCheLeSoddisfano()
    {
        var c = await App.ClientAsync();
        var prefisso = $"Having {Guid.NewGuid():N}";
        await c.CreaAziendaAsync($"Having a {Guid.NewGuid():N}", new() { ["citta"] = $"{prefisso} doppia", ["fatturato"] = "10" });
        await c.CreaAziendaAsync($"Having b {Guid.NewGuid():N}", new() { ["citta"] = $"{prefisso} doppia", ["fatturato"] = "20" });
        await c.CreaAziendaAsync($"Having c {Guid.NewGuid():N}", new() { ["citta"] = $"{prefisso} singola", ["fatturato"] = "100" });
        var filtri = new[] { new { istanza = "radice", campo = "citta", op = "startsWith", valore = prefisso } };
        var raggruppamento = new[] { new { istanza = "radice", campo = "citta" } };
        var misure = new object[] { new { funzione = "count" }, new { istanza = "radice", campo = "fatturato", funzione = "sum" } };

        var senza = await Anteprima(c, new { radice = new { tipo = "azienda" }, raggruppamento, misure, filtri });
        Assert.Equal(2, senza.GetProperty("total").GetInt64());

        var conteggioMaggioreDiUno = await Anteprima(c, new
        {
            radice = new { tipo = "azienda" },
            raggruppamento,
            misure,
            filtri,
            condizioni = new[] { new { misura = 0, op = "gt", valore = 1 } },
        });
        var riga = Assert.Single(conteggioMaggioreDiUno.GetProperty("righe").EnumerateArray());
        Assert.Equal($"{prefisso} doppia", riga[0].GetString());
        Assert.Equal(2, riga[1].GetInt64());
        Assert.Equal(1, conteggioMaggioreDiUno.GetProperty("total").GetInt64());

        // Più condizioni sono in AND; il valore può arrivare anche come testo numerico.
        var inAnd = await Anteprima(c, new
        {
            radice = new { tipo = "azienda" },
            raggruppamento,
            misure,
            filtri,
            condizioni = new object[] { new { misura = 0, op = "gte", valore = "1" }, new { misura = 1, op = "gt", valore = 50 } },
        });
        var unica = Assert.Single(inAnd.GetProperty("righe").EnumerateArray());
        Assert.Equal($"{prefisso} singola", unica[0].GetString());
    }

    [Fact]
    public async Task Condizioni_NonValide_RispondonoBadRequest()
    {
        var c = await App.ClientAsync();
        var raggruppamento = new[] { new { istanza = "radice", campo = "citta" } };
        var misure = new[] { new { funzione = "count" } };

        async Task<HttpStatusCode> Stato(object definizione) => (await c.PostAsync("/api/report/anteprima", new { definizione })).StatusCode;

        // Indice di misura inesistente.
        Assert.Equal(HttpStatusCode.BadRequest, await Stato(new
        {
            radice = new { tipo = "azienda" }, raggruppamento, misure,
            condizioni = new[] { new { misura = 3, op = "gt", valore = 1 } },
        }));
        // Operatore non ammesso.
        Assert.Equal(HttpStatusCode.BadRequest, await Stato(new
        {
            radice = new { tipo = "azienda" }, raggruppamento, misure,
            condizioni = new[] { new { misura = 0, op = "contains", valore = 1 } },
        }));
        // Valore non numerico.
        Assert.Equal(HttpStatusCode.BadRequest, await Stato(new
        {
            radice = new { tipo = "azienda" }, raggruppamento, misure,
            condizioni = new[] { new { misura = 0, op = "gt", valore = "uno" } },
        }));
        // Report non aggregato.
        Assert.Equal(HttpStatusCode.BadRequest, await Stato(new
        {
            radice = new { tipo = "azienda" },
            colonne = new[] { new { istanza = "radice", campo = "ragioneSociale" } },
            condizioni = new[] { new { misura = 0, op = "gt", valore = 1 } },
        }));
    }

    [Fact]
    public async Task Raggruppamento_PerRagioneSociale_RestituisceAncoraEIdDelRecord()
    {
        var c = await App.ClientAsync();
        var nome = $"Ancora {Guid.NewGuid():N}";
        var azienda = await c.CreaAziendaAsync(nome, new() { ["citta"] = "Torino" });

        var risultato = await Anteprima(c, new
        {
            radice = new { tipo = "azienda" },
            raggruppamento = new[] { new { istanza = "radice", campo = "ragioneSociale" } },
            misure = new[] { new { funzione = "count" } },
            filtri = new[] { new { istanza = "radice", campo = "ragioneSociale", op = "eq", valore = nome } },
        });

        Assert.Equal("Azienda", risultato.GetProperty("colonne")[0].GetProperty("ancora").GetString());
        Assert.True(risultato.GetProperty("colonne")[1].GetProperty("ancora").ValueKind == JsonValueKind.Null);
        var id = risultato.GetProperty("idRighe")[0].GetProperty("radice").GetInt64();
        Assert.True(id > 0);
    }

    [Fact]
    public async Task ContattiTotaliAzienda_ContaTuttiIContattiAncheSeIlGruppoEPiuPiccolo()
    {
        var c = await App.ClientAsync();
        var nome = $"Doppi {Guid.NewGuid():N}";
        var az = await c.CreaAziendaAsync(nome, new() { ["citta"] = "Torino" });
        await c.CreaContattoAsync(az, "Mario Rossi");
        await c.CreaContattoAsync(az, "Mario Rossi");
        await c.CreaContattoAsync(az, "Luca Bianchi");

        var risultato = await Anteprima(c, new
        {
            radice = new { tipo = "contatto" },
            join = new[] { new { id = "azienda", da = "radice", core = "azienda", inversa = false, opzionale = false } },
            raggruppamento = new[] { new { istanza = "azienda", campo = "ragioneSociale" }, new { istanza = "radice", campo = "nomeCompleto" } },
            misure = new object[] { new { funzione = "count" }, new { funzione = "contattiAzienda" } },
            condizioni = new[] { new { misura = 0, op = "gt", valore = 1 } },
            filtri = new[] { new { istanza = "azienda", campo = "ragioneSociale", op = "eq", valore = nome } },
        });

        var riga = Assert.Single(risultato.GetProperty("righe").EnumerateArray());
        Assert.Equal("Mario Rossi", riga[1].GetString());
        Assert.Equal(2, riga[2].GetInt64());   // omonimi nel gruppo
        Assert.Equal(3, riga[3].GetInt64());   // contatti totali dell'azienda
    }

    private static async Task<JsonElement> Anteprima(ApiClient c, object definizione) =>
        await c.PostJsonAsync("/api/report/anteprima", new { definizione });
}
