using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

/// <summary>
/// Opportunità come oggetto di sistema (tappa 1, primo passo): il campo Fase elenca le fasi attive della pipeline,
/// è di sistema, e l'oggetto è collegato ad Azienda e Contatto con relazioni tra oggetti.
/// </summary>
public class ObjectManagerOpportunitaFaseTests(TestApp app) : ApiTest(app)
{
    [Fact]
    public async Task CampoFase_ElencaLeFasiAttiveDellaPipeline()
    {
        var admin = await App.ClientAsync();
        var campo = (await admin.GetJsonAsync("/api/admin/object-manager/oggetti/opportunita/campi")).EnumerateArray()
            .Single(c => c.GetProperty("name").GetString() == "fase");
        Assert.Equal("Lista", campo.GetProperty("tipo").GetString());
        Assert.Equal("sistema", campo.GetProperty("origine").GetString());

        using var scope = App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var attese = await db.FasiOpportunita.Where(x => x.Attiva).OrderBy(x => x.Ordine).Select(x => x.Nome).ToArrayAsync();
        var ottenute = campo.GetProperty("opzioni").EnumerateArray().Select(x => x.GetString()).ToArray();
        Assert.Equal(attese, ottenute);
    }

    [Fact]
    public async Task Opportunita_HaRelazioniVersoAziendaEContatto()
    {
        var admin = await App.ClientAsync();
        var id = (await admin.GetJsonAsync("/api/oggetti")).EnumerateArray()
            .Single(o => o.GetProperty("name").GetString() == "opportunita").GetProperty("id").GetInt32();

        using var scope = App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var destinazioni = await db.DefinizioniRelazione.Where(x => x.SorgenteOggettoId == id).Select(x => x.DestinazioneTipo).ToListAsync();
        Assert.Contains("azienda", destinazioni);
        Assert.Contains("contatto", destinazioni);
    }
}
