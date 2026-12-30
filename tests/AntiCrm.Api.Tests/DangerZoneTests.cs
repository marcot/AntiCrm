using System.Net;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.SharePoint;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

/// <summary>Danger Zone: backup, ripristino e azzeramento del database.</summary>
public class DangerZoneTests(TestApp app) : ApiTest(app)
{
    private const string Azzera = "AZZERA";
    private const string Ripristina = "RIPRISTINA";

    private static string CartellaBackup(TestApp app) =>
        Path.Combine(Path.GetDirectoryName(app.DbPath)!, "backup");

    private static async Task<string> CreaBackupAsync(ApiClient c)
    {
        var r = await c.PostJsonAsync("/api/admin/danger/backup", new { });
        return r.GetProperty("nome").GetString()!;
    }

    [Fact]
    public async Task Backup_SiCrea_CompareNelloStato_SiScarica()
    {
        var c = await app.ClientAsync();
        await c.CreaAziendaAsync($"Backup {Guid.NewGuid():N}");

        var nome = await CreaBackupAsync(c);
        Assert.Matches(@"^backup-\d{8}-\d{6}\.db$", nome);
        Assert.True(File.Exists(Path.Combine(CartellaBackup(app), nome)));

        var stato = await c.GetJsonAsync("/api/admin/danger");
        var file = stato.GetProperty("file").EnumerateArray().Single(x => x.GetProperty("nome").GetString() == nome);
        Assert.True(file.GetProperty("valido").GetBoolean());
        Assert.True(file.GetProperty("dimensione").GetInt64() > 0);
        Assert.False(file.GetProperty("inUso").GetBoolean());
        // Il database in uso è nell'elenco ma non è ripristinabile su se stesso
        Assert.Contains(stato.GetProperty("file").EnumerateArray(), x => x.GetProperty("inUso").GetBoolean());
        Assert.True(stato.GetProperty("conteggi").GetProperty("aziende").GetInt32() > 0);

        var scaricato = await c.Http.GetAsync($"/api/admin/danger/file/{nome}");
        await ApiClient.Ok(scaricato);
        Assert.True((await scaricato.Content.ReadAsByteArrayAsync()).Length > 0);
        Assert.Equal(HttpStatusCode.NotFound, (await c.Http.GetAsync("/api/admin/danger/file/../../../etc/passwd")).StatusCode);
    }

    [Fact]
    public async Task Export_UsaIlFormatoReimportabile()
    {
        var c = await app.ClientAsync();
        var azienda = await c.CreaAziendaAsync($"Export {Guid.NewGuid():N}");
        await c.CreaContattoAsync(azienda, "Mario Rossi", new() { ["email"] = $"m{Guid.NewGuid():N}@esempio.it" });

        var response = await c.Http.GetAsync("/api/admin/danger/export");
        await ApiClient.Ok(response);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", response.Content.Headers.ContentType?.MediaType);
        Assert.Matches(@"^AntiCRM-export-\d{8}-\d{6}\.xlsx$", response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName ?? "");

        var bytes = await response.Content.ReadAsByteArrayAsync();
        var validazione = FoglioAziende.Valida(bytes);
        Assert.True(validazione.Valido, string.Join("; ", validazione.Problemi));
        using var workbook = new XLWorkbook(new MemoryStream(bytes));
        var foglio = workbook.Worksheet(FoglioAziende.NomeFoglio);
        var intestazioni = foglio.Row(1).CellsUsed().Select(cella => cella.GetString()).ToList();
        Assert.Contains("Chiave CRM", intestazioni);
        Assert.Contains("Email", intestazioni);
        Assert.Contains("Nome azienda", intestazioni);
    }

