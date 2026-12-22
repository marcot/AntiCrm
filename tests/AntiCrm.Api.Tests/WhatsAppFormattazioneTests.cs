using AntiCrm.Api.Features.Assistente;

namespace AntiCrm.Api.Tests;

public class WhatsAppFormattazioneTests
{
    private const string AnteprimaReport = """
        {"total":5866,"colonne":[{"istanza":"radice","campo":"ragioneSociale","etichetta":"Ragione sociale","tipo":"Testo"},{"istanza":"radice","campo":"qualifica","etichetta":"Qualifica","tipo":"Lista"}],
        "righe":[["01 INFORMATICA S.R.L.","Contattato via email"],["01 Sistemi S.R.L.","Poco probabile"],["2 S.I. Software e Servizi per l'Ingegneria S.r.l. (2SI)",null]]}
        """;

    [Fact]
    public void AnteprimaDiUnReport_DiventaUnElencoNumeratoSenzaJson()
    {
        var testo = WhatsAppFormattazione.Proposta("report", AnteprimaReport);

        Assert.Contains("1. *01 INFORMATICA S.R.L.* — Qualifica: Contattato via email", testo);
        Assert.Contains("2. *01 Sistemi S.R.L.* — Qualifica: Poco probabile", testo);
        Assert.Contains("3. *2 S.I. Software e Servizi per l'Ingegneria S.r.l. (2SI)*", testo);
        Assert.Contains("…e altri 5863 (totale 5866)", testo);
        Assert.DoesNotContain("{", testo);
        Assert.DoesNotContain("\"", testo);
    }

    [Fact]
    public void Elenco_siLimitaAlleRigheMassime()
    {
        var righe = string.Join(",", Enumerable.Range(1, 25).Select(i => $"[\"Azienda {i}\"]"));
        var testo = WhatsAppFormattazione.Proposta("report",
            $$"""{"total":25,"colonne":[{"campo":"ragioneSociale","etichetta":"Ragione sociale"}],"righe":[{{righe}}]}""");

        Assert.Equal(WhatsAppFormattazione.MaxRighe, testo.Split('\n').Count(r => r.Length > 0 && char.IsDigit(r[0])));
        Assert.Contains($"…e altri {25 - WhatsAppFormattazione.MaxRighe} (totale 25)", testo);
    }

    [Fact]
    public void DatiDiUnaAnalisi_UsanoLeEtichetteELeDateInItaliano()
    {
        var testo = WhatsAppFormattazione.Dati("""
            {"entita":"analisi","total":2,"columns":["Ragione sociale","Creata il","Attiva"],
             "rows":[{"Ragione sociale":"Acme","Creata il":"2026-11-30","Attiva":true},{"Ragione sociale":"Beta","Creata il":null,"Attiva":false}],"links":[{},{}]}
            """);

        Assert.Contains("1. *Acme* — Creata il: 30/11/2026 · Attiva: sì", testo);
        Assert.Contains("2. *Beta* — Attiva: no", testo);
        Assert.DoesNotContain("links", testo);
    }

    [Fact]
    public void DatiDiUnaRicerca_DannoEtichetteLeggibiliDalleChiavi()
    {
        var testo = WhatsAppFormattazione.Dati("""
            {"entita":"contatto","total":1,"columns":["nomeCompleto","azienda.ragioneSociale","email"],
             "rows":[{"nomeCompleto":"Mario Rossi","azienda.ragioneSociale":"Zenitco Srl","email":"m@example.com"}]}
            """);

        Assert.Contains("1. *Mario Rossi* — Ragione sociale: Zenitco Srl · Email: m@example.com", testo);
    }

    [Fact]
    public void NessunRisultato_LoDice()
    {
        Assert.Equal("Nessun risultato.", WhatsAppFormattazione.Dati("""{"total":0,"columns":["a"],"rows":[]}"""));
    }

    [Fact]
    public void AggiornamentoMassivo_RiassumeIConteggi()
    {
        var testo = WhatsAppFormattazione.Proposta("aggiornamento_massivo",
            """{"id":3,"trovate":1,"modificate":1,"invariate":0,"saltate":0,"conflitti":0,"errori":0}""");

        Assert.Equal("Record trovati: 1\nDa modificare: 1", testo);
    }

