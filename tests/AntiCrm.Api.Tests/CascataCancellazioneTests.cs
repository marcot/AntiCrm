using System.Net;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Tests;

/// <summary>Cancellando un Contatto o un'Azienda spariscono anche i dati collegati per id; restano Storico e Black list.</summary>
public class CascataCancellazioneTests(TestApp app) : ApiTest(app)
{
    private void Collega(int aziendaId, int contattoId, int altroContattoId) => app.WithDb<int>(db =>
    {
        db.SnapshotImpieghi.AddRange(new SnapshotImpiegoLinkedIn { ContattoId = contattoId, Hash = "x", OsservatoIl = DateTime.UtcNow },
            new SnapshotImpiegoLinkedIn { ContattoId = altroContattoId, Hash = "y", OsservatoIl = DateTime.UtcNow });
        db.Proposte.AddRange(
            new Proposta { Entita = EntitaTipo.Contatto, EntitaId = contattoId, AziendaId = aziendaId, Tipo = "t", Campo = "ruolo", CreataIl = DateTime.UtcNow },
            new Proposta { Entita = EntitaTipo.Contatto, EntitaId = altroContattoId, AziendaId = aziendaId, Tipo = "t", Campo = "ruolo", CreataIl = DateTime.UtcNow });
        db.EventiFeed.Add(new EventoFeed { Tipo = "t", Entita = EntitaTipo.Contatto, EntitaId = contattoId, AziendaId = aziendaId, RilevatoIl = DateTime.UtcNow, ChiaveDedup = $"d{contattoId}" });
        db.CondivisioniRecord.Add(new CondivisioneRecord { Entita = EntitaCondivisibili.Azienda, RecordId = aziendaId, UtenteId = "u" });
        db.BlackList.Add(new VoceBlackList { Livello = LivelloBlackList.Contatto, ValoreHash = $"h{contattoId}", Motivo = MotivoBlackList.OptOut, ContattoId = contattoId });
        return db.SaveChanges();
    });

    private int Conta(Func<AppDbContext, IQueryable<object>> q) => app.WithDb(db => q(db).Count());

    [Fact]
    public async Task CancellareUnContatto_TogliSoloIlSuoCollegato()
    {
        var c = await app.ClientAsync();
        var az = await c.CreaAziendaAsync($"Cascata {Guid.NewGuid():N}");
        var uno = await c.CreaContattoAsync(az, "Mario Rossi");
        var due = await c.CreaContattoAsync(az, "Anna Neri");
        Collega(az, uno, due);

        Assert.Equal(HttpStatusCode.NoContent, (await c.DeleteAsync($"/api/contatti/{uno}")).StatusCode);

        Assert.Equal(0, Conta(db => db.SnapshotImpieghi.Where(x => x.ContattoId == uno)));
        Assert.Equal(0, Conta(db => db.Proposte.Where(x => x.EntitaId == uno && x.Entita == EntitaTipo.Contatto)));
        Assert.Equal(0, Conta(db => db.EventiFeed.Where(x => x.EntitaId == uno && x.Entita == EntitaTipo.Contatto)));
        // L'altro contatto e l'azienda restano intatti; Storico e Black list non si toccano.
        Assert.Equal(1, Conta(db => db.SnapshotImpieghi.Where(x => x.ContattoId == due)));
        Assert.Equal(1, Conta(db => db.Proposte.Where(x => x.EntitaId == due && x.Entita == EntitaTipo.Contatto)));
        Assert.Equal(1, Conta(db => db.CondivisioniRecord.Where(x => x.RecordId == az)));
        Assert.Equal(1, Conta(db => db.BlackList.Where(x => x.ContattoId == uno)));
        Assert.True(Conta(db => db.Storico.Where(x => x.Entita == "Contatto" && x.EntitaId == uno)) > 0);
    }

    [Fact]
    public async Task CancellareUnAzienda_TogliAnchePerIContatti()
    {
        var c = await app.ClientAsync();
        var az = await c.CreaAziendaAsync($"Cascata azienda {Guid.NewGuid():N}");
        var uno = await c.CreaContattoAsync(az, "Mario Rossi");
        var due = await c.CreaContattoAsync(az, "Anna Neri");
        Collega(az, uno, due);

        Assert.Equal(HttpStatusCode.NoContent, (await c.DeleteAsync($"/api/aziende/{az}")).StatusCode);

        Assert.Equal(0, Conta(db => db.SnapshotImpieghi.Where(x => x.ContattoId == uno || x.ContattoId == due)));
        Assert.Equal(0, Conta(db => db.Proposte.Where(x => x.AziendaId == az)));
        Assert.Equal(0, Conta(db => db.EventiFeed.Where(x => x.AziendaId == az)));
        Assert.Equal(0, Conta(db => db.CondivisioniRecord.Where(x => x.Entita == EntitaCondivisibili.Azienda && x.RecordId == az)));
        Assert.Equal(1, Conta(db => db.BlackList.Where(x => x.ContattoId == uno)));
        Assert.True(Conta(db => db.Storico.Where(x => x.Entita == "Azienda" && x.EntitaId == az)) > 0);
    }

    [Fact]
    public async Task CancellareContattiInMassa_RimuoveSoloLaSelezione()
    {
        var c = await app.ClientAsync();
        var az = await c.CreaAziendaAsync($"Cascata massa {Guid.NewGuid():N}");
        var uno = await c.CreaContattoAsync(az, "Mario Rossi");
        var due = await c.CreaContattoAsync(az, "Anna Neri");
        var tre = await c.CreaContattoAsync(az, "Luca Bianchi");
        Collega(az, uno, tre);

        var esito = await c.PostJsonAsync("/api/contatti/cancella-massa", new
        {
            selezione = new { ids = new[] { uno, due } },
        });

        Assert.Equal(2, esito.GetProperty("eliminati").GetInt32());
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/api/contatti/{uno}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/api/contatti/{due}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync($"/api/contatti/{tre}")).StatusCode);
        Assert.Equal(0, Conta(db => db.SnapshotImpieghi.Where(x => x.ContattoId == uno)));
        Assert.True(Conta(db => db.Storico.Where(x => x.Entita == "Contatto" && x.EntitaId == uno)) > 0);
    }

    [Fact]
    public async Task CancellareContattiInMassa_AccettaLaQueryDellaLista()
    {
        var c = await app.ClientAsync();
        var az = await c.CreaAziendaAsync($"Cascata query {Guid.NewGuid():N}");
        var uno = await c.CreaContattoAsync(az, "Mario Rossi");
        var due = await c.CreaContattoAsync(az, "Anna Neri");
        var crmKey = (await c.GetJsonAsync($"/api/aziende/{az}")).GetProperty("crmKey").GetString();

        var esito = await c.PostJsonAsync("/api/contatti/cancella-massa", new
        {
            selezione = new
            {
                query = new
                {
                    filters = new[] { new { field = "azienda.crmKey", op = "eq", value = crmKey } },
                    columns = Array.Empty<string>(),
                },
            },
        });

        Assert.Equal(2, esito.GetProperty("eliminati").GetInt32());
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/api/contatti/{uno}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/api/contatti/{due}")).StatusCode);
    }
}
