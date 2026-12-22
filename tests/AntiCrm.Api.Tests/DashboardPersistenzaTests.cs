using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Web;
using AntiCrm.Api.Domain;

namespace AntiCrm.Api.Tests;

/// <summary>Salvataggio, condivisione, dati e scelta della home delle Dashboard.</summary>
public partial class DashboardPersistenzaTests(TestApp app) : ApiTest(app)
{
    private static object Componente(string titolo, string viz = "griglia", string? dimensione = null) => new
    {
        titolo, viz, dimensioni = dimensione is null ? Array.Empty<string>() : [dimensione], entita = "Azienda",
        misure = new object[] { new { funzione = "count" } },
    };

    private static object Definizione(params object[][] righe) => new { righe };

    private static async Task<int> Salva(ApiClient c, string nome, object definizione, bool condivisa = false)
    {
        var r = await c.PostJsonAsync("/api/dashboard", new { nome, condivisa, definizione });
        return r.GetProperty("id").GetInt32();
    }

    private async Task<ApiClient> SecondoUtenteAsync()
    {
        var admin = await App.ClientAsync();
        var email = $"dash-{Guid.NewGuid():N}@test.local";
        await admin.PostJsonAsync("/api/users", new { email, nome = "Secondo Utente", ruolo = "User" });
        var url = LinkRegex().Match(App.Mail.Sent.Last(m => m.To == email).Text).Value;
        var q = HttpUtility.ParseQueryString(new Uri(url).Query);
        var anon = await App.ClientAsync(email: null);
        await ApiClient.Ok(await anon.PostAsync("/api/auth/reset-password", new { email = q["email"], token = q["token"], password = "password-iniziale-123" }));
        return await App.ClientAsync(email, "password-iniziale-123");
    }

    [Fact]
    public async Task ComponenteTesto_SiSalvaConMarkdownERiquadro_ESiRileggeIdentico()
    {
        var c = await App.ClientAsync();
        var markdown = "## Qualità dei dati\n\nI numeri sono **aggiornati** a ogni apertura.\n\n- sito\n- LinkedIn";
        var id = await Salva(c, "Con testo", Definizione(
            [new { widget = "testo", titolo = "Presentazione", testo = markdown, senzaRiquadro = true }],
            [Componente("Totale")]));

        var d = await c.GetJsonAsync($"/api/dashboard/{id}");
        var testo = d.GetProperty("definizione").GetProperty("righe")[0][0];
        Assert.Equal("testo", testo.GetProperty("widget").GetString());
        Assert.Equal("Presentazione", testo.GetProperty("titolo").GetString());
        Assert.Equal(markdown, testo.GetProperty("testo").GetString());
        Assert.True(testo.GetProperty("senzaRiquadro").GetBoolean());
        Assert.False(string.IsNullOrEmpty(testo.GetProperty("id").GetString()));

        // I dati della Dashboard non cercano aggregazioni per il testo e non lo considerano un errore.
        var dati = await c.GetJsonAsync($"/api/dashboard/{id}/dati");
        var primo = dati.GetProperty("dati")[0][0];
        Assert.Equal(JsonValueKind.Null, primo.GetProperty("errore").ValueKind);
    }

    [Fact]
    public async Task ComponenteTesto_VuotoOTroppoLungo_ERifiutato()
    {
        var c = await App.ClientAsync();
        var vuoto = await c.PostAsync("/api/dashboard", new { nome = "x", condivisa = false, definizione = Definizione([new { widget = "testo", testo = "  " }]) });
        Assert.Equal(HttpStatusCode.BadRequest, vuoto.StatusCode);
        var lungo = await c.PostAsync("/api/dashboard", new { nome = "x", condivisa = false, definizione = Definizione([new { widget = "testo", testo = new string('a', 4001) }]) });
        Assert.Equal(HttpStatusCode.BadRequest, lungo.StatusCode);
        // Con il solo titolo è valido: serve a intitolare la pagina.
        var soloTitolo = await c.PostAsync("/api/dashboard", new { nome = "x", condivisa = false, definizione = Definizione([new { widget = "testo", titolo = "Qualità dati", senzaRiquadro = true }]) });
        Assert.Equal(HttpStatusCode.OK, soloTitolo.StatusCode);
    }

