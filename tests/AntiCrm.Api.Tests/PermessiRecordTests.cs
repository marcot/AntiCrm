using System.Net;
using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

/// <summary>
/// Permessi per singolo record (piano: proprietario + condivisione). Un utente User vede e modifica solo i
/// record che possiede o che gli sono stati condivisi; l'Admin vede tutto; i record senza proprietario
/// restano visibili a tutti finché un Admin non li assegna.
/// </summary>
public partial class PermessiRecordTests(TestApp app) : ApiTest(app)
{
    private const string PasswordUtente = "password-utente-123";

    // ---------- helper ----------

    private async Task<string> CreaUtenteAsync()
    {
        var email = $"user{Guid.NewGuid():N}@test.local";
        using var scope = App.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var u = new AppUser { UserName = email, Email = email, EmailConfirmed = true, NomeVisualizzato = "Utente" };
        Assert.True((await users.CreateAsync(u, PasswordUtente)).Succeeded);
        Assert.True((await users.AddToRoleAsync(u, Ruoli.User)).Succeeded);
        return email;
    }

    private async Task<(ApiClient Client, string Email)> UtenteAsync()
    {
        var email = await CreaUtenteAsync();
        return (await App.ClientAsync(email, PasswordUtente), email);
    }

    private string UserId(string email)
    {
        using var scope = App.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        return users.FindByEmailAsync(email).GetAwaiter().GetResult()!.Id;
    }

    /// <summary>Azienda con un nome univoco, così la ricerca non la confonde con altri test.</summary>
    private static string Nome(string prefisso) => $"{prefisso}{Guid.NewGuid():N}".Substring(0, 24);

    /// <summary>Righe della lista Aziende che contengono il nome cercato.</summary>
    private static async Task<bool> ListaContiene(ApiClient c, string nome)
    {
        var r = await c.PostJsonAsync("/api/aziende/query", new
        {
            filters = new[] { new { field = "ragioneSociale", op = "contains", value = nome } },
            columns = new[] { "ragioneSociale" },
        });
        return r.GetProperty("rows").EnumerateArray().Any();
    }

    private static async Task<int> VersioneAsync(ApiClient c, int aziendaId)
    {
        var d = await c.GetJsonAsync($"/api/aziende/{aziendaId}");
        return d.GetProperty("version").GetInt32();
    }

    /// <summary>Condivisione inserita direttamente: l'API di condivisione arriva nella Fase 2.</summary>
    private void Condividi(int aziendaId, string utenteEmail, string diritto)
    {
        var uid = UserId(utenteEmail);
        App.WithDb(db => db.Database.ExecuteSqlInterpolated(
            $"INSERT INTO CondivisioneRecord (Entita, RecordId, UtenteId, Diritto, CreatedAt, CreatedBy, UpdatedAt) VALUES ('azienda', {aziendaId}, {uid}, {diritto}, datetime('now'), 'test', datetime('now'))"));
    }

    // ---------- lista e ricerca ----------

    [Fact]
    public async Task Lista_UtenteVedeSoloSuoiRecord()
    {
        var (a, _) = await UtenteAsync();
        var (b, _) = await UtenteAsync();
        var nomeA = Nome("ListaA");
        var nomeB = Nome("ListaB");
        await a.PostJsonAsync("/api/aziende", new { campi = new { ragioneSociale = nomeA } });
        await b.PostJsonAsync("/api/aziende", new { campi = new { ragioneSociale = nomeB } });

        Assert.True(await ListaContiene(a, nomeA));
        Assert.False(await ListaContiene(a, nomeB));
        Assert.True(await ListaContiene(b, nomeB));
        Assert.False(await ListaContiene(b, nomeA));
    }

    [Fact]
    public async Task Lista_AdminVedeTutto()
    {
        var (a, _) = await UtenteAsync();
        var nome = Nome("AdminVede");
        await a.PostJsonAsync("/api/aziende", new { campi = new { ragioneSociale = nome } });

        var admin = await App.ClientAsync();
        Assert.True(await ListaContiene(admin, nome));
    }

