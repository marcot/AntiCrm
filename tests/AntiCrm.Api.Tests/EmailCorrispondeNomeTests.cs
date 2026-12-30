using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Tests;

/// <summary>Campo calcolato di sistema «Email corrisponde al nome» del Contatto, con colore rosso solo sul valore di allarme.</summary>
public class EmailCorrispondeNomeTests(TestApp app) : ApiTest(app)
{
    private const string Colonna = "custom.email_corrisponde_nome";
    private const string Corrisponde = "Sembra corrispondere";
    private const string NonCorrisponde = "Email non corrispondente";

    [Theory]
    [InlineData("Mario Rossi", "mario.rossi@acme.it", Corrisponde)]
    [InlineData("Mario Rossi", "m.rossi@acme.it", Corrisponde)]
    [InlineData("Mario Rossi", "mrossi@acme.it", Corrisponde)]
    [InlineData("Mario Rossi", "rossi.mario@acme.it", Corrisponde)]
    [InlineData("Mario Rossi", "MARIO.ROSSI@acme.it", Corrisponde)]
    [InlineData("Niccolò D'Angelo", "niccolo.dangelo@acme.it", Corrisponde)]
    [InlineData("Mario Rossi", "giulia.verdi@acme.it", NonCorrisponde)]
    [InlineData("Mario Rossi", "info@acme.it", NonCorrisponde)]
    [InlineData("Mario Rossi", "mario@acme.it", NonCorrisponde)]
    [InlineData("Mario Rossi", "rossi@acme.it", NonCorrisponde)]
    [InlineData("Mario Rossi", "luigi.rossi@acme.it", NonCorrisponde)]
    public async Task ConfrontaEmailConNomeECognome(string nome, string email, string atteso)
    {
        var c = await app.ClientAsync();
        var az = await c.CreaAziendaAsync($"Email nome {Guid.NewGuid():N}");
        var id = await c.CreaContattoAsync(az, nome, new() { ["email"] = Unica(email) });
        Assert.Equal(atteso, await ValoreAsync(c, id));
    }

    [Fact]
    public async Task SenzaEmailOSenzaCognome_ValoreVuoto()
    {
        var c = await app.ClientAsync();
        var az = await c.CreaAziendaAsync($"Email nome vuoto {Guid.NewGuid():N}");
        var senzaEmail = await c.CreaContattoAsync(az, "Mario Rossi");
        var senzaCognome = await c.CreaContattoAsync(az, "Mario", new() { ["email"] = Unica("mario@acme.it") });
        Assert.True(string.IsNullOrEmpty(await ValoreAsync(c, senzaEmail)));
        Assert.True(string.IsNullOrEmpty(await ValoreAsync(c, senzaCognome)));
    }

    [Fact]
    public async Task ColoreRossoSoloSulValoreDiAllarme()
    {
        var c = await app.ClientAsync();
        var az = await c.CreaAziendaAsync($"Email nome colore {Guid.NewGuid():N}");
        var id = await c.CreaContattoAsync(az, "Mario Rossi", new() { ["email"] = Unica("giulia.verdi@acme.it") });
        var buono = await c.CreaContattoAsync(az, "Anna Neri", new() { ["email"] = Unica("anna.neri@acme.it") });

        var colonna = (await c.GetJsonAsync("/api/catalogo/Contatto")).EnumerateArray().First(x => x.GetProperty("key").GetString() == Colonna);
        Assert.Equal("red", colonna.GetProperty("evidenza").GetString());
        Assert.Equal(NonCorrisponde, colonna.GetProperty("evidenzaSeValore").GetString());

        // Nella scheda il colore arriva solo per il valore di allarme.
        Assert.Equal("red", await EvidenzaSchedaAsync(c, id));
        Assert.Null(await EvidenzaSchedaAsync(c, buono));
    }

    /// <summary>Le email dei Contatti sono uniche: il dominio cambia a ogni chiamata, la parte locale no.</summary>
    private static string Unica(string email) => email.Replace("@acme.it", $"@acme-{Guid.NewGuid():N}.it");

    private static async Task<string?> EvidenzaSchedaAsync(ApiClient c, int id)
    {
        var r = await c.GetJsonAsync($"/api/contatti/{id}/campi-calcolati");
        var riga = r.GetProperty("righe").EnumerateArray().First(x => x.GetProperty("chiave").GetString() == Colonna);
        var e = riga.GetProperty("evidenza");
        return e.ValueKind == JsonValueKind.Null ? null : e.GetString();
    }

    private static async Task<string?> ValoreAsync(ApiClient c, int id)
    {
        var r = await c.PostJsonAsync("/api/contatti/query", new { ids = new[] { id }, columns = new[] { Colonna }, pageSize = 1 });
        var v = r.GetProperty("rows").EnumerateArray().First().GetProperty(Colonna);
        return v.ValueKind == JsonValueKind.Null ? null : v.GetString();
    }
}

/// <summary>Campo calcolato di sistema «Email valida» del Contatto: solo il formato dell'indirizzo.</summary>
public class EmailValidaTests(TestApp app) : ApiTest(app)
{
    [Theory]
    [InlineData("mario.rossi@acme.it", "Sì")]
    [InlineData("m+tag@sub.acme.co.uk", "Sì")]
    [InlineData("mario.rossi@acme", "No")]
    [InlineData("mario.rossi@@acme.it", "No")]
    [InlineData("mario rossi@acme.it", "No")]
    [InlineData("@acme.it", "No")]
    [InlineData("mario@.it", "No")]
    [InlineData("mario@acme..it", "No")]
    [InlineData("mario@acme.i", "No")]
    [InlineData("mario@acme.it.", "No")]
    [InlineData("mario.acme.it", "No")]
    public async Task ControllaIlFormato(string email, string atteso)
    {
        var c = await app.ClientAsync();
        var az = await c.CreaAziendaAsync($"Email valida {Guid.NewGuid():N}");
        var id = await c.CreaContattoAsync(az, "Mario Rossi");
        // L'API rifiuta già molti formati sbagliati: il campo serve per i dati importati o storici, quindi l'email si scrive nel DB.
        app.WithDb(db => db.Contatti.Where(x => x.Id == id).ExecuteUpdate(u => u.SetProperty(x => x.Email, email)));
        var r = await c.PostJsonAsync("/api/contatti/query", new { ids = new[] { id }, columns = new[] { "custom.email_valida" }, pageSize = 1 });
        Assert.Equal(atteso, r.GetProperty("rows").EnumerateArray().First().GetProperty("custom.email_valida").GetString());
    }
}
