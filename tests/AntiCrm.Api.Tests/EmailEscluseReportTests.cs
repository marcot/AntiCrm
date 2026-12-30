using System.Text.Json;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Arricchimento;
using AntiCrm.Api.Features.Report;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

/// <summary>Colonne «N. email escluse» ed «Email escluse» del Contatto: le email tolte con «Escludi email dalle proposte future».</summary>
public sealed class EmailEscluseReportTests(TestApp app) : ApiTest(app)
{
    private const string PasswordUtente = "password-utente-123";

    [Fact]
    public async Task Report_Contatti_ContaLeEmailEscluseSenzaDoppioniEFiltraMaggioreDiZero()
    {
        var c = await App.ClientAsync();
        var token = Guid.NewGuid().ToString("N")[..10];
        var azienda = await c.CreaAziendaAsync($"Email escluse report {token}");
        var conEsclusioni = await c.CreaContattoAsync(azienda, $"Escluse{token} Rossi");
        var senzaEsclusioni = await c.CreaContattoAsync(azienda, $"Pulito{token} Bianchi");

        // Il clic sul pulsante registra l'email esclusa: la prima esclusione passa dall'endpoint vero.
        await c.PutAsync($"/api/contatti/{conEsclusioni}", new
        {
            version = (await c.GetJsonAsync($"/api/contatti/{conEsclusioni}")).GetProperty("version").GetInt32(),
            campi = new Dictionary<string, object?> { ["email"] = $"primo.{token}@example.com" },
        });
        await ApiClient.Ok(await c.PostAsync($"/api/contatti/{conEsclusioni}/email-escludi", new
        {
            version = (await c.GetJsonAsync($"/api/contatti/{conEsclusioni}")).GetProperty("version").GetInt32(),
        }));
        App.WithDb(db =>
        {
            // Stesso indirizzo con maiuscole diverse: conta una volta, come nella scheda.
            db.Proposte.Add(Esclusione(conEsclusioni, azienda, $"PRIMO.{token}@Example.com", StatoProposta.Rifiutata));
            db.Proposte.Add(Esclusione(conEsclusioni, azienda, $"secondo.{token}@example.com", StatoProposta.Rifiutata));
            // Non sono esclusioni attive: una proposta di altro stato e una rifiutata di un altro tipo.
            db.Proposte.Add(Esclusione(conEsclusioni, azienda, $"terzo.{token}@example.com", StatoProposta.Applicata));
            var altroTipo = Esclusione(conEsclusioni, azienda, $"quarto.{token}@example.com", StatoProposta.Rifiutata);
            altroTipo.Tipo = "email.indovina";
            db.Proposte.Add(altroTipo);
            db.SaveChanges();
            return 0;
        });

        var tutti = await AnteprimaAsync(c, token, soloConEsclusioni: false);
        Assert.Equal(2, tutti.Count);
        var riga = tutti.Single(r => r[0]!.StartsWith($"Escluse{token}", StringComparison.Ordinal));
        Assert.Equal("2", riga[1]);
        Assert.Equal($"primo.{token}@example.com, secondo.{token}@example.com",
            string.Join(", ", riga[2]!.Split(", ").Order(StringComparer.Ordinal)));
        var pulito = tutti.Single(r => r[0]!.StartsWith($"Pulito{token}", StringComparison.Ordinal));
        Assert.Equal("0", pulito[1]);
        Assert.Null(pulito[2]);

        var filtrati = await AnteprimaAsync(c, token, soloConEsclusioni: true);
        Assert.Equal([$"Escluse{token} Rossi"], filtrati.Select(r => r[0]).ToArray());
        _ = senzaEsclusioni;
    }

    [Fact]
    public async Task Catalogo_SenzaLetturaDellEmail_NonEsponeLeEmailEscluse()
    {
        var admin = await App.ClientAsync();
        var utente = await UtenteAsync();
        Assert.Contains("numeroEmailEscluse", await ChiaviCatalogoAsync(utente));

        await ApiClient.Ok(await admin.PutAsync("/api/admin/object-manager/oggetti/contatto/permessi-campo",
            new[] { new { chiave = "email", ruolo = Ruoli.User, livello = LivelloCampo.Nascosto } }));
        try
        {
            var chiavi = await ChiaviCatalogoAsync(utente);
            Assert.DoesNotContain("numeroEmailEscluse", chiavi);
            Assert.DoesNotContain("emailEscluse", chiavi);
            Assert.Contains("numeroEmailEscluse", await ChiaviCatalogoAsync(admin));
        }
        finally
        {
            await admin.PutAsync("/api/admin/object-manager/oggetti/contatto/permessi-campo",
                new[] { new { chiave = "email", ruolo = Ruoli.User, livello = LivelloCampo.Modifica } });
        }
    }

    private static Proposta Esclusione(int contatto, int azienda, string email, StatoProposta stato) => new()
    {
        Entita = EntitaTipo.Contatto, EntitaId = contatto, AziendaId = azienda,
        Tipo = CampiSpeciali.TipoEsclusioneEmailManuale, Campo = "email", ValoreProposto = email,
        Stato = stato, CreataIl = DateTime.UtcNow, DecisaIl = DateTime.UtcNow,
    };

    private static async Task<List<string?[]>> AnteprimaAsync(ApiClient c, string token, bool soloConEsclusioni)
    {
        List<FiltroReport> filtri = [new("radice", "nome", "contains", JsonSerializer.SerializeToElement(token))];
        if (soloConEsclusioni) filtri.Add(new("radice", "numeroEmailEscluse", "gt", JsonSerializer.SerializeToElement(0)));
        var definizione = new DefinizioneReport
        {
            Radice = new("contatto", null),
            Colonne = [new("radice", "nomeCompleto"), new("radice", "numeroEmailEscluse"), new("radice", "emailEscluse")],
            Filtri = filtri,
        };
        var risultato = await c.PostJsonAsync("/api/report/anteprima", new { definizione });
        return risultato.GetProperty("righe").EnumerateArray()
            .Select(r => r.EnumerateArray().Select(v => v.ValueKind switch
            {
                JsonValueKind.Null => null,
                JsonValueKind.String => v.GetString(),
                _ => v.GetRawText(),
            }).ToArray())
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
