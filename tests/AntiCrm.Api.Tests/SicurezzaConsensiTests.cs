using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using AntiCrm.Api.Domain;

namespace AntiCrm.Api.Tests;

/// <summary>
/// Regressione della revisione di sicurezza: un terzo non deve poter attivare un consenso
/// a nome di un'altra persona, né ricevere i token di conferma o di revoca dalle risposte pubbliche.
/// </summary>
public sealed class SicurezzaConsensiTests(TestApp app) : ApiTest(app)
{
    private int VersioneInformativaId() =>
        App.WithDb(db => db.VersioniInformativa.Where(x => x.Codice == "privacy" && x.Numero == "1.0").Select(x => x.Id).First());

    private async Task<string> ModuloPubblicoAsync(string finalitaFacoltativa)
    {
        var client = await App.ClientAsync();
        var slug = $"sic-{Guid.NewGuid():N}"[..24];
        var config = new
        {
            campi = new[] { new { chiave = "email", obbligatorio = true } },
            mappature = new { email = "email" }, defaults = new { },
            finalitaObbligatorie = Array.Empty<string>(), finalitaFacoltative = new[] { finalitaFacoltativa },
        };
        var created = await client.PostJsonAsync("/api/admin/moduli-web", new
        {
            slug, nome = $"Modulo {slug}", attivo = true, configurazione = config,
            htmlTemplate = (string?)null, cssTemplate = (string?)null, versioneInformativaId = VersioneInformativaId(),
        });
        var id = created.GetProperty("id").GetInt32();
        await client.PostJsonAsync($"/api/admin/moduli-web/{id}/pubblica", new { });
        return slug;
    }

    [Fact]
    public async Task ModuloJson_NonRestituisceTokenDiConfermaEIlConsensoNonSiAttivaSenzaEmail()
    {
        var slug = await ModuloPubblicoAsync("marketing");
        var email = $"vittima-{Guid.NewGuid():N}@example.com";
        while (App.Mail.Sent.TryDequeue(out _)) { }

        // Un terzo che conosce lo slug e l'indirizzo della vittima invia il modulo via JSON.
        using var attaccante = App.CreateClient();
        var risposta = await attaccante.PostAsJsonAsync($"/api/public/moduli-web/{slug}/submit", new
        {
            campi = new Dictionary<string, string?> { ["email"] = email },
            consensi = new Dictionary<string, bool> { ["marketing"] = true },
            submissionId = Guid.NewGuid().ToString(),
        });
        Assert.Equal(HttpStatusCode.Created, risposta.StatusCode);
        var corpo = await risposta.Content.ReadAsStringAsync();
        Assert.DoesNotContain("token", corpo, StringComparison.OrdinalIgnoreCase);

        // Il token è arrivato solo alla vittima, per email; quello che il terzo può indovinare non conferma nulla.
        var inviata = Assert.Single(App.Mail.Sent);
        Assert.Equal(email, inviata.To);
        var tokenFalso = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        Assert.Equal(HttpStatusCode.NotFound, (await attaccante.PostAsync($"/api/public/consensi/opt-in/{tokenFalso}", null)).StatusCode);
        Assert.All(App.WithDb(db => db.Consensi.Where(x => x.EmailNormalizzata == email).ToList()), c => Assert.False(c.Concesso));
    }

    [Fact]
    public async Task ModuloJson_ConsensoFacoltativoRicontattoRestaInAttesaDellaConferma()
    {
        var slug = await ModuloPubblicoAsync("ricontatto-commerciale");
        var email = $"ricontatto-{Guid.NewGuid():N}@example.com";
        while (App.Mail.Sent.TryDequeue(out _)) { }

        using var pub = App.CreateClient();
        var risposta = await pub.PostAsJsonAsync($"/api/public/moduli-web/{slug}/submit", new
        {
            campi = new Dictionary<string, string?> { ["email"] = email },
            consensi = new Dictionary<string, bool> { ["ricontatto-commerciale"] = true },
            submissionId = Guid.NewGuid().ToString(),
        });
        Assert.Equal(HttpStatusCode.Created, risposta.StatusCode);
        Assert.Equal(1, App.WithDb(db => db.Consensi.Count(x => x.EmailNormalizzata == email && !x.Concesso && x.RichiestoDoubleOptIn)));
        Assert.Single(App.Mail.Sent);
    }

    [Fact]
    public async Task ConsensoPubblico_FacoltativoNonSiAttivaSenzaConferma_eIlTokenDiRevocaNonTornaAlChiamante()
    {
        var email = $"pubblico-{Guid.NewGuid():N}@example.com";
        while (App.Mail.Sent.TryDequeue(out _)) { }

        using var pub = App.CreateClient();
        var risposta = await pub.PostAsJsonAsync("/api/public/consensi", new
        {
            email, finalita = "profilazione", versioneInformativa = "1.0", concesso = true,
        });
        Assert.Equal(HttpStatusCode.Created, risposta.StatusCode);
        var corpo = await risposta.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>(TestApp.Json);
        Assert.Equal(System.Text.Json.JsonValueKind.Null, corpo.GetProperty("tokenRevoca").ValueKind);

        var stato = App.WithDb(db => db.Consensi.Single(x => x.EmailNormalizzata == email));
        Assert.False(stato.Concesso);
        Assert.True(stato.RichiestoDoubleOptIn);

        // La conferma avviene solo dal link ricevuto per email: è l'unico modo per rendere il consenso attivo.
        var token = Regex.Match(Assert.Single(App.Mail.Sent).Text, @"/api/public/consensi/opt-in/([A-F0-9]+)").Groups[1].Value;
        Assert.Equal(HttpStatusCode.OK, (await pub.PostAsync($"/api/public/consensi/opt-in/{token}", null)).StatusCode);
        Assert.True(App.WithDb(db => db.Consensi.Single(x => x.EmailNormalizzata == email).Concesso));
    }

    [Fact]
    public async Task Admin_NonPuoDisattivareLaConfermaPerIConsensiFacoltativi()
    {
        var client = await App.ClientAsync();
        var finalita = await client.PutJsonAsync("/api/admin/sales/finalita/ricontatto-commerciale",
            new { conservazioneGiorni = 365, richiedeDoubleOptIn = false, attiva = true });
        // Il server ignora il «no» dell'Admin: la finalità resta con la conferma via email attiva.
        Assert.True(finalita.GetProperty("richiedeDoubleOptIn").GetBoolean());

        var email = $"admin-flag-{Guid.NewGuid():N}@example.com";
        using var pub = App.CreateClient();
        Assert.Equal(HttpStatusCode.Created, (await pub.PostAsJsonAsync("/api/public/consensi", new
        {
            email, finalita = "ricontatto-commerciale", versioneInformativa = "1.0", concesso = true,
        })).StatusCode);
        Assert.False(App.WithDb(db => db.Consensi.Single(x => x.EmailNormalizzata == email).Concesso));
    }
}
