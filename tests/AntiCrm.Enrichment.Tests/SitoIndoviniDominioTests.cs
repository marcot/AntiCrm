using AntiCrm.Enrichment.Company;
using AntiCrm.Enrichment.Web;

namespace AntiCrm.Enrichment.Tests;

/// <summary>
/// Indovini di dominio e verifica a due livelli. Quando i motori non rispondono (bloccati o degradati)
/// la ricerca web non trova nulla; il dominio però si può costruire dalla ragione sociale, e su quello si applica
/// la seconda prova: senza P.IVA pubblicata, nome nel testo più città valgono una proposta da rivedere, mai
/// un'applicazione automatica.
/// </summary>
public class SitoIndoviniDominioTests
{
    [Fact]
    public void IndoviniDiDominio_DerivaLeEtichetteDalNome_ConUnTetto()
    {
        var semplici = SiteChecker.IndoviniDiDominio("KEBULA S.R.L.");
        Assert.Equal(["https://kebula.it/", "https://kebula.com/"], semplici.Select(i => i.Url));
        Assert.All(semplici, i => Assert.Equal("domain_guess", i.Source));

        var multi = SiteChecker.IndoviniDiDominio("NEXT-STEL SOLUTIONS S.R.L.");
        Assert.Equal("https://nextstelsolutions.it/", multi[0].Url);
        Assert.Contains(multi, i => i.Url == "https://next-stel-solutions.it/");
        Assert.Equal(SiteChecker.MaxGuesses, multi.Count);

        // Caso reale (action-ict.it): per un nome di due parole si provano tutte e tre le etichette su .it e .com.
        Assert.Equal([
            "https://actionict.it/", "https://actionict.com/",
            "https://action-ict.it/", "https://action-ict.com/",
            "https://action.it/", "https://action.com/",
        ], SiteChecker.IndoviniDiDominio("ACTION ICT S.R.L.").Select(i => i.Url));
    }

    [Fact]
    public async Task SenzaSito_QuandoLaRicercaNonTrovaNulla_IlDominioIndovinatoConfermaIlSito()
    {
        // Motori muti (nessun risultato): l'unico modo per arrivare al sito è costruire il dominio dal nome.
        var fetcher = new FakeFetcher(url => url.Contains("kebula.it")
            ? "<html><head><title>Kebula</title></head><body>P.IVA 09577271217</body></html>"
            : "<html><body>nessun risultato</body></html>");
        var r = await new SiteChecker(fetcher, new WebSearch(fetcher))
            .VerifyOrFindSiteAsync("09577271217", null, "Kebula S.r.l.", "Pellezzano", null, default);

        Assert.Equal("corrected", r.Status);
        Assert.Equal("https://kebula.it/", r.CorrectedSite);
        Assert.Equal("domain_guess", r.Source);
    }

    [Fact]
    public async Task SenzaPiva_NomeNelTestoECitta_ValgonoUnaPropostaDaRivedere()
    {
        var fetcher = new FakeFetcher(url => url.Contains("kebula.it")
            ? "<html><head><title>Kebula — software e dati</title></head><body>La nostra sede di Pellezzano (SA)</body></html>"
            : "<html><body>nessun risultato</body></html>");
        var r = await new SiteChecker(fetcher, new WebSearch(fetcher))
            .VerifyOrFindSiteAsync("09577271217", null, "Kebula S.r.l.", "Pellezzano", null, default);

        Assert.Equal("unverified", r.Status);
        Assert.Equal("https://kebula.it/", r.CorrectedSite);
        Assert.Equal("domain_guess", r.Source);
        Assert.Equal("present", r.LocalitaStatus);
        Assert.Equal("present", r.NameStatus);
        Assert.Contains("Pellezzano", r.Note);
    }

    [Fact]
    public async Task SenzaPiva_IlDominioDaSoloNonBasta()
    {
        // L'etichetta del dominio è derivata dal nome per costruzione: senza il nome nel testo e senza la città
        // non c'è una seconda prova, quindi resta «non trovato» (e nessuna proposta).
        var fetcher = new FakeFetcher(url => url.Contains("kebula.it")
            ? "<html><head><title>Benvenuti</title></head><body>Soluzioni per le aziende.</body></html>"
            : "<html><body>nessun risultato</body></html>");
        var r = await new SiteChecker(fetcher, new WebSearch(fetcher))
            .VerifyOrFindSiteAsync("09577271217", null, "Kebula S.r.l.", "Pellezzano", null, default);

        Assert.Equal("not_found", r.Status);
        Assert.Null(r.CorrectedSite);
    }

    [Fact]
    public void LocalitaOnPage_ConfrontaSenzaAccenti_EConCittaLunghe()
    {
        Assert.Equal("text", SiteChecker.LocalitaOnPage("Pellezzano", "<html><body>sede di Pellezzano (SA)</body></html>"));
        Assert.Equal("text", SiteChecker.LocalitaOnPage("Sesto San Giovanni", "<html><body>Via Roma 1, Sesto San Giovanni</body></html>"));
        // Una città troppo corta non è un indizio affidabile.
        Assert.Equal("", SiteChecker.LocalitaOnPage("Re", "<html><body>Regolamento</body></html>"));
        Assert.Equal("", SiteChecker.LocalitaOnPage("Pellezzano", "<html><body>nessun segnale</body></html>"));
    }
}
