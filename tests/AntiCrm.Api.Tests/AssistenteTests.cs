using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AntiCrm.Api.Features.Assistente;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

/// <summary>App di test con un planner scriptato: il test decide cosa "propone" il modello.</summary>
public sealed class AssistentePlannerApp : TestApp
{
    public PianificatoreFinto Planner { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(s => s.AddScoped<IAssistentePlanner>(_ => Planner));
    }
}

public sealed class PianificatoreFinto : IAssistentePlanner
{
    public PianoAssistente Prossimo { get; set; } = new("fuori_ambito", "", null);

    /// <summary>Quanti messaggi di storia ha ricevuto l'ultima chiamata: serve a verificare il limite.</summary>
    public int UltimaStoria { get; private set; }

    /// <summary>Catalogo ricevuto dall'ultima chiamata: quello che il modello può vedere.</summary>
    public string UltimoCatalogo { get; private set; } = "";

    /// <summary>Simula un provider che non risponde: il planner attende fino all'annullamento.</summary>
    public bool NonRisponde { get; set; }
    public TaskCompletionSource? Entrato { get; set; }
    public TaskCompletionSource? Sblocco { get; set; }

    public async Task<PianoAssistente> PianificaAsync(string richiesta, string contesto,
        IReadOnlyList<(string Ruolo, string Testo)> storia, string catalogo, CancellationToken ct)
    {
        UltimaStoria = storia.Count;
        UltimoCatalogo = catalogo;
        if (NonRisponde) await Task.Delay(Timeout.Infinite, ct);
        return Prossimo;
    }

    public Task<bool> DisponibileAsync(CancellationToken ct) => Task.FromResult(true);

    /// <summary>Risposte in sequenza, una per chiamata al modello: simula un modello che consulta i metadati e poi risponde.</summary>
    public Queue<PianoAssistente> Sequenza { get; } = new();

    /// <summary>Risultati degli strumenti ricevuti a ogni chiamata (null alla prima): è tutto ciò che il modello vede dei metadati.</summary>
    public List<string?> RisultatiRicevuti { get; } = [];

    public async Task<PianoAssistente> PianificaConStrumentiAsync(string richiesta, string contesto,
        IReadOnlyList<(string Ruolo, string Testo)> storia, string catalogo, string? risultatiStrumenti, CancellationToken ct)
    {
        RisultatiRicevuti.Add(risultatiStrumenti);
        if (Sblocco is not null)
        {
            Entrato?.TrySetResult();
            await Sblocco.Task.WaitAsync(ct);
        }
        if (Sequenza.Count > 0) return Sequenza.Dequeue();
        return await PianificaAsync(richiesta, contesto, storia, catalogo, ct);
    }
}

public class AssistentePlannerParsingTests
{
    [Fact]
    public void PayloadComeOggettoOStringa_VienePassatoAlloStessoMotore()
    {
        const string payload = """{"entita":"azienda","filtri":[]}""";
        var oggetto = AssistentePlanner.LeggiPiano("""{"ambito":"conteggio","risposta":"Ecco","payload":{"entita":"azienda","filtri":[]}}""");
        var stringa = AssistentePlanner.LeggiPiano("""{"ambito":"conteggio","risposta":"Ecco","payload":"{\"entita\":\"azienda\",\"filtri\":[]}"}""");

        Assert.Equal(new PianoAssistente("conteggio", "Ecco", payload), oggetto);
        Assert.Equal(oggetto, stringa);
    }

    [Fact]
    public void PayloadNulloOMancante_RestaNullo()
    {
        Assert.Null(AssistentePlanner.LeggiPiano("""{"ambito":"consulenza","risposta":"Ecco","payload":null}""").Payload);
        Assert.Null(AssistentePlanner.LeggiPiano("""{"Ambito":"consulenza","Risposta":"Ecco"}""").Payload);
    }

    [Fact]
    public void LogDelProvider_OscuraEmailEChiavi_EAccorcia()
    {
        var testo = "Incorrect API key provided: sk-proj-abcdef123456. Scrivi a mario.rossi@example.com\nBearer abc.def " + new string('x', 50);
        var log = AntiCrm.Enrichment.Company.OscuraLog.Estratto(testo);
        Assert.DoesNotContain("mario.rossi", log);
        Assert.DoesNotContain("sk-proj", log);
        Assert.DoesNotContain("abc.def", log);
        Assert.DoesNotContain('\n', log);
        Assert.Contains("Incorrect API key provided", log);
        Assert.True(AntiCrm.Enrichment.Company.OscuraLog.Estratto(new string('a', 5_000) + " fine").Length <= 2_001);
    }

    [Fact]
    public void RispostaSenzaAmbito_ConUnTesto_DiventaConsulenza()
    {
        var piano = AssistentePlanner.LeggiPiano("""{"risposta":"Non ho capito, puoi precisare?"}""");
        Assert.Equal("consulenza", piano.Ambito);
        Assert.Null(piano.Payload);
        Assert.Throws<JsonException>(() => AssistentePlanner.LeggiPiano("""{"altro":"x"}"""));
    }

    [Theory]
    [InlineData("""{"ambito":"conteggio","risposta":"Ecco","payload":[]}""")]
    [InlineData("""{"ambito":"conteggio","risposta":"Ecco","payload":42}""")]
    public void PayloadDiAltroTipo_VieneRifiutato(string risposta)
    {
        Assert.Throws<JsonException>(() => AssistentePlanner.LeggiPiano(risposta));
    }
}