    [Fact]
    public async Task OrdinamentoDelComponente_SiSalvaESiApplicaAiDati()
    {
        var c = await App.ClientAsync();
        var id = await Salva(c, "Ordinata", Definizione([new
        {
            titolo = "Per provincia", viz = "barre", dimensioni = new[] { "provincia" }, entita = "Azienda",
            misure = new object[] { new { funzione = "count" } }, ordinamento = new { campo = "provincia", direzione = "DESC" },
        }]));

        var ordinamento = (await c.GetJsonAsync($"/api/dashboard/{id}")).GetProperty("definizione").GetProperty("righe")[0][0].GetProperty("ordinamento");
        Assert.Equal("provincia", ordinamento.GetProperty("campo").GetString());
        Assert.Equal("desc", ordinamento.GetProperty("direzione").GetString()); // normalizzata
        var righe = (await c.GetJsonAsync($"/api/dashboard/{id}/dati")).GetProperty("dati")[0][0].GetProperty("risultato").GetProperty("righe")
            .EnumerateArray().Select(x => x.GetProperty("d0").GetString() ?? "").ToList();
        Assert.Equal(righe.OrderByDescending(x => x, StringComparer.OrdinalIgnoreCase), righe);
    }

    [Fact]
    public async Task Salva_AssegnaGliIdEMantieneRigheEComponenti()
    {
        var c = await App.ClientAsync();
        var id = await Salva(c, "Panoramica", Definizione(
            [Componente("Aziende per qualifica", "barre", "qualifica"), Componente("Totale")],
            [Componente("Solo uno")]));

        var d = await c.GetJsonAsync($"/api/dashboard/{id}");
        Assert.Equal("Panoramica", d.GetProperty("nome").GetString());
        var righe = d.GetProperty("definizione").GetProperty("righe");
        Assert.Equal(2, righe.GetArrayLength());
        Assert.Equal(2, righe[0].GetArrayLength());
        Assert.Equal("barre", righe[0][0].GetProperty("viz").GetString());
        var ids = righe.EnumerateArray().SelectMany(r => r.EnumerateArray()).Select(x => x.GetProperty("id").GetString()).ToList();
        Assert.All(ids, x => Assert.False(string.IsNullOrEmpty(x)));
        Assert.Equal(ids.Count, ids.Distinct().Count());

        var elenco = await c.GetJsonAsync("/api/dashboard");
        Assert.Contains(elenco.EnumerateArray(), x => x.GetProperty("id").GetInt32() == id);
    }

    [Fact]
    public async Task DefinizioniNonValide_SonoRifiutate()
    {
        var c = await App.ClientAsync();
        async Task<HttpStatusCode> Prova(object def, string nome = "X") =>
            (await c.PostAsync("/api/dashboard", new { nome, definizione = def })).StatusCode;

        var quattro = Enumerable.Range(0, 4).Select(i => Componente($"c{i}")).ToArray();
        Assert.Equal(HttpStatusCode.BadRequest, await Prova(Definizione(quattro)));                    // max 3 per riga
        Assert.Equal(HttpStatusCode.BadRequest, await Prova(Definizione([Componente("x", "radar")])));  // resa sconosciuta
        Assert.Equal(HttpStatusCode.BadRequest, await Prova(Definizione([Componente("x", "barre")])));   // un grafico richiede un raggruppamento
        Assert.Equal(HttpStatusCode.BadRequest, await Prova(Definizione(Array.Empty<object>())));       // riga vuota
        Assert.Equal(HttpStatusCode.BadRequest, await Prova(Definizione(                                 // componente non eseguibile
            [new { entita = "Azienda", misure = new object[] { new { colonna = "ragioneSociale", funzione = "sum" } } }])));
        Assert.Equal(HttpStatusCode.BadRequest, await Prova(Definizione([Componente("x")]), nome: " "));  // nome obbligatorio
        var tredici = Enumerable.Range(0, 13).Select(_ => new[] { Componente("r") }).ToArray();
        Assert.Equal(HttpStatusCode.BadRequest, await Prova(new { righe = tredici }));                   // max 12 righe
    }

