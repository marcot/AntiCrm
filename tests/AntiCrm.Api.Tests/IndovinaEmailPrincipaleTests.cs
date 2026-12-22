using AntiCrm.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Tests;

/// <summary>«Indovina email» automatico quando un Contatto diventa principale senza email.</summary>
public class IndovinaEmailPrincipaleTests(TestApp app) : ApiTest(app)
{
    [Fact]
    public async Task PrimoContattoSenzaEmail_AccodaIndovinaEmail()
    {
        var c = await App.ClientAsync();
        var azienda = await c.CreaAziendaAsync($"Principale senza email {Guid.NewGuid():N}");

        var contatto = await CreaContattoAsync(c, azienda, "Mario Rossi");

        Assert.Equal(1, ItemPerContatto(contatto));
    }

    [Fact]
    public async Task PrincipaleConEmail_NonAccodaNulla()
    {
        var c = await App.ClientAsync();
        var azienda = await c.CreaAziendaAsync($"Principale con email {Guid.NewGuid():N}");

        var contatto = await CreaContattoAsync(c, azienda, "Luca Bianchi", new() { ["email"] = "luca@example.com" });

        Assert.Equal(0, ItemPerContatto(contatto));
    }

    [Fact]
    public async Task ContattoDiventaPrincipale_SenzaEmail_AccodaIndovinaEmail()
    {
        var c = await App.ClientAsync();
        var azienda = await c.CreaAziendaAsync($"Cambio principale {Guid.NewGuid():N}");
        await CreaContattoAsync(c, azienda, "Primo", new() { ["email"] = "primo@example.com" });
        var secondo = await CreaContattoAsync(c, azienda, "Secondo");
        Assert.Equal(0, ItemPerContatto(secondo));

        await ApiClient.Ok(await c.PostAsync($"/api/contatti/{secondo}/principale", new { }));

        Assert.Equal(1, ItemPerContatto(secondo));
    }

    [Fact]
    public async Task Disattivato_NonAccodaNulla()
    {
        var c = await App.ClientAsync();
        App.WithDb(db =>
        {
            db.Impostazioni.Add(new Impostazione { Chiave = "arricchimento.principale.indovina-email", Valore = "false" });
            db.SaveChanges();
            return 0;
        });
        try
        {
            var azienda = await c.CreaAziendaAsync($"Disattivato {Guid.NewGuid():N}");

            var contatto = await CreaContattoAsync(c, azienda, "Anna Verdi");

            Assert.Equal(0, ItemPerContatto(contatto));
        }
        finally
        {
            App.WithDb(db =>
            {
                db.Impostazioni.Where(i => i.Chiave == "arricchimento.principale.indovina-email").ExecuteDelete();
                return 0;
            });
        }
    }

    private static async Task<int> CreaContattoAsync(ApiClient c, int aziendaId, string nome, Dictionary<string, string?>? campi = null)
    {
        var valori = new Dictionary<string, string?>(campi ?? []) { ["nomeCompleto"] = nome };
        var r = await c.PostJsonAsync("/api/contatti", new { aziendaId, campi = valori });
        return r.GetProperty("id").GetInt32();
    }

    private int ItemPerContatto(int contattoId) => App.WithDb(db =>
        db.JobItems.Count(i => i.EntitaId == contattoId && i.Job!.Parametri == OrigineJob.PrincipaleAutomatico));
}
