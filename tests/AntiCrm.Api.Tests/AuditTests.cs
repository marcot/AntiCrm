using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Entita;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

public class AuditTests(TestApp app) : ApiTest(app)
{
    private static string Unico() => Guid.NewGuid().ToString("N")[..8];

    [Fact]
    public async Task NuovaAzienda_HaCrmKeyAuditEStoricoDiInserimento()
    {
        var c = await App.ClientAsync();
        var id = await c.CreaAziendaAsync($"Alfa {Unico()}", new() { ["citta"] = "Torino", ["custom.appartenenza_gruppo"] = "Gruppo X" });
        var a = await c.GetJsonAsync($"/api/aziende/{id}");
        Assert.Matches(@"^A-\d{6}$", a.GetProperty("crmKey").GetString());
        Assert.Equal("Da valutare", a.GetProperty("campi").GetProperty("qualifica").GetString());
        var audit = a.GetProperty("audit");
        Assert.False(string.IsNullOrEmpty(audit.GetProperty("createdBy").GetString()));
        Assert.Equal(audit.GetProperty("createdAt").GetDateTime(), audit.GetProperty("updatedAt").GetDateTime());

        var storico = await c.GetJsonAsync($"/api/aziende/{id}/storico");
        var campi = storico.GetProperty("rows").EnumerateArray().Select(r => r.GetProperty("campo").GetString()).ToList();
        Assert.Contains("CrmKey", campi);
        Assert.Contains("RagioneSociale", campi);
        Assert.Contains("Qualifica", campi);
        Assert.Contains("custom.appartenenza_gruppo", campi);
        Assert.All(storico.GetProperty("rows").EnumerateArray(), r => Assert.Equal("Insert", r.GetProperty("operazione").GetString()));
    }

    [Fact]
    public async Task Modifica_RegistraVecchioENuovo_SoloPerICampiCambiati()
    {
        var c = await App.ClientAsync();
        var id = await c.CreaAziendaAsync($"Beta {Unico()}", new() { ["citta"] = "Roma", ["fatturato"] = "1.000.000" });
        var a = await c.GetJsonAsync($"/api/aziende/{id}");
        var prima = (await c.GetJsonAsync($"/api/aziende/{id}/storico")).GetProperty("total").GetInt32();

        var dopo = await c.PutJsonAsync($"/api/aziende/{id}", new
        {
            version = a.GetProperty("version").GetInt32(),
            campi = new Dictionary<string, string?> { ["citta"] = "Milano", ["fatturato"] = "1000000", ["qualifica"] = "Poco probabile" },
        });
        var storico = await c.GetJsonAsync($"/api/aziende/{id}/storico");
        var nuove = storico.GetProperty("rows").EnumerateArray().Take(storico.GetProperty("total").GetInt32() - prima).ToList();
        Assert.Equal(2, nuove.Count); // fatturato invariato
        var citta = nuove.Single(r => r.GetProperty("campo").GetString() == "Citta");
        Assert.Equal("Roma", citta.GetProperty("valoreVecchio").GetString());
        Assert.Equal("Milano", citta.GetProperty("valoreNuovo").GetString());
        var q = nuove.Single(r => r.GetProperty("campo").GetString() == "Qualifica");
        Assert.Equal("Da valutare", q.GetProperty("valoreVecchio").GetString());
        Assert.Equal("Poco probabile", q.GetProperty("valoreNuovo").GetString());
        Assert.Equal(a.GetProperty("version").GetInt32() + 1, dopo.GetProperty("version").GetInt32());
    }

