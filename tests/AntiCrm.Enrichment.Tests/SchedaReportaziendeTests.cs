using AntiCrm.Enrichment.Http;
using AntiCrm.Enrichment.Reportaziende;

namespace AntiCrm.Enrichment.Tests;

/// <summary>
/// Scheda reportaziende.it: sito dalla sezione «web», referente dal blocco JSON delle cariche, sessione con login.
/// L'HTML è sintetico e riproduce i due punti che il parser usa (id="web" e il marcatore delle cariche): non è una
/// copia di una scheda reale, che richiede un abbonamento per essere letta.
/// </summary>
public class SchedaReportaziendeTests
{
    private const string SchedaSbloccata = """
        <html><body>
        <div id="web"><a href="https://www.reportaziende.it/acme">Scheda</a>
          <a href="https://www.acme-esempio.it/">Sito</a>
          <a href="https://www.paginegialle.it/acme">Elenco</a>
        </div>
        <div id="altro"><a href="https://www.altro-sito.it/">Non è il sito</a></div>
        <script>var dati_1 = {"tipo":"contattiCeoSociEsponenti","contenuto":{"ceo":[{"nome":"Luca Bianchi","carica":"Presidente"},{"nome":"Anna Verdi","carica":"Amministratore Delegato"},{"nome":"Carlo Neri","carica":"Socio"}]}};</script>
        </body></html>
        """;

    private const string SchedaChiusa = "<html><body><p>Contenuto riservato agli abbonati</p></body></html>";

    [Fact]
    public void Legge_il_sito_dalla_sezione_web_scartando_portali_e_il_link_alla_scheda()
    {
        var dati = SchedaReportaziende.Parse(SchedaSbloccata);

        Assert.Equal(new[] { "https://www.acme-esempio.it/" }, dati.SitiCandidati);
    }

    [Fact]
    public void Legge_le_cariche_con_la_carica_legale_piu_alta_per_prima()
    {
        var dati = SchedaReportaziende.Parse(SchedaSbloccata);

        Assert.Equal(new[] { "Anna Verdi", "Luca Bianchi", "Carlo Neri" }, dati.Cariche.Select(c => c.Nome));
    }

    [Fact]
    public void Scheda_chiusa_non_da_sito_ne_cariche()
    {
        var dati = SchedaReportaziende.Parse(SchedaChiusa);

        Assert.Empty(dati.SitiCandidati);
        Assert.Empty(dati.Cariche);
    }

    [Fact]
    public void Il_referente_segue_la_priorita_dei_ruoli_cercati_poi_la_carica_legale()
    {
        var cariche = new[] { new CaricaLegale("Luca Bianchi", "Presidente"), new CaricaLegale("Anna Verdi", "Amministratore Delegato") };

        // Nessun ruolo cercato: vince la carica legale più alta (amministratore delegato batte presidente).
        Assert.Equal("Anna Verdi", SchedaReportaziende.Referente(cariche, _ => null)!.Nome);

        // Se il presidente è nei ruoli cercati con priorità 1, batte l'amministratore delegato fuori dai ruoli.
        Assert.Equal("Luca Bianchi", SchedaReportaziende.Referente(cariche, c => c.Carica == "Presidente" ? 1 : null)!.Nome);
    }

    [Fact]
    public void Senza_cariche_non_c_e_referente()
    {
        Assert.Null(SchedaReportaziende.Referente([], _ => null));
    }

    [Fact]
    public void Sessione_accede_una_volta_e_riaccede_se_la_scheda_appare_chiusa()
    {
        var http = new FetcherScripted(
            login: ["{\"success\":true}", "{\"success\":true}"],
            pagine: [SchedaChiusa, SchedaSbloccata]);
        using var sessione = new SessioneReportaziende(http, "utente", "segreto");

        var lettura = sessione.LeggiAsync("https://www.reportaziende.it/acme", CancellationToken.None).GetAwaiter().GetResult();

        Assert.Equal(StatoLetturaReportaziende.Ok, lettura.Stato);
        Assert.Equal(2, http.Login);
        Assert.Equal(2, http.Pagine);
    }

    [Fact]
    public void Login_respinto_non_legge_la_pagina()
    {
        var http = new FetcherScripted(login: ["{\"success\":false}"], pagine: []);
        using var sessione = new SessioneReportaziende(http, "utente", "errata");

        var lettura = sessione.LeggiAsync("https://www.reportaziende.it/acme", CancellationToken.None).GetAwaiter().GetResult();

        Assert.Equal(StatoLetturaReportaziende.NonAutenticato, lettura.Stato);
        Assert.Equal(0, http.Pagine);
    }

    [Fact]
    public void Scheda_sempre_chiusa_dopo_il_secondo_accesso_e_paywall()
    {
        var http = new FetcherScripted(login: ["{\"success\":true}", "{\"success\":true}"], pagine: [SchedaChiusa, SchedaChiusa]);
        using var sessione = new SessioneReportaziende(http, "utente", "segreto");

        var lettura = sessione.LeggiAsync("https://www.reportaziende.it/acme", CancellationToken.None).GetAwaiter().GetResult();

        Assert.Equal(StatoLetturaReportaziende.Paywall, lettura.Stato);
    }

    /// <summary>Risposte in sequenza: una per ogni login e una per ogni pagina richiesta.</summary>
    private sealed class FetcherScripted(string[] login, string[] pagine) : IWebFetcher
    {
        private int _login, _pagine;
        public int Login => _login;
        public int Pagine => _pagine;

        public Task<HttpRisposta> GetAsync(string url, IReadOnlyDictionary<string, string>? headers = null, TimeSpan? timeout = null,
            bool insecure = false, CancellationToken ct = default)
        {
            var corpo = pagine[_pagine++];
            return Task.FromResult(new HttpRisposta(200, url, corpo));
        }

        public Task<HttpRisposta> PostFormAsync(string url, IReadOnlyDictionary<string, string> form, TimeSpan? timeout = null, CancellationToken ct = default)
        {
            var corpo = login[_login++];
            return Task.FromResult(new HttpRisposta(200, url, corpo));
        }
    }
}
