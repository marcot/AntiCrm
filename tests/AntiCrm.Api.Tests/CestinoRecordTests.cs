using System.Net;
using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Admin;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

/// <summary>
/// Cestino dei record (Aziende, Contatti, record di oggetti custom): istantanea all'eliminazione, ripristino con gli
/// stessi Id, visibilità per utente e GDPR. Nessuna query esistente cambia: il record nel cestino è fuori da tutto.
/// </summary>
public class CestinoRecordTests(TestApp app) : ApiTest(app)
{
    private const string PasswordUtente = "password-utente-123";
    private const string Url = "/api/cestino";

    private static string Unico() => Guid.NewGuid().ToString("N")[..10];

    private async Task<(ApiClient Client, string Id)> UtenteAsync()
    {
        var email = $"cestino{Guid.NewGuid():N}@test.local";
        string id;
        using (var scope = App.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var u = new AppUser { UserName = email, Email = email, EmailConfirmed = true, NomeVisualizzato = "Utente cestino" };
            Assert.True((await users.CreateAsync(u, PasswordUtente)).Succeeded);
            Assert.True((await users.AddToRoleAsync(u, Ruoli.User)).Succeeded);
            id = u.Id;
        }
        return (await App.ClientAsync(email, PasswordUtente), id);
    }

    private static async Task<JsonElement> VociAsync(ApiClient c) => await c.GetJsonAsync(Url);

    private static JsonElement? Voce(JsonElement voci, string tipo, int recordId) =>
        voci.EnumerateArray().Where(v => v.GetProperty("tipo").GetString() == tipo && v.GetProperty("recordId").GetInt32() == recordId)
            .Select(v => (JsonElement?)v).FirstOrDefault();

    private static int IdVoce(JsonElement voce) => voce.GetProperty("id").GetInt32();

    private async Task<int> RecordCustomAsync(ApiClient c)
    {
        var codice = "cr_" + Unico();
        await c.PostJsonAsync("/api/admin/oggetti", new { name = codice, nome = "Pratica", plurale = "Pratiche", attivo = true });
        var tipo = (await c.GetJsonAsync("/api/admin/oggetti")).EnumerateArray().Single(x => x.GetProperty("name").GetString() == codice).GetProperty("id").GetInt32();
        var r = await c.PostJsonAsync($"/api/oggetti/{tipo}/records", new { campi = new { nome = "Alfa" } });
        return r.GetProperty("id").GetInt32();
    }

    [Fact]
    public async Task EliminaAzienda_ConContatti_VaNelCestino_ERitornaConGliStessiId()
    {
        var c = await App.ClientAsync();
        var nome = "Cestino azienda " + Unico();
        var az = await c.CreaAziendaAsync(nome);
        var uno = await c.CreaContattoAsync(az, "Mario Rossi");
        var due = await c.CreaContattoAsync(az, "Anna Neri");
        var crmKey = App.WithDb(db => db.Aziende.Where(a => a.Id == az).Select(a => a.CrmKey).Single());

        Assert.Equal(HttpStatusCode.NoContent, (await c.DeleteAsync($"/api/aziende/{az}")).StatusCode);
        Assert.Equal(0, App.WithDb(db => db.Aziende.IgnoreQueryFilters().Count(a => a.Id == az)));
        var voce = Voce(await VociAsync(c), "azienda", az);
        Assert.NotNull(voce);
        Assert.Equal(nome, voce!.Value.GetProperty("titolo").GetString());
        Assert.Equal(2, voce.Value.GetProperty("nContatti").GetInt32());
        // L'API non restituisce il contenuto dell'istantanea.
        Assert.False(voce.Value.TryGetProperty("payload", out _));

        Assert.Equal(HttpStatusCode.NoContent, (await c.PostAsync($"{Url}/{IdVoce(voce.Value)}/ripristina", new { })).StatusCode);
        Assert.Equal(crmKey, App.WithDb(db => db.Aziende.IgnoreQueryFilters().Where(a => a.Id == az).Select(a => a.CrmKey).Single()));
        Assert.Equal(2, App.WithDb(db => db.Contatti.IgnoreQueryFilters().Count(k => k.AziendaId == az && (k.Id == uno || k.Id == due))));
        Assert.Null(Voce(await VociAsync(c), "azienda", az));
        // Torna anche nella ricerca libera (indice FTS).
        var cerca = await c.PostJsonAsync("/api/aziende/query", new { q = nome, columns = new[] { "ragioneSociale" } });
        Assert.Single(cerca.GetProperty("rows").EnumerateArray());
    }

