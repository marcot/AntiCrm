using System.Net;
using AntiCrm.Api.Domain;

namespace AntiCrm.Api.Tests;

/// <summary>
/// Guardrail dell'estensione di <see cref="EntitaTipo"/>: Lead e Opportunità non ricadono mai sui dati di Contatto.
/// Quando un'entità diventa completa, si aggiunge a <see cref="EntitaTipoSupporto.Completi"/> e il test cambia con lei.
/// </summary>
public class EntitaTipoSupportoTests(TestApp app) : ApiTest(app)
{
    [Fact]
    public void SoloAziendaEContattoSonoCompleteFinoAlPassoSuccessivo()
    {
        Assert.Equal(new[] { EntitaTipo.Azienda, EntitaTipo.Contatto }, EntitaTipoSupporto.Completi.OrderBy(x => x).ToArray());
        Assert.Throws<NotSupportedException>(() => EntitaTipoSupporto.Verifica(EntitaTipo.Lead, "test"));
        Assert.Throws<NotSupportedException>(() => EntitaTipoSupporto.Verifica(EntitaTipo.Opportunita, "test"));
    }

    [Fact]
    public async Task CampoCustomDiLeadEOpportunitaRifiutato()
    {
        var admin = await App.ClientAsync();
        foreach (var entita in new[] { "Lead", "Opportunita" })
        {
            var r = await admin.PostAsync("/api/admin/campi-custom", new
            {
                entita, name = "nota_test", etichetta = "Nota", tipo = "Testo", opzioni = (string[]?)null, ordine = 10,
                visibileInLista = true, attivo = true, @default = (string?)null,
            });
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        }
    }
}
