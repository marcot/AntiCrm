using System.Text.Json;

namespace AntiCrm.Api.Tests;

/// <summary>
/// Le impostazioni dell'applicazione (Impostazioni › Applicazione) stanno nel database con le variabili
/// d'ambiente come ripiego: si cambiano dalla UI senza riavviare e la diagnostica ne mostra i dati di connessione.
/// </summary>
public class ImpostazioniApplicativeTests(TestApp app) : ApiTest(app)
{
    [Fact]
    public async Task SenzaConfigurazione_ModelloECookieNonPronti()
    {
        var c = await App.ClientAsync();
        var d = await c.GetJsonAsync("/api/diagnostica");
        Assert.False(d.GetProperty("llm").GetProperty("configurato").GetBoolean());
        Assert.Equal(JsonValueKind.Null, d.GetProperty("llm").GetProperty("modello").ValueKind);
        Assert.Equal(JsonValueKind.Null, d.GetProperty("llm").GetProperty("provider").ValueKind);
        Assert.False(d.GetProperty("linkedin").GetProperty("configurato").GetBoolean());

        // Le prove su richiesta dicono cosa manca, senza errori.
        var linkedin = await c.PostJsonAsync("/api/diagnostica/linkedin", new { });
        Assert.False(linkedin.GetProperty("ok").GetBoolean());
        Assert.Contains("cookie", linkedin.GetProperty("messaggio").GetString()!.ToLowerInvariant());
        var llm = await c.PostJsonAsync("/api/diagnostica/llm", new { });
        Assert.False(llm.GetProperty("ok").GetBoolean());
        Assert.Contains("modello", llm.GetProperty("messaggio").GetString()!.ToLowerInvariant());
    }

    [Fact]
    public async Task ChiaveOpenAi_SalvataMascherata_EIlModelloEDisponibileSubito()
    {
        var c = await App.ClientAsync();
        await ApiClient.Ok(await c.PutAsync("/api/admin/impostazioni", new
        {
            llmProvider = "openai",
            anthropicChiave = (string?)null,
            anthropicModello = (string?)null,
            openAiChiave = "chiave-di-prova-123456",
            openAiBaseUrl = "http://localhost:9/v1",
            openAiModello = "modello-di-prova",
            searxngUrl = "https://searx.example.org",
            resendChiave = (string?)null,
            mittente = (string?)null,
        }));

        // Il valore salvato si mostra solo mascherato, con l'origine.
        var lette = await c.GetJsonAsync("/api/admin/impostazioni");
        Assert.Equal("…123456", lette.GetProperty("openAiChiave").GetString());
        Assert.Equal("modello-di-prova", lette.GetProperty("openAiModello").GetString());
        Assert.Equal("https://searx.example.org", lette.GetProperty("searxngUrl").GetString());
        Assert.Equal("impostazione", lette.GetProperty("origine").GetProperty("llm.openai.chiave").GetString());

        // Il modello è disponibile subito: diagnostica e tipi di arricchimento lo vedono, senza riavviare.
        var d = await c.GetJsonAsync("/api/diagnostica");
        Assert.True(d.GetProperty("llm").GetProperty("configurato").GetBoolean());
        Assert.Equal("OpenAI-compatibile", d.GetProperty("llm").GetProperty("provider").GetString());
        Assert.Equal("modello-di-prova", d.GetProperty("llm").GetProperty("modello").GetString());
        Assert.Equal("http://localhost:9/v1", d.GetProperty("llm").GetProperty("endpoint").GetString());
        Assert.Equal("OpenAI (modello-di-prova)", d.GetProperty("llm").GetProperty("nome").GetString());
        var tipi = await c.GetJsonAsync("/api/arricchimenti/tipi");
        var profilo = tipi.EnumerateArray().Single(t => t.GetProperty("tipo").GetString() == "azienda.profilo");
        Assert.Equal(JsonValueKind.Null, profilo.GetProperty("nonDisponibile").ValueKind);
    }

