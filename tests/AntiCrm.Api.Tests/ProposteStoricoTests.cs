using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Arricchimento;
using AntiCrm.Api.Features.Entita;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

public class ProposteStoricoTests(TestApp app) : ApiTest(app)
{
    private const string Campo = "custom.appartenenza_gruppo";
    private const string Valore = "Gruppo Acme";

    private async Task<Proposta> RegistraAsync(int aziendaId, PropostaNuova nuova, int? soglia = 1)
    {
        await using var scope = App.Services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<AppDbContext>();
        const string tipo = "test.storico-rifiuti";
        await sp.GetRequiredService<ImpostazioniArricchimento>().SalvaSoglieAsync(new() { [tipo] = soglia }, default);
        var item = new JobItem { EntitaId = aziendaId, Stato = StatoItem.Completato };
        var job = new Job
        {
            Tipo = tipo, Entita = EntitaTipo.Azienda, UtenteId = AuditContext.Sistema,
            Stato = StatoJob.Completato, Totale = 1, CreatoIl = DateTime.UtcNow, Items = [item],
        };
        db.Jobs.Add(job);
        await db.SaveChangesAsync();
        var rif = await Riferimenti.LoadAsync(db, default);
        var risultato = await sp.GetRequiredService<ProposteService>().RegistraAsync(job, item, [nuova], rif, default);
        Assert.Equal(1, risultato.Create);
        return await db.Proposte.AsNoTracking().SingleAsync(p => p.JobId == job.Id);
    }

    private long Storica(int id, Action<Proposta>? configura = null)
    {
        return App.WithDb(db =>
        {
            var p = new Proposta
            {
                Entita = EntitaTipo.Azienda, EntitaId = id, AziendaId = id,
                Tipo = "altro.arricchimento", Campo = Campo, ValoreProposto = Valore,
                Confidenza = 90, Evidenze = "Fonte originale", Stato = StatoProposta.Rifiutata,
                CreataIl = DateTime.UtcNow.AddYears(-1), DecisaIl = DateTime.UtcNow.AddYears(-1), DecisaDa = "altro-utente",
                // Anche i rifiuti vecchi, rimasti dopo l'eliminazione del job, devono contare.
                JobId = null, JobItemId = null,
            };
            configura?.Invoke(p);
            db.Proposte.Add(p);
            db.SaveChanges();
            return p.Id;
        });
    }

    [Theory]
    [InlineData(100, 40)]
    [InlineData(90, 36)]
    [InlineData(80, 32)]
    [InlineData(99, 39)]
    [InlineData(0, 0)]
    [InlineData(140, 40)]
    [InlineData(-10, 0)]
    public async Task ValoreGiaRifiutato_PercentualeRelativaERestaInAttesaAncheConSogliaBassa(int confidenza, int attesa)
    {
        var c = await App.ClientAsync();
        var az = await c.CreaAziendaAsync($"Storico {Guid.NewGuid():N}");
        var precedente = Storica(az, p => p.ValoreProposto = "  GRUPPO ACME  ");

        var nuova = await RegistraAsync(az, new(Campo, Valore, confidenza, "Nuova fonte"));

        Assert.Equal(attesa, nuova.Confidenza);
        Assert.Equal(StatoProposta.InAttesa, nuova.Stato);
        Assert.Contains("Nuova fonte", nuova.Evidenze);
        Assert.Contains("60%", nuova.Evidenze);
        Assert.Null(nuova.DecisaIl);
        Assert.False((await c.GetJsonAsync($"/api/aziende/{az}")).GetProperty("customFields").TryGetProperty("appartenenza_gruppo", out _));
        var storica = App.WithDb(db => db.Proposte.Single(p => p.Id == precedente));
        Assert.Equal(StatoProposta.Rifiutata, storica.Stato);
        Assert.Equal(90, storica.Confidenza);
        Assert.Equal("Fonte originale", storica.Evidenze);
    }

    [Theory]
    [InlineData("record")]
    [InlineData("entita")]
    [InlineData("campo")]
    [InlineData("valore")]
    [InlineData("applicata")]
    [InlineData("superata")]
    [InlineData("in-attesa")]
    public async Task NonPenalizzaAltriRecordCampiValoriODecisioni(string differenza)
    {
        var c = await App.ClientAsync();
        var az = await c.CreaAziendaAsync($"Isolamento {Guid.NewGuid():N}");
        Storica(az, p =>
        {
            switch (differenza)
            {
                case "record": p.EntitaId += 1_000_000; break;
                case "entita": p.Entita = EntitaTipo.Contatto; break;
                case "campo": p.Campo = "custom.descrizione_servizi"; break;
                case "valore": p.ValoreProposto = "Gruppo diverso"; break;
                case "applicata": p.Stato = StatoProposta.Applicata; break;
                case "superata": p.Stato = StatoProposta.Superata; break;
                case "in-attesa": p.Stato = StatoProposta.InAttesa; break;
            }
        });

        var nuova = await RegistraAsync(az, new(Campo, Valore, 90, "Fonte verificata"));

        Assert.Equal(90, nuova.Confidenza);
        Assert.Equal(StatoProposta.Applicata, nuova.Stato);
        Assert.Equal("Fonte verificata", nuova.Evidenze);
    }