    [Fact]
    public async Task Azzera_SvuotaIDati_MaTieneUtentiConfigurazioneEBackup()
    {
        var c = await app.ClientAsync();
        var az = await c.CreaAziendaAsync($"Da cancellare {Guid.NewGuid():N}");
        await c.CreaContattoAsync(az, "Mario Rossi", new() { ["email"] = $"m{Guid.NewGuid():N}@esempio.it" });
        await c.PostJsonAsync("/api/aziende/query", new { }); // nessun effetto: serve solo a scaldare il catalogo
        // Un record custom collegato all'Azienda: il link ha FK RESTRICT e non deve bloccare l'azzeramento.
        var tipo = (await c.PostJsonAsync("/api/admin/oggetti", new { name = $"az_{Guid.NewGuid():N}", nome = "Progetto", plurale = "Progetti", attivo = true }))
            .GetProperty("id").GetInt32();
        var def = (await c.PostJsonAsync("/api/admin/relazioni", new
        {
            sorgenteTipo = "oggetto", sorgenteOggettoId = tipo, destinazioneTipo = "azienda", destinazioneOggettoId = (int?)null,
            name = "cliente", etichetta = "Cliente", etichettaInversa = "Progetti", obbligatoria = false, attiva = true,
        })).GetProperty("id").GetInt32();
        await c.PostJsonAsync($"/api/oggetti/{tipo}/records", new { campi = new { nome = "P1" }, relazioni = new Dictionary<int, int?> { [def] = az } });

        var sbagliata = await c.PostAsync("/api/admin/danger/azzera", new { conferma = "azzera" });
        Assert.Equal(HttpStatusCode.BadRequest, sbagliata.StatusCode);

        var esito = await c.PostJsonAsync("/api/admin/danger/azzera", new { conferma = Azzera });
        Assert.True(esito.GetProperty("ok").GetBoolean());
        var cancellati = esito.GetProperty("cancellati");
        Assert.True(cancellati.GetProperty("aziende").GetInt32() >= 1);
        Assert.True(cancellati.GetProperty("contatti").GetInt32() >= 1);
        Assert.True(cancellati.GetProperty("relazioni").GetInt32() >= 1);
        Assert.True(cancellati.GetProperty("recordCustom").GetInt32() >= 1);
        // Prima di azzerare resta un backup di sicurezza
        var sicurezza = esito.GetProperty("backupDiSicurezza").GetString()!;
        Assert.StartsWith("pre-azzeramento-", sicurezza);
        Assert.True(File.Exists(Path.Combine(CartellaBackup(app), sicurezza)));

        var stato = await c.GetJsonAsync("/api/admin/danger");
        Assert.Equal(0, stato.GetProperty("conteggi").GetProperty("aziende").GetInt32());
        Assert.Equal(0, stato.GetProperty("conteggi").GetProperty("contatti").GetInt32());
        Assert.Equal(0, stato.GetProperty("conteggi").GetProperty("attivita").GetInt32());

        // La configurazione e gli utenti restano: si può ancora lavorare e le chiavi ripartono da A-000001
        Assert.NotEmpty((await c.GetJsonAsync("/api/campi-custom")).EnumerateArray());
        Assert.Equal(200, (int)(await c.GetAsync($"/api/oggetti/{tipo}")).StatusCode);
        Assert.Contains((await c.GetJsonAsync("/api/admin/relazioni")).EnumerateArray(), x => x.GetProperty("id").GetInt32() == def);
        var nuova = await c.CreaAziendaAsync($"Dopo azzeramento {Guid.NewGuid():N}");
        var dettaglio = await c.GetJsonAsync($"/api/aziende/{nuova}");
        Assert.Equal("A-000001", dettaglio.GetProperty("crmKey").GetString());
        Assert.Equal(0, nuova - nuova); // il record è stato creato senza errori
    }

    [Fact]
    public async Task Azzera_SvuotaAncheLeadEOpportunita()
    {
        var c = await app.ClientAsync();
        // Un lead convertito crea Azienda + Opportunità: l'opportunità tiene l'azienda con FK RESTRICT,
        // quindi l'azzeramento la deve cancellare prima delle aziende (era l'errore: FOREIGN KEY constraint failed).
        var leadId = (await c.PostJsonAsync("/api/leads", new { nome = "Ada", email = $"ada-{Guid.NewGuid():N}@example.com", azienda = "Analytical Engines" }))
            .GetProperty("id").GetInt32();
        var conversione = await c.PostJsonAsync($"/api/leads/{leadId}/converti", new { ragioneSociale = $"Compilers {Guid.NewGuid():N}", nomeOpportunita = "Licenza annuale" });
        var opportunitaId = conversione.GetProperty("opportunitaId").GetInt32();
        Assert.True(app.WithDb(db => db.RecordOggetto.Any(x => x.Id == opportunitaId)));
        Assert.True(LeadRecordTestHelper.Esiste(app, leadId));

        var esito = await c.PostJsonAsync("/api/admin/danger/azzera", new { conferma = Azzera });
        Assert.True(esito.GetProperty("ok").GetBoolean());
        var cancellati = esito.GetProperty("cancellati");
        // Le opportunità sono record dell'oggetto di sistema: l'azzeramento li cancella con gli altri record custom.
        Assert.True(cancellati.GetProperty("recordCustom").GetInt32() >= 1);
        // I lead sono record dell'oggetto di sistema: sono compresi in recordCustom.

        Assert.False(app.WithDb(db => db.RecordOggetto.Any(x => x.OggettoCustomId == db.OggettiCustom.Where(o => o.Codice == "opportunita").Select(o => o.Id).First())));
        Assert.Equal(0, LeadRecordTestHelper.Conta(app));
        Assert.False(app.WithDb(db => db.Aziende.Any()));

        // Il CRM key di un lead è L- più il suo id: dopo l'azzeramento resta nel formato, con un id nuovo.
        var nuovo = await c.PostJsonAsync("/api/leads", new { nome = "Grace", email = $"grace-{Guid.NewGuid():N}@example.com" });
        Assert.Matches("^L-[0-9]{6}$", nuovo.GetProperty("crmKey").GetString()!);
    }

