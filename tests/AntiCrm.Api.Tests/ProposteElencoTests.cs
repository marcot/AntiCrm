using AntiCrm.Api.Domain;

namespace AntiCrm.Api.Tests;

public class ProposteElencoTests(TestApp app) : ApiTest(app)
{
    [Theory]
    [InlineData(false, "Milano", "MI")]
    [InlineData(true, "Milano", "MI")]
    [InlineData(false, null, "MI")]
    [InlineData(true, "Roma", null)]
    [InlineData(false, null, null)]
    [InlineData(true, null, null)]
    public async Task Proposte_IncludonoCittaEProvinciaDellAziendaAnchePerIContatti(bool contatto, string? citta, string? provincia)
    {
        var c = await App.ClientAsync();
        var nome = $"Azienda proposte {Guid.NewGuid():N}";
        var az = await c.CreaAziendaAsync(nome, new() { ["citta"] = citta, ["provincia"] = provincia });
        var entita = contatto ? EntitaTipo.Contatto : EntitaTipo.Azienda;
        var id = contatto ? await c.CreaContattoAsync(az, "Mario Rossi") : az;
        App.WithDb(db =>
        {
            db.Proposte.Add(new Proposta
            {
                Entita = entita, EntitaId = id, AziendaId = az, Tipo = "test.elenco",
                Campo = contatto ? "ruolo" : "sito", ValoreProposto = contatto ? "Responsabile IT" : "https://azienda.example",
                Confidenza = 70, Stato = StatoProposta.InAttesa, CreataIl = DateTime.UtcNow,
            });
            return db.SaveChanges();
        });

        var elenco = await c.GetJsonAsync($"/api/proposte?entita={entita}&entitaId={id}");
        var proposta = Assert.Single(elenco.GetProperty("rows").EnumerateArray());

        Assert.Equal(nome, proposta.GetProperty("azienda").GetString());
        Assert.Equal(citta, proposta.GetProperty("aziendaCitta").GetString());
        Assert.Equal(provincia, proposta.GetProperty("aziendaProvincia").GetString());
        Assert.Equal(contatto ? "Mario Rossi" : null, proposta.GetProperty("contatto").GetString());
    }

    [Fact]
    public async Task Proposte_SonoPaginabiliA50Righe()
    {
        var c = await App.ClientAsync();
        var aziendaId = await c.CreaAziendaAsync($"Azienda paginazione {Guid.NewGuid():N}");
        App.WithDb(db =>
        {
            db.Proposte.AddRange(Enumerable.Range(1, 51).Select(i => new Proposta
            {
                Entita = EntitaTipo.Azienda,
                EntitaId = aziendaId,
                AziendaId = aziendaId,
                Tipo = "test.paginazione",
                Campo = $"campo{i}",
                ValoreProposto = $"valore{i}",
                Confidenza = i,
                Stato = StatoProposta.InAttesa,
                CreataIl = DateTime.UtcNow,
            }));
            return db.SaveChanges();
        });

        var prima = await c.GetJsonAsync($"/api/proposte?aziendaId={aziendaId}&page=1");
        var seconda = await c.GetJsonAsync($"/api/proposte?aziendaId={aziendaId}&page=2");

        Assert.Equal(51, prima.GetProperty("total").GetInt32());
        Assert.Equal(50, prima.GetProperty("rows").GetArrayLength());
        Assert.Single(seconda.GetProperty("rows").EnumerateArray());
        Assert.True(prima.GetProperty("rows")[0].GetProperty("confidenza").GetInt32() >
            seconda.GetProperty("rows")[0].GetProperty("confidenza").GetInt32());

        var idSeconda = seconda.GetProperty("rows")[0].GetProperty("id").GetInt64();
        var diretta = await c.GetJsonAsync($"/api/proposte?propostaId={idSeconda}");
        Assert.Equal(1, diretta.GetProperty("total").GetInt32());
        Assert.Equal(idSeconda, diretta.GetProperty("rows")[0].GetProperty("id").GetInt64());
    }
}