    [Fact]
    public async Task RifiutoDaApi_PenalitaNonCumulativa_EAccettazioneManualeConsentita()
    {
        var c = await App.ClientAsync();
        var az = await c.CreaAziendaAsync($"Decisioni {Guid.NewGuid():N}");
        var prima = await RegistraAsync(az, new(Campo, Valore, 90), soglia: null);
        await ApiClient.Ok(await c.PostAsync("/api/proposte/decidi", new { ids = new[] { prima.Id }, azione = "rifiuta" }));

        var seconda = await RegistraAsync(az, new(Campo, Valore, 90));
        Assert.Equal(36, seconda.Confidenza);
        Assert.Equal(StatoProposta.InAttesa, seconda.Stato);
        await ApiClient.Ok(await c.PostAsync("/api/proposte/decidi", new { ids = new[] { seconda.Id }, azione = "rifiuta" }));

        var terza = await RegistraAsync(az, new(Campo, Valore, 90));
        Assert.Equal(36, terza.Confidenza); // La penalità si applica una volta al nuovo punteggio originale.
        var decisione = await c.PostJsonAsync("/api/proposte/decidi", new { ids = new[] { terza.Id }, azione = "applica" });
        Assert.Equal(1, decisione.GetProperty("ok").GetInt32());
        Assert.Equal(Valore, (await c.GetJsonAsync($"/api/aziende/{az}")).GetProperty("customFields").GetProperty("appartenenza_gruppo").GetString());
    }

    [Theory]
    [InlineData(CampiSpeciali.NuovoContatto,
        "{\"nomeCompleto\":\"Mario Rossi\",\"linkedIn\":\"https://www.linkedin.com/in/mario-rossi/?trk=ricerca\",\"ruolo\":\"Tecnico\"}",
        "{\"ruolo\":\"Responsabile\",\"linkedIn\":\"https://www.linkedin.com/in/mario-rossi\",\"nomeCompleto\":\"Mario Rossi\"}", 40)]
    [InlineData(CampiSpeciali.Esperienze,
        "[{\"azienda\":\"Acme\",\"ruolo\":\"Tecnico\"}]",
        "[ {\"ruolo\":\"Tecnico\",\"azienda\":\"Acme\"} ]", 40)]
    [InlineData(CampiSpeciali.NuovoContatto,
        "{\"nomeCompleto\":\"Mario Rossi\",\"linkedIn\":\"https://www.linkedin.com/in/mario-rossi\"}",
        "{\"nomeCompleto\":\"Mario Rossi\",\"linkedIn\":\"https://www.linkedin.com/in/altro-mario\"}", 100)]
    [InlineData(CampiSpeciali.Esperienze,
        "[{\"azienda\":\"Acme\",\"ruolo\":\"Tecnico\"}]",
        "[{\"azienda\":\"Acme\",\"ruolo\":\"Responsabile\"}]", 100)]
    [InlineData(CampiSpeciali.NuovoContatto,
        "payload storico non valido", "{\"nomeCompleto\":\"Mario Rossi\"}", 100)]
    public async Task ValoriStrutturati_ContaIlContenutoNonLaSerializzazione(string campo, string precedente, string nuovo, int attesa)
    {
        var c = await App.ClientAsync();
        var az = await c.CreaAziendaAsync($"JSON {Guid.NewGuid():N}");
        var entita = campo == CampiSpeciali.Esperienze ? EntitaTipo.Contatto : EntitaTipo.Azienda;
        var id = entita == EntitaTipo.Contatto ? await c.CreaContattoAsync(az, "Mario Rossi") : az;
        Storica(id, p =>
        {
            p.Entita = entita;
            p.AziendaId = az;
            p.Campo = campo;
            p.ValoreProposto = precedente;
        });

        var proposta = await RegistraAsync(az, new(campo, nuovo, 100, Entita: entita, EntitaId: id), soglia: null);

        Assert.Equal(attesa, proposta.Confidenza);
        Assert.Equal(StatoProposta.InAttesa, proposta.Stato);
    }

    [Fact]
    public async Task AggancioLinkedIn_StessoProfiloConMetadatiDiversi_ERecordDestinazioneDellaProposta()
    {
        var c = await App.ClientAsync();
        var az = await c.CreaAziendaAsync($"Profilo {Guid.NewGuid():N}");
        var contatto = await c.CreaContattoAsync(az, "Mario Rossi");
        Storica(contatto, p =>
        {
            p.Entita = EntitaTipo.Contatto;
            p.AziendaId = az;
            p.Campo = CampiSpeciali.AggancioLinkedIn;
            p.ValoreProposto = JsonSerializer.Serialize(new AggancioLinkedIn("https://www.linkedin.com/in/mario-rossi/?trk=ricerca", "mario-rossi", "Ruolo vecchio", "Roma"), ProposteService.Json);
        });
        var valore = JsonSerializer.Serialize(new AggancioLinkedIn("https://www.linkedin.com/in/mario-rossi", "mario-rossi", "Nuovo ruolo", "Milano", "Mario Rossi"), ProposteService.Json);

        var nuova = await RegistraAsync(az, new(CampiSpeciali.AggancioLinkedIn, valore, 100, Entita: EntitaTipo.Contatto, EntitaId: contatto));

        Assert.Equal(40, nuova.Confidenza);
        Assert.Equal(StatoProposta.InAttesa, nuova.Stato);
        Assert.Null(App.WithDb(db => db.Contatti.Single(p => p.Id == contatto).LinkedInAgganciatoIl));
    }
}