    [Fact]
    public async Task RicercaLibera_NonRivelaRecordAltrui()
    {
        var (a, _) = await UtenteAsync();
        var (b, _) = await UtenteAsync();
        var parola = Nome("FtsSegreto");
        await a.PostJsonAsync("/api/aziende", new { campi = new { ragioneSociale = $"{parola} spa" } });

        var r = await b.PostJsonAsync("/api/aziende/query", new { q = parola, columns = new[] { "ragioneSociale" } });
        Assert.Empty(r.GetProperty("rows").EnumerateArray());
        Assert.Equal(0, r.GetProperty("total").GetInt64());
    }

    // ---------- dettaglio, modifica, storico ----------

    [Fact]
    public async Task Dettaglio_AltruiRecord_404()
    {
        var (a, _) = await UtenteAsync();
        var (b, _) = await UtenteAsync();
        var id = await a.CreaAziendaAsync(Nome("DettAltrui"));

        Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync($"/api/aziende/{id}")).StatusCode);
    }

    [Fact]
    public async Task Modifica_AltruiRecord_404()
    {
        var (a, _) = await UtenteAsync();
        var (b, _) = await UtenteAsync();
        var id = await a.CreaAziendaAsync(Nome("ModAltrui"));
        var v = await VersioneAsync(a, id);

        var r = await b.PutAsync($"/api/aziende/{id}", new { version = v, campi = new { citta = "Roma" } });
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task Storico_AltruiRecord_404()
    {
        var (a, _) = await UtenteAsync();
        var (b, _) = await UtenteAsync();
        var id = await a.CreaAziendaAsync(Nome("StoAltrui"));

        Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync($"/api/aziende/{id}/storico")).StatusCode);
    }

    [Fact]
    public async Task Dettaglio_ProprioRecord_200()
    {
        var (a, _) = await UtenteAsync();
        var id = await a.CreaAziendaAsync(Nome("ProprioOk"));

        Assert.Equal(HttpStatusCode.OK, (await a.GetAsync($"/api/aziende/{id}")).StatusCode);
    }

    [Fact]
    public async Task Admin_VedeEModificaTutto()
    {
        var (a, _) = await UtenteAsync();
        var id = await a.CreaAziendaAsync(Nome("AdminModifica"));
        var admin = await App.ClientAsync();
        var v = await VersioneAsync(admin, id);

        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"/api/aziende/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsync($"/api/aziende/{id}", new { version = v, campi = new { citta = "Torino" } })).StatusCode);
    }

    // ---------- condivisione ----------

    [Fact]
    public async Task Condivisione_Lettura_VedeMaNonModifica()
    {
        var (a, _) = await UtenteAsync();
        var (b, emailB) = await UtenteAsync();
        var nome = Nome("CondLettura");
        var id = await a.CreaAziendaAsync(nome);
        Condividi(id, emailB, "Lettura");

        Assert.Equal(HttpStatusCode.OK, (await b.GetAsync($"/api/aziende/{id}")).StatusCode);
        Assert.True(await ListaContiene(b, nome));
        var v = await VersioneAsync(a, id);
        Assert.Equal(HttpStatusCode.Forbidden, (await b.PutAsync($"/api/aziende/{id}", new { version = v, campi = new { citta = "Bari" } })).StatusCode);
    }

    [Fact]
    public async Task Condivisione_Modifica_PuoModificare()
    {
        var (a, _) = await UtenteAsync();
        var (b, emailB) = await UtenteAsync();
        var id = await a.CreaAziendaAsync(Nome("CondModifica"));
        Condividi(id, emailB, "Modifica");

        var v = await VersioneAsync(b, id);
        Assert.Equal(HttpStatusCode.OK, (await b.PutAsync($"/api/aziende/{id}", new { version = v, campi = new { citta = "Bari" } })).StatusCode);
    }

    [Fact]
    public async Task Condivisione_NonRivelaAdAltriUtenti()
    {
        var (a, _) = await UtenteAsync();
        var (b, emailB) = await UtenteAsync();
        var (c, _) = await UtenteAsync();
        var id = await a.CreaAziendaAsync(Nome("CondSoloB"));
        Condividi(id, emailB, "Lettura");

        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/api/aziende/{id}")).StatusCode);
    }

    // ---------- export e report ----------

    [Fact]
    public async Task Export_NonIncludeRecordAltrui()
    {
        var (a, _) = await UtenteAsync();
        var (b, _) = await UtenteAsync();
        var nome = Nome("ExportAltrui");
        await a.PostJsonAsync("/api/aziende", new { campi = new { ragioneSociale = nome } });

        var r = await b.PostAsync("/api/aziende/export?format=csv", new
        {
            query = new { columns = new[] { "ragioneSociale" } },
        });
        await ApiClient.Ok(r);
        var testo = await r.Content.ReadAsStringAsync();
        Assert.DoesNotContain(nome, testo);
    }

    // ---------- contatti ereditano l'Azienda ----------

    [Fact]
    public async Task Contatto_SegueVisibilitaAzienda()
    {
        var (a, _) = await UtenteAsync();
        var (b, _) = await UtenteAsync();
        var aziendaId = await a.CreaAziendaAsync(Nome("AzContatto"));
        var contattoId = await a.CreaContattoAsync(aziendaId, "Mario Rossi");

        Assert.Equal(HttpStatusCode.OK, (await a.GetAsync($"/api/contatti/{contattoId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync($"/api/contatti/{contattoId}")).StatusCode);
    }

    // ---------- record senza proprietario ----------

    private int CreaAziendaDiSistema(string nome) => App.WithDb(db =>
    {
        var q = db.Qualifiche.First();
        var az = new Azienda { CrmKey = $"A-{Guid.NewGuid():N}"[..14], RagioneSociale = nome, QualificaId = q.Id, Version = 1 };
        db.Aziende.Add(az);
        db.SaveChanges();
        return az.Id;
    });

    [Fact]
    public async Task RecordCreatoDaSistema_HaComeProprietarioLAdmin()
    {
        var id = CreaAziendaDiSistema(Nome("SistemaAdmin"));

        var proprietario = App.WithDb(db => db.Aziende.IgnoreQueryFilters().Where(a => a.Id == id).Select(a => a.ProprietarioId).Single());
        Assert.NotNull(proprietario);
        Assert.Equal(TestApp.AdminEmail, App.WithDb(db => db.Users.Single(u => u.Id == proprietario).Email));
    }

    [Fact]
    public async Task RecordCreatoDaSistema_NonVisibileAUnUtenteSenzaCondivisione()
    {
        var (b, _) = await UtenteAsync();
        var nome = Nome("SistemaPrivato");
        var id = CreaAziendaDiSistema(nome);

        Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync($"/api/aziende/{id}")).StatusCode);
        Assert.False(await ListaContiene(b, nome));
    }

    [Fact]
    public async Task RecordCondivisoConTutti_VisibileEModificabileDaOgniUtente()
    {
        var (b, _) = await UtenteAsync();
        var nome = Nome("TuttiGli");
        var id = CreaAziendaDiSistema(nome);
        App.WithDb(db => db.Database.ExecuteSqlInterpolated(
            $"INSERT INTO CondivisioneRecord (Entita, RecordId, UtenteId, Diritto, CreatedAt, CreatedBy, UpdatedAt) VALUES ('azienda', {id}, '*', 'Modifica', datetime('now'), 'test', datetime('now'))"));

        Assert.Equal(HttpStatusCode.OK, (await b.GetAsync($"/api/aziende/{id}")).StatusCode);
        Assert.True(await ListaContiene(b, nome));
        var v = await VersioneAsync(b, id);
        Assert.Equal(HttpStatusCode.OK, (await b.PutAsync($"/api/aziende/{id}", new { version = v, campi = new { citta = "Genova" } })).StatusCode);
    }

    // ---------- scritture sui Contatti e in blocco ----------

    [Fact]
    public async Task Contatto_CreareInAziendaSoloLettura_403()
    {
        var (a, _) = await UtenteAsync();
        var (b, emailB) = await UtenteAsync();
        var aziendaId = await a.CreaAziendaAsync(Nome("CreaContLett"));
        Condividi(aziendaId, emailB, "Lettura");

        var r = await b.PostAsync("/api/contatti", new { aziendaId, campi = new { nomeCompleto = "Luca Verdi" } });
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task Contatto_CreareInAziendaModifica_200()
    {
        var (a, _) = await UtenteAsync();
        var (b, emailB) = await UtenteAsync();
        var aziendaId = await a.CreaAziendaAsync(Nome("CreaContMod"));
        Condividi(aziendaId, emailB, "Modifica");

        await ApiClient.Ok(await b.PostAsync("/api/contatti", new { aziendaId, campi = new { nomeCompleto = "Luca Verdi" } }));
    }

    [Fact]
    public async Task Contatto_CancellareSoloLettura_403()
    {
        var (a, _) = await UtenteAsync();
        var (b, emailB) = await UtenteAsync();
        var aziendaId = await a.CreaAziendaAsync(Nome("DelContLett"));
        var contattoId = await a.CreaContattoAsync(aziendaId, "Anna Bianchi");
        Condividi(aziendaId, emailB, "Lettura");

        Assert.Equal(HttpStatusCode.Forbidden, (await b.DeleteAsync($"/api/contatti/{contattoId}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await a.GetAsync($"/api/contatti/{contattoId}")).StatusCode);
    }

    [Fact]
    public async Task Contatti_CancellareInMassaSoloLettura_403()
    {
        var (a, _) = await UtenteAsync();
        var (b, emailB) = await UtenteAsync();
        var aziendaId = await a.CreaAziendaAsync(Nome("BulkDelContLett"));
        var contattoId = await a.CreaContattoAsync(aziendaId, "Anna Bianchi");
        Condividi(aziendaId, emailB, "Lettura");

        var r = await b.PostAsync("/api/contatti/cancella-massa", new
        {
            selezione = new { ids = new[] { contattoId } },
        });

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await a.GetAsync($"/api/contatti/{contattoId}")).StatusCode);
    }

    [Fact]
    public async Task QualificaInBlocco_SaltaLeAziendeSoloLettura()
    {
        var (a, _) = await UtenteAsync();
        var (b, emailB) = await UtenteAsync();
        var mio = await b.CreaAziendaAsync(Nome("BlkMio"));
        var altrui = await a.CreaAziendaAsync(Nome("BlkLetto"));
        Condividi(altrui, emailB, "Lettura");
        var qualifica = App.WithDb(db => db.Qualifiche.Select(q => q.Nome).First());

        var r = await b.PostJsonAsync("/api/aziende/bulk-qualifica", new
        {
            qualifica,
            selezione = new { ids = new[] { mio, altrui } },
        });

        Assert.Equal(1, r.GetProperty("saltate").GetInt32());
    }

    // ---------- API di condivisione (Fase 2) ----------

    private static object Condivisioni(params (string? UtenteId, bool Tutti, string Diritto)[] items) =>
        new { condivisioni = items.Select(i => new { utenteId = i.UtenteId, tutti = i.Tutti, diritto = i.Diritto }).ToArray() };

    [Fact]
    public async Task ApiCondivisione_ProprietarioCondivideConUnUtente_EPoiRevoca()
    {
        var (a, _) = await UtenteAsync();
        var (b, _) = await UtenteAsync();
        var idB = UserId((await b.GetJsonAsync("/api/auth/me")).GetProperty("email").GetString()!);
        var id = await a.CreaAziendaAsync(Nome("ApiCond"));

        await ApiClient.Ok(await a.PutAsync($"/api/aziende/{id}/condivisioni", Condivisioni((idB, false, "Lettura"))));
        Assert.Equal(HttpStatusCode.OK, (await b.GetAsync($"/api/aziende/{id}")).StatusCode);

        await ApiClient.Ok(await a.PutAsync($"/api/aziende/{id}/condivisioni", Condivisioni()));
        Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync($"/api/aziende/{id}")).StatusCode);
    }

    [Fact]
    public async Task ApiCondivisione_NonProprietarioNonPuoGestire_403()
    {
        var (a, _) = await UtenteAsync();
        var (b, emailB) = await UtenteAsync();
        var id = await a.CreaAziendaAsync(Nome("ApiNonGest"));
        Condividi(id, emailB, "Modifica");

        var r = await b.PutAsync($"/api/aziende/{id}/condivisioni", Condivisioni());
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task ApiCondivisione_TuttiGliUtenti_VisibileAdAltriUtenti()
    {
        var (a, _) = await UtenteAsync();
        var (b, _) = await UtenteAsync();
        var (c, _) = await UtenteAsync();
        var nome = Nome("ApiTutti");
        var id = await a.CreaAziendaAsync(nome);

        await ApiClient.Ok(await a.PutAsync($"/api/aziende/{id}/condivisioni", Condivisioni((null, true, "Modifica"))));
        Assert.True(await ListaContiene(b, nome));
        Assert.True(await ListaContiene(c, nome));
        var v = await VersioneAsync(c, id);
        Assert.Equal(HttpStatusCode.OK, (await c.PutAsync($"/api/aziende/{id}", new { version = v, campi = new { citta = "Parma" } })).StatusCode);
    }

    [Fact]
    public async Task ApiCondivisione_DirittoNonValido_400()
    {
        var (a, _) = await UtenteAsync();
        var id = await a.CreaAziendaAsync(Nome("ApiBadDir"));

        var r = await a.PutAsync($"/api/aziende/{id}/condivisioni", Condivisioni((null, true, "Scrittura")));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task ApiCondivisione_Lettura_ElencoConProprietario()
    {
        var (a, _) = await UtenteAsync();
        var id = await a.CreaAziendaAsync(Nome("ApiLista"));

        var d = await a.GetJsonAsync($"/api/aziende/{id}/condivisioni");
        Assert.True(d.GetProperty("puoGestire").GetBoolean());
        Assert.NotNull(d.GetProperty("proprietarioId").GetString());
    }

    [Fact]
    public async Task CondividiSempre_NuoviRecordNasconoCondivisi()
    {
        var (b, emailB) = await UtenteAsync();
        var (c, _) = await UtenteAsync();
        await ApiClient.Ok(await b.PutAsync("/api/auth/me/condivisione-predefinita", new
        {
            attiva = true,
            condivisioni = new[] { new { utenteId = (string?)null, tutti = true, diritto = "Lettura" } },
        }));

        var nome = Nome("SempreSi");
        var id = await b.CreaAziendaAsync(nome);

        Assert.True(await ListaContiene(c, nome));
        // Visibile a tutti in lettura: la modifica è vietata (403), non nascosta (404).
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PutAsync($"/api/aziende/{id}", new { version = await VersioneAsync(b, id), campi = new { citta = "Lodi" } })).StatusCode);
    }

    [Fact]
    public async Task AssegnaProprietario_SoloAdmin_PoiIlNuovoProprietarioVede()
    {
        var (a, _) = await UtenteAsync();
        var (b, emailB) = await UtenteAsync();
        var id = await a.CreaAziendaAsync(Nome("AssegnaOk"));
        var idB = UserId(emailB);

        Assert.Equal(HttpStatusCode.Forbidden, (await b.PostAsync("/api/admin/proprietari/assegna", new { entita = "azienda", ids = new[] { id }, proprietarioId = idB })).StatusCode);

        var admin = await App.ClientAsync();
        await ApiClient.Ok(await admin.PostAsync("/api/admin/proprietari/assegna", new { entita = "azienda", ids = new[] { id }, proprietarioId = idB }));
        Assert.Equal(HttpStatusCode.OK, (await b.GetAsync($"/api/aziende/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await a.GetAsync($"/api/aziende/{id}")).StatusCode);
    }

    // ---------- catalogo: nomi di record collegati ----------

    [Fact]
    public async Task RelazioneVersoAziendaNonVisibile_NonRivelaIlNome()
    {
        var admin = await App.ClientAsync();
        var (b, emailB) = await UtenteAsync();
        var nomeAzienda = Nome("SegretoRel");
        var aziendaId = await admin.CreaAziendaAsync(nomeAzienda);

        var tipo = (await admin.PostJsonAsync("/api/admin/oggetti", new { name = $"rel_{Guid.NewGuid():N}"[..20], nome = "Offerta", plurale = "Offerte", attivo = true }))
            .GetProperty("id").GetInt32();
        var def = (await admin.PostJsonAsync("/api/admin/relazioni", new
        {
            sorgenteTipo = "oggetto", sorgenteOggettoId = tipo, destinazioneTipo = "azienda", destinazioneOggettoId = (int?)null,
            name = "cliente", etichetta = "Cliente", etichettaInversa = "Offerte", obbligatoria = false, attiva = true,
        })).GetProperty("id").GetInt32();
        var rec = await admin.PostJsonAsync($"/api/oggetti/{tipo}/records", new { campi = new { nome = "Offerta condivisa" } });
        var recId = rec.GetProperty("id").GetInt32();
        await ApiClient.Ok(await admin.PutAsync($"/api/relazioni/{def}/record/{recId}", new { destinazioneId = aziendaId, version = rec.GetProperty("version").GetInt32() }));

        // Il record dell'oggetto è condiviso con l'utente; l'azienda no.
        var uid = UserId(emailB);
        App.WithDb(db => db.Database.ExecuteSqlInterpolated(
            $"INSERT INTO CondivisioneRecord (Entita, RecordId, UtenteId, Diritto, CreatedAt, CreatedBy, UpdatedAt) VALUES ('oggetto', {recId}, {uid}, 'Lettura', datetime('now'), 'test', datetime('now'))"));

        var query = new { columns = new[] { "titolo", "cliente.titolo" } };
        var comeAdmin = await admin.PostAsync($"/api/oggetti/{tipo}/query", query);
        await ApiClient.Ok(comeAdmin);
        Assert.Contains(nomeAzienda, await comeAdmin.Content.ReadAsStringAsync());

        var comeUtente = await b.PostAsync($"/api/oggetti/{tipo}/query", query);
        await ApiClient.Ok(comeUtente);
        var testo = await comeUtente.Content.ReadAsStringAsync();
        Assert.Contains("Offerta condivisa", testo);
        Assert.DoesNotContain(nomeAzienda, testo);
    }

    // ---------- dashboard ----------

    private static async Task<double> Conta(ApiClient c)
    {
        var r = await c.PostJsonAsync("/api/dashboard/anteprima", new { entita = "Azienda", misure = new object[] { new { funzione = "count" } } });
        return r.GetProperty("righe")[0].GetProperty("m0").GetDouble();
    }

    [Fact]
    public async Task Dashboard_ContaSoloIRecordVisibili()
    {
        var (b, emailB) = await UtenteAsync();
        var admin = await App.ClientAsync();
        var prima = await Conta(b);

        var id = await admin.CreaAziendaAsync(Nome("DashAdmin"));
        Assert.Equal(prima, await Conta(b));

        Condividi(id, emailB, "Lettura");
        Assert.Equal(prima + 1, await Conta(b));
    }

    // ---------- report ----------

    [Fact]
    public async Task Report_ConteggiaSoloLeAziendeVisibili()
    {
        var (b, emailB) = await UtenteAsync();
        var admin = await App.ClientAsync();
        var spec = new
        {
            radice = new { tipo = "azienda" },
            join = Array.Empty<object>(),
            colonne = new[] { new { istanza = "radice", campo = "ragioneSociale" } },
            filtri = Array.Empty<object>(), ordinamento = Array.Empty<object>(),
        };
        var prima = (await b.PostJsonAsync("/api/report/anteprima", new { definizione = spec })).GetProperty("total").GetInt64();

        var nome = Nome("RepAdmin");
        var id = await admin.CreaAziendaAsync(nome);
        Assert.Equal(prima, (await b.PostJsonAsync("/api/report/anteprima", new { definizione = spec })).GetProperty("total").GetInt64());

        Condividi(id, emailB, "Lettura");
        var dopo = await b.PostJsonAsync("/api/report/anteprima", new { definizione = spec });
        Assert.Equal(prima + 1, dopo.GetProperty("total").GetInt64());
        Assert.Contains(nome, dopo.GetRawText());
    }

    [Fact]
    public async Task Report_FiltriInOR_NonScavalcanoLaVisibilita()
    {
        var (b, emailB) = await UtenteAsync();
        var admin = await App.ClientAsync();
        var visibile = Nome("RepOrVis");
        var nascosta = Nome("RepOrNas");
        Condividi(await admin.CreaAziendaAsync(visibile), emailB, "Lettura");
        await admin.CreaAziendaAsync(nascosta);
        var spec = new
        {
            radice = new { tipo = "azienda" },
            join = Array.Empty<object>(),
            colonne = new[] { new { istanza = "radice", campo = "ragioneSociale" } },
            filtri = new object[]
            {
                new { istanza = "radice", campo = "ragioneSociale", op = "eq", valore = visibile },
                new { istanza = "radice", campo = "ragioneSociale", op = "eq", valore = nascosta, logica = "or" },
            },
            ordinamento = Array.Empty<object>(),
        };

        var r = await b.PostJsonAsync("/api/report/anteprima", new { definizione = spec });
        Assert.Equal(1, r.GetProperty("total").GetInt64());
        Assert.Contains(visibile, r.GetRawText());
        Assert.DoesNotContain(nascosta, r.GetRawText());
    }

    [Fact]
    public async Task Report_JoinVersoAziendaNonVisibile_NonRivelaIlNome()
    {
        var admin = await App.ClientAsync();
        var (b, emailB) = await UtenteAsync();
        var nomeAzienda = Nome("RepSegreto");
        var aziendaId = await admin.CreaAziendaAsync(nomeAzienda);

        var tipo = (await admin.PostJsonAsync("/api/admin/oggetti", new { name = $"rep_{Guid.NewGuid():N}"[..20], nome = "Scheda", plurale = "Schede", attivo = true }))
            .GetProperty("id").GetInt32();
        var def = (await admin.PostJsonAsync("/api/admin/relazioni", new
        {
            sorgenteTipo = "oggetto", sorgenteOggettoId = tipo, destinazioneTipo = "azienda", destinazioneOggettoId = (int?)null,
            name = "cliente", etichetta = "Cliente", etichettaInversa = "Schede", obbligatoria = false, attiva = true,
        })).GetProperty("id").GetInt32();
        await admin.PostJsonAsync($"/api/oggetti/{tipo}/records", new { campi = new { nome = "Scheda visibile" }, relazioni = new Dictionary<int, int?> { [def] = aziendaId } });
        var recId = App.WithDb(db => db.RecordOggetto.IgnoreQueryFilters().Where(r => r.OggettoCustomId == tipo).Select(r => r.Id).Single());
        var uid = UserId(emailB);
        App.WithDb(db => db.Database.ExecuteSqlInterpolated(
            $"INSERT INTO CondivisioneRecord (Entita, RecordId, UtenteId, Diritto, CreatedAt, CreatedBy, UpdatedAt) VALUES ('oggetto', {recId}, {uid}, 'Lettura', datetime('now'), 'test', datetime('now'))"));

        var spec = new
        {
            radice = new { tipo = "oggetto", oggettoId = tipo },
            join = new object[] { new { id = "azienda", da = "radice", relazioneId = (int?)def, core = (string?)null, inversa = false, opzionale = true } },
            colonne = new[] { new { istanza = "radice", campo = "custom.nome" }, new { istanza = "azienda", campo = "ragioneSociale" } },
            filtri = Array.Empty<object>(), ordinamento = Array.Empty<object>(),
        };
        var comeAdmin = await admin.PostAsync("/api/report/anteprima", new { definizione = spec });
        await ApiClient.Ok(comeAdmin);
        Assert.Contains(nomeAzienda, await comeAdmin.Content.ReadAsStringAsync());

        var comeUtente = await b.PostAsync("/api/report/anteprima", new { definizione = spec });
        await ApiClient.Ok(comeUtente);
        var testo = await comeUtente.Content.ReadAsStringAsync();
        Assert.Contains("Scheda visibile", testo);
        Assert.DoesNotContain(nomeAzienda, testo);
    }

    // ---------- arricchimento e storico ----------

    [Fact]
    public async Task Proposte_NonMostranoValoriDiRecordInvisibili()
    {
        var admin = await App.ClientAsync();
        var (b, _) = await UtenteAsync();
        var aziendaId = await admin.CreaAziendaAsync(Nome("PropAz"));
        var valore = Nome("ValoreSegreto");
        App.WithDb(db =>
        {
            db.Proposte.Add(new Proposta
            {
                Entita = EntitaTipo.Azienda, EntitaId = aziendaId, AziendaId = aziendaId, Tipo = "test", Campo = "citta",
                ValoreProposto = valore, Confidenza = 90, Stato = StatoProposta.InAttesa, CreataIl = DateTime.UtcNow,
            });
            return db.SaveChanges();
        });

        Assert.Contains(valore, await (await admin.GetAsync("/api/proposte")).Content.ReadAsStringAsync());
        Assert.DoesNotContain(valore, await (await b.GetAsync("/api/proposte")).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Job_DiAltroUtente_NonSiElencaNeSiLegge()
    {
        var admin = await App.ClientAsync();
        var (b, _) = await UtenteAsync();
        var adminId = App.WithDb(db => db.Users.Single(u => u.Email == TestApp.AdminEmail).Id);
        var jobId = App.WithDb(db =>
        {
            var j = new Job { Tipo = "azienda.verifica-sito", Entita = EntitaTipo.Azienda, Stato = StatoJob.Completato, UtenteId = adminId, CreatoIl = DateTime.UtcNow, Totale = 1 };
            db.Jobs.Add(j);
            db.SaveChanges();
            return j.Id;
        });

        var elenco = await (await b.GetAsync("/api/jobs")).Content.ReadAsStringAsync();
        Assert.DoesNotContain($"\"id\":{jobId}", elenco);
        Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync($"/api/jobs/{jobId}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"/api/jobs/{jobId}")).StatusCode);
    }

    [Fact]
    public async Task StoricoRelazione_NonRivelaIlNomeDiUnAziendaInvisibile()
    {
        var admin = await App.ClientAsync();
        var (b, emailB) = await UtenteAsync();
        var nomeAzienda = Nome("StoRelSeg");
        var aziendaId = await admin.CreaAziendaAsync(nomeAzienda);
        var tipo = (await admin.PostJsonAsync("/api/admin/oggetti", new { name = $"sto_{Guid.NewGuid():N}"[..20], nome = "Pratica", plurale = "Pratiche", attivo = true }))
            .GetProperty("id").GetInt32();
        var def = (await admin.PostJsonAsync("/api/admin/relazioni", new
        {
            sorgenteTipo = "oggetto", sorgenteOggettoId = tipo, destinazioneTipo = "azienda", destinazioneOggettoId = (int?)null,
            name = "cliente", etichetta = "Cliente", etichettaInversa = "Pratiche", obbligatoria = false, attiva = true,
        })).GetProperty("id").GetInt32();
        var rec = await admin.PostJsonAsync($"/api/oggetti/{tipo}/records", new { campi = new { nome = "Pratica visibile" } });
        var recId = rec.GetProperty("id").GetInt32();
        await ApiClient.Ok(await admin.PutAsync($"/api/relazioni/{def}/record/{recId}", new { destinazioneId = aziendaId, version = rec.GetProperty("version").GetInt32() }));
        var uid = UserId(emailB);
        App.WithDb(db => db.Database.ExecuteSqlInterpolated(
            $"INSERT INTO CondivisioneRecord (Entita, RecordId, UtenteId, Diritto, CreatedAt, CreatedBy, UpdatedAt) VALUES ('oggetto', {recId}, {uid}, 'Lettura', datetime('now'), 'test', datetime('now'))"));

        Assert.Contains(nomeAzienda, await (await admin.GetAsync($"/api/oggetti/{tipo}/records/{recId}/storico")).Content.ReadAsStringAsync());
        var comeUtente = await (await b.GetAsync($"/api/oggetti/{tipo}/records/{recId}/storico")).Content.ReadAsStringAsync();
        Assert.DoesNotContain(nomeAzienda, comeUtente);
        Assert.Contains("Record non visibile", comeUtente);
    }
}
