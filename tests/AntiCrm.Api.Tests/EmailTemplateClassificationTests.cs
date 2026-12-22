using System.Net;
using System.Net.Http.Json;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.EmailTemplates;

namespace AntiCrm.Api.Tests;

public sealed class EmailTemplateClassificationUnitTests
{
    [Fact]
    public void Normalizzazione_ConservaHtmlOriginaleERimuoveSoloMarkupAttivo()
    {
        const string originale = "<!doctype html><html><head><meta charset=\"utf-8\"><!--[if mso]><![endif]--></head><body><table width=\"600\"><tr><td><img src='x.png'></td></tr></table></body></html>";
        Assert.Equal(originale, EmailHtmlNormalizer.Normalize("  " + originale + "\n"));

        var result = EmailHtmlNormalizer.Normalize("<p onclick=\"x()\">Ciao</p><script>alert(1)</script><a href=\"javascript:alert(1)\">l</a>");
        Assert.DoesNotContain("<script", result, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("onclick", result, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("javascript:", result, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("email-container", EmailHtmlNormalizer.Normalize("<p>Ciao</p>"));
    }

    [Fact]
    public void ContenitoreLegacy_VieneRimossoInLettura()
    {
        var legacyPrefix = typeof(EmailHtmlNormalizer).GetField("PrefissoLegacy", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetRawConstantValue()!;
        var legacySuffix = typeof(EmailHtmlNormalizer).GetField("SuffissoLegacy", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetRawConstantValue()!;
        Assert.Equal("<p>Ciao</p>", EmailHtmlNormalizer.RimuoviContenitoreLegacy(legacyPrefix + "<p>Ciao</p>" + legacySuffix));
        Assert.Equal("<p>Ciao</p>", EmailHtmlNormalizer.RimuoviContenitoreLegacy("<p>Ciao</p>"));
    }

    [Fact]
    public void Selezione_PreferisceTipoPoiDefaultConOrdineDeterministico()
    {
        var templates = new[]
        {
            new ModelloEmailPersonale { Id = 9, TipoAzienda = TipoAzienda.SoftwareHouse, Attivo = true, Predefinito = false },
            new ModelloEmailPersonale { Id = 3, TipoAzienda = TipoAzienda.Consulenza, Attivo = true, Predefinito = true },
            new ModelloEmailPersonale { Id = 2, TipoAzienda = null, Attivo = true, Predefinito = true },
            new ModelloEmailPersonale { Id = 1, TipoAzienda = TipoAzienda.SoftwareHouse, Attivo = false, Predefinito = true },
        };

        Assert.Equal(9, TemplateEmailService.Seleziona(templates, TipoAzienda.SoftwareHouse)!.Id);
        Assert.Equal(2, TemplateEmailService.Seleziona(templates, TipoAzienda.SystemIntegrator)!.Id);
        Assert.Null(TemplateEmailService.Seleziona(templates.Where(x => !x.Attivo), TipoAzienda.SoftwareHouse));
    }

    [Fact]
    public void Interpolazione_EsegueEscapeHtmlEGeneraTestoSenzaTag()
    {
        var result = TemplateEmailService.Interpola(
            "Ciao {{contatto.nomeCompleto}}<br><strong>{{azienda.ragioneSociale}}</strong>",
            new Dictionary<string, string?>
            {
                ["contatto.nomeCompleto"] = "Ada <script>alert(1)</script>",
                ["azienda.ragioneSociale"] = "Acme & Figli",
            });

        Assert.Equal("Ciao Ada &lt;script&gt;alert(1)&lt;/script&gt;<br><strong>Acme &amp; Figli</strong>", result.Html);
        Assert.Equal("Ciao Ada <script>alert(1)</script> Acme & Figli", result.Text);

        var sanitized = TemplateEmailService.Interpola("<script>alert(1)</script><p>{{x}}</p>", new Dictionary<string, string?> { ["x"] = "ok" });
        Assert.Equal("<p>ok</p>", sanitized.Html);
    }

    [Fact]
    public void TipoAzienda_AccettaSoloValoriControllati()
    {
        Assert.True(TipoAziendaParser.TryParse("softwareHouse", out var tipo));
        Assert.Equal(TipoAzienda.SoftwareHouse, tipo);
        Assert.False(TipoAziendaParser.TryParse("cliente-preferito", out _));
    }
}

public sealed class EmailTemplateApiTests(TestApp app) : ApiTest(app)
{
    [Fact]
    public async Task ClassificazioneAzienda_EControlloTipoSonoPersistenti()
    {
        var client = await App.ClientAsync();
        var id = await client.CreaAziendaAsync("Classificata", new() { ["tipoAzienda"] = "SoftwareHouse" });
        var azienda = await client.GetJsonAsync($"/api/aziende/{id}");
        Assert.Equal("SoftwareHouse", azienda.GetProperty("campi").GetProperty("tipoAzienda").GetString());

        var invalid = await client.PutAsync($"/api/aziende/{id}", new
        {
            version = azienda.GetProperty("version").GetInt32(),
            campi = new Dictionary<string, string?> { ["tipoAzienda"] = "NonEsistente" },
        });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
    }

    [Fact]
    public async Task CrudESelezioneSonoPersonaliEConcorrenziali()
    {
        var client = await App.ClientAsync();
        var created = await client.PostAsync("/api/email-templates", new
        {
            name = "Software intro",
            subject = "Ciao {{contatto.nome}}",
            htmlBody = "<p>Buongiorno {{contatto.nome}}</p>",
            tipoAzienda = "SoftwareHouse",
            predefinito = true,
            attivo = true,
        });
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var template = await created.Content.ReadFromJsonAsync<TemplateJson>(TestApp.Json);
        Assert.NotNull(template);
        Assert.Equal("SoftwareHouse", template!.TipoAzienda);
        Assert.Equal(1, template.Version);

        var selected = await client.GetJsonAsync("/api/email-templates/select?tipoAzienda=SoftwareHouse");
        Assert.Equal(template.Id, selected.GetProperty("id").GetInt32());

        var update = await client.PutAsync($"/api/email-templates/{template.Id}", new
        {
            version = template.Version,
            name = "Software intro v2",
            subject = template.Subject,
            htmlBody = template.HtmlBody,
            tipoAzienda = "SoftwareHouse",
            predefinito = true,
            attivo = true,
        });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        var updated = await update.Content.ReadFromJsonAsync<TemplateJson>(TestApp.Json);
        Assert.Equal(2, updated!.Version);

        var second = await client.PostAsync("/api/email-templates", new
        {
            name = "Software intro second", subject = "Second", htmlBody = "<p>Second</p>",
            tipoAzienda = "SoftwareHouse", predefinito = true, attivo = true,
        });
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var selectedSecond = await client.GetJsonAsync("/api/email-templates/select?tipoAzienda=SoftwareHouse");
        Assert.Equal("Software intro second", selectedSecond.GetProperty("name").GetString());

        var privateId = App.WithDb(db =>
        {
            db.ModelliEmailPersonali.Add(new ModelloEmailPersonale { UtenteId = "different-user", Nome = "Private", Oggetto = "Private", CorpoHtml = "<p>Private</p>", Version = 1 });
            db.SaveChanges();
            return db.ModelliEmailPersonali.OrderByDescending(x => x.Id).First().Id;
        });
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/email-templates/{privateId}")).StatusCode);

        var other = await App.ClientAsync();
        // The second session is the same seeded admin, so ownership is still enforced by user id rather than client state.
        Assert.Equal(HttpStatusCode.OK, (await other.GetAsync($"/api/email-templates/{template.Id}")).StatusCode);
    }

    private sealed record TemplateJson(int Id, string Name, string Subject, string HtmlBody, string? TipoAzienda,
        bool Predefinito, bool Attivo, int Version);
}
