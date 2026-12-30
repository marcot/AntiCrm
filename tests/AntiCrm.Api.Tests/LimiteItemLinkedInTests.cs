using AntiCrm.Enrichment.LinkedIn;
using AntiCrm.Api.Features.Arricchimento;

namespace AntiCrm.Api.Tests;

public class LimiteItemLinkedInTests
{
    // Un item per account, in tutto fino a workers − 1 (con almeno due workers ne resta uno per web e LLM).
    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    [InlineData(3, 2)]
    [InlineData(4, 3)]
    [InlineData(16, 15)]
    public void LimiteItemLinkedIn_LasciaUnWorkerAWebELlm(int workers, int atteso)
    {
        Assert.Equal(atteso, JobWorker.LimiteItemLinkedIn(workers));
    }

    [Theory]
    [InlineData(3, 0, 1)] // tre posti liberi, ma un account ne usa uno solo
    [InlineData(3, 1, 0)] // l'account ha già un item in corso
    [InlineData(0, 0, 0)] // nessun posto libero
    public void ItemAvviabiliAccount_UnoPerAccount(int liberi, int inCorsoAccount, int atteso)
    {
        Assert.Equal(atteso, JobWorker.ItemAvviabiliAccount(liberi, inCorsoAccount));
    }

    [Theory]
    [InlineData(99, 0, 0, false)]
    [InlineData(100, 0, 0, true)]   // elementi del giorno
    [InlineData(0, 100, 0, true)]   // ricerche
    [InlineData(0, 0, 250, true)]   // profili
    [InlineData(0, 99, 249, false)]
    public void Budget_SuperatoDaUnoQualsiasiDeiTetti(int item, int ricerche, int profili, bool atteso)
    {
        var limiti = new LimitiRisorse(LinkedInGiornaliero: 100, LinkedInRicercheGiornaliere: 100, LinkedInProfiliGiornalieri: 250);
        Assert.Equal(atteso, BudgetLinkedIn.Superato(new BudgetLinkedIn.Uso(item, ricerche, profili, 0), limiti));
    }

    [Fact]
    public void Budget_ZeroVuolDireNessunTetto()
    {
        var limiti = new LimitiRisorse(LinkedInRicercheGiornaliere: 0, LinkedInProfiliGiornalieri: 0);
        Assert.False(BudgetLinkedIn.Superato(new BudgetLinkedIn.Uso(0, 5000, 5000, 0), limiti));
    }

    [Fact]
    public void Limiti_SalvatiPrimaDelBudget_PrendonoIPredefiniti()
    {
        // JSON salvato da una versione senza i tetti di ricerche e profili.
        var vecchio = System.Text.Json.JsonSerializer.Deserialize<LimitiRisorse>("{\"Smtp\":4,\"LinkedInGiornaliero\":80,\"Workers\":4}")!;
        Assert.Equal(80, vecchio.LinkedInGiornaliero);
        Assert.Equal(LimitiRisorse.Predefiniti.LinkedInRicercheGiornaliere, vecchio.LinkedInRicercheGiornaliere);
        Assert.Equal(LimitiRisorse.Predefiniti.LinkedInProfiliGiornalieri, vecchio.LinkedInProfiliGiornalieri);
    }

    [Fact]
    public void LimiteRisorsa_LinkedInSegueIlLimiteDeiWorkersEAltreRisorseNo()
    {
        var limiti = new LimitiRisorse(Smtp: 3, Llm: 5, Web: 7, Workers: 2);
        Assert.Equal(1, JobWorker.LimiteRisorsa(Risorse.LinkedIn, limiti));
        Assert.Equal(3, JobWorker.LimiteRisorsa(Risorse.Smtp, limiti));
        Assert.Equal(5, JobWorker.LimiteRisorsa(Risorse.Llm, limiti));
        Assert.Equal(7, JobWorker.LimiteRisorsa(Risorse.Web, limiti));
    }

