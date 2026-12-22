using System.Net;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Arricchimento;
using AntiCrm.Enrichment.LinkedIn;

namespace AntiCrm.Api.Tests;

/// <summary>Pause graduate dopo un blocco LinkedIn.</summary>
public class FermoLinkedInTests
{
    private static readonly DateTime Ora = new(2026, 11, 13, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Pause_CresconoConIBlocchiRavvicinati()
    {
        FermoLinkedIn.Stato? s = null;
        var attese = new[] { 0.5, 2, 8, 24, 24 };
        var ora = Ora;
        foreach (var ore in attese)
        {
            s = FermoLinkedIn.DopoBlocco(s, ora);
            Assert.Equal(TimeSpan.FromHours(ore), s.RiprendeIl - ora);
            // Il blocco successivo arriva appena finita la pausa.
            ora = s.RiprendeIl;
        }
        Assert.Equal(5, s!.Blocchi);
    }

    [Fact]
    public void Dopo48OreSenzaBlocchi_SiRiparteDalPrimoGradino()
    {
        var s = FermoLinkedIn.DopoBlocco(FermoLinkedIn.DopoBlocco(null, Ora), Ora.AddHours(1));
        Assert.Equal(2, s.Blocchi);
        var dopo = FermoLinkedIn.DopoBlocco(s, Ora.AddHours(1) + FermoLinkedIn.Memoria);
        Assert.Equal(1, dopo.Blocchi);
        Assert.Equal(TimeSpan.FromMinutes(30), dopo.RiprendeIl - dopo.UltimoIl);
    }

    [Fact]
    public void Motivo_DiceQuandoRiprende()
    {
        var s = FermoLinkedIn.DopoBlocco(null, Ora, "HTTP 429");
        var motivo = FermoLinkedIn.Motivo(s);
        Assert.StartsWith(FermoLinkedIn.PrefissoMotivo, motivo);
        Assert.Contains("30 minuti", motivo);
        Assert.Contains("13/11 10:30 UTC", motivo);
        Assert.Contains("HTTP 429", motivo);
        Assert.True(s.Attivo(Ora.AddMinutes(29)));
        Assert.False(s.Attivo(Ora.AddMinutes(30)));
    }

    [Fact]
    public void Serializzazione_AndataERitorno_EValoreIlleggibileNull()
    {
        var s = FermoLinkedIn.DopoBlocco(null, Ora, "x");
        Assert.Equal(s, FermoLinkedIn.Leggi(FermoLinkedIn.Serializza(s)));
        Assert.Null(FermoLinkedIn.Leggi("non json"));
        Assert.Null(FermoLinkedIn.Leggi(null));
    }
}

/// <summary>«Trova referenti» legge meno profili quando l'headline basta.</summary>
public class RisparmioProfiliTrovaReferentiTests
{
    private static PersonEntry P(string ruolo, bool dalWeb = false) =>
        new() { Name = "Sara Neri", Role = ruolo, LinkedInUrl = "https://www.linkedin.com/in/sara-neri/", DalWeb = dalWeb };

    [Theory]
    [InlineData("CEO at Acme Robotics", true)]
    [InlineData("Sales Manager presso ACME ROBOTICS S.p.A.", true)]
    [InlineData("CEO at Beta Srl", false)]
    [InlineData("", false)]
    public void ImpiegoDallHeadline_SoloSeCitaLAzienda(string ruolo, bool atteso) =>
        Assert.Equal(atteso, TrovaReferenti.ImpiegoDallHeadline(P(ruolo), "Acme Robotics S.r.l."));

    [Fact]
    public void ImpiegoDallHeadline_MaiPerChiArrivaDalWeb() =>
        Assert.False(TrovaReferenti.ImpiegoDallHeadline(P("CEO at Acme Robotics", dalWeb: true), "Acme Robotics S.r.l."));

    [Theory]
    [InlineData("Responsabile Acquisti presso Acme", "Responsabile acquisti", true)]
    [InlineData("Direttore Commerciale · Acme", "Direttore commerciale", true)]
    [InlineData("Direttore Generale presso Acme", "Direttore commerciale", false)]
    [InlineData("CEO", "", false)]
    [InlineData("CTO at Acme", "CT", false)]
    // Parole intere: «Sales» non è contenuto in «Wholesales».
    [InlineData("Wholesales manager", "Sales", false)]
    public void RuoloInvariato_ConfrontaParoleIntere(string headline, string ruolo, bool atteso) =>
        Assert.Equal(atteso, TrovaReferenti.RuoloInvariato(headline, ruolo));
}

/// <summary>Cancellando un Contatto le risposte LinkedIn in cache del suo profilo spariscono subito.</summary>
public class CacheLinkedInCancellazioneTests(TestApp app) : ApiTest(app)
{
    private void Salva(string url) => App.WithDb(db =>
    {
        db.CacheLinkedIn.Add(new CacheLinkedIn { Chiave = CacheLinkedInDb.Hash(url), Url = url, Corpo = [1], LettoIl = DateTime.UtcNow, ScadeIl = DateTime.UtcNow.AddDays(2) });
        return db.SaveChanges();
    });

    private bool InCache(string url) => App.WithDb(db => db.CacheLinkedIn.Any(x => x.Url == url));

    private (string Html, string Voyager) UrlProfilo(string slug) =>
        (PersonFinder.NormalizzaUrlProfilo($"https://www.linkedin.com/in/{slug}/"), PersonFinder.ProfiloVoyagerUrl(slug));

    [Fact]
    public async Task CancellaContatto_ToglieLaCacheDelSuoProfilo_ENonQuellaDegliAltri()
    {
        var c = await App.ClientAsync();
        var slug = $"mario-cache-{Guid.NewGuid():N}";
        var altro = $"altro-cache-{Guid.NewGuid():N}";
        var az = await c.CreaAziendaAsync($"Cache {Guid.NewGuid():N}");
        var contatto = await c.CreaContattoAsync(az, "Mario Cache", new() { ["linkedIn"] = $"https://it.linkedin.com/in/{slug}" });
        var (html, voyager) = UrlProfilo(slug);
        var (htmlAltro, voyagerAltro) = UrlProfilo(altro);
        foreach (var u in new[] { html, voyager, htmlAltro, voyagerAltro }) Salva(u);

        Assert.Equal(HttpStatusCode.NoContent, (await c.DeleteAsync($"/api/contatti/{contatto}")).StatusCode);

        Assert.False(InCache(html));
        Assert.False(InCache(voyager));
        Assert.True(InCache(htmlAltro));
        Assert.True(InCache(voyagerAltro));
    }

    [Fact]
    public async Task CancellazioneGdpr_ToglieLaCacheDelProfilo()
    {
        var c = await App.ClientAsync();
        var slug = $"gdpr-cache-{Guid.NewGuid():N}";
        var az = await c.CreaAziendaAsync($"Cache GDPR {Guid.NewGuid():N}");
        var contatto = await c.CreaContattoAsync(az, "Gina Cache", new() { ["linkedIn"] = $"https://www.linkedin.com/in/{slug}/" });
        var (html, voyager) = UrlProfilo(slug);
        Salva(html);
        Salva(voyager);

        await ApiClient.Ok(await c.PostAsync($"/api/contatti/{contatto}/cancella-gdpr", new { }));

        Assert.False(InCache(html));
        Assert.False(InCache(voyager));
    }
}
