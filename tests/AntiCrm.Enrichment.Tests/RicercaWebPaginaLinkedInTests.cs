using AntiCrm.Enrichment.Company;
using AntiCrm.Enrichment.Web;

namespace AntiCrm.Enrichment.Tests;

/// <summary>
/// La ricerca web della pagina aziendale prova più formulazioni, dalla più precisa alla più larga, e si ferma
/// alla prima che trova qualcosa (la formulazione dell'utente: ragione sociale completa + site:linkedin.com).
/// </summary>
public class RicercaWebPaginaLinkedInTests
{
    private const string Risultato = """
        <a rel="nofollow" class="result__a" href="https://www.linkedin.com/company/think-academy-srl-semplificata/">Think Academy</a>
        """;

    private static SiteChecker Checker(Func<string, string, bool> trovata)
    {
        var f = new FakeFetcher((url, q) =>
            !url.Contains("duckduckgo") ? "<html><body>niente</body></html>"
            : trovata(url, q) ? Risultato
            : "<html><body>nessun risultato</body></html>");
        return new SiteChecker(f, new WebSearch(f));
    }

    [Fact]
    public async Task SecondaFormulazione_SenzaRestrizioneDiPercorso()
    {
        // La prima (site:linkedin.com/company) non trova nulla; la seconda (nome + site:linkedin.com), sì.
        var checker = Checker((_, q) => !q.Contains("site:linkedin.com/company"));
        var (slugs, stato, note) = await checker.LinkedInSlugsOnWebAsync("THINK ACADEMY S.R.L. SEMPLIFICATA", null, default);

        Assert.Equal(["think-academy-srl-semplificata"], slugs);
        Assert.Equal("ok", stato);
        Assert.Contains(note, n => n.Contains("trovata con") && n.Contains("site:linkedin.com"));
        Assert.Contains(note, n => n.Contains("site:linkedin.com/company") && n.Contains("nessuna pagina"));
    }

    [Fact]
    public async Task PrimaFormulazione_BastaDaSola()
    {
        var checker = Checker((_, _) => true);
        var (slugs, stato, _) = await checker.LinkedInSlugsOnWebAsync("PAPRIKA SOFTWARE S.R.L.", "Milano", default);

        Assert.Equal(["think-academy-srl-semplificata"], slugs);
        Assert.Equal("ok", stato);
    }

    [Fact]
    public async Task NessunaFormulazione_TrovaQualcosa()
    {
        var checker = Checker((_, _) => false);
        var (slugs, stato, note) = await checker.LinkedInSlugsOnWebAsync("THINK ACADEMY S.R.L. SEMPLIFICATA", null, default);

        Assert.Empty(slugs);
        Assert.Equal("no_results", stato);
        // Tutte le formulazioni provate, compresa quella senza qualifiche giuridiche e quella senza il site:
        Assert.Equal(4, note.Count(n => n.Contains("nessuna pagina aziendale LinkedIn nei risultati")));
        Assert.Contains(note, n => n.Contains("\"think academy\""));
        Assert.Contains(note, n => n.Contains("linkedin.com/company") && !n.Contains("site:"));
    }
}
