using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Arricchimento;
using AntiCrm.Api.Features.Entita;
using AntiCrm.Api.Features.SharePoint;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

/// <summary>App con Microsoft simulato e worker spento: gli item del monitor si eseguono a mano.</summary>
public sealed class MonitorConsegnaApp : TestApp
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(s =>
        {
            s.AddSingleton<MicrosoftFinto>();
            s.AddHttpClient("graph").ConfigurePrimaryHttpMessageHandler(sp => sp.GetRequiredService<MicrosoftFinto>());
            s.AddHttpClient("entra").ConfigurePrimaryHttpMessageHandler(sp => sp.GetRequiredService<MicrosoftFinto>());
        });
    }
}

public sealed class MonitorConsegnaOutlookTests(MonitorConsegnaApp app) : IClassFixture<MonitorConsegnaApp>
{
    private string UserId() => app.WithDb(db => db.Users.Single(x => x.Email == TestApp.AdminEmail).Id);

    private async Task PreparaOffice365Async(string userId)
    {
        app.Services.GetRequiredService<MicrosoftFinto>().Azzera();
        using var scope = app.Services.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<Office365Store>();
        await store.SalvaConfigAsync(new ConfigOffice365(true, "T-1", "11111111-2222-3333-4444-555555555555", true), default);
        await store.SalvaSegretoAsync("SECRET-VALUE", default);
        await store.SalvaCredenzialiAsync(userId, "admin@test.local", "RT-0", default);
    }

    /// <summary>Graph restituisce, nella Posta in arrivo, un solo NDR «casella non trovata» per <paramref name="email"/>.</summary>
    private static Func<HttpRequestMessage, HttpResponseMessage?> CasellaConNdr(string email, string oggetto) =>
        CasellaConMessaggioNdr($"Undeliverable: {oggetto}",
            $"<p>Your message to {email} couldn't be delivered.</p><p>Remote server returned '550 5.1.1 RESOLVER.ADR.RecipNotFound; not found'</p>");