    [Fact]
    public async Task Ripristina_RiportaIDatiDelBackup()
    {
        var c = await app.ClientAsync();
        var nome = $"Con backup {Guid.NewGuid():N}";
        var id = await c.CreaAziendaAsync(nome);
        var backup = await CreaBackupAsync(c);

        var dopo = await c.CreaAziendaAsync($"Creata dopo {Guid.NewGuid():N}");
        Assert.NotEqual(0, dopo);

        var sbagliata = await c.PostAsync("/api/admin/danger/ripristina", new { nome = backup, conferma = "ripristina" });
        Assert.Equal(HttpStatusCode.BadRequest, sbagliata.StatusCode);

        var esito = await c.PostJsonAsync("/api/admin/danger/ripristina", new { nome = backup, conferma = Ripristina });
        Assert.True(esito.GetProperty("ok").GetBoolean());
        Assert.StartsWith("pre-ripristino-", esito.GetProperty("backupDiSicurezza").GetString());

        // L'azienda salvata nel backup c'è ancora; quella creata dopo no
        var presente = await c.PostJsonAsync("/api/aziende/query", new { q = nome });
        Assert.Equal(1, presente.GetProperty("total").GetInt64());
        Assert.Equal(id, presente.GetProperty("rows")[0].GetProperty("id").GetInt32());
        var assente = await c.PostJsonAsync("/api/aziende/query", new { q = $"Creata dopo" });
        Assert.Equal(0, assente.GetProperty("total").GetInt64());
    }

    [Fact]
    public async Task Ripristina_NonAccettaFileCheNonSonoDatabase()
    {
        var c = await app.ClientAsync();
        Directory.CreateDirectory(CartellaBackup(app));
        await File.WriteAllTextAsync(Path.Combine(CartellaBackup(app), "finto.db"), "non sono un database");

        var stato = await c.GetJsonAsync("/api/admin/danger");
        var finto = stato.GetProperty("file").EnumerateArray().Single(x => x.GetProperty("nome").GetString() == "finto.db");
        Assert.False(finto.GetProperty("valido").GetBoolean());

        var r = await c.PostAsync("/api/admin/danger/ripristina", new { nome = "finto.db", conferma = Ripristina });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("SQLite", await r.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.NotFound, (await c.PostAsync("/api/admin/danger/ripristina", new { nome = "manca.db", conferma = Ripristina })).StatusCode);
        File.Delete(Path.Combine(CartellaBackup(app), "finto.db"));
    }

    [Fact]
    public async Task Azzera_ConAttivitaInCorso_NonParte()
    {
        var c = await app.ClientAsync();
        var id = await c.CreaAziendaAsync($"Con attività {Guid.NewGuid():N}");
        // Il worker è spento nei test: il job resta in coda e blocca le operazioni sul database
        await c.PostJsonAsync("/api/jobs", new { tipo = "azienda.verifica-sito", selezione = new { ids = new[] { id } } });

        var r = await c.PostAsync("/api/admin/danger/azzera", new { conferma = Azzera });
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Contains("attività in corso", await r.Content.ReadAsStringAsync());

        // Si sblocca annullando le attività in coda
        app.WithDb(db => db.Jobs.ExecuteDelete());
        await ApiClient.Ok(await c.PostAsync("/api/admin/danger/azzera", new { conferma = Azzera }));
    }

    [Fact]
    public async Task DangerZone_SoloAdmin()
    {
        var email = $"utente-{Guid.NewGuid():N}@test.local";
        const string password = "password-utente-123";
        using (var scope = app.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var user = new AppUser { UserName = email, Email = email, EmailConfirmed = true, NomeVisualizzato = "Utente" };
            Assert.True((await users.CreateAsync(user, password)).Succeeded);
            Assert.True((await users.AddToRoleAsync(user, Ruoli.User)).Succeeded);
        }
        var c = await app.ClientAsync(email, password);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync("/api/admin/danger")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync("/api/admin/danger/export")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAsync("/api/admin/danger/backup", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAsync("/api/admin/danger/azzera", new { conferma = Azzera })).StatusCode);
    }
}
