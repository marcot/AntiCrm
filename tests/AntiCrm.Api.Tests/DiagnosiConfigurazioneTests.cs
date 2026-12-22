using AntiCrm.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Tests;

/// <summary>
/// Gli arricchimenti non disponibili devono dire il motivo vero: un segreto salvato ma non più decifrabile
/// (chiavi di Data Protection cambiate) o un provider senza la sua chiave non sono «non configurati».
/// </summary>
public class DiagnosiConfigurazioneTests(TestApp app) : ApiTest(app)
{
    private static async Task<string?> MotivoAsync(ApiClient c, string tipo) =>
        (await c.GetJsonAsync("/api/arricchimenti/tipi")).EnumerateArray()
            .Single(t => t.GetProperty("tipo").GetString() == tipo).GetProperty("nonDisponibile").GetString();

    [Fact]
    public async Task Chiave_del_modello_illeggibile_o_provider_senza_chiave_hanno_un_messaggio_proprio()
    {
        var c = await App.ClientAsync();
        Assert.StartsWith("Nessun modello linguistico configurato", await MotivoAsync(c, "azienda.profilo"));

        // Una chiave cifrata con altre chiavi di Data Protection: c'è, ma non si legge.
        App.WithDb(db =>
        {
            db.Impostazioni.Add(new Impostazione { Chiave = "llm.anthropic.chiave", Valore = "CfDJ8-cifrata-con-altre-chiavi" });
            return db.SaveChanges();
        });
        await ApiClient.Ok(await c.PutAsync("/api/admin/impostazioni", new { })); // svuota la cache del modello
        var motivo = await MotivoAsync(c, "azienda.profilo");
        Assert.Contains("chiave Anthropic salvata non si può più leggere", motivo);
        Assert.Contains("Modello AI", motivo);
        var impostazioni = await c.GetJsonAsync("/api/admin/impostazioni");
        Assert.Equal("illeggibile", impostazioni.GetProperty("origine").GetProperty("llm.anthropic.chiave").GetString());
        var diagnostica = await c.GetJsonAsync("/api/diagnostica");
        Assert.Contains("non si può più leggere", diagnostica.GetProperty("llm").GetProperty("motivo").GetString());

        // Provider Anthropic con la sola chiave OpenAI.
        App.WithDb(db => db.Impostazioni.Where(i => i.Chiave == "llm.anthropic.chiave").ExecuteDelete());
        await ApiClient.Ok(await c.PutAsync("/api/admin/impostazioni", new { llmProvider = "anthropic", openAiChiave = "sk-prova" }));
        Assert.Contains("c'è solo la chiave OpenAI", await MotivoAsync(c, "azienda.profilo"));

        // Con «Automatico» la chiave OpenAI basta.
        await ApiClient.Ok(await c.PutAsync("/api/admin/impostazioni", new { llmProvider = "" }));
        Assert.Null(await MotivoAsync(c, "azienda.profilo"));
        await ApiClient.Ok(await c.PutAsync("/api/admin/impostazioni", new { openAiChiave = "" }));
    }

    [Fact]
    public async Task Cookie_linkedin_illeggibile_non_e_dato_per_mancante()
    {
        var c = await App.ClientAsync();
        var mancante = await MotivoAsync(c, "azienda.trova-linkedin");
        Assert.StartsWith("Manca il tuo cookie LinkedIn", mancante);
        Assert.Contains("Setup › LinkedIn", mancante);

        App.WithDb(db => db.Users.Where(u => u.Email == TestApp.AdminEmail)
            .ExecuteUpdate(u => u.SetProperty(x => x.LinkedinCookieProtetto, "CfDJ8-cifrato-con-altre-chiavi")));
        Assert.Contains("non si può più leggere", await MotivoAsync(c, "azienda.trova-referenti"));
        var sessione = await c.GetJsonAsync("/api/auth/linkedin");
        Assert.Contains("non si può più leggere", sessione.GetProperty("motivo").GetString());

        // Reinserendolo torna disponibile.
        await ApiClient.Ok(await c.PutAsync("/api/auth/linkedin", new { cookieLinkedIn = "li_at-nuovo-xyz", cancellaCookie = false }));
        Assert.Null(await MotivoAsync(c, "azienda.trova-linkedin"));
    }
}
