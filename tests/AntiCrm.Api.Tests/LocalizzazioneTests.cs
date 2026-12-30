namespace AntiCrm.Api.Tests;

public sealed class LocalizzazioneTests(TestApp app) : ApiTest(app)
{
    [Fact]
    public async Task CatalogoPubblico_RestituisceItalianoEInglese()
    {
        var anonimo = await App.ClientAsync(email: null);
        var en = await anonimo.GetJsonAsync("/api/i18n?locale=en");
        var it = await anonimo.GetJsonAsync("/api/i18n?locale=it");

        Assert.Contains("en", en.GetProperty("lingue").EnumerateArray().Select(x => x.GetString()));
        Assert.Equal("Companies", en.GetProperty("traduzioni").GetProperty("nav.companies").GetString());
        Assert.Equal("Jobs", it.GetProperty("traduzioni").GetProperty("nav.enrichment").GetString());
        Assert.Equal("Jobs", it.GetProperty("traduzioni").GetProperty("nav.activities").GetString());
        Assert.Equal("Pianificazione Jobs", it.GetProperty("traduzioni").GetProperty("nav.activityPlanning").GetString());
    }

    [Fact]
    public async Task Admin_PuoSovrascrivereERipristinareUnaTraduzione()
    {
        var admin = await App.ClientAsync();
        var key = $"test.{Guid.NewGuid():N}";

        var saved = await admin.PutJsonAsync($"/api/admin/translations/{key}", new
        {
            lingua = "en",
            valore = "Custom company",
            descrizione = "Test",
        });
        Assert.Equal("Custom company", saved.GetProperty("valore").GetString());

        var catalogo = await admin.GetJsonAsync($"/api/i18n?locale=en");
        Assert.Equal("Custom company", catalogo.GetProperty("traduzioni").GetProperty(key).GetString());

        var rows = await admin.GetJsonAsync($"/api/admin/translations?locale=en&search={key}");
        Assert.Equal(key, rows.GetProperty("righe").EnumerateArray().Single().GetProperty("chiave").GetString());

        await ApiClient.Ok(await admin.DeleteAsync($"/api/admin/translations/{key}?locale=en"));
        var restored = await admin.GetJsonAsync("/api/i18n?locale=en");
        Assert.False(restored.GetProperty("traduzioni").TryGetProperty(key, out _));
    }

    [Fact]
    public async Task Utente_PuoScegliereLaLinguaNelProfilo()
    {
        var email = $"locale-{Guid.NewGuid():N}@test.local";
        var admin = await App.ClientAsync();
        await admin.PostJsonAsync("/api/users", new { email, nome = "Locale", ruolo = "User" });
        var (_, token) = EstraiLink(App.Mail.Sent.Last(m => m.To == email).Text);
        var anonimo = await App.ClientAsync(email: null);
        await ApiClient.Ok(await anonimo.PostAsync("/api/auth/reset-password", new { email, token, password = "password-locale-123" }));
        var client = await App.ClientAsync(email, "password-locale-123");

        var updated = await client.PutJsonAsync("/api/auth/preferences", new { lingua = "en" });
        Assert.Equal("en", updated.GetProperty("lingua").GetString());
        Assert.Equal("en", (await client.GetJsonAsync("/api/auth/me")).GetProperty("lingua").GetString());

        await ApiClient.Ok(await client.PutAsync("/api/auth/preferences", new { lingua = (string?)null }));
    }

    private static (string Email, string Token) EstraiLink(string text)
    {
        var url = System.Text.RegularExpressions.Regex.Match(text, @"http://test\.local/app/reset-password\S+").Value;
        var query = System.Web.HttpUtility.ParseQueryString(new Uri(url).Query);
        return (query["email"]!, query["token"]!);
    }
}
