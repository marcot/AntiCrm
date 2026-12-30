using System.Net;
using System.Text;
using System.Text.Json;
using AntiCrm.Api.Features.Arricchimento;
using AntiCrm.Enrichment.Email;
using AntiCrm.Enrichment.Http;
using AntiCrm.Enrichment.LinkedIn;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

/// <summary>
/// Rete finta per gli arricchimenti che escono sul web: SearXNG (JSON), DuckDuckGo/Bing (senza risultati) e i
/// siti aziendali usati da «Trova e verifica sito aziendale» e «Profilo aziendale».
/// </summary>
public sealed class FetcherFunzioni : IWebFetcher
{
    public Task<HttpRisposta> GetAsync(string url, IReadOnlyDictionary<string, string>? headers = null, TimeSpan? timeout = null,
        bool insecure = false, CancellationToken ct = default) => Task.FromResult(new HttpRisposta(200, url, Pagina(url)));

    public Task<HttpRisposta> PostFormAsync(string url, IReadOnlyDictionary<string, string> form, TimeSpan? timeout = null, CancellationToken ct = default)
        => Task.FromResult(new HttpRisposta(200, url, Pagina(url)));

    private static string Pagina(string url)
    {
        // SearXNG: l'indirizzo arriva dalle Impostazioni (provider dinamico), quindi risponde qualunque host.
        // Ricerca web dei ruoli di vertice di «Acme Web»: due CEO, uno confermato dal profilo e uno con il
        // profilo illeggibile (titolo indicizzato vecchio o di un'omonima).
        if (url.Contains("/search?") && url.Contains("format=json") && Uri.UnescapeDataString(url).Contains("site:linkedin.com/in \"acme web\"", StringComparison.OrdinalIgnoreCase))
            return """
                {"query": "x", "results": [
                  {"title": "Sara Web - CEO - Acme Web | LinkedIn", "url": "https://it.linkedin.com/in/sara-web", "content": ""},
                  {"title": "Mario Fantasma - CEO - Acme Web | LinkedIn", "url": "https://it.linkedin.com/in/mario-fantasma", "content": ""}
                ]}
                """;
        if (url.Contains("/search?") && url.Contains("format=json"))
            return """
                {"query": "x", "results": [
                  {"title": "Think Academy", "url": "https://thinkacademy-funzioni.it", "content": "Corsi e formazione"}
                ]}
                """;
        if (url.Contains("duckduckgo") || url.Contains("bing.com")) return "<html><body>nessun risultato</body></html>";
        if (url.Contains("thinkacademy-catena-funzioni.it"))
            return """
                <html><head><title>Think Academy</title></head>
                <body>THINK ACADEMY S.R.L. SEMPLIFICATA &ndash; P.IVA 98765432103 &ndash; Roma</body></html>
                """;
        if (url.Contains("thinkacademy-funzioni.it"))
            return """
                <html><head><title>Think Academy</title></head>
                <body>THINK ACADEMY S.R.L. SEMPLIFICATA &ndash; P.IVA 13621331001 &ndash; Roma</body></html>
                """;
        // Nuovo dominio di «Profilo Nuovo Sito», indicato dal modello: pubblica la P.IVA dell'azienda.
        if (url.Contains("profilo-nuovo.it"))
            return """
                <html><head><title>Profilo Nuovo Sito</title></head>
                <body>Profilo Nuovo Sito S.r.l. &ndash; P.IVA 01234567897</body></html>
                """;
        // Dominio indicato dal modello per «Profilo Sito Altrui»: pubblica la P.IVA di un'altra azienda.
        if (url.Contains("profilo-altrui.it"))
            return """
                <html><head><title>Altra Azienda</title></head>
                <body>Altra Azienda S.p.A. &ndash; P.IVA 98765432103</body></html>
                """;
        if (url.Contains("azienda-profilo.it"))
            return """
                <html><head><title>Azienda Profilo</title></head>
                <body>Integrazione dati, database SQL Server e partnership Microsoft. <a href="/servizi">Servizi</a></body></html>
                """;
        return "<html><body>nessun risultato</body></html>";
    }
}

/// <summary>LinkedIn finto: MiniCompany, ricerca persone (formato nuovo, entità inline) e profili pubblici.</summary>
public sealed class LinkedInFunzioni : ILinkedInHttp
{
    /// <summary>Risposta della ricerca persone nel formato servito oggi da LinkedIn (elementi in cima, entityResult inline).</summary>
    public static string Persone(params (string Nome, string Ruolo, string Slug)[] persone)
    {
        var items = persone.Select((p, i) => new
        {
            position = i + 1,
            itemUnion = new
            {
                entityResult = new
                {
                    title = new { text = p.Nome },
                    primarySubtitle = new { text = p.Ruolo },
                    secondarySubtitle = new { text = "Milano" },
                    navigationUrl = $"https://www.linkedin.com/in/{p.Slug}?trk=search",
                },
            },
        });
        return JsonSerializer.Serialize(new
        {
            metadata = new { primaryResultType = "PEOPLE", totalResultCount = persone.Length },
            elements = new[] { new { position = 1, items } },
            paging = new { total = persone.Length, count = 10, start = 0 },
        });
    }

