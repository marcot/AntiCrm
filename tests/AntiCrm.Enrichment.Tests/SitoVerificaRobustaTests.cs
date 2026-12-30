using AntiCrm.Enrichment.Company;
using AntiCrm.Enrichment.Http;
using AntiCrm.Enrichment.Web;

namespace AntiCrm.Enrichment.Tests;

/// <summary>Verifica del candidato più robusta: redirect, dati strutturati, telefono, fallback HTTP.</summary>
public class SitoVerificaRobustaTests
{
    private const string Piva = "08874310967";

    /// <summary>Fetcher che simula un redirect: l'URL finale della risposta è diverso da quello richiesto.</summary>
    private sealed class RedirectFetcher(string finale, string corpo) : IWebFetcher
    {
        public Task<HttpRisposta> GetAsync(string url, IReadOnlyDictionary<string, string>? headers = null, TimeSpan? timeout = null,
            bool insecure = false, CancellationToken ct = default) => Task.FromResult(new HttpRisposta(200, finale, corpo));

        public Task<HttpRisposta> PostFormAsync(string url, IReadOnlyDictionary<string, string> form, TimeSpan? timeout = null, CancellationToken ct = default)
            => Task.FromResult(new HttpRisposta(200, url, ""));
    }

    [Fact]
    public async Task Redirect_VersoUnPortale_NonSiLeggeComeSitoAziendale()
    {
        var f = new RedirectFetcher("https://www.facebook.com/rossi", $"<html><body>Rossi Impianti S.r.l. P.IVA {Piva}</body></html>");
        var checker = new SiteChecker(f, new WebSearch(f));

        var r = await checker.ComparePartitaIvaAsync(Piva, "https://rossiimpianti.it/", "Rossi Impianti S.r.l.", CancellationToken.None);

        Assert.NotEqual("match", r.Status);
        Assert.Contains(r.Errors, e => e.Contains("non è un sito aziendale"));
    }

    [Fact]
    public async Task Redirect_VersoAltroDominio_RestaLeggibileEAnnotato()
    {
        var f = new RedirectFetcher("https://rossi-group.com/", $"<html><body>Rossi Impianti S.r.l. P.IVA {Piva}</body></html>");
        var checker = new SiteChecker(f, new WebSearch(f));

        var r = await checker.ComparePartitaIvaAsync(Piva, "https://rossiimpianti.it/", "Rossi Impianti S.r.l.", CancellationToken.None);

        Assert.Equal("match", r.Status);
        Assert.Contains(r.Errors, e => e.Contains("reindirizza a rossi-group.com"));
    }

    [Fact]
    public void Piva_DaDatiStrutturatiJsonLd()
    {
        var html = $$"""<html><head><script type="application/ld+json">{"@type":"Organization","vatID":"IT{{Piva}}"}</script></head><body>Rossi</body></html>""";

        Assert.True(SiteChecker.ContainsVat(html, Piva));
        Assert.False(SiteChecker.ContainsVat(html, "12345678903"));
    }

    [Fact]
    public void Telefono_ConfrontatoSulleCifre()
    {
        const string pagina = "<html><body>Tel. 011 123 4567 - Torino</body></html>";

        Assert.True(SiteChecker.PhoneOnPage("+39 011.1234567", pagina));
        Assert.True(SiteChecker.PhoneOnPage("0111234567", pagina));
        Assert.False(SiteChecker.PhoneOnPage("0119999999", pagina));
        Assert.False(SiteChecker.PhoneOnPage("12345", pagina));
    }

    [Fact]
    public async Task SenzaPiva_NomeETelefonoSulSito_ProponeUnverifiedAncheSenzaCitta()
    {
        var f = new FakeFetcher(url => url.Contains("rossiimpianti.it")
            ? "<html><head><title>Rossi Impianti S.r.l.</title></head><body>Rossi Impianti S.r.l. Tel. 011 123 4567</body></html>"
            : "<html><body>nulla</body></html>");
        var checker = new SiteChecker(f, new WebSearch(f));

        var r = await checker.VerifyOrFindSiteAsync(null, null, "Rossi Impianti S.r.l.", "Torino", [], CancellationToken.None, phone: "011 1234567");

        Assert.Equal("unverified", r.Status);
        Assert.Contains("rossiimpianti.it", r.CorrectedSite);
    }
}