    [Fact]
    public void Starvation_ConDueWorkersWebNonRestaAZero()
    {
        // Simula il giro con 2 workers: un item LinkedIn già in corso, e poi web che chiede uno slot.
        var limiti = new LimitiRisorse(Workers: 2, Web: 1);
        var linkedInInCorso = 1;
        var liberiPerLinkedIn = JobWorker.CapacitaRisorsa(limiti.Workers, linkedInInCorso,
            JobWorker.LimiteRisorsa(Risorse.LinkedIn, limiti), linkedInInCorso);
        Assert.Equal(0, liberiPerLinkedIn); // non se ne avvia un secondo
        var liberiPerWeb = JobWorker.CapacitaRisorsa(limiti.Workers, linkedInInCorso,
            JobWorker.LimiteRisorsa(Risorse.Web, limiti), 0);
        Assert.Equal(1, liberiPerWeb);
    }

    [Fact]
    public void Capacita_NonSupera_IWorkersNeLimiteDellaRisorsa()
    {
        Assert.Equal(0, JobWorker.CapacitaRisorsa(workers: 4, inCorsoTotali: 4, limiteRisorsa: 2, inCorsoRisorsa: 0));
        Assert.Equal(1, JobWorker.CapacitaRisorsa(workers: 4, inCorsoTotali: 3, limiteRisorsa: 2, inCorsoRisorsa: 1));
        Assert.Equal(0, JobWorker.CapacitaRisorsa(workers: 4, inCorsoTotali: 0, limiteRisorsa: 2, inCorsoRisorsa: 2));
        Assert.Equal(2, JobWorker.CapacitaRisorsa(workers: 4, inCorsoTotali: 0, limiteRisorsa: 2, inCorsoRisorsa: 0));
    }

    [Theory]
    [InlineData(2, 400, 0, 2)]    // ci sono due posti e il limite è lontano
    [InlineData(2, 400, 399, 1)]  // ne resta uno solo: non se ne avviano due
    [InlineData(2, 400, 400, 0)]  // limite raggiunto: nessun avvio
    [InlineData(2, 400, 401, 0)]  // sopra il limite (per esempio per una modifica del limite): nessun avvio
    [InlineData(0, 400, 0, 0)]    // nessun posto libero
    public void ItemAvviabiliLinkedIn_NonSupera_IlLimiteGiornaliero(int liberi, int limite, int oggi, int atteso)
    {
        Assert.Equal(atteso, JobWorker.ItemAvviabiliLinkedIn(liberi, limite, oggi));
    }

    private sealed record Costo(int RicercheMassime, int ProfiliMassimi) : ICostoLinkedIn;

    private static readonly LimitiRisorse Orari = new(LinkedInRicercheOrarie: 10, LinkedInProfiliOrari: 20);

    // Senza costo dichiarato un elemento parte finché il tetto orario non è raggiunto.
    [Theory]
    [InlineData(9, 19, false)]
    [InlineData(10, 0, true)]
    [InlineData(0, 20, true)]
    public void Orario_SenzaCosto_ParteFinoAlTetto(int ricercheOra, int profiliOra, bool atteso)
    {
        Assert.Equal(atteso, BudgetLinkedIn.SuperatoOrario(new BudgetLinkedIn.Uso(0, 0, 0, 0, ricercheOra, profiliOra), Orari));
    }

    // Con il costo massimo dichiarato l'elemento parte solo se entra nel residuo: il tetto non si supera mai.
    [Theory]
    [InlineData(8, 14, false)] // 8 + 2 = 10 e 14 + 6 = 20: entra giusto
    [InlineData(9, 0, true)]   // 9 + 2 > 10
    [InlineData(0, 15, true)]  // 15 + 6 > 20
    public void Orario_ConCosto_ParteSoloSeEntraNelResiduo(int ricercheOra, int profiliOra, bool atteso)
    {
        Assert.Equal(atteso, BudgetLinkedIn.SuperatoOrario(new BudgetLinkedIn.Uso(0, 0, 0, 0, ricercheOra, profiliOra), Orari, new Costo(2, 6)));
    }

    [Fact]
    public void Orario_CostoPiuAltoDelTetto_ParteAOraAppenaCominciata()
    {
        var limiti = new LimitiRisorse(LinkedInRicercheOrarie: 1, LinkedInProfiliOrari: 3);
        Assert.False(BudgetLinkedIn.SuperatoOrario(new BudgetLinkedIn.Uso(0, 0, 0, 0), limiti, new Costo(2, 6)));
        Assert.True(BudgetLinkedIn.SuperatoOrario(new BudgetLinkedIn.Uso(0, 0, 0, 0, 0, 1), limiti, new Costo(2, 6)));
    }