    [Fact]
    public async Task Modifica_RiusaGliIdEPermetteDiRiordinare()
    {
        var c = await App.ClientAsync();
        var id = await Salva(c, "Da modificare", Definizione([Componente("A"), Componente("B")]));
        var prima = (await c.GetJsonAsync($"/api/dashboard/{id}")).GetProperty("definizione").GetProperty("righe")[0];
        var idA = prima[0].GetProperty("id").GetString()!;

        // Si inverte l'ordine e si sposta A su una seconda riga, mantenendone l'id.
        var r = await c.PutJsonAsync($"/api/dashboard/{id}", new
        {
            nome = "Modificata", condivisa = false,
            definizione = Definizione([new { id = prima[1].GetProperty("id").GetString(), titolo = "B", viz = "griglia", entita = "Azienda", misure = new object[] { new { funzione = "count" } } }],
                [new { id = idA, titolo = "A", viz = "torta", dimensione = "qualifica", entita = "Azienda", misure = new object[] { new { funzione = "count" } } }]),
        });
        Assert.Equal("Modificata", r.GetProperty("nome").GetString());
        var righe = r.GetProperty("definizione").GetProperty("righe");
        Assert.Equal(2, righe.GetArrayLength());
        Assert.Equal(idA, righe[1][0].GetProperty("id").GetString());
        Assert.Equal("torta", righe[1][0].GetProperty("viz").GetString());
    }

    [Fact]
    public async Task IlRaggruppamentoSingoloDelleVecchieVersioni_VieneNormalizzatoInSalvataggioEInLettura()
    {
        var c = await App.ClientAsync();
        var vecchio = new { titolo = "v", viz = "barre", dimensione = "qualifica", entita = "Azienda", misure = new object[] { new { funzione = "count" } } };
        var id = await Salva(c, "Vecchia", new { righe = new[] { new[] { vecchio } } });
        var salvato = (await c.GetJsonAsync($"/api/dashboard/{id}")).GetProperty("definizione").GetProperty("righe")[0][0];
        Assert.Equal(["qualifica"], salvato.GetProperty("dimensioni").EnumerateArray().Select(x => x.GetString()));

        // Una dashboard già nel database con il solo campo singolo esce comunque nella forma nuova, e si apre.
        var ownerId = (await c.GetJsonAsync("/api/auth/me")).GetProperty("id").GetString()!;
        var legacyId = App.WithDb(db =>
        {
            var d = new Dashboard
            {
                Nome = "Legacy", OwnerId = ownerId,
                Definizione = """{"righe":[[{"id":"abc","titolo":"v","viz":"barre","dimensione":"qualifica","entita":"Azienda","misure":[{"funzione":"count"}]}]]}""",
            };
            db.Dashboards.Add(d);
            db.SaveChanges();
            return d.Id;
        });
        var letto = (await c.GetJsonAsync($"/api/dashboard/{legacyId}")).GetProperty("definizione").GetProperty("righe")[0][0];
        Assert.Equal(["qualifica"], letto.GetProperty("dimensioni").EnumerateArray().Select(x => x.GetString()));
        var dati = await c.GetJsonAsync($"/api/dashboard/{legacyId}/dati");
        Assert.Equal(1, dati.GetProperty("dati")[0][0].GetProperty("risultato").GetProperty("dimensioniLabel").GetArrayLength());
    }