    private static Func<HttpRequestMessage, HttpResponseMessage?> CasellaConMessaggioNdr(string oggettoNdr, string corpoNdr) => req =>
    {
        var percorso = Uri.UnescapeDataString(req.RequestUri!.AbsolutePath);
        if (req.Method == HttpMethod.Get && percorso == "/v1.0/me/mailFolders")
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { value = Array.Empty<object>() }) };
        if (req.Method == HttpMethod.Get && percorso == "/v1.0/me/mailFolders/inbox/messages")
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new
                {
                    value = new[]
                    {
                        new
                        {
                            id = "NDR-1", receivedDateTime = DateTime.UtcNow.ToString("O"),
                            subject = oggettoNdr,
                            from = new { emailAddress = new { address = "postmaster@outlook.com" } },
                            body = new { content = corpoNdr },
                        },
                    },
                }),
            };
        if (req.Method == HttpMethod.Patch && percorso == "/v1.0/me/messages/NDR-1")
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { id = "NDR-1" }) };
        if (req.Method == HttpMethod.Post && percorso == "/v1.0/me/mailFolders")
            return new HttpResponseMessage(HttpStatusCode.Created) { Content = JsonContent.Create(new { id = "ERRORI-1" }) };
        if (req.Method == HttpMethod.Post && percorso == "/v1.0/me/messages/NDR-1/move")
            return new HttpResponseMessage(HttpStatusCode.Created) { Content = JsonContent.Create(new { id = "NDR-MOVED" }) };
        return null;
    };

    private async Task<EsitoArricchimento> EseguiItemAsync(long itemId)
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var item = db.JobItems.Single(i => i.Id == itemId);
        var job = db.Jobs.Single(j => j.Id == item.JobId);
        var rif = await Riferimenti.LoadAsync(db, default);
        return await new MonitorConsegnaOutlook().EseguiAsync(
            new ContestoItem(db, rif, item.EntitaId, job, scope.ServiceProvider, item.Parametri), default);
    }

    [Fact]
    public async Task invio_massivo_controlla_ogni_destinatario_con_i_parametri_del_proprio_item()
    {
        var userId = UserId();
        await PreparaOffice365Async(userId);
        var c = await app.ClientAsync();
        var aziendaId = await c.CreaAziendaAsync($"Monitor {Guid.NewGuid():N}"[..20]);
        var primaEmail = $"primo-{Guid.NewGuid():N}@x.test";
        var secondaEmail = $"secondo-{Guid.NewGuid():N}@x.test";
        var primo = await c.CreaContattoAsync(aziendaId, "Primo Destinatario", new() { ["email"] = primaEmail });
        var secondo = await c.CreaContattoAsync(aziendaId, "Secondo Destinatario", new() { ["email"] = secondaEmail });
        var invioId = app.WithDb(db =>
        {
            var invio = new Job
            {
                Tipo = "outlook.bozze", Entita = EntitaTipo.Azienda, Stato = StatoJob.InCorso, Totale = 2,
                UtenteId = userId, CreatoIl = DateTime.UtcNow,
            };
            db.Jobs.Add(invio);
            db.SaveChanges();
            return invio.Id;
        });

        using (var scope = app.Services.CreateScope())
        {
            var monitoraggio = scope.ServiceProvider.GetRequiredService<MonitoraggioInviiOutlookService>();
            var adesso = DateTime.UtcNow;
            await monitoraggio.AccodaAsync(userId, primo, primaEmail, "Proposta per Primo", adesso, null, default, invioId);
            await monitoraggio.AccodaAsync(userId, secondo, secondaEmail, "Proposta per Secondo", adesso, null, default, invioId);
        }

        var items = app.WithDb(db => db.JobItems
            .Where(i => i.Job!.Tipo == OrigineJob.TipoMonitorConsegnaOutlook && i.Job.DopoJobId == invioId)
            .OrderBy(i => i.Id).Select(i => new { i.Id, i.JobId, i.EntitaId, i.Parametri }).ToList());
        Assert.Equal(2, items.Count);
        Assert.Single(items.Select(i => i.JobId).Distinct());
        Assert.Contains(secondaEmail, items[1].Parametri);

        // Outlook ha respinto solo la seconda email: il suo item la riconosce, quello del primo no.
        app.Services.GetRequiredService<MicrosoftFinto>().Intercetta = CasellaConNdr(secondaEmail, "Proposta per Secondo");

        var primaDelControllo = DateTime.UtcNow;
        var esitoPrimo = await EseguiItemAsync(items[0].Id);
        Assert.Null(esitoPrimo.Codice);
        Assert.Equal("In attesa di un rapporto di mancata consegna", esitoPrimo.Riepilogo);
        // Il prossimo controllo cade dopo 5 minuti, non a un quarto della durata del monitor (15 minuti con il default).
        Assert.NotNull(esitoPrimo.RiprovaIl);
        Assert.InRange(esitoPrimo.RiprovaIl!.Value, primaDelControllo.AddMinutes(5), DateTime.UtcNow.AddMinutes(5));

        var esitoSecondo = await EseguiItemAsync(items[1].Id);
        Assert.Equal(EsitiItem.DatoDiverso, esitoSecondo.Codice);
        Assert.Contains(secondaEmail, esitoSecondo.Riepilogo);
        Assert.Null(app.WithDb(db => db.Contatti.Single(x => x.Id == secondo).Email));
        Assert.Equal(primaEmail, app.WithDb(db => db.Contatti.Single(x => x.Id == primo).Email));
    }

    [Fact]
    public async Task item_senza_parametri_propri_usa_quelli_del_job()
    {
        var userId = UserId();
        await PreparaOffice365Async(userId);
        var c = await app.ClientAsync();
        var aziendaId = await c.CreaAziendaAsync($"Monitor {Guid.NewGuid():N}"[..20]);
        var email = $"vecchio-{Guid.NewGuid():N}@x.test";
        var contatto = await c.CreaContattoAsync(aziendaId, "Item Vecchio", new() { ["email"] = email });
        var itemId = app.WithDb(db =>
        {
            var job = new Job
            {
                Tipo = OrigineJob.TipoMonitorConsegnaOutlook, Entita = EntitaTipo.Contatto, Stato = StatoJob.InCorso, Totale = 1,
                UtenteId = userId, CreatoIl = DateTime.UtcNow,
                Parametri = JsonSerializer.Serialize(new ParametriMonitorConsegnaOutlook(email, "Oggetto vecchio", DateTime.UtcNow, null), ProposteService.Json),
            };
            db.Jobs.Add(job);
            db.SaveChanges();
            var item = new JobItem { JobId = job.Id, EntitaId = contatto, Stato = StatoItem.InCorso };
            db.JobItems.Add(item);
            db.SaveChanges();
            return item.Id;
        });
        app.Services.GetRequiredService<MicrosoftFinto>().Intercetta = CasellaConNdr(email, "Oggetto vecchio");

        var esito = await EseguiItemAsync(itemId);

        Assert.Equal(EsitiItem.DatoDiverso, esito.Codice);
        Assert.Contains(email, esito.Riepilogo);
    }

    private int AziendaContattata(ApiClient c) => c.CreaAziendaAsync($"Ndr {Guid.NewGuid():N}"[..20],
        new() { ["qualifica"] = Qualifica.ContattatoViaEmail }).GetAwaiter().GetResult();

    private string QualificaDi(int aziendaId) => app.WithDb(db => db.Aziende.Where(a => a.Id == aziendaId).Select(a => a.Qualifica!.Nome).Single());

    private long ItemMonitor(string userId, int contattoId, string email, string oggetto) => app.WithDb(db =>
    {
        var job = new Job
        {
            Tipo = OrigineJob.TipoMonitorConsegnaOutlook, Entita = EntitaTipo.Contatto, Stato = StatoJob.InCorso, Totale = 1,
            UtenteId = userId, CreatoIl = DateTime.UtcNow,
        };
        db.Jobs.Add(job);
        db.SaveChanges();
        var item = new JobItem
        {
            JobId = job.Id, EntitaId = contattoId, Stato = StatoItem.InCorso,
            Parametri = JsonSerializer.Serialize(new ParametriMonitorConsegnaOutlook(email, oggetto, DateTime.UtcNow, null), ProposteService.Json),
        };
        db.JobItems.Add(item);
        db.SaveChanges();
        return item.Id;
    });

    [Fact]
    public async Task ndr_office365_in_italiano_esclude_l_email_e_riporta_l_azienda_a_da_valutare()
    {
        var userId = UserId();
        await PreparaOffice365Async(userId);
        var c = await app.ClientAsync();
        var aziendaId = AziendaContattata(c);
        var email = $"rizzelli-{Guid.NewGuid():N}@ethicasystem.test";
        var contatto = await c.CreaContattoAsync(aziendaId, "Antonio Rizzelli", new() { ["email"] = email });
        var oggetto = "Zenitco: competenze database a supporto della tua offerta";
        var itemId = ItemMonitor(userId, contatto, email, oggetto);
        // Il rapporto reale di Office 365 (job #1383): codice 5.4.1 e testo in italiano, senza 5.1.1 né frasi inglesi.
        app.Services.GetRequiredService<MicrosoftFinto>().Intercetta = CasellaConMessaggioNdr($"Non recapitabile: {oggetto}",
            $"<p>Non è stato possibile recapitare il messaggio a <a>{email}</a>.</p><p>rizzelli non è stato trovato in ethicasystem.test.</p>"
            + "<p>Azione richiesta</p><p>Destinatario</p><p>Indirizzo destinatario sconosciuto</p>"
            + "<p>Remote server returned '550 5.4.1 Recipient address rejected: Access denied. AS(201806281)'</p>");

        var esito = await EseguiItemAsync(itemId);

        Assert.Equal(EsitiItem.DatoDiverso, esito.Codice);
        Assert.Null(app.WithDb(db => db.Contatti.Single(x => x.Id == contatto).Email));
        Assert.Equal(Qualifica.DaValutare, QualificaDi(aziendaId));
    }

    /// <summary>
    /// Come arriva su Zenitco l'NDR di 3dsurface.it: mittente postmaster, oggetto «Non recapitabile: …», nel corpo solo
    /// l'avviso «email esterna» e il rapporto vero in un allegato message/rfc822. Il MIME (<c>$value</c>)
    /// contiene il rapporto anche se il corpo esterno menziona già il destinatario.
    /// </summary>
    private static Func<HttpRequestMessage, HttpResponseMessage?> CasellaConNdrInAllegato(string oggetto, string? corpoMessaggio, string mime,
        string? oggettoRapporto = null) => req =>
    {
        var percorso = Uri.UnescapeDataString(req.RequestUri!.AbsolutePath);
        if (req.Method == HttpMethod.Get && percorso == "/v1.0/me/mailFolders")
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { value = Array.Empty<object>() }) };
        if (req.Method == HttpMethod.Get && percorso == "/v1.0/me/mailFolders/inbox/messages")
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new
                {
                    value = new[]
                    {
                        new
                        {
                            id = "NDR-1", receivedDateTime = DateTime.UtcNow.ToString("O"), subject = oggettoRapporto ?? $"Non recapitabile: {oggetto}",
                            from = new { emailAddress = new { address = "postmaster@3dsurface.test" } },
                            body = new { content = corpoMessaggio ?? "<p>Attenzione: questa email proviene da un indirizzo esterno a Zenitco.</p>" },
                            hasAttachments = true,
                        },
                    },
                }),
            };
        if (req.Method == HttpMethod.Get && percorso == "/v1.0/me/messages/NDR-1/attachments")
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"value":[{"@odata.type":"#microsoft.graph.itemAttachment","id":"ATT-1","name":"Non recapitabile","contentType":"message/rfc822","size":40000}]}""",
                    System.Text.Encoding.UTF8, "application/json"),
            };
        if (req.Method == HttpMethod.Get && percorso == "/v1.0/me/messages/NDR-1/attachments/ATT-1")
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"@odata.type":"#microsoft.graph.itemAttachment","id":"ATT-1"}""",
                    System.Text.Encoding.UTF8, "application/json"),
            };
        if (req.Method == HttpMethod.Get && percorso == "/v1.0/me/messages/NDR-1/attachments/ATT-1/$value")
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(mime) };
        if (req.Method == HttpMethod.Patch && percorso == "/v1.0/me/messages/NDR-1")
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { id = "NDR-1" }) };
        if (req.Method == HttpMethod.Post && percorso == "/v1.0/me/mailFolders")
            return new HttpResponseMessage(HttpStatusCode.Created) { Content = JsonContent.Create(new { id = "ERRORI-1" }) };
        if (req.Method == HttpMethod.Post && percorso == "/v1.0/me/messages/NDR-1/move")
            return new HttpResponseMessage(HttpStatusCode.Created) { Content = JsonContent.Create(new { id = "NDR-MOVED" }) };
        return null;
    };

    private static string MimeNdr(string email, string oggetto) => $"""
        Content-Type: multipart/report; report-type=delivery-status; boundary="b1"
        Subject: Non recapitabile: {oggetto}

        --b1
        Content-Type: text/plain; charset="iso-8859-1"
        Content-Transfer-Encoding: quoted-printable

        Non =E8 stato possibile recapitare il messaggio a {email[..^2]}=
        {email[^2..]}.
        --b1
        Content-Type: message/delivery-status

        Final-Recipient: rfc822;{email}
        Action: failed
        Status: 5.1.10
        Diagnostic-Code: smtp;550 5.1.10 RESOLVER.ADR.RecipientNotFound; Recipient {email} not found by SMTP address lookup
        --b1--
        """;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ndr_in_allegato_viene_riconosciuto_dal_contenuto_dell_allegato(bool corpoElemento)
    {
        var userId = UserId();
        await PreparaOffice365Async(userId);
        var c = await app.ClientAsync();
        var aziendaId = AziendaContattata(c);
        var email = $"murari-{Guid.NewGuid():N}@3dsurface.test";
        var contatto = await c.CreaContattoAsync(aziendaId, "Murari Thakur", new() { ["email"] = email });
        var oggetto = "Zenitco: competenze database a supporto della tua offerta";
        var itemId = ItemMonitor(userId, contatto, email, oggetto);
        app.Services.GetRequiredService<MicrosoftFinto>().Intercetta = CasellaConNdrInAllegato(oggetto,
            corpoElemento ? $"<p>Non è stato possibile recapitare il messaggio a {email}.</p><p>murari non è stato trovato in 3dsurface.test.</p>"
                + $"<p>Errore: 550 5.1.10 RESOLVER.ADR.RecipientNotFound; Recipient {email} not found by SMTP address lookup</p>" : null,
            MimeNdr(email, oggetto));

        var esito = await EseguiItemAsync(itemId);

        Assert.Equal(EsitiItem.DatoDiverso, esito.Codice);
        Assert.Contains("5.1.10", esito.Anomalia);
        Assert.Null(app.WithDb(db => db.Contatti.Single(x => x.Id == contatto).Email));
        Assert.Equal(Qualifica.DaValutare, QualificaDi(aziendaId));
        var richieste = app.Services.GetRequiredService<MicrosoftFinto>().Richieste;
        Assert.Contains("GRAPH PATCH /v1.0/me/messages/NDR-1", richieste);
        Assert.Contains("GRAPH POST /v1.0/me/messages/NDR-1/move", richieste);
    }

    [Fact]
    public async Task ndr_con_destinatario_nel_corpo_e_oggetto_solo_nell_allegato_viene_riconosciuto()
    {
        var userId = UserId();
        await PreparaOffice365Async(userId);
        var c = await app.ClientAsync();
        var aziendaId = AziendaContattata(c);
        var email = $"allegato-{Guid.NewGuid():N}@x.test";
        var contatto = await c.CreaContattoAsync(aziendaId, "Ndr Allegato", new() { ["email"] = email });
        var oggetto = "Proposta commerciale";
        var itemId = ItemMonitor(userId, contatto, email, oggetto);
        app.Services.GetRequiredService<MicrosoftFinto>().Intercetta = CasellaConNdrInAllegato(oggetto,
            $"<p>Rapporto relativo a {email}</p>", MimeNdr(email, oggetto), "Non recapitabile: messaggio allegato");

        var esito = await EseguiItemAsync(itemId);

        Assert.Equal(EsitiItem.DatoDiverso, esito.Codice);
        Assert.Null(app.WithDb(db => db.Contatti.Single(x => x.Id == contatto).Email));
        var richieste = app.Services.GetRequiredService<MicrosoftFinto>().Richieste;
        Assert.Contains("GRAPH GET /v1.0/me/messages/NDR-1/attachments/ATT-1/$value", richieste);
        Assert.Contains("GRAPH PATCH /v1.0/me/messages/NDR-1", richieste);
        Assert.Contains("GRAPH POST /v1.0/me/messages/NDR-1/move", richieste);
    }

    [Theory]
    [InlineData("552 5.2.2 Mailbox full, quota exceeded")]
    [InlineData("550 5.7.1 Delivery not authorized by recipient policy")]
    [InlineData("550 5.4.1 Relay Access Denied")]
    [InlineData("550 5.0.350 Remote server returned an error")]
    [InlineData("554 5.4.14 Hop count exceeded")]
    public async Task ndr_smtp_di_classe_5_esclude_l_email_anche_se_la_casella_non_risulta_inesistente(string diagnostica)
    {
        var userId = UserId();
        await PreparaOffice365Async(userId);
        var c = await app.ClientAsync();
        var aziendaId = AziendaContattata(c);
        var email = $"recapito-{Guid.NewGuid():N}@x.test";
        var contatto = await c.CreaContattoAsync(aziendaId, "Recapito Incerto", new() { ["email"] = email });
        var oggetto = "Proposta commerciale";
        var itemId = ItemMonitor(userId, contatto, email, oggetto);
        app.Services.GetRequiredService<MicrosoftFinto>().Intercetta = CasellaConMessaggioNdr($"Undeliverable: {oggetto}",
            $"<p>Delivery to {email} failed.</p><p>{diagnostica}</p>");

        var esito = await EseguiItemAsync(itemId);

        Assert.Equal(EsitiItem.DatoDiverso, esito.Codice);
        Assert.Null(app.WithDb(db => db.Contatti.Single(x => x.Id == contatto).Email));
        Assert.Equal(Qualifica.DaValutare, QualificaDi(aziendaId));
        Assert.Empty(esito.Proposte);
    }

    [Fact]
    public async Task ndr_smtp_di_classe_4_non_esclude_l_email()
    {
        var userId = UserId();
        await PreparaOffice365Async(userId);
        var c = await app.ClientAsync();
        var aziendaId = AziendaContattata(c);
        var email = $"temporanea-{Guid.NewGuid():N}@x.test";
        var contatto = await c.CreaContattoAsync(aziendaId, "Recapito Temporaneo", new() { ["email"] = email });
        var itemId = ItemMonitor(userId, contatto, email, "Proposta commerciale");
        app.Services.GetRequiredService<MicrosoftFinto>().Intercetta = CasellaConMessaggioNdr("Undeliverable: Proposta commerciale",
            $"<p>Delivery to {email} failed.</p><p>451 4.4.7 Message expired</p>");

        var esito = await EseguiItemAsync(itemId);

        Assert.Equal(EsitiItem.DatoIncerto, esito.Codice);
        Assert.Equal(email, app.WithDb(db => db.Contatti.Single(x => x.Id == contatto).Email));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task messaggio_outlook_spostato_durante_il_controllo_attende_il_prossimo_giro(bool duranteLetturaAllegati)
    {
        var userId = UserId();
        await PreparaOffice365Async(userId);
        var c = await app.ClientAsync();
        var aziendaId = AziendaContattata(c);
        var email = $"spostata-{Guid.NewGuid():N}@x.test";
        var contatto = await c.CreaContattoAsync(aziendaId, "Messaggio Spostato", new() { ["email"] = email });
        var oggetto = "Proposta commerciale";
        var itemId = ItemMonitor(userId, contatto, email, oggetto);
        var casella = duranteLetturaAllegati
            ? CasellaConNdrInAllegato(oggetto, $"<p>Delivery to {email} failed.</p>", MimeNdr(email, oggetto))
            : CasellaConMessaggioNdr($"Undeliverable: {oggetto}", $"<p>Delivery to {email} failed. 550 5.7.1</p>");
        app.Services.GetRequiredService<MicrosoftFinto>().Intercetta = req =>
        {
            var percorso = Uri.UnescapeDataString(req.RequestUri!.AbsolutePath);
            if (req.Method == HttpMethod.Get && duranteLetturaAllegati && percorso == "/v1.0/me/messages/NDR-1/attachments" ||
                req.Method == HttpMethod.Patch && !duranteLetturaAllegati && percorso == "/v1.0/me/messages/NDR-1")
                return MicrosoftFinto.ErroreGraph(HttpStatusCode.NotFound, "ErrorItemNotFound", "Il messaggio è stato spostato");
            return casella(req);
        };

        var prima = DateTime.UtcNow;
        var esito = await EseguiItemAsync(itemId);

        Assert.Null(esito.Codice);
        Assert.NotNull(esito.RiprovaIl);
        Assert.InRange(esito.RiprovaIl.Value, prima.AddMinutes(5), DateTime.UtcNow.AddMinutes(5));
        Assert.Equal(email, app.WithDb(db => db.Contatti.Single(x => x.Id == contatto).Email));
    }

    [Fact]
    public async Task outlook_550_5_5_0_mailbox_unavailable_esclude_la_casella_outlook()
    {
        var userId = UserId();
        await PreparaOffice365Async(userId);
        var c = await app.ClientAsync();
        var aziendaId = AziendaContattata(c);
        var email = $"inesistente-{Guid.NewGuid():N}@outlook.com";
        var contatto = await c.CreaContattoAsync(aziendaId, "Casella Outlook", new() { ["email"] = email });
        var oggetto = "Proposta commerciale";
        var itemId = ItemMonitor(userId, contatto, email, oggetto);
        app.Services.GetRequiredService<MicrosoftFinto>().Intercetta = CasellaConMessaggioNdr($"Undeliverable: {oggetto}",
            $"<p>Delivery to {email} failed.</p><p>550 5.5.0 Requested action not taken: mailbox unavailable</p>");

        var esito = await EseguiItemAsync(itemId);

        Assert.Equal(EsitiItem.DatoDiverso, esito.Codice);
        Assert.Null(app.WithDb(db => db.Contatti.Single(x => x.Id == contatto).Email));
    }

    [Fact]
    public async Task rapporto_con_piu_destinatari_usa_solo_la_diagnostica_del_destinatario_monitorato()
    {
        var userId = UserId();
        await PreparaOffice365Async(userId);
        var c = await app.ClientAsync();
        var aziendaId = AziendaContattata(c);
        var email = $"valida-{Guid.NewGuid():N}@x.test";
        var contatto = await c.CreaContattoAsync(aziendaId, "Destinatario Valido", new() { ["email"] = email });
        var oggetto = "Proposta commerciale";
        var itemId = ItemMonitor(userId, contatto, email, oggetto);
        var mime = $"""
            Subject: {oggetto}
            Content-Type: message/delivery-status

            Final-Recipient: rfc822; altra@x.test
            Action: failed
            Status: 5.1.10
            Diagnostic-Code: smtp; 550 RecipientNotFound

            Final-Recipient: rfc822; {email}
            Action: failed
            Status: 5.7.1
            Diagnostic-Code: smtp; 550 Delivery not authorized

            """;
        app.Services.GetRequiredService<MicrosoftFinto>().Intercetta = CasellaConNdrInAllegato(oggetto, null, mime);

        var esito = await EseguiItemAsync(itemId);

        Assert.Equal(EsitiItem.DatoDiverso, esito.Codice);
        Assert.Null(app.WithDb(db => db.Contatti.Single(x => x.Id == contatto).Email));
        Assert.Empty(esito.Proposte);
        Assert.Contains("5.7.1", esito.Anomalia);
    }

    [Fact]
    public async Task conferma_della_mancata_consegna_esclude_l_email_e_riporta_l_azienda_a_da_valutare()
    {
        var userId = UserId();
        var c = await app.ClientAsync();
        var aziendaId = AziendaContattata(c);
        var email = $"respinta-{Guid.NewGuid():N}@x.test";
        var contatto = await c.CreaContattoAsync(aziendaId, "Mancata Consegna", new() { ["email"] = email });
        var propostaId = app.WithDb(db =>
        {
            var p = new Proposta
            {
                Entita = EntitaTipo.Contatto, EntitaId = contatto, AziendaId = aziendaId, Tipo = MonitorConsegnaOutlook.TipoJob,
                Campo = CampiSpeciali.MancataConsegnaEmail, ValoreProposto = $"Undeliverable: Offerta · codice 5.7.1: Delivery to {email} failed",
                Confidenza = 0, Evidenze = $"Outlook ha segnalato un errore di consegna per {email}.", Stato = StatoProposta.InAttesa,
                CreataIl = DateTime.UtcNow,
            };
            db.Proposte.Add(p);
            db.SaveChanges();
            return p.Id;
        });

        var decisione = await c.PostJsonAsync("/api/proposte/decidi", new { ids = new[] { propostaId }, azione = "applica" });

        Assert.True(decisione.GetProperty("ok").GetInt32() == 1, decisione.ToString());
        Assert.Equal(StatoProposta.Applicata, app.WithDb(db => db.Proposte.Single(p => p.Id == propostaId).Stato));
        Assert.Null(app.WithDb(db => db.Contatti.Single(x => x.Id == contatto).Email));
        Assert.Equal(Qualifica.DaValutare, QualificaDi(aziendaId));
        Assert.Equal(userId, app.WithDb(db => db.Proposte.Single(p => p.Id == propostaId).DecisaDa));
    }

    [Fact]
    public async Task conferma_di_rapporto_troncato_usa_il_destinatario_nelle_evidenze()
    {
        var c = await app.ClientAsync();
        var aziendaId = AziendaContattata(c);
        var email = $"respinta-{Guid.NewGuid():N}@x.test";
        var contatto = await c.CreaContattoAsync(aziendaId, "Rapporto Lungo", new() { ["email"] = email });
        var propostaId = app.WithDb(db =>
        {
            var p = new Proposta
            {
                Entita = EntitaTipo.Contatto, EntitaId = contatto, AziendaId = aziendaId,
                Tipo = MonitorConsegnaOutlook.TipoJob, Campo = CampiSpeciali.MancataConsegnaEmail,
                ValoreProposto = new string('X', 4000),
                Evidenze = $"Outlook ha segnalato un errore di consegna per {email}.",
                Stato = StatoProposta.InAttesa, CreataIl = DateTime.UtcNow,
            };
            db.Proposte.Add(p);
            db.SaveChanges();
            return p.Id;
        });

        var decisione = await c.PostJsonAsync("/api/proposte/decidi", new { ids = new[] { propostaId }, azione = "applica" });

        Assert.Equal(1, decisione.GetProperty("ok").GetInt32());
        Assert.Null(app.WithDb(db => db.Contatti.Single(x => x.Id == contatto).Email));
        Assert.Equal(Qualifica.DaValutare, QualificaDi(aziendaId));
    }

    [Fact]
    public async Task rapporto_lungo_con_codice_smtp_5_esclude_l_email_senza_proposta()
    {
        var userId = UserId();
        await PreparaOffice365Async(userId);
        var c = await app.ClientAsync();
        var aziendaId = AziendaContattata(c);
        var email = $"respinta-{Guid.NewGuid():N}@x.test";
        var contatto = await c.CreaContattoAsync(aziendaId, "Rapporto Lungo", new() { ["email"] = email });
        var oggetto = "Offerta";
        var itemId = ItemMonitor(userId, contatto, email, oggetto);
        var corpo = $"<p>550 5.4.12 {new string('X', 4200)} Delivery to {email} failed.</p>";
        app.Services.GetRequiredService<MicrosoftFinto>().Intercetta = CasellaConMessaggioNdr($"Undeliverable: {oggetto}", corpo);

        var esito = await EseguiItemAsync(itemId);

        Assert.Equal(EsitiItem.DatoDiverso, esito.Codice);
        Assert.Null(app.WithDb(db => db.Contatti.Single(x => x.Id == contatto).Email));
        Assert.Empty(esito.Proposte);
    }

    [Fact]
    public async Task conferma_della_mancata_consegna_non_tocca_altre_qualifiche_ne_un_email_cambiata()
    {
        var c = await app.ClientAsync();
        var aziendaId = await c.CreaAziendaAsync($"Ndr {Guid.NewGuid():N}"[..20], new() { ["qualifica"] = "Già in contatto" });
        var nuovaEmail = $"nuova-{Guid.NewGuid():N}@x.test";
        var contatto = await c.CreaContattoAsync(aziendaId, "Email Cambiata", new() { ["email"] = nuovaEmail });
        var propostaId = app.WithDb(db =>
        {
            var p = new Proposta
            {
                Entita = EntitaTipo.Contatto, EntitaId = contatto, AziendaId = aziendaId, Tipo = MonitorConsegnaOutlook.TipoJob,
                Campo = CampiSpeciali.MancataConsegnaEmail, ValoreProposto = "Undeliverable: Offerta: Delivery to vecchia@x.test failed",
                Confidenza = 0, Evidenze = "Outlook ha segnalato un errore di consegna per vecchia@x.test.", Stato = StatoProposta.InAttesa,
                CreataIl = DateTime.UtcNow,
            };
            db.Proposte.Add(p);
            db.SaveChanges();
            return p.Id;
        });

        await c.PostJsonAsync("/api/proposte/decidi", new { ids = new[] { propostaId }, azione = "applica" });

        Assert.Equal(nuovaEmail, app.WithDb(db => db.Contatti.Single(x => x.Id == contatto).Email));
        Assert.Equal("Già in contatto", QualificaDi(aziendaId));
    }
}
