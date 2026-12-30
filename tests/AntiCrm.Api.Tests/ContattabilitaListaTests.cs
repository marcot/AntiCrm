using System.Net;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.BlackList;

namespace AntiCrm.Api.Tests;

public sealed class ContattabilitaListaTests(TestApp app) : ApiTest(app)
{
    private static string Piva() => Random.Shared.NextInt64(10_000_000_000, 99_999_999_999).ToString();

    private static string? Valore(System.Text.Json.JsonElement risposta, int id, string chiave = "contattabilita")
    {
        foreach (var riga in risposta.GetProperty("rows").EnumerateArray())
            if (riga.GetProperty("id").GetInt32() == id)
                return riga.GetProperty(chiave).ValueKind == System.Text.Json.JsonValueKind.Null ? null : riga.GetProperty(chiave).GetString();
        return null;
    }

    [Fact]
    public async Task Lista_Contatti_MostraLaContattabilitaPerRiga()
    {
        var c = await App.ClientAsync();
        var az = await c.CreaAziendaAsync($"Lst {Guid.NewGuid():N}");
        var ok = await c.CreaContattoAsync(az, "Olga Lista", new() { ["email"] = $"ok-{Guid.NewGuid():N}@example.com" });
        var emailBloccata = $"blk-{Guid.NewGuid():N}@example.com";
        var bloccato = await c.CreaContattoAsync(az, "Piero Lista", new() { ["email"] = emailBloccata });
        App.WithDb(db =>
        {
            new BlackListService(db, App.BlackListKey).AggiungiAsync(LivelloBlackList.Contatto, emailBloccata, MotivoBlackList.Cliente, OrigineBlackList.Manuale).GetAwaiter().GetResult();
            return 0;
        });

        var risposta = await c.PostJsonAsync("/api/contatti/query", new { columns = new[] { "contattabilita" }, page = 1, pageSize = 200 });
        Assert.Equal("OK", Valore(risposta, ok));
        Assert.StartsWith("NO · Lista di esclusione · cliente", Valore(risposta, bloccato)!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Lista_Aziende_MostraLaBlackListDiLivelloAzienda()
    {
        var c = await App.ClientAsync();
        var piva = Piva();
        var bloccata = await c.CreaAziendaAsync($"LstAz {Guid.NewGuid():N}", new() { ["partitaIva"] = piva });
        var libera = await c.CreaAziendaAsync($"LstAzOk {Guid.NewGuid():N}", new() { ["partitaIva"] = Piva() });
        App.WithDb(db =>
        {
            new BlackListService(db, App.BlackListKey).AggiungiAsync(LivelloBlackList.Azienda, piva, MotivoBlackList.Concorrente, OrigineBlackList.Manuale).GetAwaiter().GetResult();
            return 0;
        });

        var risposta = await c.PostJsonAsync("/api/aziende/query", new { columns = new[] { "contattabilita" }, page = 1, pageSize = 200 });
        Assert.StartsWith("NO · Azienda nella lista di esclusione", Valore(risposta, bloccata)!, StringComparison.Ordinal);
        Assert.Equal("OK", Valore(risposta, libera));
    }

    [Fact]
    public async Task La_colonna_Contattabilita_non_si_filtra_ne_si_ordina()
    {
        var c = await App.ClientAsync();
        var filtro = await c.PostAsync("/api/contatti/query", new { columns = new[] { "contattabilita" }, filters = new[] { new { field = "contattabilita", op = "equals", value = "OK" } } });
        Assert.Equal(HttpStatusCode.BadRequest, filtro.StatusCode);
        Assert.Contains("non filtrabile", await filtro.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        var ordine = await c.PostAsync("/api/contatti/query", new { columns = new[] { "contattabilita" }, sort = new[] { new { field = "contattabilita", desc = false } } });
        Assert.Equal(HttpStatusCode.BadRequest, ordine.StatusCode);
    }
}