    private static string? Keywords(string url)
    {
        var i = url.IndexOf("keywords:", StringComparison.Ordinal);
        if (i < 0) return null;
        var fine = url.IndexOf(',', i);
        return Uri.UnescapeDataString(url[(i + 9)..(fine < 0 ? url.Length : fine)]);
    }

    /// <summary>Risposta Voyager identity/dash/profiles: entità Profile, Position (date «yyyy-MM», fine null = in corso) e Company.</summary>
    public static string ProfiloVoyager(string id, string nome, string cognome, string headline,
        params (string Ruolo, string Azienda, string? Slug, string Inizio, string? Fine)[] posizioni)
    {
        object Data(string d) => d.Split('-') is [var y, var m]
            ? new Dictionary<string, int> { ["year"] = int.Parse(y), ["month"] = int.Parse(m) }
            : new Dictionary<string, int> { ["year"] = int.Parse(d) };
        var included = new List<object>
        {
            new Dictionary<string, object?> { ["$type"] = "com.linkedin.voyager.dash.identity.profile.Profile", ["entityUrn"] = $"urn:li:fsd_profile:{id}",
                ["publicIdentifier"] = id, ["firstName"] = nome, ["lastName"] = cognome, ["headline"] = headline },
        };
        foreach (var (p, i) in posizioni.Select((p, i) => (p, i)))
        {
            string? companyUrn = null;
            if (p.Slug is not null)
            {
                companyUrn = $"urn:li:fsd_company:{1000 + i}";
                included.Add(new Dictionary<string, object?> { ["$type"] = "com.linkedin.voyager.dash.organization.Company",
                    ["entityUrn"] = companyUrn, ["universalName"] = p.Slug, ["name"] = p.Azienda });
            }
            var posizione = new Dictionary<string, object?> { ["$type"] = "com.linkedin.voyager.dash.identity.profile.Position",
                ["entityUrn"] = $"urn:li:fsd_profilePosition:({id},{i})", ["title"] = p.Ruolo, ["companyName"] = p.Azienda,
                ["dateRange"] = p.Fine is null ? new { start = Data(p.Inizio) } : new { start = Data(p.Inizio), end = Data(p.Fine) } };
            if (companyUrn is not null) posizione["companyUrn"] = companyUrn;
            included.Add(posizione);
        }
        return JsonSerializer.Serialize(new Dictionary<string, object?> { ["data"] = new { paging = new { count = 10, start = 0 } }, ["included"] = included });
    }