    [Fact]
    public async Task ModificaSenzaCambiamenti_NonTocca()
    {
        var c = await App.ClientAsync();
        var id = await c.CreaAziendaAsync($"Gamma {Unico()}", new() { ["citta"] = "Roma" });
        var a = await c.GetJsonAsync($"/api/aziende/{id}");
        var prima = (await c.GetJsonAsync($"/api/aziende/{id}/storico")).GetProperty("total").GetInt32();
        var dopo = await c.PutJsonAsync($"/api/aziende/{id}", new
        {
            version = a.GetProperty("version").GetInt32(),
            campi = new Dictionary<string, string?> { ["citta"] = " Roma ", ["ragioneSociale"] = a.GetProperty("campi").GetProperty("ragioneSociale").GetString() },
        });
        Assert.Equal(prima, (await c.GetJsonAsync($"/api/aziende/{id}/storico")).GetProperty("total").GetInt32());
        Assert.Equal(a.GetProperty("audit").GetProperty("updatedAt").GetDateTime(), dopo.GetProperty("audit").GetProperty("updatedAt").GetDateTime());
        Assert.Equal(a.GetProperty("version").GetInt32(), dopo.GetProperty("version").GetInt32());
    }

    [Fact]
    public async Task ModificaConcorrente_409()
    {
        var c = await App.ClientAsync();
        var id = await c.CreaAziendaAsync($"Delta {Unico()}");
        var a = await c.GetJsonAsync($"/api/aziende/{id}");
        var v = a.GetProperty("version").GetInt32();
        await c.PutJsonAsync($"/api/aziende/{id}", new { version = v, campi = new Dictionary<string, string?> { ["citta"] = "A" } });
        var r = await c.PutAsync($"/api/aziende/{id}", new { version = v, campi = new Dictionary<string, string?> { ["citta"] = "B" } });
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }

    [Fact]
    public async Task PartitaIva_NormalizzataEUnica()
    {
        var c = await App.ClientAsync();
        var id = await c.CreaAziendaAsync($"Eps {Unico()}", new() { ["partitaIva"] = "IT 7207120010" });
        var a = await c.GetJsonAsync($"/api/aziende/{id}");
        Assert.Equal("07207120010", a.GetProperty("campi").GetProperty("partitaIva").GetString());
        var r = await c.PostAsync("/api/aziende", new { campi = new Dictionary<string, string?> { ["ragioneSociale"] = "Dup", ["partitaIva"] = "07207120010" } });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        var errore = await r.Content.ReadFromJsonAsync<JsonElement>(TestApp.Json);
        Assert.Contains("già usata", errore.GetProperty("message").GetString());
        // Il conflitto porta con sé il record esistente, così l'interfaccia può offrire il link di verifica.
        var conflitto = errore.GetProperty("conflitti").GetProperty("partitaIva");
        Assert.Equal("Azienda", conflitto.GetProperty("entita").GetString());
        Assert.Equal(id, conflitto.GetProperty("id").GetInt32());
        Assert.Equal(a.GetProperty("crmKey").GetString(), conflitto.GetProperty("etichetta").GetString());
        var bad = await c.PostAsync("/api/aziende", new { campi = new Dictionary<string, string?> { ["ragioneSociale"] = "Bad", ["partitaIva"] = "0720712001X" } });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }

    [Fact]
    public async Task CollisioneTardivaSulVincoloDb_RileggeIlRecordEsistentePerIlLink()
    {
        var c = await App.ClientAsync();
        var piva = "7" + Random.Shared.NextInt64(0, 10_000_000_000).ToString("D10");
        var id = await c.CreaAziendaAsync($"Vincolo {Unico()}", new() { ["partitaIva"] = piva });
        var crm = (await c.GetJsonAsync($"/api/aziende/{id}")).GetProperty("crmKey").GetString();

        // Simula le entità presenti in DbUpdateException.Entries dopo che una richiesta concorrente ha già vinto.
        using var scope = App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var errori = await ConflittiUnicita.TrovaDopoVincoloAsync(db, [new Azienda { PartitaIva = piva }], CancellationToken.None);

        var conflitto = errori.Conflitti["partitaIva"];
        Assert.Equal("Azienda", conflitto.Entita);
        Assert.Equal(id, conflitto.Id);
        Assert.Equal(crm, conflitto.Etichetta);
    }