    [Fact]
    public async Task ProxyPubbliciEmail_SiSalvanoDalleImpostazioniArricchimenti()
    {
        var c = await App.ClientAsync();
        var prima = await c.GetJsonAsync("/api/admin/arricchimenti");
        Assert.False(prima.GetProperty("proxyEmailPubblici").GetBoolean());
        Assert.Equal(4, prima.GetProperty("limiti").GetProperty("workers").GetInt32());
        // Default al primo setup: nessun valore salvato, la UI mostra 20.
        Assert.Equal(20, prima.GetProperty("numeroProxyEmail").GetInt32());
        Assert.Equal(10, prima.GetProperty("minimoProxySpamhaus").GetInt32());

        var rifiutata = await c.PutAsync("/api/admin/arricchimenti", new
        {
            soglie = new Dictionary<string, int?>(),
            limiti = new { workers = 0, smtp = 4, linkedIn = 1, llm = 2, web = 2, linkedInGiornaliero = 400 },
            proxyEmailPubblici = false,
        });
        Assert.False(rifiutata.IsSuccessStatusCode);

        var numeroFuoriRange = await c.PutAsync("/api/admin/arricchimenti", new
        {
            soglie = new Dictionary<string, int?>(),
            limiti = new { workers = 3, smtp = 4, linkedIn = 1, llm = 2, web = 2, linkedInGiornaliero = 400 },
            numeroProxyEmail = 0,
            minimoProxySpamhaus = 2,
        });
        Assert.False(numeroFuoriRange.IsSuccessStatusCode);

        await ApiClient.Ok(await c.PutAsync("/api/admin/arricchimenti", new
        {
            soglie = new Dictionary<string, int?>(),
            limiti = new { workers = 3, smtp = 4, linkedIn = 1, llm = 2, web = 2, linkedInGiornaliero = 400 },
            proxyEmailPubblici = true,
            numeroProxyEmail = 5,
        }));
        var dopo = await c.GetJsonAsync("/api/admin/arricchimenti");
        Assert.True(dopo.GetProperty("proxyEmailPubblici").GetBoolean());
        Assert.Equal(5, dopo.GetProperty("numeroProxyEmail").GetInt32());
        Assert.Equal(10, dopo.GetProperty("minimoProxySpamhaus").GetInt32());

        var minimoFuoriRange = await c.PutAsync("/api/admin/arricchimenti", new
        {
            soglie = new Dictionary<string, int?>(),
            limiti = new { workers = 3, smtp = 4, linkedIn = 1, llm = 2, web = 2, linkedInGiornaliero = 400 },
            minimoProxySpamhaus = 0,
        });
        Assert.False(minimoFuoriRange.IsSuccessStatusCode);

        await ApiClient.Ok(await c.PutAsync("/api/admin/arricchimenti", new
        {
            soglie = new Dictionary<string, int?>(),
            limiti = new { workers = 3, smtp = 4, linkedIn = 1, llm = 2, web = 2, linkedInGiornaliero = 400 },
            minimoProxySpamhaus = 4,
        }));
        Assert.Equal(4, (await c.GetJsonAsync("/api/admin/arricchimenti")).GetProperty("minimoProxySpamhaus").GetInt32());

        await ApiClient.Ok(await c.PutAsync("/api/admin/arricchimenti", new
        {
            soglie = new Dictionary<string, int?>(),
            limiti = new { smtp = 4, linkedIn = 1, llm = 2, web = 2, linkedInGiornaliero = 400 },
            proxyEmailPubblici = false,
        }));
        Assert.False((await c.GetJsonAsync("/api/admin/arricchimenti")).GetProperty("proxyEmailPubblici").GetBoolean());
    }

    [Fact]
    public async Task Spamhaus_SiAbilitaSoloConChiaveECifraIlValore()
    {
        var c = await App.ClientAsync();
        var prima = await c.GetJsonAsync("/api/admin/arricchimenti");
        Assert.False(prima.GetProperty("verificaProxySpamhaus").GetBoolean());
        Assert.False(prima.GetProperty("spamhaus").GetProperty("configurato").GetBoolean());

        await ApiClient.Ok(await c.PutAsync("/api/admin/arricchimenti", new
        {
            soglie = new Dictionary<string, int?>(),
            limiti = new { workers = 4, smtp = 4, linkedIn = 1, llm = 2, web = 2, linkedInGiornaliero = 400 },
            chiaveSpamhaus = "query-key-di-test-123456",
            verificaProxySpamhaus = true,
        }));
        var dopo = await c.GetJsonAsync("/api/admin/arricchimenti");
        Assert.True(dopo.GetProperty("verificaProxySpamhaus").GetBoolean());
        Assert.Equal("…123456", dopo.GetProperty("spamhaus").GetProperty("mascherato").GetString());
        Assert.True(App.WithDb(db => db.Impostazioni.Single(i => i.Chiave == "arricchimento.email.spamhaus.query-key").Valore != "query-key-di-test-123456"));

        // Svuotare la chiave spegne il filtro anche se il payload prova ad abilitarlo.
        await ApiClient.Ok(await c.PutAsync("/api/admin/arricchimenti", new
        {
            soglie = new Dictionary<string, int?>(),
            limiti = new { workers = 4, smtp = 4, linkedIn = 1, llm = 2, web = 2, linkedInGiornaliero = 400 },
            chiaveSpamhaus = "",
            verificaProxySpamhaus = true,
        }));
        var svuotata = await c.GetJsonAsync("/api/admin/arricchimenti");
        Assert.False(svuotata.GetProperty("verificaProxySpamhaus").GetBoolean());
        Assert.False(svuotata.GetProperty("spamhaus").GetProperty("configurato").GetBoolean());
    }