    /// <summary>Profilo pubblico: og:title per il nome, JSON-LD per esperienze (la prima è quella attuale) e località.</summary>
    public static string Profilo(string nome, string headline, string azienda, string slugAzienda, string ruolo, string localita = "Milano")
    {
        var esperienza = new Dictionary<string, object?>
        {
            ["@type"] = "Organization",
            ["name"] = azienda,
            ["url"] = $"https://www.linkedin.com/company/{slugAzienda}/",
            ["member"] = new Dictionary<string, object?>
            {
                ["@type"] = "OrganizationRole",
                ["roleName"] = ruolo,
                ["startDate"] = "2021-03-01",
            },
        };
        var ld = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["@context"] = "https://schema.org",
            ["@type"] = "Person",
            ["name"] = nome,
            ["address"] = new { addressLocality = localita },
            ["worksFor"] = new[] { esperienza },
        });
        return $"<html><head><meta property=\"og:title\" content=\"{nome} - {headline} | LinkedIn\">"
            + $"<script type=\"application/ld+json\">{ld}</script></head><body></body></html>";
    }

    public Task<HttpRisposta> GetAsync(string url, string accept, CancellationToken ct)
    {
        string? body = null;
        // Cookie a metà: l'ID azienda rimbalza in un 302 che non si risolve.
        if (url.Contains("/voyagerOrganizationDashCompanies") && url.Contains("universalName=acme-redirect"))
            return Task.FromResult(new HttpRisposta(302, url, ""));
        if (url.Contains("/voyagerOrganizationDashCompanies") && url.Contains("universalName=quadrata"))
            body = """
                {"elements": [{"entityUrn": "urn:li:fsd_company:515151", "name": "Quadrata Service Group s.r.l.",
                 "url": "https://www.linkedin.com/company/quadrata/"}]}
                """;
        else if (url.Contains("/voyager/api/identity/dash/profiles") && url.Contains("memberIdentity=dimitri-berlini"))
            body = ProfiloVoyager("dimitri-berlini", "Dimitri", "Berlini", "Quadrata",
                ("Interim Chief Executive Officer", "Quadrata", null, "2009-11", null),
                ("System Integrator", "Quadrata Service Group s.r.l.", "quadrata", "2008-10", null));
        else if (url.Contains("/search/dash/clusters") && url.Contains("currentCompany:List(515151)") && url.Contains("keywords:"))
            // Il titolo da CEO è nelle esperienze; la scheda di ricerca espone soltanto il marchio.
            body = Persone(("Dimitri Berlini", "Quadrata", "dimitri-berlini"));
        else if (url.Contains("/search/dash/clusters") && url.Contains("currentCompany:List(515151)"))
            body = Persone();
        else if (url.Contains("/voyagerOrganizationDashCompanies") && url.Contains("universalName=acme-web"))
            body = """
                {"elements": [{"entityUrn": "urn:li:fsd_company:434343", "name": "Acme Web",
                 "url": "https://www.linkedin.com/company/acme-web/"}]}
                """;
        else if (url.Contains("/in/sara-web"))
            body = Profilo("Sara Web", "CEO", "Acme Web", "acme-web", "CEO");
        else if (url.Contains("/voyagerOrganizationDashCompanies"))
            body = """
                {"elements": [{"entityUrn": "urn:li:fsd_company:424242", "name": "Acme Funzioni",
                 "url": "https://www.linkedin.com/company/acme-funzioni/"}]}
                """;
        else if (url.Contains("/search/dash/clusters") && Keywords(url) is { } kw && People.TerminiRicerca(kw) > People.TerminiMassimiRicerca)
            // Come LinkedIn reale: oltre 6 termini in OR la ricerca risponde 413 senza risultati.
            return Task.FromResult(new HttpRisposta(413, url, ""));
        else if (url.Contains("/search/dash/clusters") && url.Contains(Uri.EscapeDataString(People.RuoliVerticeKeywords[0])))
            // Ricerca mirata ai ruoli di vertice di «Trova referenti»: il CEO compare anche nella ricerca generica.
            body = Persone(("Paola Blu", "CEO at Acme Funzioni", "paola-blu-003"));
        else if (url.Contains("/search/dash/clusters") && People.RuoliVerticeKeywords.Skip(1).Any(k => url.Contains(Uri.EscapeDataString(k))))
            body = Persone();
        else if (url.Contains("/voyager/api/identity/dash/profiles") && url.Contains("memberIdentity=paola-blu-003"))
            // Profilo dall'API Voyager con due incarichi in corso: il primo nel board di un'altra azienda del gruppo, il secondo
            // da CEO in Acme Funzioni. Basta il secondo per confermarla (caso reale: CEO che siede anche nel board della holding).
            body = ProfiloVoyager("paola-blu-003", "Paola", "Blu", "CEO at Acme Funzioni",
                ("Board Member", "Gruppo Holding", "gruppo-holding", "2025-06", null),
                ("CEO", "Acme Funzioni", "acme-funzioni", "2010-01", null),
                ("Sales Manager", "Vecchia Spa", "vecchia-spa", "2005-03", "2009-12"));
        else if (url.Contains("/search/dash/clusters") && url.Contains("keywords:"))
            body = Persone(("Mario Rossi", "Direttore Commerciale at Acme Funzioni", "mario-rossi-123"));
        else if (url.Contains("/search/dash/clusters"))
            // Jonathan Estraneo arriva da un cluster accessorio della ricerca (assonanza di nome) ma lavora altrove:
            // «Trova referenti» deve leggerne il profilo e NON importarlo (issue referenti presso un'altra azienda).
            body = Persone(
                ("Anna Verdi", "Head of Partnerships at Acme Funzioni", "anna-verdi-001"),
                ("Luca Neri", "Software Engineer at Acme Funzioni", "luca-neri-002"),
                ("Paola Blu", "CEO at Acme Funzioni", "paola-blu-003"),
                ("Jonathan Estraneo", "Consulente", "jonathan-estraneo"));
        else if (url.Contains("/in/mario-rossi-123"))
            body = Profilo("Mario Rossi", "Direttore Commerciale", "Acme Funzioni", "acme-funzioni", "Direttore Commerciale");
        else if (url.Contains("/in/mario-rossi-cambiato"))
            body = Profilo("Mario Rossi", "Direttore Commerciale", "Altra Societa", "altra-societa", "Direttore Commerciale");
        else if (url.Contains("/in/mario-rossi-posizione"))
            // Headline e posizione divergono: la posizione dell'esperienza attuale deve prevalere sull'headline.
            body = Profilo("Mario Rossi", "Consulente freelance (headline generica)", "Acme Funzioni", "acme-funzioni", "Direttore Vendite Italia");
        else if (url.Contains("/in/anna-verdi-001"))
            body = Profilo("Anna Verdi", "Head of Partnerships", "Acme Funzioni", "acme-funzioni", "Head of Partnerships");
        else if (url.Contains("/in/luca-neri-002"))
            body = Profilo("Luca Neri", "Software Engineer", "Acme Funzioni", "acme-funzioni", "Software Engineer");
        else if (url.Contains("/in/paola-blu-003"))
            body = Profilo("Paola Blu", "CEO", "Acme Funzioni", "acme-funzioni", "CEO");
        else if (url.Contains("/in/jonathan-estraneo"))
            body = Profilo("Jonathan Estraneo", "Consulente", "Altra Societa", "altra-societa", "Consulente");
        else if (url.Contains("/company/microsoft/"))
            body = "<html><head><title>Microsoft | LinkedIn</title></head><body>ok</body></html>";
        return Task.FromResult(body is null
            ? new HttpRisposta(404, url, "")
            : new HttpRisposta(200, url, body));
    }
}

/// <summary>Modello linguistico finto: risponde alle chat completions con il profilo aziendale indicato.</summary>
public sealed class LlmFunzioni : HttpMessageHandler
{
    public const string Risposta = """
        {"descrizione_servizi": "Integrazione dati e gestione di database relazionali per imprese.",
         "competenze_data_e_database": "SQL Server, Business Intelligence.",
         "partnership_tecnologiche": "Microsoft Partner.",
         "appartenenza_gruppo": null,
         "note": null,
         "fonti": ["https://azienda-profilo.it/"]}
        """;

