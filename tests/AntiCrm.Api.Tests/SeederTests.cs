using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AntiCrm.Api.Tests;

public class SeederTests(TestApp app) : ApiTest(app)
{
    [Fact]
    public async Task LaChiaveLinkedInVieneMigrataNelCampoCore()
    {
        _ = await App.ClientAsync();

        // Stato pre-migrazione: la chiave esterna esiste e due aziende la usano — una col campo core vuoto,
        // l'altra con un valore già presente (il campo deve restare intatto).
        var (idVuota, idPiena) = App.WithDb(db =>
        {
            var qualifica = db.Qualifiche.Single(q => q.Nome == Qualifica.DaValutare);
            var tipo = new TipoChiaveEsterna { Codice = "linkedin_company", Nome = "Pagina LinkedIn aziendale", Normalizzazione = Normalizzazione.Url };
            var vuota = new Azienda { RagioneSociale = $"Migra LinkedIn vuota {Guid.NewGuid():N}", QualificaId = qualifica.Id };
            var piena = new Azienda { RagioneSociale = $"Migra LinkedIn piena {Guid.NewGuid():N}", QualificaId = qualifica.Id, LinkedInAzienda = "linkedin.com/company/campo-core" };
            db.TipiChiaveEsterna.Add(tipo);
            db.Aziende.AddRange(vuota, piena);
            db.SaveChanges();
            db.ChiaviEsterne.AddRange(
                new ChiaveEsterna { AziendaId = vuota.Id, TipoId = tipo.Id, Valore = "linkedin.com/company/da-chiave-vuota" },
                new ChiaveEsterna { AziendaId = piena.Id, TipoId = tipo.Id, Valore = "linkedin.com/company/da-chiave-piena" });
            db.SaveChanges();
            return (vuota.Id, piena.Id);
        });

        // Rilancio del seeder, come fa l'app all'avvio (l'Admin esiste già: le credenziali non contano).
        using var scope = App.Services.CreateScope();
        await Seeder.SeedAsync(scope.ServiceProvider, new AppSettings(),
            App.Services.GetRequiredService<ILoggerFactory>().CreateLogger("SeederTests"));

        Assert.Equal("linkedin.com/company/da-chiave-vuota", App.WithDb(db => db.Aziende.Single(a => a.Id == idVuota).LinkedInAzienda));
        Assert.Equal("linkedin.com/company/campo-core", App.WithDb(db => db.Aziende.Single(a => a.Id == idPiena).LinkedInAzienda));
        Assert.False(App.WithDb(db => db.TipiChiaveEsterna.Any(t => t.Codice == "linkedin_company")));
        Assert.Equal(0, App.WithDb(db => db.ChiaviEsterne.Count()));
    }
}