public class AssistenteTests(AssistentePlannerApp app) : IClassFixture<AssistentePlannerApp>
{
    private readonly AssistentePlannerApp _app = app;

    private static string Unico() => Guid.NewGuid().ToString("N")[..8];

    private static async Task<int> NuovaConversazioneAsync(ApiClient c) =>
        (await c.PostJsonAsync("/api/assistente/conversazioni", new { titolo = "Prova" })).GetProperty("id").GetInt32();

    private static Task<HttpResponseMessage> InviaAsync(ApiClient c, int conversazione, string testo) =>
        c.PostAsync($"/api/assistente/conversazioni/{conversazione}/messaggi", new { testo, contesto = (object?)null });

    [Fact]
    public async Task DomandaSuiContattiConUnaPersona_CercaLaSchedaAncheSeIlPlannerProponeUnReport()
    {
        var c = await _app.ClientAsync();
        var conversazione = await NuovaConversazioneAsync(c);
        var aziendaId = await c.CreaAziendaAsync($"Ricerca {Unico()}");
        var email = $"michele.{Unico()}@example.test";
        var contattoId = await c.CreaContattoAsync(aziendaId, "Mario Rossi", new() { ["email"] = email });
        _app.Planner.Prossimo = new PianoAssistente("report", "Crea il report privato «Conteggio email escluse per contatto»", "{}");
        var attivitaOggetto = (await c.GetJsonAsync("/api/oggetti")).EnumerateArray()
            .Single(o => o.GetProperty("name").GetString() == "attivita").GetProperty("id").GetInt32();
        var relazione = (await c.GetJsonAsync("/api/relazioni/schema?tipo=oggetto&oggettoId=" + attivitaOggetto)).EnumerateArray()
            .Single(d => d.GetProperty("name").GetString() == "contatto").GetProperty("id").GetInt32();
        var attivitaId = (await c.PostJsonAsync($"/api/oggetti/{attivitaOggetto}/records", new
        {
            campi = new { name = "Email di presentazione", tipo = "Email", stato = "Inviata" },
            relazioni = new Dictionary<int, int?> { [relazione] = contattoId },
        })).GetProperty("id").GetInt32();

        var risposta = await InviaAsync(c, conversazione, "quante volte ho contattato Mario Rossi?");

        await ApiClient.Ok(risposta);
        var json = await risposta.Content.ReadFromJsonAsync<JsonElement>(TestApp.Json);
        Assert.Equal(JsonValueKind.Null, json.GetProperty("azione").ValueKind);
        Assert.DoesNotContain("email escluse", json.GetProperty("messaggio").GetProperty("contenuto").GetString());
        Assert.Contains("1 attività", json.GetProperty("messaggio").GetProperty("contenuto").GetString());
        var dati = json.GetProperty("dati");
        Assert.Equal("analisi", dati.GetProperty("entita").GetString());
        Assert.Equal(1, dati.GetProperty("total").GetInt64());
        Assert.Equal("Email di presentazione", dati.GetProperty("rows")[0].GetProperty("Name").GetString());
        var link = dati.GetProperty("links")[0].GetProperty("Name");
        Assert.Equal("Oggetto", link.GetProperty("tipo").GetString());
        Assert.Equal(attivitaId, link.GetProperty("id").GetInt32());
        Assert.Equal("attivita", link.GetProperty("oggetto").GetString());
    }

    [Fact]
    public async Task PlannerCheNonRisponde_ChiudeLaRichiestaConErroreEntroIlLimite()
    {
        var c = await _app.ClientAsync();
        var conversazione = await NuovaConversazioneAsync(c);
        _app.Planner.NonRisponde = true;
        AssistenteService.TimeoutPlanner = TimeSpan.FromSeconds(1);
        try
        {
            var r = await InviaAsync(c, conversazione, "chiedi qualcosa");
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
            Assert.Contains("non ha risposto in tempo", await r.Content.ReadAsStringAsync());
            var storico = await c.GetJsonAsync($"/api/assistente/conversazioni/{conversazione}");
            Assert.Equal("assistente", storico.GetProperty("messaggi").EnumerateArray().Last().GetProperty("ruolo").GetString());
            Assert.Contains("non ha risposto in tempo", storico.GetProperty("messaggi").EnumerateArray().Last().GetProperty("contenuto").GetString());
        }
        finally
        {
            _app.Planner.NonRisponde = false;
            AssistenteService.TimeoutPlanner = TimeSpan.FromSeconds(90);
        }
    }