    /// <summary>Come <see cref="Risposta"/>, con il sito ufficiale indicato dal modello.</summary>
    public static string ConSito(string sito) => Risposta.Replace("\"appartenenza_gruppo\": null,", $"\"appartenenza_gruppo\": null, \"sito_ufficiale\": \"{sito}\",");

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        // Il sito ufficiale dipende dall'azienda nel materiale: un dominio nuovo che pubblica la P.IVA, o uno di un'altra azienda.
        var richiesta = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
        var risposta = richiesta.Contains("Profilo Nuovo Sito") ? ConSito("www.profilo-nuovo.it/chi-siamo")
            : richiesta.Contains("Profilo Sito Altrui") ? ConSito("https://profilo-altrui.it/")
            : Risposta;
        var corpo = JsonSerializer.Serialize(new { choices = new[] { new { message = new { content = risposta } } } });
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(corpo, Encoding.UTF8, "application/json"),
        };
    }
}

/// <summary>App di prova con tutte le uscite finte: web, LinkedIn, SMTP/email e modello linguistico.</summary>
public sealed class FunzioniApp : TestApp
{
    public const string Searxng = "http://searx.test";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("ANTICRM_WORKER_ENABLED", "true");
        builder.UseSetting("LLM_PROVIDER", "openai");
        builder.UseSetting("OPENAI_API_KEY", "chiave-di-prova");
        builder.UseSetting("OPENAI_MODEL", "modello-di-prova");
        builder.ConfigureTestServices(s =>
        {
            s.AddSingleton<IWebFetcher, FetcherFunzioni>();
            s.AddSingleton(sp => new LinkedInServizio(_ => new LinkedInFunzioni(), TimeSpan.Zero, TimeSpan.Zero));
            s.AddSingleton<ISmtpTransport, SmtpFinto>();
            s.AddSingleton<IMxResolver, MxFinto>();
            s.AddSingleton(new EmailVerifierOptions { ConnectGap = TimeSpan.Zero });
            s.AddHttpClient("modello-llm").ConfigurePrimaryHttpMessageHandler(() => new LlmFunzioni());
        });
    }

    // I test LinkedIn devono configurare esplicitamente il cookie dell'utente: non esiste più un fallback condiviso.
    public new async Task<ApiClient> ClientAsync(string? email = AdminEmail, string password = AdminPassword)
    {
        var c = await base.ClientAsync(email, password);
        if (email is not null)
            await ApiClient.Ok(await c.PutAsync("/api/auth/linkedin", new { cookieLinkedIn = "li_at-di-prova-funzioni", cancellaCookie = false }));
        return c;
    }
}

/// <summary>
/// Un test end-to-end per ogni funzione di arricchimento: job vero, worker vero, esito e proposte verificati
/// sull'API. Le reti esterne sono finte, così i test non escono su Internet e non dipendono da terzi.
/// </summary>
public class ArricchimentiFunzioniTests(FunzioniApp app) : IClassFixture<FunzioniApp>
{
    internal static async Task<JsonElement> EseguiAsync(ApiClient c, string tipo, int id, int secondi = 60)
    {
        var r = await c.PostJsonAsync("/api/jobs", new { tipo, selezione = new { ids = new[] { id } } });
        var jobId = r.GetProperty("job").GetProperty("id").GetInt32();
        for (var i = 0; i < secondi * 10; i++)
        {
            var j = (await c.GetJsonAsync($"/api/jobs/{jobId}")).GetProperty("job");
            if (j.GetProperty("stato").GetString() is "Completato" or "Fallito") return j;
            await Task.Delay(100);
        }
        throw new TimeoutException($"Job {jobId} ({tipo}) non concluso");
    }

    internal static void CompletatoSenzaErrori(JsonElement job)
    {
        Assert.Equal("Completato", job.GetProperty("stato").GetString());
        Assert.Equal(0, job.GetProperty("falliti").GetInt32());
        Assert.Equal(0, job.GetProperty("saltati").GetInt32());
    }

    private static async Task<JsonElement> ProposteAsync(ApiClient c, int jobId) =>
        await c.GetJsonAsync($"/api/proposte?jobId={jobId}");

