using System.Text.Json;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Report;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

/// <summary>«Qualifica azienda» come campo proprio del Contatto: report senza relazione Azienda, lista e scheda.</summary>
public sealed class QualificaAziendaContattoTests(TestApp app) : ApiTest(app)
{
    private const string PasswordUtente = "password-utente-123";

    [Fact]
    public async Task Report_Contatti_LeggeEFiltraLaQualificaDellAziendaSenzaRelazione()
    {
        var c = await App.ClientAsync();
        var token = Guid.NewGuid().ToString("N")[..10];
        var azienda = await c.CreaAziendaAsync($"Qualifica report {token}");
        await c.CreaContattoAsync(azienda, $"Qualifica{token} Rossi");
        var qualifica = App.WithDb(db => db.Aziende.Where(a => a.Id == azienda).Select(a => a.Qualifica!.Nome).Single());

        var righe = await AnteprimaAsync(c,
        [
            new("radice", "nome", "contains", JsonSerializer.SerializeToElement(token)),
            new("radice", "qualificaAzienda", "eq", JsonSerializer.SerializeToElement(qualifica)),
        ]);
        Assert.Equal(qualifica, Assert.Single(righe)[1]);

        var nessuna = await AnteprimaAsync(c,
        [
            new("radice", "nome", "contains", JsonSerializer.SerializeToElement(token)),
            new("radice", "qualificaAzienda", "neq", JsonSerializer.SerializeToElement(qualifica)),
        ]);
        Assert.Empty(nessuna);
    }

    [Fact]
    public async Task Catalogo_ELaScheda_MostranoLaQualificaInSolaLettura()
    {
        var c = await App.ClientAsync();
        var token = Guid.NewGuid().ToString("N")[..10];
        var azienda = await c.CreaAziendaAsync($"Qualifica scheda {token}");
        var contatto = await c.CreaContattoAsync(azienda, $"Scheda{token} Verdi");
        var qualifica = App.WithDb(db => db.Aziende.Where(a => a.Id == azienda).Select(a => a.Qualifica!.Nome).Single());

        var colonna = (await c.GetJsonAsync("/api/catalogo/Contatto")).EnumerateArray()
            .Single(x => x.GetProperty("key").GetString() == "qualificaAzienda");
        Assert.True(colonna.GetProperty("defaultVisibile").GetBoolean());
        Assert.Equal("Contatto", colonna.GetProperty("gruppo").GetString());

        var calcolati = await c.GetJsonAsync($"/api/contatti/{contatto}/campi-calcolati");
        var riga = calcolati.GetProperty("righe").EnumerateArray().Single(r => r.GetProperty("chiave").GetString() == "qualificaAzienda");
        Assert.Equal(qualifica, riga.GetProperty("valore").GetString());
    }

    [Fact]
    public async Task Catalogo_SenzaLetturaDellaQualificaAzienda_NonLaEspone()
    {
        var admin = await App.ClientAsync();
        var utente = await UtenteAsync();
        Assert.Contains("qualificaAzienda", await ChiaviCatalogoAsync(utente));

        await ApiClient.Ok(await admin.PutAsync("/api/admin/object-manager/oggetti/azienda/permessi-campo",
            new[] { new { chiave = "qualifica", ruolo = Ruoli.User, livello = LivelloCampo.Nascosto } }));
        try
        {
            Assert.DoesNotContain("qualificaAzienda", await ChiaviCatalogoAsync(utente));
            Assert.Contains("qualificaAzienda", await ChiaviCatalogoAsync(admin));
        }
        finally
        {
            await admin.PutAsync("/api/admin/object-manager/oggetti/azienda/permessi-campo",
                new[] { new { chiave = "qualifica", ruolo = Ruoli.User, livello = LivelloCampo.Modifica } });
        }
    }

    private static async Task<List<string?[]>> AnteprimaAsync(ApiClient c, List<FiltroReport> filtri)
    {
        var definizione = new DefinizioneReport
        {
            Radice = new("contatto", null),
            Colonne = [new("radice", "nomeCompleto"), new("radice", "qualificaAzienda")],
            Filtri = filtri,
        };
        var risultato = await c.PostJsonAsync("/api/report/anteprima", new { definizione });
        return risultato.GetProperty("righe").EnumerateArray()
            .Select(r => r.EnumerateArray().Select(v => v.ValueKind == JsonValueKind.Null ? null : v.ToString()).ToArray())
            .ToList();
    }

    private static async Task<string[]> ChiaviCatalogoAsync(ApiClient c) =>
        (await c.GetJsonAsync("/api/catalogo/Contatto")).EnumerateArray()
            .Select(x => x.GetProperty("key").GetString()!).ToArray();

    private async Task<ApiClient> UtenteAsync()
    {
        var email = $"user{Guid.NewGuid():N}@test.local";
        using var scope = App.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var u = new AppUser { UserName = email, Email = email, EmailConfirmed = true, NomeVisualizzato = "Utente" };
        Assert.True((await users.CreateAsync(u, PasswordUtente)).Succeeded);
        Assert.True((await users.AddToRoleAsync(u, Ruoli.User)).Succeeded);
        return await App.ClientAsync(email, PasswordUtente);
    }
}