    [Fact]
    public async Task ChiusuraDellaPagina_NonInterrompeLaRisposta_E_LaLasciaNelloStorico()
    {
        var c = await _app.ClientAsync();
        var conversazione = await NuovaConversazioneAsync(c);
        var entrato = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sblocco = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _app.Planner.Entrato = entrato;
        _app.Planner.Sblocco = sblocco;
        _app.Planner.Prossimo = new PianoAssistente("consulenza", "Elaborazione completata", null);
        using var chiusuraPagina = new CancellationTokenSource();
        try
        {
            var richiesta = c.Http.PostAsJsonAsync($"/api/assistente/conversazioni/{conversazione}/messaggi",
                new { testo = "mostrami i jobs attivi", contesto = (object?)null }, TestApp.Json, chiusuraPagina.Token);
            await entrato.Task.WaitAsync(TimeSpan.FromSeconds(10));
            chiusuraPagina.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await richiesta);
            sblocco.SetResult();

            for (var i = 0; i < 100; i++)
            {
                var storico = await c.GetJsonAsync($"/api/assistente/conversazioni/{conversazione}");
                if (storico.GetProperty("messaggi").EnumerateArray().Any(m =>
                    m.GetProperty("ruolo").GetString() == "assistente" &&
                    m.GetProperty("contenuto").GetString() == "Elaborazione completata")) return;
                await Task.Delay(50);
            }
            Assert.Fail("La risposta non è stata salvata dopo la chiusura della richiesta HTTP");
        }
        finally
        {
            sblocco.TrySetResult();
            _app.Planner.Entrato = null;
            _app.Planner.Sblocco = null;
        }
    }

    [Fact]
    public async Task MessaggioUtenteSenzaRisposta_NonBloccaLaConversazione()
    {
        var c = await _app.ClientAsync();
        var conversazione = await NuovaConversazioneAsync(c);
        // Richiesta di una versione precedente o interrotta da un riavvio: resta il messaggio utente senza risposta.
        using (var scope = _app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AntiCrm.Api.Data.AppDbContext>();
            db.MessaggiAssistente.Add(new AntiCrm.Api.Domain.MessaggioAssistente
            {
                ConversazioneAssistenteId = conversazione, Ruolo = "utente", Contenuto = "richiesta orfana",
            });
            await db.SaveChangesAsync();
        }
        Assert.False((await c.GetJsonAsync($"/api/assistente/conversazioni/{conversazione}")).GetProperty("inElaborazione").GetBoolean());

        var entrato = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sblocco = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _app.Planner.Entrato = entrato;
        _app.Planner.Sblocco = sblocco;
        _app.Planner.Prossimo = new PianoAssistente("consulenza", "Fatto", null);
        try
        {
            var richiesta = InviaAsync(c, conversazione, "nuova richiesta");
            await entrato.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True((await c.GetJsonAsync($"/api/assistente/conversazioni/{conversazione}")).GetProperty("inElaborazione").GetBoolean());
            Assert.Equal(HttpStatusCode.Conflict, (await InviaAsync(c, conversazione, "doppia")).StatusCode);
            sblocco.SetResult();
            await ApiClient.Ok(await richiesta);
            Assert.False((await c.GetJsonAsync($"/api/assistente/conversazioni/{conversazione}")).GetProperty("inElaborazione").GetBoolean());
        }
        finally
        {
            sblocco.TrySetResult();
            _app.Planner.Entrato = null;
            _app.Planner.Sblocco = null;
        }
    }

    private async Task<JsonElement> ScrivIAsync(ApiClient c, string testo)
    {
        var conversazione = await NuovaConversazioneAsync(c);
        var r = await InviaAsync(c, conversazione, testo);
        await ApiClient.Ok(r);
        return await r.Content.ReadFromJsonAsync<JsonElement>(TestApp.Json);
    }

    [Fact]
    public async Task Metadati_ElencaIValoriDiUnaLista_EIlModelloLiVedeNellaChiamataSuccessiva()
    {
        var c = await _app.ClientAsync();
        _app.Planner.Sequenza.Clear();
        _app.Planner.RisultatiRicevuti.Clear();
        _app.Planner.Sequenza.Enqueue(new PianoAssistente("metadati", "", JsonSerializer.Serialize(new { entita = "azienda", campo = "qualifica" })));
        _app.Planner.Sequenza.Enqueue(new PianoAssistente("consulenza", "La qualifica ammette i valori elencati.", null));

        var r = await ScrivIAsync(c, "quali valori ha la qualifica?");

        // Prima chiamata senza risultati, seconda con i valori della lista: il modello li usa per rispondere.
        Assert.Equal(2, _app.Planner.RisultatiRicevuti.Count);
        Assert.Null(_app.Planner.RisultatiRicevuti[0]);
        Assert.Contains("Da valutare", _app.Planner.RisultatiRicevuti[1]);
        // L'utente vede la tabella dei valori.
        var dati = r.GetProperty("dati");
        Assert.Equal("metadati:azienda.qualifica", dati.GetProperty("entita").GetString());
        Assert.Contains(dati.GetProperty("rows").EnumerateArray(), x => x.GetProperty("valore").GetString() == "Da valutare");
        Assert.Equal("La qualifica ammette i valori elencati.", r.GetProperty("messaggio").GetProperty("contenuto").GetString());
    }

    [Fact]
    public async Task Metadati_ElencaICampiConTipoEOperatori_ESegnalaICampiAValori()
    {
        var c = await _app.ClientAsync();
        _app.Planner.Sequenza.Clear();
        _app.Planner.Sequenza.Enqueue(new PianoAssistente("metadati", "", JsonSerializer.Serialize(new { entita = "contatto" })));
        _app.Planner.Sequenza.Enqueue(new PianoAssistente("consulenza", "Ecco i campi.", null));

        var r = await ScrivIAsync(c, "che campi ha un contatto?");

        var righe = r.GetProperty("dati").GetProperty("rows").EnumerateArray().ToList();
        var email = righe.Single(x => x.GetProperty("chiave").GetString() == "email");
        Assert.Contains("contains", email.GetProperty("operatori").GetString());
        Assert.Contains("email", _app.Planner.RisultatiRicevuti.Last());
    }

    [Fact]
    public async Task Metadati_ChiaveInesistente_TornaAlModelloComeErroreECosiPuoCorreggersi()
    {
        var c = await _app.ClientAsync();
        _app.Planner.Sequenza.Clear();
        _app.Planner.RisultatiRicevuti.Clear();
        _app.Planner.Sequenza.Enqueue(new PianoAssistente("metadati", "", JsonSerializer.Serialize(new { entita = "azienda", campo = "campoCheNonEsiste" })));
        _app.Planner.Sequenza.Enqueue(new PianoAssistente("consulenza", "Quel campo non esiste.", null));

        var r = await ScrivIAsync(c, "valori di un campo inventato");

        Assert.Contains("Errore", _app.Planner.RisultatiRicevuti[1]);
        Assert.Equal(JsonValueKind.Null, r.GetProperty("dati").ValueKind);
    }

    [Fact]
    public async Task Metadati_LoSpegnimentoDelCiclo_ChiudeDopoIPassaggiMassimi()
    {
        var c = await _app.ClientAsync();
        _app.Planner.Sequenza.Clear();
        _app.Planner.RisultatiRicevuti.Clear();
        for (var i = 0; i < 10; i++)
            _app.Planner.Sequenza.Enqueue(new PianoAssistente("metadati", "", JsonSerializer.Serialize(new { entita = "azienda" })));

        var r = await ScrivIAsync(c, "ciclo infinito");

        // Una chiamata iniziale più al massimo MaxPassiStrumenti consultazioni: poi si chiude senza altre chiamate al modello.
        Assert.Equal(AssistenteService.MaxPassiStrumenti + 1, _app.Planner.RisultatiRicevuti.Count);
        Assert.Equal("Ecco i metadati richiesti.", r.GetProperty("messaggio").GetProperty("contenuto").GetString());
        _app.Planner.Sequenza.Clear();
    }

    [Fact]
    public async Task Metadati_GliOggettiCustom_SiElencanoConLeRelazioni()
    {
        var c = await _app.ClientAsync();
        var codice = $"og{Unico()}";
        await c.PostJsonAsync("/api/admin/oggetti", new { name = codice, nome = "Progetto", plurale = "Progetti", attivo = true });
        _app.Planner.Sequenza.Clear();
        _app.Planner.Sequenza.Enqueue(new PianoAssistente("metadati", "", JsonSerializer.Serialize(new { entita = "oggetti" })));
        _app.Planner.Sequenza.Enqueue(new PianoAssistente("consulenza", "Ecco gli oggetti.", null));

        var r = await ScrivIAsync(c, "che oggetti ho?");

        Assert.Contains(r.GetProperty("dati").GetProperty("rows").EnumerateArray(), x =>
            x.GetProperty("oggetto").GetString() == codice && x.GetProperty("id").GetInt32() > 0);
        Assert.Contains("id | codice", _app.Planner.RisultatiRicevuti.Last()!);
    }

    [Fact]
    public async Task Analisi_InterrogaIDatiConUnaDefinizioneDiReport_SenzaSalvareNulla()
    {
        var c = await _app.ClientAsync();
        var marker = Unico();
        await c.CreaAziendaAsync($"Analisi {marker} Alfa");
        await c.CreaAziendaAsync($"Analisi {marker} Beta");
        var definizione = new
        {
            radice = new { tipo = "azienda", oggettoId = (int?)null },
            join = Array.Empty<object>(),
            colonne = new[] { new { istanza = "radice", campo = "ragioneSociale" } },
            filtri = new[] { new { istanza = "radice", campo = "ragioneSociale", op = "contains", valore = marker } },
            ordinamento = new[] { new { istanza = "radice", campo = "ragioneSociale", desc = false } },
        };
        _app.Planner.Sequenza.Clear();
        _app.Planner.Sequenza.Enqueue(new PianoAssistente("analisi", "Elenco delle aziende trovate.", JsonSerializer.Serialize(new { definizione })));
        var prima = _app.WithDb(db => db.ReportSalvati.Count());

        var r = await ScrivIAsync(c, "elenca le aziende " + marker);

        var dati = r.GetProperty("dati");
        Assert.Equal("analisi", dati.GetProperty("entita").GetString());
        Assert.Equal(2, dati.GetProperty("total").GetInt64());
        Assert.Equal($"Analisi {marker} Alfa", dati.GetProperty("rows")[0].GetProperty("Ragione sociale").GetString());
        var link = dati.GetProperty("links")[0].GetProperty("Ragione sociale");
        Assert.Equal("Azienda", link.GetProperty("tipo").GetString());
        Assert.True(link.GetProperty("id").GetInt64() > 0);
        Assert.Equal(JsonValueKind.Null, r.GetProperty("azione").ValueKind);
        Assert.Equal(prima, _app.WithDb(db => db.ReportSalvati.Count()));
        // I dati non tornano al modello: nessuna chiamata successiva con risultati.
        Assert.DoesNotContain(_app.Planner.RisultatiRicevuti.TakeLast(1), x => x is not null && x.Contains(marker));
    }

    [Fact]
    public async Task Vista_LaProposta_ESempreUnaVistaPrivata_EAllaConfermaSiCrea()
    {
        var c = await _app.ClientAsync();
        var nome = $"Vista AI {Unico()}";
        var piano = new
        {
            entita = "azienda", nome,
            definizione = new
            {
                filters = new[] { new { field = "ragioneSociale", op = "contains", value = "srl" } },
                sort = new[] { new { field = "ragioneSociale", desc = false } },
                columns = new[] { "ragioneSociale", "citta" },
            },
        };
        _app.Planner.Sequenza.Clear();
        _app.Planner.Sequenza.Enqueue(new PianoAssistente("vista", "Ecco la vista.", JsonSerializer.Serialize(piano)));

        var r = await ScrivIAsync(c, "crea una vista delle srl");

        var azione = r.GetProperty("azione");
        Assert.Equal("vista", azione.GetProperty("tipo").GetString());
        Assert.False(_app.WithDb(db => db.Viste.Any(v => v.Nome == nome)), "nulla si crea prima della conferma");
        await ApiClient.Ok(await c.PostAsync($"/api/assistente/azioni/{azione.GetProperty("id").GetInt32()}/conferma", new { }));

        var vista = _app.WithDb(db => db.Viste.Single(v => v.Nome == nome));
        Assert.False(vista.Condivisa);
        Assert.Equal(AntiCrm.Api.Domain.EntitaTipo.Azienda, vista.Entita);
        var elenco = await c.GetJsonAsync("/api/viste?entita=Azienda");
        Assert.Contains(elenco.EnumerateArray(), x => x.GetProperty("nome").GetString() == nome);
    }

    [Fact]
    public async Task Vista_ConUnaColonnaFuoriCatalogo_VieneRifiutata()
    {
        var c = await _app.ClientAsync();
        var nome = $"Vista errata {Unico()}";
        _app.Planner.Sequenza.Clear();
        // Il modello riceve l'errore e può correggersi: qui ripropone sempre la stessa colonna inventata.
        for (var i = 0; i <= AssistenteService.MaxCorrezioni; i++)
            _app.Planner.Sequenza.Enqueue(new PianoAssistente("vista", "Ecco.", JsonSerializer.Serialize(
                new { entita = "azienda", nome, definizione = new { columns = new[] { "colonnaInventata" } } })));
        var conversazione = await NuovaConversazioneAsync(c);

        var r = await InviaAsync(c, conversazione, "crea una vista");

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.False(_app.WithDb(db => db.AzioniAssistente.Any(x => x.Payload.Contains(nome))));
    }

    [Fact]
    public async Task Vista_SuUnOggettoCustom_SiCreaSuLOggetto()
    {
        var c = await _app.ClientAsync();
        var codice = $"ogv{Unico()}";
        await c.PostJsonAsync("/api/admin/oggetti", new { name = codice, nome = "Pratica", plurale = "Pratiche", attivo = true });
        var nome = $"Vista oggetto {Unico()}";
        _app.Planner.Sequenza.Clear();
        _app.Planner.Sequenza.Enqueue(new PianoAssistente("vista", "Ecco.", JsonSerializer.Serialize(
            new { entita = "oggetto", oggetto = codice, nome, definizione = new { filters = Array.Empty<object>() } })));

        var r = await ScrivIAsync(c, "crea una vista per le pratiche");
        await ApiClient.Ok(await c.PostAsync($"/api/assistente/azioni/{r.GetProperty("azione").GetProperty("id").GetInt32()}/conferma", new { }));

        Assert.Equal(1, _app.WithDb(db => db.VisteOggetto.Count(v => v.Nome == nome && !v.Condivisa)));
    }

    [Fact]
    public async Task Consulenza_RispondeAParole_EToglieIBlocchiDiCodice()
    {
        var c = await _app.ClientAsync();
        _app.Planner.Sequenza.Clear();
        _app.Planner.Sequenza.Enqueue(new PianoAssistente("consulenza",
            "Crea un campo calcolato in Setup.\n```sql\nSELECT * FROM Aziende\n```\nPoi aggiungilo a una vista.", null));

        var r = await ScrivIAsync(c, "come ottengo le aziende senza sito?");

        var testo = r.GetProperty("messaggio").GetProperty("contenuto").GetString()!;
        Assert.Contains("campo calcolato", testo);
        Assert.DoesNotContain("SELECT", testo);
        Assert.DoesNotContain("```", testo);
        Assert.Equal(JsonValueKind.Null, r.GetProperty("azione").ValueKind);
    }

    [Fact]
    public async Task RichiestaFuoriAmbito_RispondeSenzaCreareProposte()
    {
        var c = await _app.ClientAsync();
        var conversazione = await NuovaConversazioneAsync(c);
        _app.Planner.Prossimo = new PianoAssistente("fuori_ambito", "ignorata", null);

        var r = await c.PostJsonAsync($"/api/assistente/conversazioni/{conversazione}/messaggi",
            new { testo = "scrivi una poesia", contesto = (object?)null });

        Assert.Equal(JsonValueKind.Null, r.GetProperty("azione").ValueKind);
        Assert.Contains("soltanto", r.GetProperty("messaggio").GetProperty("contenuto").GetString());
    }

    [Fact]
    public async Task Email_VersoIndirizzoNonPresenteInAntiCrm_VieneRifiutata()
    {
        var c = await _app.ClientAsync();
        var conversazione = await NuovaConversazioneAsync(c);
        var indirizzo = $"esterno.{Unico()}@esempio.test";
        _app.Planner.Prossimo = new PianoAssistente("email", "Ecco la bozza", JsonSerializer.Serialize(
            new { a = indirizzo, oggetto = "Ciao", body = "<p>Ciao</p>" }));

        var r = await InviaAsync(c, conversazione, "scrivi a questo indirizzo");

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.False(_app.WithDb(db => db.AzioniAssistente.Any(x => x.Tipo == "email" && x.Payload.Contains(indirizzo))));
    }

    [Fact]
    public async Task ConfermeContemporanee_EseguonoLaPropostaUnaSolaVolta()
    {
        var c = await _app.ClientAsync();
        var conversazione = await NuovaConversazioneAsync(c);
        var nome = $"Report prova {Unico()}";
        var definizione = new
        {
            radice = new { tipo = "azienda", oggettoId = (int?)null },
            join = Array.Empty<object>(),
            colonne = new[] { new { istanza = "radice", campo = "ragioneSociale" } },
            filtri = Array.Empty<object>(),
            ordinamento = Array.Empty<object>(),
        };
        _app.Planner.Prossimo = new PianoAssistente("report", "Ecco la proposta",
            JsonSerializer.Serialize(new { nome, condiviso = false, definizione }));
        var risposta = await InviaAsync(c, conversazione, "crea un report");
        await ApiClient.Ok(risposta);
        var proposta = await risposta.Content.ReadFromJsonAsync<JsonElement>(TestApp.Json);
        var azioneId = proposta.GetProperty("azione").GetProperty("id").GetInt32();

        var risposte = await Task.WhenAll(
            c.PostAsync($"/api/assistente/azioni/{azioneId}/conferma", new { }),
            c.PostAsync($"/api/assistente/azioni/{azioneId}/conferma", new { }));

        Assert.Equal(1, risposte.Count(x => x.StatusCode == HttpStatusCode.OK));
        Assert.Equal(1, _app.WithDb(db => db.ReportSalvati.Count(x => x.Nome == nome)));
    }

    /// <summary>Classifica delle aziende per provincia: l'errore tipico del modello è lasciare le colonne con il raggruppamento.</summary>
    private static string ClassificaProvince(string nome, bool conColonne) => JsonSerializer.Serialize(new
    {
        nome,
        condiviso = false,
        definizione = new
        {
            radice = new { tipo = "azienda", oggettoId = (int?)null },
            join = Array.Empty<object>(),
            colonne = conColonne ? new object[] { new { istanza = "radice", campo = "provincia" } } : [],
            filtri = Array.Empty<object>(),
            raggruppamento = new[] { new { istanza = "radice", campo = "provincia" } },
            misure = new[] { new { funzione = "count" } },
            ordinamento = new[] { new { misura = 0, desc = true } },
        },
    });

    [Fact]
    public async Task ReportRifiutatoDalMotore_IlModelloRiceveLErroreECorreggeLaProposta()
    {
        var c = await _app.ClientAsync();
        var conversazione = await NuovaConversazioneAsync(c);
        var nome = $"Aziende per provincia {Unico()}";
        _app.Planner.RisultatiRicevuti.Clear();
        _app.Planner.Sequenza.Enqueue(new PianoAssistente("report", "Ecco la classifica", ClassificaProvince(nome, conColonne: true)));
        _app.Planner.Sequenza.Enqueue(new PianoAssistente("report", "Ecco la classifica", ClassificaProvince(nome, conColonne: false)));

        var risposta = await InviaAsync(c, conversazione, "Crea un report con la classifica delle aziende per provincia");

        await ApiClient.Ok(risposta);
        var corpo = await risposta.Content.ReadFromJsonAsync<JsonElement>(TestApp.Json);
        Assert.Equal("in_attesa", corpo.GetProperty("azione").GetProperty("stato").GetString());
        Assert.Equal(2, _app.Planner.RisultatiRicevuti.Count);
        Assert.Null(_app.Planner.RisultatiRicevuti[0]);
        Assert.Contains("svuota le colonne", _app.Planner.RisultatiRicevuti[1]);
    }

    [Fact]
    public async Task AmbitoInventatoDalModello_RiceveGliAmbitiValidiERiproponeConUnoAmmesso()
    {
        var c = await _app.ClientAsync();
        var conversazione = await NuovaConversazioneAsync(c);
        var nome = $"Classifica {Unico()}";
        _app.Planner.RisultatiRicevuti.Clear();
        // Un endpoint compatibile OpenAI non impone l'enum dello schema: il modello può rispondere «classifica».
        _app.Planner.Sequenza.Enqueue(new PianoAssistente("classifica", "Ecco la classifica", ClassificaProvince(nome, conColonne: false)));
        _app.Planner.Sequenza.Enqueue(new PianoAssistente("report", "Ecco la classifica", ClassificaProvince(nome, conColonne: false)));

        var risposta = await InviaAsync(c, conversazione, "Crea un report con la classifica delle aziende per provincia");

        await ApiClient.Ok(risposta);
        var corpo = await risposta.Content.ReadFromJsonAsync<JsonElement>(TestApp.Json);
        Assert.Equal("in_attesa", corpo.GetProperty("azione").GetProperty("stato").GetString());
        Assert.Contains("«classifica» non esiste", _app.Planner.RisultatiRicevuti[1]);
        Assert.Contains("report", _app.Planner.RisultatiRicevuti[1]);
    }

    [Fact]
    public async Task ReportSempreRifiutato_DopoLeCorrezioniLErroreArrivaAllUtente()
    {
        var c = await _app.ClientAsync();
        var conversazione = await NuovaConversazioneAsync(c);
        var nome = $"Sempre sbagliato {Unico()}";
        _app.Planner.RisultatiRicevuti.Clear();
        for (var i = 0; i <= AssistenteService.MaxCorrezioni; i++)
            _app.Planner.Sequenza.Enqueue(new PianoAssistente("report", "Ecco la classifica", ClassificaProvince(nome, conColonne: true)));

        var risposta = await InviaAsync(c, conversazione, "Crea un report con la classifica delle aziende per provincia");

        Assert.Equal(HttpStatusCode.BadRequest, risposta.StatusCode);
        Assert.Contains("svuota le colonne", await risposta.Content.ReadAsStringAsync());
        Assert.Equal(AssistenteService.MaxCorrezioni + 1, _app.Planner.RisultatiRicevuti.Count);
        Assert.Empty(_app.Planner.Sequenza);
        Assert.Equal(0, _app.WithDb(db => db.AzioniAssistente.Count(x => x.Riepilogo.Contains(nome))));
    }

    [Fact]
    public async Task EmailConfermata_RicontrollaLaContattabilitaPrimaDellInvio()
    {
        var c = await _app.ClientAsync();
        var conversazione = await NuovaConversazioneAsync(c);
        var aziendaId = await c.CreaAziendaAsync($"Revalida {Unico()}");
        var email = $"revalida.{Unico()}@esempio.test";
        var contattoId = await c.CreaContattoAsync(aziendaId, "Rita", new() { ["email"] = email });
        _app.Planner.Prossimo = new PianoAssistente("email", "Ecco la bozza", JsonSerializer.Serialize(
            new { a = email, oggetto = "Ciao", body = "<p>Ciao</p>" }));
        var proposta = await InviaAsync(c, conversazione, "scrivi a Rita");
        await ApiClient.Ok(proposta);
        var azioneId = (await proposta.Content.ReadFromJsonAsync<JsonElement>(TestApp.Json)).GetProperty("azione").GetProperty("id").GetInt32();

        // Tra la proposta e la conferma il contatto esce dai contatti attivi (cancellazione GDPR).
        await ApiClient.Ok(await c.PostAsync($"/api/contatti/{contattoId}/cancella-gdpr", new { }));

        await c.PostAsync($"/api/assistente/azioni/{azioneId}/conferma", new { });
        Assert.NotEqual("eseguita", _app.WithDb(db => db.AzioniAssistente.First(x => x.Id == azioneId).Stato));
    }

    [Fact]
    public async Task Email_ISegnapostoSiRisolvonoColContattoVeroNellaProposta()
    {
        var c = await _app.ClientAsync();
        var conversazione = await NuovaConversazioneAsync(c);
        var aziendaId = await c.CreaAziendaAsync($"Aqua {Unico()}");
        var email = $"franco.{Unico()}@esempio.test";
        await c.CreaContattoAsync(aziendaId, "FRANCO PINARDI", new() { ["email"] = email });
        // Il modello non conosce il nome: se ne inventa uno («Massimiliano») resta nel testo, se usa il segnaposto si compila con il contatto vero.
        _app.Planner.Prossimo = new PianoAssistente("email", "Ecco la bozza", JsonSerializer.Serialize(
            new { a = email, oggetto = "Ciao {{nome}}", body = "<p>Buongiorno {{nome}} {{cognome}}, di {{azienda}}</p>" }));
        var risposta = await InviaAsync(c, conversazione, "scrivi a Franco");
        await ApiClient.Ok(risposta);
        var azione = (await risposta.Content.ReadFromJsonAsync<JsonElement>(TestApp.Json)).GetProperty("azione");
        var payload = _app.WithDb(db => db.AzioniAssistente.First(x => x.Id == azione.GetProperty("id").GetInt32()).Payload);
        Assert.Contains("Buongiorno Franco Pinardi", payload);
        Assert.DoesNotContain("{{", payload);
        Assert.Contains("Franco Pinardi", azione.GetProperty("riepilogo").GetString());
    }

    [Theory]
    [InlineData("<p>Buongiorno Massimiliano,</p><p>Testo</p>")]
    [InlineData("<p>Gentile Dott. Rossi,</p>")]
    [InlineData("<p>Ciao Massimiliano Bianchi,<br>testo</p>")]
    [InlineData("<p>Buongiorno {{nome}} {{titolo}},</p>")]
    public async Task Email_NomeSbagliatoOSegnapostoInventato_NonPreparaNulla(string corpo)
    {
        var c = await _app.ClientAsync();
        var conversazione = await NuovaConversazioneAsync(c);
        var aziendaId = await c.CreaAziendaAsync($"Controllo {Unico()}");
        var email = $"franco.{Unico()}@esempio.test";
        await c.CreaContattoAsync(aziendaId, "Franco Pinardi", new() { ["email"] = email });
        var prima = _app.WithDb(db => db.AzioniAssistente.Count(x => x.Tipo == "email" && x.Payload.Contains(email)));
        _app.Planner.Prossimo = new PianoAssistente("email", "Ecco la bozza", JsonSerializer.Serialize(new { a = email, oggetto = "Ciao", body = corpo }));
        var risposta = await InviaAsync(c, conversazione, "scrivi a Franco");
        Assert.False(risposta.IsSuccessStatusCode);
        Assert.Equal(prima, _app.WithDb(db => db.AzioniAssistente.Count(x => x.Tipo == "email" && x.Payload.Contains(email))));
    }

    [Theory]
    [InlineData("<p>Buongiorno {{nome}},</p>")]
    [InlineData("<p>Buongiorno Franco,</p>")]
    [InlineData("<p>Gentile Dott. Pinardi,</p>")]
    [InlineData("<p>Buongiorno a tutti,</p>")]
    [InlineData("<p>Buongiorno, ti scrivo da Zenitco.</p>")]
    public async Task Email_SalutoCoerente_ProponeLaBozza(string corpo)
    {
        var c = await _app.ClientAsync();
        var conversazione = await NuovaConversazioneAsync(c);
        var aziendaId = await c.CreaAziendaAsync($"Controllo ok {Unico()}");
        var email = $"franco.{Unico()}@esempio.test";
        await c.CreaContattoAsync(aziendaId, "Franco Pinardi", new() { ["email"] = email });
        _app.Planner.Prossimo = new PianoAssistente("email", "Ecco la bozza", JsonSerializer.Serialize(new { a = email, oggetto = "Ciao", body = corpo }));
        await ApiClient.Ok(await InviaAsync(c, conversazione, "scrivi a Franco"));
    }

    private static readonly object FiltroAziendeEscluse = new
    {
        entita = "azienda",
        filtri = new[] { new { campo = "marketingEsclusione", op = "eq", valore = true } },
    };

    private static int ConteggioDa(string risposta) =>
        int.Parse(System.Text.RegularExpressions.Regex.Match(risposta, @"\d+").Value);

    [Fact]
    public async Task ConteggioProvincia_AccettaIlNomeItalianoEUsaLaSiglaSalvata()
    {
        var c = await _app.ClientAsync();
        var conversazione = await NuovaConversazioneAsync(c);
        await c.CreaAziendaAsync($"Provincia {Unico()}", new() { ["provincia"] = "MI" });

        async Task<int> ContaAsync(string provincia)
        {
            _app.Planner.Prossimo = new PianoAssistente("conteggio", "", JsonSerializer.Serialize(new
            {
                entita = "azienda",
                filtri = new[] { new { campo = "provincia", op = "eq", valore = provincia } },
            }));
            var risposta = await InviaAsync(c, conversazione, $"quante aziende in provincia di {provincia}?");
            await ApiClient.Ok(risposta);
            var json = await risposta.Content.ReadFromJsonAsync<JsonElement>(TestApp.Json);
            return ConteggioDa(json.GetProperty("messaggio").GetProperty("contenuto").GetString()!);
        }

        var perSigla = await ContaAsync("MI");
        var perNome = await ContaAsync("Milano");
        Assert.True(perSigla > 0);
        Assert.Equal(perSigla, perNome);
    }

    [Fact]
    public async Task Conteggio_AziendeEscluse_CresceDiUnaDopoUnaEsclusioneBusiness()
    {
        var c = await _app.ClientAsync();
        var conversazione = await NuovaConversazioneAsync(c);
        _app.Planner.Prossimo = new PianoAssistente("conteggio", "ignorata", JsonSerializer.Serialize(FiltroAziendeEscluse));
        var prima = ConteggioDa((await (await InviaAsync(c, conversazione, "conta le aziende escluse")).Content
            .ReadFromJsonAsync<JsonElement>(TestApp.Json)).GetProperty("messaggio").GetProperty("contenuto").GetString()!);

        var piva = Random.Shared.NextInt64(10_000_000_000, 99_999_999_999).ToString();
        await c.CreaAziendaAsync($"Escl {Unico()}", new() { ["partitaIva"] = piva });
        await c.PostJsonAsync("/api/admin/esclusioni-business",
            new { livello = "Azienda", valore = piva, motivo = "Cliente", note = "prova" });

        var risposta = await InviaAsync(c, conversazione, "conta di nuovo");
        await ApiClient.Ok(risposta);
        var testo = (await risposta.Content.ReadFromJsonAsync<JsonElement>(TestApp.Json))
            .GetProperty("messaggio").GetProperty("contenuto").GetString()!;
        Assert.Contains("Esclusione marketing attiva eq sì", testo);
        Assert.Equal(prima + 1, ConteggioDa(testo));
    }

    [Fact]
    public async Task Conteggio_CampoNonFiltrabile_RispondeErroreSenzaDati()
    {
        var c = await _app.ClientAsync();
        var conversazione = await NuovaConversazioneAsync(c);
        _app.Planner.Prossimo = new PianoAssistente("conteggio", "", JsonSerializer.Serialize(new
        {
            entita = "azienda",
            filtri = new[] { new { campo = "chiaveInesistente", op = "eq", valore = "x" } },
        }));

        var r = await InviaAsync(c, conversazione, "conta");

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("Campo non filtrabile", await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task NonSupportato_RispondeConLaSpiegazioneSenzaProposte()
    {
        var c = await _app.ClientAsync();
        var conversazione = await NuovaConversazioneAsync(c);
        _app.Planner.Prossimo = new PianoAssistente("non_supportato", "Non posso ancora calcolare medie.", null);

        var r = await c.PostJsonAsync($"/api/assistente/conversazioni/{conversazione}/messaggi",
            new { testo = "qual è la media del fatturato?", contesto = (object?)null });

        Assert.Equal(JsonValueKind.Null, r.GetProperty("azione").ValueKind);
        Assert.Equal("Non posso ancora calcolare medie.", r.GetProperty("messaggio").GetProperty("contenuto").GetString());
    }
}