    /// <summary>Ogni funzione registrata deve avere un test qui o in una delle suite dedicate (vedi il commento).</summary>
    [Fact]
    public async Task TuttiITipiDiArricchimentoSonoAttesi()
    {
        var c = await app.ClientAsync();
        var tipi = (await c.GetJsonAsync("/api/arricchimenti/tipi")).EnumerateArray()
            .Select(x => x.GetProperty("tipo").GetString()).OrderBy(x => x).ToList();
        // email.verifica e email.indovina → JobTests.VerificaEIndovinaEmail_ConSmtpSimulato
        // azienda.verifica-sito → qui (senza sito) e VerificaSitoRefusoTests (refuso P.IVA)
        // azienda.trova-linkedin → TrovaLinkedInTests
        // azienda.classifica-tipo → ClassificaTipoAziendaTests
        // azienda.email-personale → EmailPersonaleTests
        // azienda.trova-referenti-leggero → TrovaReferentiLeggeroTests
        // azienda.crea-bozza-outlook → BozzeOutlookJobTests (solo dal suo dialog: soloDialog)
        // azienda.invia-email-outlook → BozzeOutlookJobTests (stesso dialog, invio diretto)
        // email.monitor-consegna-outlook → invio Outlook diretto e pianificazioni su viste Attività
        Assert.Equal(new[]
        {
            "azienda.classifica-tipo", "azienda.crea-bozza-outlook", "azienda.email-personale", "azienda.invia-email-outlook", "azienda.profilo", "azienda.rivaluta-contatto-principale", "azienda.sito-e-contatto-reportaziende", "azienda.trova-contatto-principale", "azienda.trova-linkedin", "azienda.trova-referenti", "azienda.trova-referenti-leggero", "azienda.trova-sito-da-linkedin", "azienda.verifica-sito",
            "email.indovina", "email.monitor-consegna-outlook", "email.verifica",
            "linkedin.cerca-contatto", "linkedin.importa-profilo", "linkedin.traccia-impiego", "linkedin.verifica-impiego",
        }, tipi);
        var elenco = (await c.GetJsonAsync("/api/arricchimenti/tipi")).EnumerateArray().ToList();
        foreach (var tipo in new[] { "azienda.crea-bozza-outlook", "azienda.invia-email-outlook" })
        {
            var job = elenco.Single(x => x.GetProperty("tipo").GetString() == tipo);
            Assert.True(job.GetProperty("soloDialog").GetBoolean());
            Assert.False(job.GetProperty("pianificabile").GetBoolean());
        }
        var monitor = elenco.Single(x => x.GetProperty("tipo").GetString() == "email.monitor-consegna-outlook");
        Assert.True(monitor.GetProperty("soloDialog").GetBoolean());
        Assert.True(monitor.GetProperty("pianificabile").GetBoolean());
    }

    [Fact]
    public async Task LinkedIn_cerca_contatto_trova_il_profilo_e_lo_aggancia()
    {
        var c = await app.ClientAsync();
        var az = await c.CreaAziendaAsync($"Acme Funzioni {Guid.NewGuid():N}", new()
        {
            ["linkedInAzienda"] = "https://www.linkedin.com/company/acme-funzioni/",
        });
        var contatto = await c.CreaContattoAsync(az, "Mario Rossi");

        var job = await EseguiAsync(c, "linkedin.cerca-contatto", contatto);
        CompletatoSenzaErrori(job);

        // Confidenza 100 (nome identico + dipendente dell'azienda): l'aggancio si applica da solo (soglia 85).
        var d = await c.GetJsonAsync($"/api/contatti/{contatto}");
        Assert.Equal("https://www.linkedin.com/in/mario-rossi-123/", d.GetProperty("campi").GetProperty("linkedIn").GetString());
        Assert.Equal("mario-rossi-123", d.GetProperty("campi").GetProperty("linkedInProfileId").GetString());
        Assert.Equal("Direttore Commerciale at Acme Funzioni", d.GetProperty("campi").GetProperty("linkedInHeadline").GetString());
        Assert.True(d.GetProperty("campi").GetProperty("linkedInAgganciatoIl").ValueKind == JsonValueKind.String);
    }

    [Fact]
    public async Task LinkedIn_importa_profilo_propone_ruolo_ed_esperienze()
    {
        var c = await app.ClientAsync();
        var az = await c.CreaAziendaAsync($"Acme Funzioni {Guid.NewGuid():N}");
        var contatto = await c.CreaContattoAsync(az, "Mario Rossi", new()
        {
            ["linkedIn"] = "https://www.linkedin.com/in/mario-rossi-123/",
        });

        var job = await EseguiAsync(c, "linkedin.importa-profilo", contatto);
        CompletatoSenzaErrori(job);

        // Ruolo (85) ed esperienze (95) sono sopra soglia 80: applicati; headline e località aggiornate dirette.
        var d = await c.GetJsonAsync($"/api/contatti/{contatto}");
        Assert.Equal("Direttore Commerciale", d.GetProperty("campi").GetProperty("ruolo").GetString());
        Assert.Equal("Direttore Commerciale", d.GetProperty("campi").GetProperty("linkedInHeadline").GetString());
        Assert.Equal("Milano", d.GetProperty("campi").GetProperty("linkedInLocalita").GetString());
        var esperienze = app.WithDb(db => db.Esperienze.Where(e => e.ContattoId == contatto).ToList());
        var attuale = Assert.Single(esperienze);
        Assert.Equal("Acme Funzioni", attuale.Azienda);
        Assert.Equal("Direttore Commerciale", attuale.Ruolo);
        Assert.True(attuale.Attuale);
    }

