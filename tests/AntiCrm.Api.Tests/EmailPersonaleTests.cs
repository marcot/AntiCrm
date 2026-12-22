using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Arricchimento;
using AntiCrm.Api.Features.Entita;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

/// <summary>
/// azienda.email-personale: sostituisce l'email generica del contatto principale con una personale e marca la generica
/// come esclusa. Lo SMTP finto (SmtpFinto) accetta solo gli indirizzi «ugo.gallini@…».
/// </summary>
public class EmailPersonaleTests(FunzioniApp app) : IClassFixture<FunzioniApp>
{
    private static string Dom() => $"personale-{Guid.NewGuid():N}.it";

    private async Task<(ApiClient C, int Azienda, int Contatto, string Dominio, string Generica)> ScenarioAsync(
        string nome = "Ugo Gallini", string? email = "info", bool principale = true)
    {
        var c = await app.ClientAsync();
        var dominio = Dom();
        var az = await c.CreaAziendaAsync($"Personale {Guid.NewGuid():N}", new() { ["sito"] = $"https://www.{dominio}/" });
        var generica = $"{email}@{dominio}";
        var ct = await c.CreaContattoAsync(az, nome, email is null ? null : new() { ["email"] = generica });
        app.WithDb(db => db.Contatti.Where(x => x.Id == ct).ExecuteUpdate(u => u.SetProperty(x => x.Principale, principale)));
        return (c, az, ct, dominio, generica);
    }

    private static string Esito(JsonElement job) => job.GetProperty("items")[0].GetProperty("esito").GetString()!;

    private static async Task<JsonElement> JobAsync(ApiClient c, int aziendaId)
    {
        var job = await ArricchimentiFunzioniTests.EseguiAsync(c, EmailPersonaleReferente.TipoJob, aziendaId);
        return await c.GetJsonAsync($"/api/jobs/{job.GetProperty("id").GetInt32()}");
    }

    private bool Esclusa(int contatto, string email) => app.WithDb(db => db.Proposte.Any(p =>
        p.Entita == EntitaTipo.Contatto && p.EntitaId == contatto && p.Campo == "email"
        && p.Tipo == CampiSpeciali.TipoEsclusioneEmailManuale && p.ValoreProposto == email && p.Stato == StatoProposta.Rifiutata));

    [Fact]
    public async Task Propone_la_personale_e_alla_conferma_sostituisce_la_generica_e_la_esclude()
    {
        var (c, az, ct, dominio, generica) = await ScenarioAsync();
        var job = await JobAsync(c, az);

        // Confidenza 80 < soglia 90: la proposta aspetta, l'email generica resta.
        Assert.Equal("elaborato", Esito(job));
        var prima = await c.GetJsonAsync($"/api/contatti/{ct}");
        Assert.Equal(generica, prima.GetProperty("campi").GetProperty("email").GetString());
        var proposta = (await c.GetJsonAsync($"/api/proposte?entita=Contatto&entitaId={ct}")).GetProperty("rows")
            .EnumerateArray().Single(p => p.GetProperty("campo").GetString() == "email");
        Assert.Equal($"ugo.gallini@{dominio}", proposta.GetProperty("valoreProposto").GetString());
        Assert.Equal(generica, proposta.GetProperty("valoreAttuale").GetString());
        Assert.False(Esclusa(ct, generica));

        await ApiClient.Ok(await c.PostAsync("/api/proposte/decidi", new { ids = new[] { proposta.GetProperty("id").GetInt64() }, azione = "applica" }));

        var dopo = await c.GetJsonAsync($"/api/contatti/{ct}");
        Assert.Equal($"ugo.gallini@{dominio}", dopo.GetProperty("campi").GetProperty("email").GetString());
        Assert.True(Esclusa(ct, generica));
        Assert.Equal(JsonValueKind.Null, dopo.GetProperty("campi").GetProperty("esitoVerificaEmail").ValueKind);
    }

    [Fact]
    public async Task Sopra_soglia_la_sostituzione_e_la_esclusione_avvengono_da_sole()
    {
        var (c, az, ct, dominio, generica) = await ScenarioAsync();
        var personale = $"ugo.gallini@{dominio}";
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var item = new JobItem { EntitaId = az, Stato = StatoItem.Completato };
        var job = new Job
        {
            Tipo = EmailPersonaleReferente.TipoJob, Entita = EntitaTipo.Azienda, UtenteId = AuditContext.Sistema,
            Stato = StatoJob.Completato, Totale = 1, CreatoIl = DateTime.UtcNow, Items = [item],
        };
        db.Jobs.Add(job);
        await db.SaveChangesAsync();
        var rif = await Riferimenti.LoadAsync(db, default);

        var r = await scope.ServiceProvider.GetRequiredService<ProposteService>().RegistraAsync(
            job, item, [new PropostaNuova("email", personale, 95, "Test", EntitaTipo.Contatto, ct, generica)], rif, default);

        Assert.Equal((1, 1), r);
        var dopo = await c.GetJsonAsync($"/api/contatti/{ct}");
        Assert.Equal(personale, dopo.GetProperty("campi").GetProperty("email").GetString());
        Assert.True(Esclusa(ct, generica));
    }