    [Fact]
    public async Task ChiaveEsterna_NormalizzataUnicaEStoricizzata()
    {
        var c = await App.ClientAsync();
        var id = await c.CreaAziendaAsync($"Zeta {Unico()}", new() { ["chiave.reportaziende_url"] = "https://www.reportaziende.it/aziende/zeta-srl" });
        var a = await c.GetJsonAsync($"/api/aziende/{id}");
        var k = a.GetProperty("chiavi").EnumerateArray().Single();
        Assert.Equal("reportaziende.it/aziende/zeta-srl", k.GetProperty("valore").GetString());
        var r = await c.PostAsync("/api/aziende", new { campi = new Dictionary<string, string?> { ["ragioneSociale"] = "Zeta 2", ["chiave.reportaziende_url"] = "http://reportaziende.it/aziende/zeta-srl" } });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        var errore = await r.Content.ReadFromJsonAsync<JsonElement>(TestApp.Json);
        var conflitto = errore.GetProperty("conflitti").GetProperty("chiave.reportaziende_url");
        Assert.Equal(id, conflitto.GetProperty("id").GetInt32());
        Assert.Equal(a.GetProperty("crmKey").GetString(), conflitto.GetProperty("etichetta").GetString());
        var storico = await c.GetJsonAsync($"/api/aziende/{id}/storico");
        Assert.Contains(storico.GetProperty("rows").EnumerateArray(), x => x.GetProperty("entita").GetString() == "ChiaveEsterna");
    }

    [Fact]
    public async Task Contatti_PrincipaleUnico_StoricoNellAzienda()
    {
        var c = await App.ClientAsync();
        var az = await c.CreaAziendaAsync($"Eta {Unico()}");
        var c1 = await c.CreaContattoAsync(az, "Alberto De Gaspari", new() { ["email"] = $"A.DeGaspari{Unico()}@Example.it" });
        var c2 = await c.CreaContattoAsync(az, "Maria Bianchi");
        var d1 = await c.GetJsonAsync($"/api/contatti/{c1}");
        Assert.True(d1.GetProperty("campi").GetProperty("principale").GetBoolean());
        Assert.Equal("De Gaspari", d1.GetProperty("campi").GetProperty("cognome").GetString());
        Assert.Equal(d1.GetProperty("campi").GetProperty("email").GetString(), d1.GetProperty("campi").GetProperty("email").GetString()!.ToLowerInvariant());

        await c.PostJsonAsync($"/api/contatti/{c2}/principale", new { });
        var a = await c.GetJsonAsync($"/api/aziende/{az}");
        var contatti = a.GetProperty("contatti").EnumerateArray().ToList();
        Assert.Single(contatti, x => x.GetProperty("principale").GetBoolean());
        Assert.Equal(c2, contatti.Single(x => x.GetProperty("principale").GetBoolean()).GetProperty("id").GetInt32());

        var storico = await c.GetJsonAsync($"/api/aziende/{az}/storico?campo=Principale");
        Assert.True(storico.GetProperty("total").GetInt32() >= 2);
    }

    [Fact]
    public async Task CancellazioneGdpr_TogliEmailETelefono_LasciaIlRecord_EOscuraLoStorico()
    {
        var c = await App.ClientAsync();
        var az = await c.CreaAziendaAsync($"Theta {Unico()}");
        var email = $"luca{Unico()}@theta.it";
        var ct = await c.CreaContattoAsync(az, "Luca Verdi", new() { ["email"] = email, ["telefono"] = "+39 02 1234567" });
        await ApiClient.Ok(await c.PostAsync($"/api/contatti/{ct}/cancella-gdpr", new { }));

        // Il record resta, con la data della cancellazione; email e telefono non ci sono più.
        var campi = (await c.GetJsonAsync($"/api/contatti/{ct}")).GetProperty("campi");
        Assert.Equal(JsonValueKind.Null, campi.GetProperty("email").ValueKind);
        Assert.Equal(JsonValueKind.Null, campi.GetProperty("telefono").ValueKind);
        Assert.Equal(JsonValueKind.String, campi.GetProperty("nome").ValueKind);
        Assert.Equal(JsonValueKind.String, campi.GetProperty("cancellazioneGdprIl").ValueKind);

        // Lo storico conserva l'evento e non riporta più i valori di email e telefono.
        var rows = App.WithDb(db => db.Storico.Where(s => s.Entita == nameof(Contatto) && s.EntitaId == ct).ToList());
        Assert.Contains(rows, r => r.Operazione == Operazione.Evento && r.Campo == "cancellazioneGdpr");
        Assert.DoesNotContain(rows, r => r.ValoreNuovo?.Contains(email) == true || r.ValoreVecchio?.Contains(email) == true);
        Assert.DoesNotContain(rows, r => r.ValoreNuovo?.StartsWith("+39") == true || r.ValoreVecchio?.StartsWith("+39") == true);
    }