    [Fact]
    public async Task LinkedIn_verifica_impiego_segnala_il_cambio()
    {
        var c = await app.ClientAsync();
        var az = await c.CreaAziendaAsync($"Acme Funzioni {Guid.NewGuid():N}", new()
        {
            ["linkedInAzienda"] = "https://www.linkedin.com/company/acme-funzioni/",
        });
        // Il profilo dichiara un'altra pagina aziendale: il contatto risulta cambiato.
        var contatto = await c.CreaContattoAsync(az, "Mario Rossi", new()
        {
            ["linkedIn"] = "https://www.linkedin.com/in/mario-rossi-cambiato/",
        });

        var job = await EseguiAsync(c, "linkedin.verifica-impiego", contatto);
        CompletatoSenzaErrori(job);

        var d = await c.GetJsonAsync($"/api/contatti/{contatto}");
        Assert.Equal("Cambiato", d.GetProperty("campi").GetProperty("statoImpiego").GetString());
        Assert.Equal("Altra Societa", d.GetProperty("campi").GetProperty("aziendaAttualeDichiarata").GetString());
        // Soglia null: la disattivazione resta una proposta da decidere.
        var proposte = await ProposteAsync(c, job.GetProperty("id").GetInt32());
        var attivo = Assert.Single(proposte.GetProperty("rows").EnumerateArray(), p => p.GetProperty("campo").GetString() == "attivo");
        Assert.Equal("false", attivo.GetProperty("valoreProposto").GetString());
    }

    [Fact]
    public async Task LinkedIn_verifica_impiego_propone_la_posizione_attuale_come_ruolo()
    {
        // Verifica impiego: se l'azienda attuale è confermata, la posizione condivisa sul profilo (ruolo
        // dell'esperienza attuale) viene proposta come ruolo del contatto e prevale sull'headline generica.
        var c = await app.ClientAsync();
        var az = await c.CreaAziendaAsync($"Acme Funzioni {Guid.NewGuid():N}", new()
        {
            ["linkedInAzienda"] = "https://www.linkedin.com/company/acme-funzioni/",
        });
        var contatto = await c.CreaContattoAsync(az, "Mario Rossi", new()
        {
            ["linkedIn"] = "https://www.linkedin.com/in/mario-rossi-posizione/",
            ["ruolo"] = "Ruolo precedente",
        });

        var job = await EseguiAsync(c, "linkedin.verifica-impiego", contatto);
        CompletatoSenzaErrori(job);

        var d = await c.GetJsonAsync($"/api/contatti/{contatto}");
        Assert.Equal("Confermato", d.GetProperty("campi").GetProperty("statoImpiego").GetString());
        var proposte = await ProposteAsync(c, job.GetProperty("id").GetInt32());
        var ruolo = Assert.Single(proposte.GetProperty("rows").EnumerateArray(), p => p.GetProperty("campo").GetString() == "ruolo");
        Assert.Equal("Direttore Vendite Italia", ruolo.GetProperty("valoreProposto").GetString());
    }

    [Fact]
    public async Task Azienda_trova_referenti_importa_tutti_e_salta_i_contatti_esistenti()
    {
        var c = await app.ClientAsync();
        var az = await c.CreaAziendaAsync($"Acme Funzioni {Guid.NewGuid():N}", new()
        {
            ["linkedInAzienda"] = "https://www.linkedin.com/company/acme-funzioni/",
        });
        // Paola Blu è già in anagrafica (principale, come primo contatto, ma senza ruolo): non va reimportata.
        await c.CreaContattoAsync(az, "Paola Blu");

        var job = await EseguiAsync(c, "azienda.trova-referenti", az);
        CompletatoSenzaErrori(job);

        // Tutti diventano Contatti, anche chi non ha un ruolo dei Ruoli cercati. L'unica proposta è sostituire il
        // principale (Paola, senza categoria) con Anna, che è nei Ruoli cercati: il principale non cambia da solo.
        var proposte = (await ProposteAsync(c, job.GetProperty("id").GetInt32())).GetProperty("rows").EnumerateArray().ToList();
        var sostituzione = Assert.Single(proposte);
        Assert.Equal("principale", sostituzione.GetProperty("campo").GetString());
        Assert.Contains("Anna Verdi", sostituzione.GetProperty("evidenze").GetString());
        var contatti = (await c.GetJsonAsync($"/api/aziende/{az}")).GetProperty("contatti").EnumerateArray().ToList();
        Assert.Equal(["Paola", "Anna", "Luca"], contatti.Select(x => x.GetProperty("nome").GetString()));
        Assert.True(contatti[0].GetProperty("principale").GetBoolean());
        Assert.Equal(JsonValueKind.String, contatti[1].GetProperty("ruoloCercato").ValueKind);
        Assert.Equal(JsonValueKind.Null, contatti[2].GetProperty("ruoloCercato").ValueKind);
    }

    [Fact]
    public async Task Azienda_trova_referenti_importa_dal_web_solo_chi_il_profilo_conferma()
    {
        var c = await app.ClientAsync();
        // La ricerca sul web usa il SearXNG delle Impostazioni: lo configura il test stesso, senza dipendere dall'ordine
        // in cui xUnit esegue gli altri test della classe (che condividono l'app e quindi le Impostazioni).
        await ApiClient.Ok(await c.PutAsync("/api/admin/impostazioni", new { searxngUrl = FunzioniApp.Searxng }));
        var az = await c.CreaAziendaAsync($"Acme Web {Guid.NewGuid():N}", new()
        {
            ["linkedInAzienda"] = "https://www.linkedin.com/company/acme-web/",
        });

        var job = await EseguiAsync(c, "azienda.trova-referenti", az);
        CompletatoSenzaErrori(job);

        // Sara Web, trovata sul web, ha il profilo che conferma l'impiego: si importa. Mario Fantasma, trovato sul web con il
        // profilo illeggibile, no: senza il filtro di LinkedIn sull'azienda attuale non vale la regola «nel dubbio si importa».
        var nomi = (await c.GetJsonAsync($"/api/aziende/{az}")).GetProperty("contatti").EnumerateArray()
            .Select(x => $"{x.GetProperty("nome").GetString()} {x.GetProperty("cognome").GetString()}").ToList();
        var risultato = app.WithDb(db => db.JobItems.Single(i => i.JobId == job.GetProperty("id").GetInt32()).Risultato);
        Assert.True(nomi.Contains("Sara Web"), risultato);
        Assert.DoesNotContain("Mario Fantasma", nomi);
    }

