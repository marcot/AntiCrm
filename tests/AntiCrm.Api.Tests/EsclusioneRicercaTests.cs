using System.Text;
using System.Text.Json;

namespace AntiCrm.Api.Tests;

public class EsclusioneRicercaTests(TestApp app) : ApiTest(app)
{
    [Fact]
    public async Task RicercaNellaListaDiEsclusione_TrovaLaVocePerNota()
    {
        var c = await App.ClientAsync();
        var nota = $"nota-ricerca-{Guid.NewGuid():N}";
        var piva = Random.Shared.NextInt64(10_000_000_000, 99_999_999_999).ToString();
        var azienda = await c.CreaAziendaAsync($"Ricerca esclusione {Guid.NewGuid():N}", new() { ["partitaIva"] = piva });
        await c.PostJsonAsync($"/api/aziende/{azienda}/black-list", new { motivo = "Concorrente", note = nota });

        var trovate = await c.GetJsonAsync($"/api/black-list?stato=attive&q={nota}");
        Assert.Contains(trovate.EnumerateArray(), v => v.GetProperty("note").GetString() == nota);

        var nessuna = await c.GetJsonAsync("/api/black-list?stato=attive&q=testo-che-non-esiste-affatto-000");
        Assert.Empty(nessuna.EnumerateArray());
    }

    private static string NuovaPiva() => Random.Shared.NextInt64(10_000_000_000, 99_999_999_999).ToString();

    private static async Task<JsonElement?> VoceAsync(ApiClient c, string testo)
    {
        var trovate = await c.GetJsonAsync($"/api/black-list?stato=attive&q={Uri.EscapeDataString(testo)}");
        foreach (var v in trovate.EnumerateArray()) return v;
        return null;
    }

    [Fact]
    public async Task VoceAziendaConNome_SiTrovaCercandoPerNome()
    {
        var c = await App.ClientAsync();
        var nome = $"Escludenda {Guid.NewGuid():N} Srl";
        var piva = NuovaPiva();
        await c.PostJsonAsync("/api/black-list", new { livello = "Azienda", valore = piva, motivo = "Concorrente", nome });

        var voce = await VoceAsync(c, nome);
        Assert.NotNull(voce);
        Assert.Equal(nome, voce!.Value.GetProperty("nome").GetString());
        Assert.Equal(piva, voce.Value.GetProperty("valore").GetString());
    }

    [Fact]
    public async Task EscludereUnaAziendaDallaScheda_SalvaLaRagioneSociale()
    {
        var c = await App.ClientAsync();
        var ragione = $"Scheda {Guid.NewGuid():N} Spa";
        var azienda = await c.CreaAziendaAsync(ragione, new() { ["partitaIva"] = NuovaPiva() });
        await c.PostJsonAsync($"/api/aziende/{azienda}/black-list", new { motivo = "Concorrente" });

        var voce = await VoceAsync(c, ragione);
        Assert.NotNull(voce);
        Assert.Equal(ragione, voce!.Value.GetProperty("nome").GetString());
    }

    [Fact]
    public async Task ModificaVoce_AggiungeIlNome_ESiTrovaPerNome()
    {
        var c = await App.ClientAsync();
        var piva = NuovaPiva();
        var voce = await c.PostJsonAsync("/api/black-list", new { livello = "Azienda", valore = piva, motivo = "Concorrente" });
        Assert.Equal(JsonValueKind.Null, voce.GetProperty("nome").ValueKind);

        var nome = $"Rinominata {Guid.NewGuid():N}";
        await c.PutJsonAsync($"/api/admin/esclusioni-business/{voce.GetProperty("id").GetInt32()}", new { nome });

        var trovata = await VoceAsync(c, nome);
        Assert.NotNull(trovata);
        Assert.Equal(piva, trovata!.Value.GetProperty("valore").GetString());
    }

    [Fact]
    public async Task ImportCheIncontraUnaAziendaEsclusa_NeImparaIlNomeSoloQuandoApplica()
    {
        var c = await App.ClientAsync();
        var piva = NuovaPiva();
        var nome = $"Imparata {Guid.NewGuid():N} Srl";
        await c.PostJsonAsync("/api/black-list", new { livello = "Azienda", valore = piva, motivo = "Concorrente" });

        var csv = Encoding.UTF8.GetBytes($"Partita IVA;Ragione sociale\n{piva};{nome}\n");
        var up = await ImportTests.UploadAsync(c, csv, "esclusa.csv");
        var cfg = new
        {
            fileId = up.GetProperty("fileId").GetString(),
            nomeFile = "esclusa.csv",
            foglio = (string?)null,
            mapping = new[]
            {
                new { colonna = 0, target = "azienda.partitaIva" },
                new { colonna = 1, target = "azienda.ragioneSociale" },
            },
            chiave = "partitaIva",
            modalita = "SoloInserimento",
            svuotaCelleVuote = false,
            creaQualifiche = false,
        };

        var analisi = await ImportTests.AnalizzaEApplicaAsync(c, cfg, applica: false);
        Assert.Equal(1, analisi.GetProperty("errori").GetInt32());
        // L'analisi non scrive nulla: il nome resta ignoto.
        Assert.Null(await VoceAsync(c, nome));

        await c.PostJsonAsync($"/api/import/{analisi.GetProperty("id").GetInt32()}/applica", new { });
        var voce = await VoceAsync(c, nome);
        Assert.NotNull(voce);
        Assert.Equal(piva, voce!.Value.GetProperty("valore").GetString());
        Assert.Equal(nome, voce.Value.GetProperty("nome").GetString());
    }
}