    [Fact]
    public async Task CancellazioneGdpr_ChiudeLeProposteAperteEVietaDiReinserireEmail()
    {
        var c = await App.ClientAsync();
        var az = await c.CreaAziendaAsync($"Iota {Unico()}");
        var ct = await c.CreaContattoAsync(az, "Mara Bianchi", new() { ["email"] = $"mara{Unico()}@iota.it" });
        // Una proposta di email ancora in attesa prima della cancellazione...
        var prima = App.WithDb(db =>
        {
            var p = new Proposta { Entita = EntitaTipo.Contatto, EntitaId = ct, Tipo = "email.indovina", Campo = "email", ValoreProposto = $"altra{Unico()}@iota.it", Confidenza = 90, Stato = StatoProposta.InAttesa, CreataIl = DateTime.UtcNow };
            db.Proposte.Add(p);
            db.SaveChanges();
            return p.Id;
        });

        await ApiClient.Ok(await c.PostAsync($"/api/contatti/{ct}/cancella-gdpr", new { }));
        Assert.Equal(StatoProposta.Superata, App.WithDb(db => db.Proposte.Single(x => x.Id == prima).Stato));

        // ...e una riscritta dopo: non si applica, e l'email resta vuota.
        var dopo = App.WithDb(db =>
        {
            var p = new Proposta { Entita = EntitaTipo.Contatto, EntitaId = ct, Tipo = "email.indovina", Campo = "email", ValoreProposto = $"nuova{Unico()}@iota.it", Confidenza = 90, Stato = StatoProposta.InAttesa, CreataIl = DateTime.UtcNow };
            db.Proposte.Add(p);
            db.SaveChanges();
            return p.Id;
        });
        await c.PostJsonAsync("/api/proposte/decidi", new { ids = new[] { dopo }, azione = "applica" });
        Assert.NotEqual(StatoProposta.Applicata, App.WithDb(db => db.Proposte.Single(x => x.Id == dopo).Stato));
        Assert.Null(App.WithDb(db => db.Contatti.Single(x => x.Id == ct).Email));
    }

    [Fact]
    public async Task BulkQualifica_UnaRigaDiStoricoPerAzienda()
    {
        var c = await App.ClientAsync();
        var tag = Unico();
        var ids = new List<int>();
        for (var i = 0; i < 3; i++) ids.Add(await c.CreaAziendaAsync($"Bulk {tag} {i}"));
        var r = await c.PostJsonAsync("/api/aziende/bulk-qualifica", new { selezione = new { ids }, qualifica = "contattato via email" });
        Assert.Equal(3, r.GetProperty("modificate").GetInt32());
        foreach (var id in ids)
        {
            var s = await c.GetJsonAsync($"/api/aziende/{id}/storico?campo=Qualifica");
            Assert.Equal(2, s.GetProperty("total").GetInt32()); // inserimento + cambio
        }
    }

    [Fact]
    public async Task CampoCustomNumerico_ValidatoESalvatoComeNumero()
    {
        var c = await App.ClientAsync();
        var id = await c.CreaAziendaAsync($"Iota {Unico()}", new() { ["custom.dipendenti"] = "1.250" });
        var a = await c.GetJsonAsync($"/api/aziende/{id}");
        Assert.Equal(1250, a.GetProperty("customFields").GetProperty("dipendenti").GetDecimal());
        var bad = await c.PostAsync("/api/aziende", new { campi = new Dictionary<string, string?> { ["ragioneSociale"] = "X", ["custom.dipendenti"] = "tanti" } });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        var err = JsonDocument.Parse(await bad.Content.ReadAsStringAsync()).RootElement;
        Assert.True(err.GetProperty("errors").TryGetProperty("custom.dipendenti", out _));
    }
}