    [Fact]
    public async Task Azienda_profilo_genera_i_campi_con_il_modello()
    {
        var c = await app.ClientAsync();
        var az = await c.CreaAziendaAsync($"Azienda Profilo {Guid.NewGuid():N}", new()
        {
            ["sito"] = "https://azienda-profilo.it/",
        });

        var job = await EseguiAsync(c, "azienda.profilo", az);
        CompletatoSenzaErrori(job);

        var proposte = await c.GetJsonAsync($"/api/proposte?jobId={job.GetProperty("id").GetInt32()}&stato=Applicata");
        var rows = proposte.GetProperty("rows").EnumerateArray().ToList();
        // Una proposta per ogni dato accertato: descrizione, competenze e partnership (il gruppo era null).
        Assert.Equal(
            new[] { "custom.descrizione_servizi", "custom.competenze_data_database", "custom.partnership_tecnologiche" },
            rows.Select(r => r.GetProperty("campo").GetString()!).OrderBy(x => x == "custom.descrizione_servizi" ? 0 : x == "custom.competenze_data_database" ? 1 : 2));
        Assert.Equal("SQL Server, Business Intelligence.", rows.Single(r => r.GetProperty("campo").GetString() == "custom.competenze_data_database").GetProperty("valoreProposto").GetString());
        Assert.Equal("Microsoft Partner.", rows.Single(r => r.GetProperty("campo").GetString() == "custom.partnership_tecnologiche").GetProperty("valoreProposto").GetString());
        var descrizione = rows.Single(r => r.GetProperty("campo").GetString() == "custom.descrizione_servizi");
        Assert.Equal("custom.descrizione_servizi", descrizione.GetProperty("campo").GetString());
        Assert.Equal("Integrazione dati e gestione di database relazionali per imprese.", descrizione.GetProperty("valoreProposto").GetString());
        // Le fonti restano nelle evidenze, non diventano una proposta a sé.
        Assert.Contains("https://azienda-profilo.it/", descrizione.GetProperty("evidenze").GetString());
        // Confidenza 70 = soglia predefinita e campi vuoti: le tre proposte si applicano da sole.
        var d = await c.GetJsonAsync($"/api/aziende/{az}");
        var custom = d.GetProperty("customFields");
        Assert.Equal("Integrazione dati e gestione di database relazionali per imprese.", custom.GetProperty("descrizione_servizi").GetString());
        Assert.Equal("SQL Server, Business Intelligence.", custom.GetProperty("competenze_data_database").GetString());
        Assert.Equal("Microsoft Partner.", custom.GetProperty("partnership_tecnologiche").GetString());
        Assert.All(rows, r => Assert.Equal("Applicata", r.GetProperty("stato").GetString()));
    }

    [Fact]
    public async Task Azienda_profilo_non_sovrascrive_in_automatico_i_campi_gia_valorizzati()
    {
        var c = await app.ClientAsync();
        var az = await c.CreaAziendaAsync($"Azienda Profilo Piena {Guid.NewGuid():N}", new()
        {
            ["sito"] = "https://azienda-profilo.it/",
            ["custom.descrizione_servizi"] = "Descrizione scritta a mano.",
        });

        var job = await EseguiAsync(c, "azienda.profilo", az);
        CompletatoSenzaErrori(job);

        var d = await c.GetJsonAsync($"/api/aziende/{az}");
        var custom = d.GetProperty("customFields");
        // Il campo già compilato resta com'è e la proposta aspetta una decisione; gli altri, vuoti, si applicano.
        Assert.Equal("Descrizione scritta a mano.", custom.GetProperty("descrizione_servizi").GetString());
        Assert.Equal("SQL Server, Business Intelligence.", custom.GetProperty("competenze_data_database").GetString());
        var proposte = await ProposteAsync(c, job.GetProperty("id").GetInt32());
        var descrizione = proposte.GetProperty("rows").EnumerateArray().Single(r => r.GetProperty("campo").GetString() == "custom.descrizione_servizi");
        Assert.Equal("InAttesa", descrizione.GetProperty("stato").GetString());
        Assert.Contains("già un valore", descrizione.GetProperty("evidenze").GetString());
    }

