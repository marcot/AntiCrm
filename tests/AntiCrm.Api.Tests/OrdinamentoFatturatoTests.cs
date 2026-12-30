namespace AntiCrm.Api.Tests;

public sealed class OrdinamentoFatturatoTests(TestApp app) : ApiTest(app)
{
    [Fact]
    public async Task Elenco_aziende_ordina_il_fatturato_come_numero()
    {
        var c = await App.ClientAsync();
        var tag = Guid.NewGuid().ToString("N");
        foreach (var f in new[] { "9", "100", "20", "1500000", "300" })
            await c.CreaAziendaAsync($"Fatt {tag} {f}", new() { ["fatturato"] = f });
        await c.CreaAziendaAsync($"Fatt {tag} vuoto");

        foreach (var desc in new[] { false, true })
        {
            var r = await c.PostJsonAsync("/api/aziende/query", new
            {
                columns = new[] { "ragioneSociale", "fatturato" },
                q = tag,
                sort = new[] { new { field = "fatturato", desc } },
                page = 1,
                pageSize = 50,
            });
            var valori = r.GetProperty("rows").EnumerateArray()
                .Select(x => x.GetProperty("fatturato").ValueKind == System.Text.Json.JsonValueKind.Null ? (double?)null : x.GetProperty("fatturato").GetDouble()).ToList();
            var attesi = desc ? new double?[] { 1500000, 300, 100, 20, 9, null } : new double?[] { 9, 20, 100, 300, 1500000, null };
            Assert.Equal(attesi, valori);
        }
    }

    [Fact]
    public async Task Nella_vista_Recenti_l_ordinamento_scelto_ha_la_precedenza_sull_ordine_dei_recenti()
    {
        var c = await App.ClientAsync();
        var tag = Guid.NewGuid().ToString("N");
        var piccola = await c.CreaAziendaAsync($"Rec {tag} piccola", new() { ["fatturato"] = "10" });
        var grande = await c.CreaAziendaAsync($"Rec {tag} grande", new() { ["fatturato"] = "5000000" });
        // Aperta per ultima = prima tra i recenti: senza la correzione resterebbe in testa anche con ordinamento decrescente.
        await c.GetJsonAsync($"/api/aziende/{grande}");
        await Task.Delay(10);
        await c.GetJsonAsync($"/api/aziende/{piccola}");

        var r = await c.PostJsonAsync("/api/aziende/query", new
        {
            q = tag,
            recenti = true,
            sort = new[] { new { field = "fatturato", desc = true } },
            columns = new[] { "ragioneSociale", "fatturato" },
        });
        Assert.Equal(new[] { grande, piccola }, r.GetProperty("rows").EnumerateArray().Select(x => x.GetProperty("id").GetInt32()).ToArray());
    }
}