    [Fact]
    public void Orario_ZeroVuolDireNessunTetto()
    {
        var limiti = new LimitiRisorse(LinkedInRicercheOrarie: 0, LinkedInProfiliOrari: 0);
        Assert.False(BudgetLinkedIn.SuperatoOrario(new BudgetLinkedIn.Uso(0, 0, 0, 0, 5000, 5000), limiti, new Costo(2, 6)));
    }

    [Fact]
    public void Motivo_IlGiornalieroPrevale_EL_OrarioDiceQuandoRiprende()
    {
        var alle = new DateTime(2026, 11, 23, 14, 37, 0, DateTimeKind.Utc);
        var limiti = new LimitiRisorse(LinkedInGiornaliero: 100, LinkedInRicercheOrarie: 10);
        Assert.Equal(JobWorker.MotivoLimiteGiornalieroLinkedIn, BudgetLinkedIn.Motivo(new BudgetLinkedIn.Uso(100, 0, 0, 0, 10, 0), limiti, null, alle));
        var orario = BudgetLinkedIn.Motivo(new BudgetLinkedIn.Uso(0, 0, 0, 0, 10, 0), limiti, null, alle)!;
        Assert.StartsWith(BudgetLinkedIn.PrefissoMotivoOrario, orario);
        Assert.Contains("dopo le 15:00 UTC", orario);
        Assert.Contains("dopo le 00:00 UTC", BudgetLinkedIn.MotivoOrario(alle.Date.AddHours(23).AddMinutes(5)));
        Assert.Null(BudgetLinkedIn.Motivo(new BudgetLinkedIn.Uso(0, 0, 0, 0, 9, 0), limiti, null, alle));
    }

    [Fact]
    public void Limiti_SalvatiPrimaDelTettoOrario_PrendonoIPredefiniti()
    {
        var vecchio = System.Text.Json.JsonSerializer.Deserialize<LimitiRisorse>("{\"LinkedInRicercheGiornaliere\":80}")!;
        Assert.Equal(LimitiRisorse.Predefiniti.LinkedInRicercheOrarie, vecchio.LinkedInRicercheOrarie);
        Assert.Equal(LimitiRisorse.Predefiniti.LinkedInProfiliOrari, vecchio.LinkedInProfiliOrari);
        Assert.NotNull(new LimitiRisorse(LinkedInProfiliOrari: -1).Errore());
        Assert.Equal(0, new LimitiRisorse(LinkedInProfiliOrari: -1).Limitati().LinkedInProfiliOrari);
    }

    [Fact]
    public void TrovaReferentiLeggero_DichiaraUnCostoCheEntraNeiTettiPredefiniti()
    {
        ICostoLinkedIn costo = new TrovaReferentiLeggero(null!, null!);
        Assert.Equal(2, costo.RicercheMassime);
        Assert.Equal(6, costo.ProfiliMassimi);
        Assert.False(BudgetLinkedIn.SuperatoOrario(new BudgetLinkedIn.Uso(0, 0, 0, 0), LimitiRisorse.Predefiniti, costo));
    }

    [Fact]
    public void TrovaLinkedInAzienda_DichiaraUnCostoCheEntraNeiTettiPredefiniti()
    {
        ICostoLinkedIn costo = new TrovaLinkedInAzienda(null!, null!, null!);
        Assert.Equal(CompanyResolver.MaxSearchTerms, costo.RicercheMassime);
        Assert.Equal(0, costo.ProfiliMassimi);
        Assert.False(BudgetLinkedIn.SuperatoOrario(new BudgetLinkedIn.Uso(0, 0, 0, 0), LimitiRisorse.Predefiniti, costo));
    }

    [Theory]
    [InlineData("/search/results/companies/: HTTP 302 (redirect non risolto) for x", true)]
    [InlineData("/search/results/companies/: HTTP 500 for x", false)]
    public void RicercaNonDisponibile_DiceSeIlCookieVaRinnovato(string errore, bool cookie)
    {
        var anomalia = TrovaLinkedInAzienda.AnomaliaRicercaNonDisponibile(errore);
        Assert.Equal(cookie, anomalia.Contains("li_at"));
        Assert.Contains(errore, anomalia);
        Assert.DoesNotContain("Dettaglio", TrovaLinkedInAzienda.AnomaliaRicercaNonDisponibile(null));
    }
}