    [Fact]
    public async Task Azienda_profilo_aggiorna_il_sito_se_la_partita_iva_lo_conferma()
    {
        var c = await app.ClientAsync();
        var az = await c.CreaAziendaAsync($"Profilo Nuovo Sito {Guid.NewGuid():N}", new()
        {
            ["sito"] = "https://azienda-profilo.it/",
            ["partitaIva"] = "01234567897",
        });

        var job = await EseguiAsync(c, "azienda.profilo", az);
        CompletatoSenzaErrori(job);

        // Il nuovo dominio pubblica la P.IVA: confidenza 100, applicato con la soglia di «Trova e verifica sito» (95).
        var d = await c.GetJsonAsync($"/api/aziende/{az}");
        Assert.Equal("https://www.profilo-nuovo.it/", d.GetProperty("campi").GetProperty("sito").GetString());
        var applicate = await c.GetJsonAsync($"/api/proposte?jobId={job.GetProperty("id").GetInt32()}&stato=Applicata");
        var sito = applicate.GetProperty("rows").EnumerateArray().Single(r => r.GetProperty("campo").GetString() == "sito");
        Assert.Equal(100, sito.GetProperty("confidenza").GetInt32());
        Assert.Contains("01234567897", sito.GetProperty("evidenze").GetString());
        // I testi del profilo, con i campi vuoti e confidenza 70, si applicano con la soglia del job.
        Assert.True(d.GetProperty("customFields").TryGetProperty("descrizione_servizi", out _));
    }

    [Fact]
    public async Task Azienda_profilo_non_propone_un_sito_con_un_altra_partita_iva()
    {
        var c = await app.ClientAsync();
        var az = await c.CreaAziendaAsync($"Profilo Sito Altrui {Guid.NewGuid():N}", new()
        {
            ["sito"] = "https://azienda-profilo.it/",
            ["partitaIva"] = "02345678904",
        });

        var job = await EseguiAsync(c, "azienda.profilo", az);
        CompletatoSenzaErrori(job);

        var d = await c.GetJsonAsync($"/api/aziende/{az}");
        Assert.Equal("https://azienda-profilo.it/", d.GetProperty("campi").GetProperty("sito").GetString());
        // Nessuna proposta sul sito, né in attesa né applicata.
        var proposte = app.WithDb(db => db.Proposte.Where(p => p.JobId == job.GetProperty("id").GetInt32()).Select(p => p.Campo).ToList());
        Assert.DoesNotContain("sito", proposte);
        Assert.NotEmpty(proposte);
    }

    [Fact]
    public async Task TuttiGliArricchimenti_Azienda_VerificaSitoCompletataSbloccaLaCatena()
    {
        var c = await app.ClientAsync();
        var az = await c.CreaAziendaAsync($"Think Academy catena {Guid.NewGuid():N}", new()
        {
            ["sito"] = "https://thinkacademy-catena-funzioni.it/",
            ["partitaIva"] = "98765432103",
        });

        var r = await c.PostJsonAsync("/api/jobs/tutti", new { entita = "Azienda", selezione = new { ids = new[] { az } } });
        var jobs = r.GetProperty("jobs").EnumerateArray().ToList();
        Assert.Equal(new[] { "azienda.verifica-sito", "azienda.trova-linkedin", "azienda.trova-sito-da-linkedin", "azienda.trova-referenti", "azienda.email-personale", "azienda.profilo", "azienda.classifica-tipo" },
            jobs.Select(j => j.GetProperty("tipo").GetString()));

        foreach (var job in jobs)
        {
            var id = job.GetProperty("id").GetInt32();
            JsonElement stato = default;
            for (var i = 0; i < 600; i++)
            {
                stato = (await c.GetJsonAsync($"/api/jobs/{id}")).GetProperty("job");
                if (stato.GetProperty("stato").GetString() is "Completato" or "Fallito") break;
                await Task.Delay(100);
            }
            Assert.True(stato.GetProperty("stato").GetString() is "Completato" or "Fallito", $"Job {id} non concluso");
            Assert.NotNull(stato.GetProperty("avviatoIl").GetString());
        }

        var verifica = await c.GetJsonAsync($"/api/jobs/{jobs[0].GetProperty("id").GetInt32()}");
        var item = verifica.GetProperty("items")[0];
        Assert.Equal("elaborato", item.GetProperty("esito").GetString());
    }

    [Fact]
    public async Task Azienda_verifica_sito_senza_sito_usa_il_searxng_delle_impostazioni()
    {
        var c = await app.ClientAsync();
        // L'indirizzo arriva dalle Impostazioni, non dall'ambiente: è il caso che faceva fallire il job con
        // NullReferenceException (il motore leggeva la variabile del costruttore invece di quella risolta).
        await ApiClient.Ok(await c.PutAsync("/api/admin/impostazioni", new { searxngUrl = FunzioniApp.Searxng }));
        var az = await c.CreaAziendaAsync("THINK ACADEMY S.R.L. SEMPLIFICATA", new()
        {
            ["partitaIva"] = "13621331001",
        });

        var job = await EseguiAsync(c, "azienda.verifica-sito", az);
        CompletatoSenzaErrori(job);

        // Il dominio trovato dal SearXNG pubblica la P.IVA esatta: confidenza 96 ≥ soglia 95, il sito si corregge.
        var d = await c.GetJsonAsync($"/api/aziende/{az}");
        Assert.Equal("https://thinkacademy-funzioni.it/", d.GetProperty("campi").GetProperty("sito").GetString());
        Assert.Equal("corrected", d.GetProperty("customFields").GetProperty("stato_verifica_sito").GetString());
    }
}
