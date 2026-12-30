namespace AntiCrm.Api.Tests;

public class EngineTests(TestApp app) : ApiTest(app)
{
    [Fact]
    public async Task EngineSiPuoAvviareEFermareDallaDiagnostica()
    {
        var c = await app.ClientAsync();
        var iniziale = await c.GetJsonAsync("/api/diagnostica");
        Assert.False(iniziale.GetProperty("engine").GetProperty("attivo").GetBoolean());

        var avviato = await c.PostJsonAsync("/api/admin/engine/avvia", new { });
        Assert.True(avviato.GetProperty("attivo").GetBoolean());
        Assert.True((await c.GetJsonAsync("/api/diagnostica")).GetProperty("engine").GetProperty("attivo").GetBoolean());

        var fermato = await c.PostJsonAsync("/api/admin/engine/ferma", new { });
        Assert.False(fermato.GetProperty("attivo").GetBoolean());
        Assert.False((await c.GetJsonAsync("/api/diagnostica")).GetProperty("engine").GetProperty("attivo").GetBoolean());
        Assert.Equal("false", app.WithDb(db => db.Impostazioni.Single(i => i.Chiave == "arricchimento.engine-attivo").Valore));
    }
}