    [Fact]
    public async Task Una_email_esclusa_non_viene_piu_riproposta_da_indovina_email()
    {
        var (c, az, ct, dominio, generica) = await ScenarioAsync();
        var job = await JobAsync(c, az);
        var proposta = (await c.GetJsonAsync($"/api/proposte?entita=Contatto&entitaId={ct}")).GetProperty("rows").EnumerateArray()
            .Single(p => p.GetProperty("campo").GetString() == "email");
        await ApiClient.Ok(await c.PostAsync("/api/proposte/decidi", new { ids = new[] { proposta.GetProperty("id").GetInt64() }, azione = "applica" }));
        Assert.Equal("elaborato", Esito(job));

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var item = new JobItem { EntitaId = ct, Stato = StatoItem.Completato };
        var j = new Job { Tipo = "email.indovina", Entita = EntitaTipo.Contatto, UtenteId = AuditContext.Sistema, Stato = StatoJob.Completato, Totale = 1, CreatoIl = DateTime.UtcNow, Items = [item] };
        db.Jobs.Add(j);
        await db.SaveChangesAsync();
        var rif = await Riferimenti.LoadAsync(db, default);
        var r = await scope.ServiceProvider.GetRequiredService<ProposteService>().RegistraAsync(
            j, item, [new PropostaNuova("email", generica, 99, "Di nuovo la generica")], rif, default);
        Assert.Equal(0, r.Create);
    }

    [Fact]
    public async Task Se_l_email_e_gia_personale_non_cambia_nulla()
    {
        var (c, az, ct, _, _) = await ScenarioAsync(email: "ugo.gallini");
        var job = await JobAsync(c, az);
        Assert.Equal("nessuna-modifica", Esito(job));
        Assert.Empty((await c.GetJsonAsync($"/api/proposte?entita=Contatto&entitaId={ct}")).GetProperty("rows").EnumerateArray());
    }

    [Fact]
    public async Task Senza_variante_confermata_la_generica_resta_com_e()
    {
        var (c, az, ct, _, generica) = await ScenarioAsync(nome: "Mario Bianchi");
        var job = await JobAsync(c, az);
        Assert.Equal("non-trovato", Esito(job));
        Assert.Equal(generica, (await c.GetJsonAsync($"/api/contatti/{ct}")).GetProperty("campi").GetProperty("email").GetString());
        Assert.False(Esclusa(ct, generica));
    }

    [Fact]
    public async Task Senza_cognome_manca_il_requisito()
    {
        var (c, az, _, _, _) = await ScenarioAsync(nome: "Ugo");
        Assert.Equal("prerequisito-mancante", Esito(await JobAsync(c, az)));
    }

    [Fact]
    public async Task Azienda_senza_contatti_manca_il_contatto_principale()
    {
        var c = await app.ClientAsync();
        var az = await c.CreaAziendaAsync($"Senza contatti {Guid.NewGuid():N}", new() { ["sito"] = $"https://www.{Dom()}/" });
        var job = await JobAsync(c, az);
        Assert.Equal("prerequisito-mancante", Esito(job));
        Assert.Contains("Nessun contatto principale", job.GetProperty("items")[0].GetProperty("riepilogo").GetString());
    }

    [Fact]
    public async Task Senza_principale_lo_identifica_tra_i_contatti_e_prosegue()
    {
        var (c, az, ct, dominio, _) = await ScenarioAsync(principale: false);
        Assert.False(app.WithDb(db => db.Contatti.Single(x => x.Id == ct).Principale));

        var job = await JobAsync(c, az);

        Assert.True(app.WithDb(db => db.Contatti.Single(x => x.Id == ct).Principale));
        Assert.Equal("elaborato", Esito(job));
        var proposta = (await c.GetJsonAsync($"/api/proposte?entita=Contatto&entitaId={ct}")).GetProperty("rows").EnumerateArray()
            .Single(p => p.GetProperty("campo").GetString() == "email");
        Assert.Equal($"ugo.gallini@{dominio}", proposta.GetProperty("valoreProposto").GetString());
    }

    [Fact]
    public async Task Su_un_record_condiviso_in_sola_lettura_non_imposta_il_principale()
    {
        var (admin, az, ct, _, _) = await ScenarioAsync(principale: false);
        // Un utente non admin a cui l'azienda è condivisa in sola lettura: vede il record ma non lo può modificare.
        var email = $"user{Guid.NewGuid():N}@test.local";
        string uid;
        using (var scope = app.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var u = new AppUser { UserName = email, Email = email, EmailConfirmed = true, NomeVisualizzato = "Utente" };
            Assert.True((await users.CreateAsync(u, "password-utente-123")).Succeeded);
            Assert.True((await users.AddToRoleAsync(u, Ruoli.User)).Succeeded);
            uid = u.Id;
        }
        app.WithDb(db => db.Database.ExecuteSqlInterpolated(
            $"INSERT INTO CondivisioneRecord (Entita, RecordId, UtenteId, Diritto, CreatedAt, CreatedBy, UpdatedAt) VALUES ('azienda', {az}, {uid}, 'Lettura', datetime('now'), 'test', datetime('now'))"));
        var lettore = await app.ClientAsync(email, "password-utente-123");

        var job = await JobAsync(lettore, az);

        Assert.Equal("prerequisito-mancante", Esito(job));
        Assert.Contains("sola lettura", job.GetProperty("items")[0].GetProperty("riepilogo").GetString());
        Assert.False(app.WithDb(db => db.Contatti.Single(x => x.Id == ct).Principale));
        _ = admin;
    }
}
