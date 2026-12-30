using System.Net;
using System.Net.Http.Json;

namespace AntiCrm.Api.Tests;

public sealed class ModuliWebConsensoTests(TestApp app) : ApiTest(app)
{
    private int VersioneInformativaId() =>
        App.WithDb(db => db.VersioniInformativa.Where(x => x.Codice == "privacy" && x.Numero == "1.0").Select(x => x.Id).First());

    private async Task<int> CreaModuloAsync(ApiClient client, string slug, object? config, string? htmlTemplate, int? versioneId)
    {
        var created = await client.PostJsonAsync("/api/admin/moduli-web", new
        {
            slug, nome = $"Modulo {slug}", attivo = true,
            configurazione = config ?? new { campi = Array.Empty<object>(), mappature = new { }, defaults = new { }, finalitaObbligatorie = Array.Empty<string>(), finalitaFacoltative = Array.Empty<string>() },
            htmlTemplate, cssTemplate = (string?)null, versioneInformativaId = versioneId,
        });
        return created.GetProperty("id").GetInt32();
    }

    private static async Task<List<string>> AvvisiAsync(ApiClient client, string slug)
    {
        var lista = await client.GetJsonAsync("/api/admin/moduli-web");
        var modulo = lista.EnumerateArray().Single(x => x.GetProperty("slug").GetString() == slug);
        return modulo.GetProperty("avvisiConformita").EnumerateArray().Select(x => x.GetString()!).ToList();
    }

    [Fact]
    public async Task DefaultTemplate_GeneraCaselleNonPreSpuntateConDescrizioneELinkAllInformativa()
    {
        var client = await App.ClientAsync();
        var config = new
        {
            campi = new[] { new { chiave = "email", obbligatorio = true } },
            mappature = new { email = "email" }, defaults = new { },
            finalitaObbligatorie = Array.Empty<string>(), finalitaFacoltative = new[] { "marketing" },
        };
        var id = await CreaModuloAsync(client, "consenso-default", config, null, VersioneInformativaId());
        await client.PostJsonAsync($"/api/admin/moduli-web/{id}/pubblica", new { });

        using var publicClient = App.CreateClient();
        var html = await (await publicClient.GetAsync("/moduli-web/consenso-default")).Content.ReadAsStringAsync();
        Assert.Contains("name=\"consenso.marketing\"", html);
        Assert.Contains("Comunicazioni marketing", html);
        Assert.Contains("/api/public/moduli-web/consenso-default/informativa", html);
        Assert.DoesNotContain("checked", html, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Informativa_MostraIlTestoDellaVersioneCollegataAlModuloPubblicato()
    {
        var client = await App.ClientAsync();
        var config = new { campi = Array.Empty<object>(), mappature = new { }, defaults = new { }, finalitaObbligatorie = Array.Empty<string>(), finalitaFacoltative = new[] { "marketing" } };
        var id = await CreaModuloAsync(client, "informativa-test", config, null, VersioneInformativaId());
        await client.PostJsonAsync($"/api/admin/moduli-web/{id}/pubblica", new { });

        using var publicClient = App.CreateClient();
        var pagina = await publicClient.GetAsync("/api/public/moduli-web/informativa-test/informativa");
        Assert.Equal(HttpStatusCode.OK, pagina.StatusCode);
        Assert.Contains("Informativa privacy predefinita", await pagina.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Avvisi_SenzaInformativaESenzaFinalita_eSparisconoQuandoSonoCollegate()
    {
        var client = await App.ClientAsync();
        var id = await CreaModuloAsync(client, "avvisi-test", null, null, null);
        var iniziali = await AvvisiAsync(client, "avvisi-test");
        Assert.Contains(iniziali, a => a.StartsWith("Nessuna informativa", StringComparison.Ordinal));
        Assert.Contains(iniziali, a => a.StartsWith("Nessuna finalità", StringComparison.Ordinal));

        await client.PutJsonAsync($"/api/admin/moduli-web/{id}", new
        {
            slug = "avvisi-test", nome = "Modulo avvisi-test", attivo = true,
            configurazione = new { campi = Array.Empty<object>(), mappature = new { }, defaults = new { }, finalitaObbligatorie = Array.Empty<string>(), finalitaFacoltative = new[] { "marketing" } },
            htmlTemplate = (string?)null, cssTemplate = (string?)null, versioneInformativaId = VersioneInformativaId(),
        });
        var dopo = await AvvisiAsync(client, "avvisi-test");
        Assert.DoesNotContain(dopo, a => a.StartsWith("Nessuna informativa", StringComparison.Ordinal));
        Assert.DoesNotContain(dopo, a => a.StartsWith("Nessuna finalità", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Avvisi_TemplatePersonalizzatoSenzaConsensoOConCasellaPreSpuntata()
    {
        var client = await App.ClientAsync();
        var config = new { campi = Array.Empty<object>(), mappature = new { }, defaults = new { }, finalitaObbligatorie = Array.Empty<string>(), finalitaFacoltative = new[] { "marketing" } };
        await CreaModuloAsync(client, "tpl-senza-consenso", config, "<form method=post action={{form.action}}><input name=email></form>", VersioneInformativaId());
        Assert.Contains(await AvvisiAsync(client, "tpl-senza-consenso"), a => a.Contains("aggiungi il segnaposto {{consensi}}", StringComparison.Ordinal));

        await CreaModuloAsync(client, "tpl-preselezionato", config,
            "<form method=post action={{form.action}}><input name=email><input type=checkbox name=\"consenso.marketing\" checked></form>", VersioneInformativaId());
        Assert.Contains(await AvvisiAsync(client, "tpl-preselezionato"), a => a.Contains("pre-spuntata", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Lead_DaModuloConEmailCliente_SiCreaConLAvvisoBlackList()
    {
        var client = await App.ClientAsync();
        var email = $"lead-cliente-{Guid.NewGuid():N}@example.com";
        App.WithDb(db =>
        {
            new AntiCrm.Api.Features.BlackList.BlackListService(db, App.BlackListKey)
                .AggiungiAsync(AntiCrm.Api.Domain.LivelloBlackList.Contatto, email, AntiCrm.Api.Domain.MotivoBlackList.Cliente,
                    AntiCrm.Api.Domain.OrigineBlackList.Manuale).GetAwaiter().GetResult();
            return 0;
        });
        var config = new { campi = new[] { new { chiave = "email", obbligatorio = true } }, mappature = new { email = "email" }, defaults = new { }, finalitaObbligatorie = Array.Empty<string>(), finalitaFacoltative = Array.Empty<string>() };
        var id = await CreaModuloAsync(client, "lead-avviso", config, null, VersioneInformativaId());
        await client.PostJsonAsync($"/api/admin/moduli-web/{id}/pubblica", new { });

        using var publicClient = App.CreateClient();
        var inviato = await publicClient.PostAsJsonAsync("/api/public/moduli-web/lead-avviso/submit", new { campi = new Dictionary<string, string?> { ["email"] = email }, consensi = new Dictionary<string, bool>(), submissionId = Guid.NewGuid().ToString() });
        Assert.Equal(HttpStatusCode.Created, inviato.StatusCode);
        Assert.Equal("cliente", LeadRecordTestHelper.ValorePerEmail(App, email, "avvisoBlackList"));
    }
}
