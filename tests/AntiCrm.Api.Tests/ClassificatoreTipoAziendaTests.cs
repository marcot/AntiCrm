using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Arricchimento;

namespace AntiCrm.Api.Tests;

/// <summary>Classificatore locale del Tipo azienda: parole chiave pesate, nel dubbio nessun tipo.</summary>
public sealed class ClassificatoreTipoAziendaTests
{
    private static TipoAzienda? Tipo(string? descrizione, string? ragione = "Acme Srl", string? competenze = null, string? partnership = null,
        string? note = null, string? settore = null) =>
        ClassificatoreTipoAzienda.Classifica(new TestiClassificazione(ragione, descrizione, competenze, partnership, note, settore))?.Tipo;

    [Theory]
    [InlineData("Rivenditore e consulente di software gestionali per PMI, ERP Arca Evolution", TipoAzienda.Rivenditore)]
    [InlineData("Sviluppo di software di biglietteria digitale", TipoAzienda.SoftwareHouse)]
    [InlineData("Produttore di software verticali on-premise e cloud", TipoAzienda.SoftwareHouse)]
    [InlineData("Servizi IT: infrastrutture, sicurezza informatica e assistenza sistemistica", TipoAzienda.SystemIntegrator)]
    [InlineData("System integrator specializzato in reti e virtualizzazione", TipoAzienda.SystemIntegrator)]
    [InlineData("Consulenza organizzativa e advisory per le imprese", TipoAzienda.Consulenza)]
    [InlineData("Web agency: comunicazione, social media e branding", TipoAzienda.Agenzia)]
    public void DescrizioneChiara_DaIlTipo(string descrizione, TipoAzienda atteso) => Assert.Equal(atteso, Tipo(descrizione));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Riparazione e manutenzione di computer e periferiche")]
    [InlineData("Sistemi integrati di collaudo e automazione industriale")]
    public void NessunSegnale_NessunTipo(string? descrizione) => Assert.Null(Tipo(descrizione));

    [Fact]
    public void SegnaliAmbigui_NessunTipo() =>
        // Sviluppo software e rivendita pesano uguale: nel dubbio non si scrive.
        Assert.Null(Tipo("Sviluppo di software e rivenditore"));

    [Fact]
    public void AgenziaImmobiliareNonEUnaAgenziaDiComunicazione() =>
        Assert.Null(Tipo("Agenzia immobiliare nel centro di Milano"));

    [Fact]
    public void RagioneSocialeEAltriCampiContribuiscono()
    {
        Assert.Equal(TipoAzienda.SoftwareHouse, Tipo(null, ragione: "Rossi Software Srl"));
        Assert.Equal(TipoAzienda.Consulenza, Tipo(null, ragione: "Verdi Consulting Srl"));
        Assert.Equal(TipoAzienda.SystemIntegrator, Tipo(null, ragione: "Alfa Sistemi Informatici", competenze: "infrastrutture e networking"));
    }

    [Fact]
    public void AltroNonSiAssegnaMai()
    {
        foreach (var testo in new[] { "Pasticceria artigianale", "Studio legale", "Trasporti e logistica", "Altro" })
            Assert.NotEqual(TipoAzienda.Altro, Tipo(testo));
    }

    [Fact]
    public void ClienteSiImpostaAMano_NonLoAssegnaIlClassificatore()
    {
        Assert.True(TipoAziendaParser.TryParse("cliente", out var tipo));
        Assert.Equal(TipoAzienda.Cliente, tipo);
        foreach (var testo in new[] { "Cliente storico, software gestionale", "Cliente", "Rivenditore di software" })
            Assert.NotEqual(TipoAzienda.Cliente, Tipo(testo));
    }

    [Fact]
    public void LeEvidenzeSpieganoLaScelta()
    {
        var r = ClassificatoreTipoAzienda.Classifica(new TestiClassificazione("Acme", "Produttore di software verticali", null, null, null, null));
        Assert.NotNull(r);
        Assert.Contains("descrizione servizi", r!.Evidenze);
        Assert.True(r.Punteggio >= ClassificatoreTipoAzienda.PunteggioMinimo);
    }
}