    [Fact]
    public void BozzaEmail_MostraDestinatarioOggettoETestoSenzaHtml()
    {
        var testo = WhatsAppFormattazione.Proposta("email",
            """{"a":"x@example.com","oggetto":"Ciao","body":"<p>Buongiorno {{nome}},</p><p>a presto &amp; grazie</p>"}""");

        Assert.Contains("A: x@example.com", testo);
        Assert.Contains("Oggetto: Ciao", testo);
        Assert.Contains("a presto & grazie", testo);
        Assert.DoesNotContain("<", testo);
    }

    [Fact]
    public void TipoOForma_Sconosciuti_NonMostranoMaiJsonGrezzo()
    {
        Assert.Equal("", WhatsAppFormattazione.Proposta("dashboard", """{"a":1}"""));
        Assert.Equal("", WhatsAppFormattazione.Dati("non è json"));
        Assert.Equal("", WhatsAppFormattazione.Dati(null));
    }

    [Fact]
    public void IstruzioniDiConferma_SpieganoIdEPin()
    {
        var testo = WhatsAppFormattazione.Conferma(2);

        Assert.Contains("CONFERMA 2", testo);
        Assert.Contains("PIN di sei cifre", testo);
        Assert.Contains("15 minuti", testo);
        Assert.DoesNotContain("<PIN>", testo);
    }

    private const string Base = "https://crm.example.it/";

    [Fact]
    public void Analisi_ConLink_AggiungeLaSchedaSottoOgniRiga()
    {
        var testo = WhatsAppFormattazione.Dati("""
            {"entita":"analisi","total":3,"columns":["Ragione sociale","Nome"],
             "rows":[{"Ragione sociale":"Acme","Nome":"Mario"},{"Ragione sociale":"Beta","Nome":"Anna"},{"Ragione sociale":"Gamma","Nome":"Zeta"}],
             "links":[{"Ragione sociale":{"tipo":"Azienda","id":12},"Nome":{"tipo":"Contatto","id":7}},
                      {"Nome":{"tipo":"Contatto","id":9}},
                      {"Ragione sociale":{"tipo":"Oggetto","id":4,"oggetto":"attivita"}}]}
            """, Base);

        Assert.Contains("1. *Acme* — Nome: Mario\n   https://crm.example.it/a/12", testo);
        Assert.Contains("2. *Beta* — Nome: Anna\n   https://crm.example.it/c/9", testo);
        Assert.Contains("   https://crm.example.it/o/attivita/4", testo);
    }

    [Fact]
    public void Ricerca_UsaLIdDellaRiga()
    {
        var testo = WhatsAppFormattazione.Dati("""
            {"entita":"contatto","total":1,"columns":["nomeCompleto"],"rows":[{"id":45,"nomeCompleto":"Mario Rossi"}]}
            """, Base);

        Assert.Contains("1. *Mario Rossi*\n   https://crm.example.it/c/45", testo);
    }

    [Fact]
    public void SenzaIndirizzoBaseONoRecordRiconoscibile_NonCiSonoLink()
    {
        const string dati = """{"entita":"contatto","total":1,"columns":["nomeCompleto"],"rows":[{"id":45,"nomeCompleto":"Mario Rossi"}]}""";
        Assert.DoesNotContain("http", WhatsAppFormattazione.Dati(dati, null));
        Assert.DoesNotContain("http", WhatsAppFormattazione.Dati(dati.Replace("\"entita\":\"contatto\"", "\"entita\":\"altro\""), Base));
    }

    [Theory]
    [InlineData("Azienda", 5, null, "https://crm.example.it/a/5")]
    [InlineData("contatto", 6, null, "https://crm.example.it/c/6")]
    [InlineData("Oggetto", 7, "ordini_web", "https://crm.example.it/o/ordini_web/7")]
    [InlineData("Oggetto", 7, "../x", null)]
    [InlineData("Job", 3, null, "https://crm.example.it/j/3")]
    [InlineData("Oggetto", 7, null, null)]
    [InlineData("Qualcosa", 7, null, null)]
    public void UrlRecord_SegueLeRotteDellApp(string tipo, int id, string? oggetto, string? atteso) =>
        Assert.Equal(atteso, WhatsAppFormattazione.UrlRecord(Base, tipo, id, oggetto));
}