    [Fact]
    public async Task PotenzaDellEngine_HaPredefinitiProfiliEValidazioni()
    {
        var c = await App.ClientAsync();
        var d = await c.GetJsonAsync("/api/admin/arricchimenti");
        var predefiniti = d.GetProperty("predefiniti");
        Assert.Equal(4, predefiniti.GetProperty("workers").GetInt32());
        Assert.Equal(100, predefiniti.GetProperty("linkedInGiornaliero").GetInt32());
        Assert.Equal(3, predefiniti.GetProperty("tentativi").GetInt32());
        Assert.Equal(30, predefiniti.GetProperty("attesaRitentativoSecondi").GetInt32());
        Assert.Equal(30, predefiniti.GetProperty("itemBloccatoMinuti").GetInt32());
        Assert.True(d.GetProperty("cpu").GetInt32() >= 1);
        var profili = d.GetProperty("profili").EnumerateArray().ToDictionary(x => x.GetProperty("id").GetString()!);
        Assert.Equal(["prudente", "standard", "potente"], profili.Keys);
        Assert.True(profili["potente"].GetProperty("workers").GetInt32() > profili["standard"].GetProperty("workers").GetInt32());
        // Il profilo «standard» coincide con i valori di partenza.
        Assert.Equal(predefiniti.GetProperty("workers").GetInt32(), profili["standard"].GetProperty("workers").GetInt32());
        Assert.Equal(predefiniti.GetProperty("web").GetInt32(), profili["standard"].GetProperty("web").GetInt32());

        object Limiti(int workers = 4, int web = 2, int tentativi = 3, int attesa = 30, int bloccato = 30) =>
            new { workers, smtp = 4, linkedIn = 1, llm = 2, web, linkedInGiornaliero = 400, tentativi, attesaRitentativoSecondi = attesa, itemBloccatoMinuti = bloccato };
        Task<HttpResponseMessage> Salva(object limiti) => c.PutAsync("/api/admin/arricchimenti", new { soglie = new Dictionary<string, int?>(), limiti });

        Assert.False((await Salva(Limiti(tentativi: 0))).IsSuccessStatusCode);
        Assert.False((await Salva(Limiti(tentativi: 11))).IsSuccessStatusCode);
        Assert.False((await Salva(Limiti(attesa: 0))).IsSuccessStatusCode);
        Assert.False((await Salva(Limiti(bloccato: 4))).IsSuccessStatusCode);
        Assert.False((await Salva(Limiti(web: 65))).IsSuccessStatusCode);

        await ApiClient.Ok(await Salva(Limiti(workers: 16, web: 6, tentativi: 5, attesa: 10, bloccato: 60)));
        var dopo = (await c.GetJsonAsync("/api/admin/arricchimenti")).GetProperty("limiti");
        Assert.Equal(16, dopo.GetProperty("workers").GetInt32());
        Assert.Equal(6, dopo.GetProperty("web").GetInt32());
        Assert.Equal(5, dopo.GetProperty("tentativi").GetInt32());
        Assert.Equal(10, dopo.GetProperty("attesaRitentativoSecondi").GetInt32());
        Assert.Equal(60, dopo.GetProperty("itemBloccatoMinuti").GetInt32());

        // Ripristina i predefiniti: gli altri test dello stesso gruppo partono da qui.
        await ApiClient.Ok(await Salva(Limiti()));
        Assert.Equal(4, (await c.GetJsonAsync("/api/admin/arricchimenti")).GetProperty("limiti").GetProperty("workers").GetInt32());
    }

    [Fact]
    public async Task SvuotareUnCampo_RiportaAlValoreDellAmbiente()
    {
        var c = await App.ClientAsync();
        await ApiClient.Ok(await c.PutAsync("/api/admin/impostazioni", new { llmProvider = "openai", searxngUrl = "https://searx.example.org" }));
        await ApiClient.Ok(await c.PutAsync("/api/admin/impostazioni", new { llmProvider = "", searxngUrl = "" }));
        var d = await c.GetJsonAsync("/api/admin/impostazioni");
        Assert.True(d.GetProperty("llmProvider").ValueKind is JsonValueKind.Null or JsonValueKind.Undefined);
        Assert.True(d.GetProperty("searxngUrl").ValueKind is JsonValueKind.Null or JsonValueKind.Undefined);
        Assert.Equal("assente", d.GetProperty("origine").GetProperty("ricerca.searxng").GetString());
    }
}