    [Fact]
    public async Task EliminaContatto_Ripristina_RiportaIlContatto_E_AziendaMancanteBlocca()
    {
        var c = await App.ClientAsync();
        var az = await c.CreaAziendaAsync("Cestino contatto " + Unico());
        var k = await c.CreaContattoAsync(az, "Giulia Bianchi");
        await c.DeleteAsync($"/api/contatti/{k}");
        var voce = Voce(await VociAsync(c), "contatto", k)!.Value;
        Assert.Equal("Giulia Bianchi", voce.GetProperty("titolo").GetString());

        // L'azienda sparisce: il contatto non può tornare finché non torna l'azienda.
        await c.DeleteAsync($"/api/aziende/{az}");
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsync($"{Url}/{IdVoce(voce)}/ripristina", new { })).StatusCode);
        Assert.Equal(0, App.WithDb(db => db.Contatti.IgnoreQueryFilters().Count(x => x.Id == k)));

        await c.PostAsync($"{Url}/{IdVoce(Voce(await VociAsync(c), "azienda", az)!.Value)}/ripristina", new { });
        Assert.Equal(HttpStatusCode.NoContent, (await c.PostAsync($"{Url}/{IdVoce(voce)}/ripristina", new { })).StatusCode);
        Assert.Equal(1, App.WithDb(db => db.Contatti.IgnoreQueryFilters().Count(x => x.Id == k && x.AziendaId == az)));
    }

    [Fact]
    public async Task EliminaRecordCustom_VaNelCestino_ERitorna()
    {
        var c = await App.ClientAsync();
        var id = await RecordCustomAsync(c);
        var oggetto = App.WithDb(db => db.RecordOggetto.IgnoreQueryFilters().Where(r => r.Id == id).Select(r => r.OggettoCustomId).Single());
        Assert.Equal(HttpStatusCode.NoContent, (await c.DeleteAsync($"/api/oggetti/{oggetto}/records/{id}")).StatusCode);
        var voce = Voce(await VociAsync(c), "record-oggetto", id)!.Value;
        Assert.Equal("Pratiche", voce.GetProperty("contesto").GetString());

        Assert.Equal(HttpStatusCode.NoContent, (await c.PostAsync($"{Url}/{IdVoce(voce)}/ripristina", new { })).StatusCode);
        Assert.Equal(1, App.WithDb(db => db.RecordOggetto.IgnoreQueryFilters().Count(r => r.Id == id)));
    }

    [Fact]
    public async Task RipristinoConChiaveGiaPresente_Risponde409_ENonLasciaNullaACasaccio()
    {
        var c = await App.ClientAsync();
        var piva = PartitaIvaValida();
        var az = await c.CreaAziendaAsync("Cestino piva " + Unico(), new() { ["partitaIva"] = piva });
        await c.DeleteAsync($"/api/aziende/{az}");
        await c.CreaAziendaAsync("Cestino piva bis " + Unico(), new() { ["partitaIva"] = piva });

        var voce = Voce(await VociAsync(c), "azienda", az)!.Value;
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsync($"{Url}/{IdVoce(voce)}/ripristina", new { })).StatusCode);
        Assert.Equal(0, App.WithDb(db => db.Aziende.IgnoreQueryFilters().Count(a => a.Id == az)));
        Assert.NotNull(Voce(await VociAsync(c), "azienda", az));
    }

    [Fact]
    public async Task User_VedeSoloLeSueVoci_NonLeAziende_ENonRipristinaQuelleAltrui()
    {
        var admin = await App.ClientAsync();
        var (a, _) = await UtenteAsync();
        var (b, _) = await UtenteAsync();

        var azA = await a.CreaAziendaAsync("Cestino utente A " + Unico());
        var contattoA = await a.CreaContattoAsync(azA, "Contatto di A");
        Assert.Equal(HttpStatusCode.NoContent, (await a.DeleteAsync($"/api/contatti/{contattoA}")).StatusCode);

        var delA = Voce(await VociAsync(a), "contatto", contattoA);
        Assert.NotNull(delA);
        Assert.True(delA!.Value.GetProperty("ripristinabile").GetBoolean());
        // B non vede la voce di A, e non può né ripristinarla né cancellarla (404 come per un record non visibile).
        Assert.Null(Voce(await VociAsync(b), "contatto", contattoA));
        Assert.Equal(HttpStatusCode.NotFound, (await b.PostAsync($"{Url}/{IdVoce(delA.Value)}/ripristina", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.DeleteAsync($"{Url}/{IdVoce(delA.Value)}")).StatusCode);
        // L'Admin vede tutto.
        Assert.NotNull(Voce(await VociAsync(admin), "contatto", contattoA));

        // Le Aziende le elimina solo l'Admin e restano invisibili agli altri, anche al proprietario.
        var azA2 = await a.CreaAziendaAsync("Cestino utente A2 " + Unico());
        Assert.Equal(HttpStatusCode.Forbidden, (await a.DeleteAsync($"/api/aziende/{azA2}")).StatusCode);
        await admin.DeleteAsync($"/api/aziende/{azA2}");
        Assert.Null(Voce(await VociAsync(a), "azienda", azA2));
        var vAdmin = Voce(await VociAsync(admin), "azienda", azA2)!.Value;
        Assert.Equal(HttpStatusCode.NotFound, (await a.PostAsync($"{Url}/{IdVoce(vAdmin)}/ripristina", new { })).StatusCode);
    }

    [Fact]
    public async Task User_RipristinaIlSuoContatto()
    {
        var (a, _) = await UtenteAsync();
        var az = await a.CreaAziendaAsync("Cestino utente " + Unico());
        var k = await a.CreaContattoAsync(az, "Contatto mio");
        await a.DeleteAsync($"/api/contatti/{k}");
        var voce = Voce(await VociAsync(a), "contatto", k)!.Value;

        Assert.Equal(HttpStatusCode.NoContent, (await a.PostAsync($"{Url}/{IdVoce(voce)}/ripristina", new { })).StatusCode);
        Assert.Equal(1, App.WithDb(db => db.Contatti.IgnoreQueryFilters().Count(x => x.Id == k)));
        Assert.Null(Voce(await VociAsync(a), "contatto", k));
    }

    [Fact]
    public async Task EliminaDefinitivamenteESvuota_RimuovonoLeVociVisibili()
    {
        var (a, _) = await UtenteAsync();
        var az = await a.CreaAziendaAsync("Cestino svuota " + Unico());
        var uno = await a.CreaContattoAsync(az, "Uno");
        var due = await a.CreaContattoAsync(az, "Due");
        await a.DeleteAsync($"/api/contatti/{uno}");
        await a.DeleteAsync($"/api/contatti/{due}");

        Assert.Equal(HttpStatusCode.NoContent, (await a.DeleteAsync($"{Url}/{IdVoce(Voce(await VociAsync(a), "contatto", uno)!.Value)}")).StatusCode);
        Assert.Null(Voce(await VociAsync(a), "contatto", uno));
        Assert.NotNull(Voce(await VociAsync(a), "contatto", due));

        await a.DeleteAsync(Url);
        Assert.Empty((await VociAsync(a)).EnumerateArray());
    }

    [Fact]
    public async Task RipristinoAzienda_RiportaLeCondivisioni_ELeDateOriginali()
    {
        var c = await App.ClientAsync();
        var az = await c.CreaAziendaAsync("Cestino condivisa " + Unico());
        App.WithDb(db => { db.CondivisioniRecord.Add(new CondivisioneRecord { Entita = EntitaCondivisibili.Azienda, RecordId = az, UtenteId = "*" }); return db.SaveChanges(); });
        var creata = App.WithDb(db => db.Aziende.IgnoreQueryFilters().Where(a => a.Id == az).Select(a => a.CreatedAt).Single());
        await c.DeleteAsync($"/api/aziende/{az}");
        Assert.Equal(0, App.WithDb(db => db.CondivisioniRecord.Count(x => x.Entita == EntitaCondivisibili.Azienda && x.RecordId == az)));

        await c.PostAsync($"{Url}/{IdVoce(Voce(await VociAsync(c), "azienda", az)!.Value)}/ripristina", new { });

        Assert.Equal(1, App.WithDb(db => db.CondivisioniRecord.Count(x => x.Entita == EntitaCondivisibili.Azienda && x.RecordId == az)));
        Assert.Equal(creata, App.WithDb(db => db.Aziende.IgnoreQueryFilters().Where(a => a.Id == az).Select(a => a.CreatedAt).Single()));
    }

    [Fact]
    public async Task Purge_CancellaLeVoceScadute_NonQuelleRecenti()
    {
        var c = await App.ClientAsync();
        var az = await c.CreaAziendaAsync("Cestino purge " + Unico());
        var k = await c.CreaContattoAsync(az, "Persona vecchia");
        var altro = await c.CreaContattoAsync(az, "Persona recente");
        await c.DeleteAsync($"/api/contatti/{k}");
        await c.DeleteAsync($"/api/contatti/{altro}");
        App.WithDb(db =>
        {
            foreach (var v in db.RecordNelCestino.Where(x => x.Tipo == "contatto" && x.RecordId == k)) v.EliminatoIl = DateTime.UtcNow.AddDays(-16);
            foreach (var v in db.RecordNelCestino.Where(x => x.Tipo == "contatto" && x.RecordId == altro)) v.EliminatoIl = DateTime.UtcNow.AddDays(-14);
            db.SaveChanges();
            return 0;
        });

        using (var scope = App.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<CestinoPurgeService>().PurgaScadutiAsync(DateTime.UtcNow, CancellationToken.None);

        Assert.Null(Voce(await VociAsync(c), "contatto", k));
        Assert.NotNull(Voce(await VociAsync(c), "contatto", altro));
    }

    [Fact]
    public async Task DimenticaContatto_TogliLeIstantaneeCheLoContengono()
    {
        var c = await App.ClientAsync();
        var az = await c.CreaAziendaAsync("Cestino gdpr " + Unico());
        var k = await c.CreaContattoAsync(az, "Persona da dimenticare");
        await c.DeleteAsync($"/api/aziende/{az}");
        Assert.Equal(1, App.WithDb(db => db.RecordNelCestino.Count(x => x.Tipo == "azienda" && x.RecordId == az)));

        using (var scope = App.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await AntiCrm.Api.Features.Cestino.CestinoRecordService.DimenticaContattoAsync(db, k, CancellationToken.None);
        }
        Assert.Equal(0, App.WithDb(db => db.RecordNelCestino.Count(x => x.Tipo == "azienda" && x.RecordId == az)));
    }

    [Fact]
    public async Task CancellazioneGdprPerEmail_TogliLeIstantaneeDiUnContattoGiaNelCestino()
    {
        var c = await App.ClientAsync();
        var az = await c.CreaAziendaAsync("Cestino gdpr email " + Unico());
        var email = $"persona.{Unico()}@esempio.test";
        var k = await c.CreaContattoAsync(az, "Persona GDPR", new() { ["email"] = email });
        await c.DeleteAsync($"/api/contatti/{k}");
        Assert.NotNull(Voce(await VociAsync(c), "contatto", k));

        // Il contatto non esiste più in tabella: la richiesta GDPR arriva per email (come dal modulo dell'interessato).
        using (var scope = App.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<AntiCrm.Api.Features.BlackList.BlackListService>()
                .AggiungiOptOutAsync(email, OrigineBlackList.CancellazioneGdpr);

        Assert.Null(Voce(await VociAsync(c), "contatto", k));
    }

    [Fact]
    public async Task CancellazioneGdprPerEmail_TrovaAncheLEmailNelleNote()
    {
        var c = await App.ClientAsync();
        var az = await c.CreaAziendaAsync("Cestino gdpr note " + Unico());
        var email = $"in.nota.{Unico()}@esempio.test";
        var k = await c.CreaContattoAsync(az, "Persona nota", new() { ["note"] = $"Scrivere a Mario <{email}> oppure all'ufficio" });
        await c.DeleteAsync($"/api/contatti/{k}");
        Assert.NotNull(Voce(await VociAsync(c), "contatto", k));

        using (var scope = App.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<AntiCrm.Api.Features.BlackList.BlackListService>()
                .AggiungiOptOutAsync(email.ToUpperInvariant(), OrigineBlackList.CancellazioneGdpr);

        Assert.Null(Voce(await VociAsync(c), "contatto", k));
    }

    [Fact]
    public async Task CancellazioneGdprPerEmail_TrovaIndirizziConApostrofoEAmpersand()
    {
        var c = await App.ClientAsync();
        var az = await c.CreaAziendaAsync("Cestino gdpr apostrofo " + Unico());
        var email = $"o'neil&figli.{Unico()}@esempio.test";
        var k = await c.CreaContattoAsync(az, "Persona apostrofo", new() { ["note"] = $"Alternativa: {email}, ufficio" });
        await c.DeleteAsync($"/api/contatti/{k}");
        Assert.NotNull(Voce(await VociAsync(c), "contatto", k));

        using (var scope = App.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<AntiCrm.Api.Features.BlackList.BlackListService>()
                .AggiungiOptOutAsync(email, OrigineBlackList.CancellazioneGdpr);

        Assert.Null(Voce(await VociAsync(c), "contatto", k));
    }

    [Fact]
    public async Task CancellazioneGdprPerEmail_TrovaIndirizziTraApiciEInTestiLunghi()
    {
        var c = await App.ClientAsync();
        var az = await c.CreaAziendaAsync("Cestino gdpr lungo " + Unico());
        var email = $"lungo.{Unico()}@esempio.test";
        // L'indirizzo sta dopo 150.000 caratteri e ha un apice attaccato davanti.
        var note = new string('x', 150_000) + $" '{email}' fine";
        var k = await c.CreaContattoAsync(az, "Persona lunga", new() { ["note"] = note });
        await c.DeleteAsync($"/api/contatti/{k}");
        Assert.NotNull(Voce(await VociAsync(c), "contatto", k));

        using (var scope = App.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<AntiCrm.Api.Features.BlackList.BlackListService>()
                .AggiungiOptOutAsync(email, OrigineBlackList.CancellazioneGdpr);

        Assert.Null(Voce(await VociAsync(c), "contatto", k));
    }

    /// <summary>Partita IVA di 11 cifre con la cifra di controllo corretta.</summary>
    private static string PartitaIvaValida()
    {
        var cifre = Enumerable.Range(0, 10).Select(_ => Random.Shared.Next(0, 10)).ToArray();
        var somma = 0;
        for (var i = 0; i < 10; i++)
        {
            var d = cifre[i];
            if (i % 2 == 1) { d *= 2; if (d > 9) d -= 9; }
            somma += d;
        }
        return string.Concat(cifre) + ((10 - somma % 10) % 10);
    }
}
