using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.BlackList;

namespace AntiCrm.Api.Tests;

/// <summary>Le voci legacy della lista GDPR devono bloccare anche quando il contatto non ha più l'email registrata.</summary>
public sealed class ContattabilitaLegacyTests(TestApp app) : ApiTest(app)
{
    private static string Unico() => Guid.NewGuid().ToString("N")[..8];

    [Fact]
    public async Task VoceLegacyCollegataAlContatto_BloccaAncheSeLEmailCambiata()
    {
        var c = await App.ClientAsync();
        var az = await c.CreaAziendaAsync($"Leg {Unico()}");
        var contatto = await c.CreaContattoAsync(az, "Dora Verde", new() { ["email"] = $"attuale-{Unico()}@example.com" });
        var emailVecchia = $"vecchia-{Unico()}@example.com";

        App.WithDb(db =>
        {
            db.BlackList.Add(new VoceBlackList
            {
                Livello = LivelloBlackList.Contatto,
                TipoLista = TipoListaEsclusione.Gdpr,
                Motivo = MotivoBlackList.OptOut,
                ValoreHash = App.BlackListKey.Hash(LivelloBlackList.Contatto, emailVecchia),
                ContattoId = contatto,
            });
            db.SaveChanges();
            return 0;
        });

        var esito = App.WithDb(db => new ContattabilitaService(db, App.BlackListKey).ValutaContattoAsync(contatto).GetAwaiter().GetResult())!;
        Assert.False(esito.Contattabile);
    }
}
