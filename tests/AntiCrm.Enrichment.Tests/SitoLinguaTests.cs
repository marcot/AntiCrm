using AntiCrm.Enrichment.Company;

namespace AntiCrm.Enrichment.Tests;

/// <summary>Lingua della homepage: attributo lang o parole comuni; header di un browser italiano.</summary>
public class SitoLinguaTests
{
    private static string Testo(string frase, int volte = 12) => string.Concat(Enumerable.Repeat(frase + " ", volte));

    [Theory]
    [InlineData("<html lang=\"it-IT\"><body>x</body></html>", true)]
    [InlineData("<html lang='en'><body>x</body></html>", false)]
    [InlineData("<HTML LANG=de><body>x</body></HTML>", false)]
    public void PaginaInItaliano_UsaLAttributoLang(string html, bool atteso) =>
        Assert.Equal(atteso, SiteChecker.PaginaInItaliano(html));

    [Fact]
    public void PaginaInItaliano_SenzaLangConfrontaLeParole()
    {
        var it = $"<html><body>{Testo("Chi siamo: la nostra azienda offre servizi per tutti i clienti con attenzione")}</body></html>";
        var en = $"<html><body>{Testo("About us: our company offers services for all of the customers with care and the best products")}</body></html>";
        Assert.True(SiteChecker.PaginaInItaliano(it));
        Assert.False(SiteChecker.PaginaInItaliano(en));
        Assert.Null(SiteChecker.PaginaInItaliano("<html><body>ciao</body></html>"));
    }

    [Fact]
    public void HeaderBrowserItaliano_ImpostaLaLingua() =>
        Assert.StartsWith("it-IT", SiteChecker.HeaderBrowserItaliano["Accept-Language"]);
}