    [Fact]
    public async Task Salva_AccettaFinoATreRaggruppamenti()
    {
        var c = await App.ClientAsync();
        var tre = new { titolo = "t", viz = "griglia", dimensioni = new[] { "qualifica", "provincia", "ragioneSociale" }, entita = "Azienda", misure = new object[] { new { funzione = "count" } } };
        var id = await Salva(c, "Tre dimensioni", new { righe = new[] { new[] { tre } } });
        var comp = (await c.GetJsonAsync($"/api/dashboard/{id}")).GetProperty("definizione").GetProperty("righe")[0][0];
        Assert.Equal(3, comp.GetProperty("dimensioni").GetArrayLength());
        var quattro = new { titolo = "q", viz = "griglia", dimensioni = new[] { "qualifica", "provincia", "ragioneSociale", "citta" }, entita = "Azienda", misure = new object[] { new { funzione = "count" } } };
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsync("/api/dashboard", new { nome = "Quattro", definizione = new { righe = new[] { new[] { quattro } } } })).StatusCode);
    }

    [Fact]
    public async Task Condivisione_SolaLetturaPerGliAltri_ModificaSoloIlProprietario()
    {
        var owner = await App.ClientAsync();
        var privata = await Salva(owner, "Privata", Definizione([Componente("p")]));
        var condivisa = await Salva(owner, "Condivisa", Definizione([Componente("c")]), condivisa: true);
        var altro = await SecondoUtenteAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await altro.GetAsync($"/api/dashboard/{privata}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await altro.GetAsync($"/api/dashboard/{condivisa}")).StatusCode);
        var elenco = (await altro.GetJsonAsync("/api/dashboard")).EnumerateArray().Select(x => x.GetProperty("id").GetInt32()).ToList();
        Assert.Contains(condivisa, elenco);
        Assert.DoesNotContain(privata, elenco);

        var modifica = await altro.PutAsync($"/api/dashboard/{condivisa}", new { nome = "Hack", condivisa = true, definizione = Definizione([Componente("x")]) });
        Assert.Equal(HttpStatusCode.Forbidden, modifica.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await altro.DeleteAsync($"/api/dashboard/{condivisa}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await altro.DeleteAsync($"/api/dashboard/{privata}")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await owner.DeleteAsync($"/api/dashboard/{condivisa}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync($"/api/dashboard/{condivisa}")).StatusCode);
    }

    [Fact]
    public async Task Dati_TornaIlRisultatoDiOgniComponente()
    {
        var c = await App.ClientAsync();
        await c.CreaAziendaAsync($"Dati {Guid.NewGuid():N}"); // con zero righe un GROUP BY non darebbe gruppi
        var id = await Salva(c, "Con dati", Definizione([Componente("Totale"), Componente("Per qualifica", "barre", "qualifica")], [Componente("Altro")]));
        var r = await c.GetJsonAsync($"/api/dashboard/{id}/dati");
        var dati = r.GetProperty("dati");
        Assert.Equal(2, dati.GetArrayLength());
        Assert.Equal(2, dati[0].GetArrayLength());
        Assert.Equal(1, dati[0][0].GetProperty("risultato").GetProperty("righe").GetArrayLength()); // senza dimensione: una riga di KPI
        Assert.True(dati[0][1].GetProperty("risultato").GetProperty("righe").GetArrayLength() >= 1);
        Assert.Equal(JsonValueKind.Null, dati[0][0].GetProperty("errore").ValueKind);
    }

    [Fact]
    public async Task Home_ScegliDashboardOComponenteEPoiTornaAllaHomeOriginale()
    {
        var c = await App.ClientAsync();
        // Senza una scelta la home resta il cruscotto.
        Assert.True((await c.GetJsonAsync("/api/dashboard/home")).GetProperty("predefinita").GetBoolean());

        var id = await Salva(c, "In home", Definizione([Componente("Uno"), Componente("Due")]));
        var componenti = (await c.GetJsonAsync($"/api/dashboard/{id}")).GetProperty("definizione").GetProperty("righe")[0];
        var idDue = componenti[1].GetProperty("id").GetString();

        await ApiClient.Ok(await c.PutAsync("/api/dashboard/home", new { dashboardId = id }));
        var intera = await c.GetJsonAsync("/api/dashboard/home");
        Assert.False(intera.GetProperty("predefinita").GetBoolean());
        Assert.Equal(2, intera.GetProperty("dati")[0].GetArrayLength());

        // Un solo componente: la home mostra solo quello.
        await ApiClient.Ok(await c.PutAsync("/api/dashboard/home", new { dashboardId = id, componenteId = idDue }));
        var solo = await c.GetJsonAsync("/api/dashboard/home");
        Assert.Equal(1, solo.GetProperty("dati")[0].GetArrayLength());
        Assert.Equal("Due", solo.GetProperty("dati")[0][0].GetProperty("componente").GetProperty("titolo").GetString());

        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsync("/api/dashboard/home", new { dashboardId = id, componenteId = "inesistente" })).StatusCode);

        // Eliminata la dashboard, la home torna al cruscotto da sola.
        await ApiClient.Ok(await c.DeleteAsync($"/api/dashboard/{id}"));
        Assert.True((await c.GetJsonAsync("/api/dashboard/home")).GetProperty("predefinita").GetBoolean());

        // Si può anche tornare esplicitamente al cruscotto.
        var id2 = await Salva(c, "Altra", Definizione([Componente("x")]));
        await ApiClient.Ok(await c.PutAsync("/api/dashboard/home", new { dashboardId = id2 }));
        await ApiClient.Ok(await c.PutAsync("/api/dashboard/home", new { dashboardId = (int?)null }));
        Assert.True((await c.GetJsonAsync("/api/dashboard/home")).GetProperty("predefinita").GetBoolean());
    }

    [Fact]
    public async Task Home_UnaDashboardCondivisaPuoEssereLaHomeDiUnAltroUtente()
    {
        var owner = await App.ClientAsync();
        var id = await Salva(owner, "Per tutti", Definizione([Componente("x")]), condivisa: true);
        var altro = await SecondoUtenteAsync();

        await ApiClient.Ok(await altro.PutAsync("/api/dashboard/home", new { dashboardId = id }));
        Assert.False((await altro.GetJsonAsync("/api/dashboard/home")).GetProperty("predefinita").GetBoolean());
        // La preferenza è per utente: quella dell'owner non cambia.
        Assert.True((await owner.GetJsonAsync("/api/dashboard/home")).GetProperty("predefinita").GetBoolean());

        // Se l'owner smette di condividerla, l'altro utente torna al cruscotto.
        await owner.PutJsonAsync($"/api/dashboard/{id}", new { nome = "Per tutti", condivisa = false, definizione = Definizione([Componente("x")]) });
        Assert.True((await altro.GetJsonAsync("/api/dashboard/home")).GetProperty("predefinita").GetBoolean());
    }

    [Fact]
    public async Task LaHomeOriginale_ÈUnaDashboardDiSistemaInSolaLettura()
    {
        var c = await App.ClientAsync();
        var elenco = (await c.GetJsonAsync("/api/dashboard")).EnumerateArray().ToList();
        Assert.True(elenco[0].GetProperty("sistema").GetBoolean()); // sempre il primo
        Assert.Equal(0, elenco[0].GetProperty("id").GetInt32());

        var d = await c.GetJsonAsync("/api/dashboard/0/dati");
        Assert.True(d.GetProperty("dashboard").GetProperty("sistema").GetBoolean());
        var widget = d.GetProperty("dashboard").GetProperty("definizione").GetProperty("righe").EnumerateArray()
            .SelectMany(r => r.EnumerateArray()).Select(x => x.GetProperty("widget").GetString()).ToList();
        Assert.Equal(["kpi", "qualifiche", "attivita", "import"], widget);

        var corpo = new { nome = "x", condivisa = false, definizione = Definizione([Componente("x")]) };
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PutAsync("/api/dashboard/0", corpo)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.DeleteAsync("/api/dashboard/0")).StatusCode);
    }

    [Fact]
    public async Task ClonaLaHomeOriginale_DaUnaCopiaPersonaleModificabileESostituibileInHome()
    {
        var c = await App.ClientAsync();
        var copia = await c.PostJsonAsync("/api/dashboard/0/clona", new { });
        var id = copia.GetProperty("id").GetInt32();
        Assert.True(id > 0);
        Assert.False(copia.GetProperty("sistema").GetBoolean());
        Assert.False(copia.GetProperty("condivisa").GetBoolean());
        Assert.Equal("Home (copia)", copia.GetProperty("nome").GetString());

        // La copia si modifica: tolgo un componente predefinito e aggiungo un'aggregazione.
        var righe = copia.GetProperty("definizione").GetProperty("righe").EnumerateArray()
            .Select(r => r.EnumerateArray().Where(x => x.GetProperty("widget").GetString() != "import").Cast<object>().ToArray())
            .Where(r => r.Length > 0).Append([Componente("Aziende per qualifica", "barre", "qualifica")]).ToArray();
        await c.PutJsonAsync($"/api/dashboard/{id}", new { nome = "Mio cruscotto", condivisa = false, definizione = Definizione(righe) });

        // Sostituisce la Home originale…
        await ApiClient.Ok(await c.PutAsync("/api/dashboard/home", new { dashboardId = id }));
        var home = await c.GetJsonAsync("/api/dashboard/home");
        Assert.False(home.GetProperty("predefinita").GetBoolean());
        Assert.Equal("Mio cruscotto", home.GetProperty("dashboard").GetProperty("nome").GetString());

        // …e l'originale resta sempre disponibile (anche scegliendolo di nuovo come home).
        await ApiClient.Ok(await c.PutAsync("/api/dashboard/home", new { dashboardId = 0 }));
        var originale = await c.GetJsonAsync("/api/dashboard/home");
        Assert.True(originale.GetProperty("predefinita").GetBoolean());
        Assert.True(originale.GetProperty("dashboard").GetProperty("sistema").GetBoolean());
        Assert.Equal(4, originale.GetProperty("dati").EnumerateArray().SelectMany(r => r.EnumerateArray()).Count());
    }

    [Fact]
    public async Task UnComponentePredefinitoNonValido_ÈRifiutato()
    {
        var c = await App.ClientAsync();
        var r = await c.PostAsync("/api/dashboard", new { nome = "x", condivisa = false, definizione = Definizione([new { widget = "inesistente" }]) });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [GeneratedRegex(@"http://test\.local/app/reset-password\S+")] private static partial Regex LinkRegex();
}
