using System.Net;
using System.Net.Http.Json;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.BlackList;
using AntiCrm.Api.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AntiCrm.Api.Tests;

public sealed class ContattabilitaTests(TestApp app) : ApiTest(app)
{
    private const string Finalita = "ricontatto-commerciale";

    private Contattabilita Valuta(int contatto) =>
        App.WithDb(db => new ContattabilitaService(db, App.BlackListKey).ValutaContattoAsync(contatto).GetAwaiter().GetResult())!;

    private static string Piva() => Random.Shared.NextInt64(10_000_000_000, 99_999_999_999).ToString();

    private static string Unico() => Guid.NewGuid().ToString("N")[..8];

    private T Bl<T>(Func<BlackListService, Task<T>> operazione) =>
        App.WithDb(db => operazione(new BlackListService(db, App.BlackListKey)).GetAwaiter().GetResult());

    private void BlVuoto(Func<BlackListService, Task> operazione) =>
        App.WithDb(db =>
        {
            operazione(new BlackListService(db, App.BlackListKey)).GetAwaiter().GetResult();
            return 0;
        });

    private async Task<HttpResponseMessage> ConsensoAsync(HttpClient pub, string email, bool concesso) =>
        await pub.PostAsJsonAsync("/api/public/consensi", new { email, finalita = Finalita, versioneInformativa = "1.0", concesso });

    [Fact]
    public async Task Consenso_BloccaSoloSeLUltimaSceltaNonEConcessa()
    {
        var c = await App.ClientAsync();
        using var pub = App.CreateClient();
        var az = await c.CreaAziendaAsync($"Cons {Unico()}");
        var email = $"cons-{Unico()}@example.com";
        var contatto = await c.CreaContattoAsync(az, "Anna Verde", new() { ["email"] = email });
        Assert.True(Valuta(contatto).Contattabile); // nessuna prova: non blocca

        Assert.Equal(HttpStatusCode.Created, (await ConsensoAsync(pub, email, concesso: false)).StatusCode);
        var negato = Valuta(contatto);
        Assert.False(negato.Contattabile);
        Assert.Contains(negato.Blocchi, b => b.Descrizione.Contains("negato", StringComparison.Ordinal));

        // Il consenso facoltativo non si attiva da solo: resta in attesa finché l'interessato conferma dall'email.
        while (App.Mail.Sent.TryDequeue(out _)) { }
        Assert.Equal(HttpStatusCode.Created, (await ConsensoAsync(pub, email, concesso: true)).StatusCode);
        Assert.False(Valuta(contatto).Contattabile);
        var conferma = System.Text.RegularExpressions.Regex.Match(Assert.Single(App.Mail.Sent).Text, @"/api/public/consensi/opt-in/([A-F0-9]+)").Groups[1].Value;
        Assert.Equal(HttpStatusCode.OK, (await pub.PostAsync($"/api/public/consensi/opt-in/{conferma}", null)).StatusCode);
        Assert.True(Valuta(contatto).Contattabile);

        var revoca = await c.PostJsonAsync("/api/admin/sales/consensi/revoca", new { soggetto = email, finalita = Finalita });
        Assert.Equal(1, revoca.GetProperty("revocati").GetInt32());
        var revocato = Valuta(contatto);
        Assert.False(revocato.Contattabile);
        Assert.Contains(revocato.Blocchi, b => b.Descrizione.Contains("revocato", StringComparison.Ordinal));

        // La revoca ha creato una proiezione GDPR HMAC, separata dalla lista business.
        Assert.True(App.WithDb(db => db.EsclusioniGdpr.Any(x => x.ContattoId == contatto && x.RimossaIl == null)));
    }

    [Fact]
    public async Task VoceBlackList_ContattoBloccato_IdempotenteEDeduplicata_eRimovibileConMotivo()
    {
        var c = await App.ClientAsync();
        var az = await c.CreaAziendaAsync($"Bl {Unico()}");
        var email = $"bl-{Unico()}@example.com";
        var contatto = await c.CreaContattoAsync(az, "Bruno Neri", new() { ["email"] = email });

        var prima = Bl(b => b.AggiungiAsync(LivelloBlackList.Contatto, email, MotivoBlackList.Cliente,
            OrigineBlackList.Manuale, note: "contratto attivo", contattoId: contatto));
        var seconda = Bl(b => b.AggiungiAsync(LivelloBlackList.Contatto, email.ToUpperInvariant(), MotivoBlackList.Cliente, OrigineBlackList.Manuale));
        Assert.Equal(prima.Id, seconda.Id);
        Assert.Equal(1, App.WithDb(db => db.BlackList.Count(x => x.ValoreHash == App.BlackListKey.Hash(LivelloBlackList.Contatto, email) && x.RimossaIl == null)));

        var blocco = Valuta(contatto);
        Assert.False(blocco.Contattabile);
        Assert.Contains(blocco.Blocchi, b => b.Descrizione.Contains("cliente", StringComparison.Ordinal) && b.Descrizione.Contains("contratto attivo"));

        // Rimozione: il motivo è obbligatorio e la voce resta nel database come traccia.
        Assert.Throws<ArgumentException>(() => BlVuoto(b => b.RimuoviAsync(prima.Id, " ")));
        BlVuoto(b => b.RimuoviAsync(prima.Id, "cliente non più attivo"));
        Assert.True(Valuta(contatto).Contattabile);
        Assert.Equal("cliente non più attivo", App.WithDb(db => db.BlackList.Single(x => x.Id == prima.Id).MotivoRimozione));
    }

    [Fact]
    public async Task OptOut_NonConservaLEmailInChiaro_EViene_TolTosoDaUnNuovoConsenso()
    {
        var c = await App.ClientAsync();
        using var pub = App.CreateClient();
        var az = await c.CreaAziendaAsync($"Opt {Unico()}");
        var email = $"opt-{Unico()}@example.com";
        var contatto = await c.CreaContattoAsync(az, "Carla Blu", new() { ["email"] = email });
        await c.PostJsonAsync("/api/admin/consensi/revoca", new { soggetto = email, finalita = Finalita });

        var voce = App.WithDb(db => db.EsclusioniGdpr.Single(x => x.ValoreHash == App.BlackListKey.HashGdpr(LivelloBlackList.Contatto, email) && x.RimossaIl == null));
        Assert.False(Valuta(contatto).Contattabile);

        // Un consenso pubblico non verificato non supera la proiezione; una scelta admin verificata sì.
        Assert.Equal(HttpStatusCode.Created, (await ConsensoAsync(pub, email, concesso: true)).StatusCode);
        Assert.False(Valuta(contatto).Contattabile);
        await c.PostJsonAsync("/api/admin/consensi", new
        {
            soggetto = email, finalita = Finalita, versioneInformativa = "1.0", concesso = true, prova = "verifica",
        });
        Assert.True(Valuta(contatto).Contattabile);
        Assert.NotNull(App.WithDb(db => db.EsclusioniGdpr.Single(x => x.Id == voce.Id).RimossaIl));
    }

    [Fact]
    public async Task OptOut_NonSiRimuoveConUnConsensoPubblicoNonVerificato()
    {
        var c = await App.ClientAsync();
        using var pub = App.CreateClient();
        var az = await c.CreaAziendaAsync($"Reg {Unico()}");
        var email = $"reg-{Unico()}@example.com";
        var contatto = await c.CreaContattoAsync(az, "Gino Arancio", new() { ["email"] = email });
        Bl(b => b.AggiungiOptOutAsync(email, OrigineBlackList.Manuale));

        // Chiunque può inviare un consenso con un'email altrui: non deve riattivare il contatto.
        Assert.Equal(HttpStatusCode.Created, (await ConsensoAsync(pub, email, concesso: true)).StatusCode);
        Assert.False(Valuta(contatto).Contattabile);
    }

    [Fact]
    public async Task VoceAzienda_BloccaTuttiIContattiDellAziendaESenzaPivaNonSiAggiunge()
    {
        var c = await App.ClientAsync();
        var piva = Piva();
        var az = await c.CreaAziendaAsync($"Pv {Unico()}", new() { ["partitaIva"] = piva });
        var uno = await c.CreaContattoAsync(az, "Dora Viola");
        var due = await c.CreaContattoAsync(az, "Elio Rosa");
        Assert.True(Valuta(uno).Contattabile);

        Bl(b => b.AggiungiAsync(LivelloBlackList.Azienda, piva, MotivoBlackList.Concorrente, OrigineBlackList.Manuale));
        Assert.False(Valuta(uno).Contattabile);
        Assert.False(Valuta(due).Contattabile);
        Assert.Contains(Valuta(due).Blocchi, b => b.Descrizione.StartsWith("Azienda nella lista di esclusione", StringComparison.Ordinal));

        var senzaPiva = await c.CreaAziendaAsync($"NoPv {Unico()}");
        var senzaPivaContatto = await c.CreaContattoAsync(senzaPiva, "Fabio Gialli");
        Assert.True(Valuta(senzaPivaContatto).Contattabile);
        Assert.Throws<ArgumentException>(() => Bl(b => b.AggiungiAsync(LivelloBlackList.Azienda, "", MotivoBlackList.Altro, OrigineBlackList.Manuale)));
    }
    [Fact]
    public async Task Destinatario_ConAziendaEsclusa_NonEContattabileAnchePerLaSolaEmail()
    {
        var c = await App.ClientAsync();
        var piva = Piva();
        var az = await c.CreaAziendaAsync($"Dest {Unico()}", new() { ["partitaIva"] = piva });
        var email = $"dest-{Unico()}@example.com";
        var contatto = await c.CreaContattoAsync(az, "Gina Blu", new() { ["email"] = email });
        ContattabilitaService Servizio(Data.AppDbContext db) => new(db, App.BlackListKey);
        Contattabilita Destinatario(string e, int? id = null) =>
            App.WithDb(db => Servizio(db).ValutaDestinatarioAsync(e, id).GetAwaiter().GetResult());
        Assert.True(Destinatario(email).Contattabile);

        // L'azienda è esclusa, l'email non è elencata da sola: l'indirizzo non è più contattabile.
        Bl(b => b.AggiungiAsync(LivelloBlackList.Azienda, piva, MotivoBlackList.Concorrente, OrigineBlackList.Manuale));
        var esito = Destinatario(email);
        Assert.False(esito.Contattabile);
        Assert.Contains(esito.Blocchi, b => b.Descrizione.StartsWith("Azienda nella lista di esclusione", StringComparison.Ordinal));
        // Anche indicando solo il Contatto, con un altro indirizzo.
        Assert.False(Destinatario("altro@example.com", contatto).Contattabile);
        // Un indirizzo che non appartiene a nessun Contatto non è toccato.
        Assert.True(Destinatario($"estraneo-{Unico()}@example.com").Contattabile);
    }
    [Fact]
    public async Task SchedaAzienda_ElencaIContattiNonContattabiliPerRagioniProprie_NonQuelliDovutiAllAzienda()
    {
        var c = await App.ClientAsync();
        var piva = Piva();
        var az = await c.CreaAziendaAsync($"Elenco {Unico()}", new() { ["partitaIva"] = piva });
        var emailEsclusa = $"escl-{Unico()}@example.com";
        await c.CreaContattoAsync(az, "Anna Libera", new() { ["email"] = $"libera-{Unico()}@example.com" });
        var bloccato = await c.CreaContattoAsync(az, "Bruno Escluso", new() { ["email"] = emailEsclusa });
        Bl(b => b.AggiungiAsync(LivelloBlackList.Contatto, emailEsclusa, MotivoBlackList.Cliente, OrigineBlackList.Manuale));

        var r = await c.GetJsonAsync($"/api/aziende/{az}/contatti-non-contattabili");
        Assert.Equal(2, r.GetProperty("totale").GetInt32());
        var elenco = r.GetProperty("bloccati").EnumerateArray().ToList();
        Assert.Single(elenco);
        Assert.Equal(bloccato, elenco[0].GetProperty("id").GetInt32());
        Assert.Equal("Bruno Escluso", elenco[0].GetProperty("nome").GetString());
        Assert.False(string.IsNullOrWhiteSpace(elenco[0].GetProperty("motivo").GetString()));

        // Se è esclusa l'intera azienda, i contatti lo sono di conseguenza: non si elencano uno per uno.
        Bl(b => b.AggiungiAsync(LivelloBlackList.Azienda, piva, MotivoBlackList.Concorrente, OrigineBlackList.Manuale));
        var dopo = await c.GetJsonAsync($"/api/aziende/{az}/contatti-non-contattabili");
        Assert.Equal(bloccato, Assert.Single(dopo.GetProperty("bloccati").EnumerateArray()).GetProperty("id").GetInt32());
    }
}

public sealed class BloccoEmailCommercialiTests(TestApp app) : ApiTest(app)
{
    [Fact]
    public async Task EmailCommerciale_NonPartePerChiHaChiestoDiNonEssereContattato_MaLeDiServizioSI()
    {
        var c = await App.ClientAsync();
        var email = $"mail-{Guid.NewGuid():N}@example.com";
        App.WithDb(db =>
        {
            new BlackListService(db, App.BlackListKey).AggiungiOptOutAsync(email, OrigineBlackList.Manuale).GetAwaiter().GetResult();
            return 0;
        });

        var fake = App.Mail;
        var blocco = new BloccoEmailCommerciali(fake, App.Services.GetRequiredService<IServiceScopeFactory>(),
            App.Services.GetRequiredService<ILogger<BloccoEmailCommerciali>>());
        await Assert.ThrowsAsync<EmailNonInviabileException>(() =>
            blocco.SendAsync(new MailMessage(email, "Promo", "<p>x</p>", "x", CategoriaEmail.Commerciale)));
        Assert.DoesNotContain(fake.Sent, m => m.To == email);

        await blocco.SendAsync(new MailMessage(email, "Conferma", "<p>x</p>", "x"));
        Assert.Contains(fake.Sent, m => m.To == email && m.Subject == "Conferma");
    }

    [Fact]
    public async Task EmailCommerciale_NonPartePerUnContattoDiUnAziendaEsclusa()
    {
        var c = await App.ClientAsync();
        var piva = Random.Shared.NextInt64(10_000_000_000, 99_999_999_999).ToString();
        var az = await c.CreaAziendaAsync($"Invio {Guid.NewGuid():N}", new() { ["partitaIva"] = piva });
        var email = $"invio-{Guid.NewGuid():N}@example.com";
        await c.CreaContattoAsync(az, "Ivo Verdi", new() { ["email"] = email });
        App.WithDb(db =>
        {
            new BlackListService(db, App.BlackListKey).AggiungiAsync(LivelloBlackList.Azienda, piva, MotivoBlackList.Concorrente, OrigineBlackList.Manuale).GetAwaiter().GetResult();
            return 0;
        });

        var fake = App.Mail;
        var blocco = new BloccoEmailCommerciali(fake, App.Services.GetRequiredService<IServiceScopeFactory>(),
            App.Services.GetRequiredService<ILogger<BloccoEmailCommerciali>>());
        await Assert.ThrowsAsync<EmailNonInviabileException>(() =>
            blocco.SendAsync(new MailMessage(email, "Promo", "<p>x</p>", "x", CategoriaEmail.Commerciale)));
        Assert.DoesNotContain(fake.Sent, m => m.To == email);
        // Le email di servizio partono comunque.
        await blocco.SendAsync(new MailMessage(email, "Conferma", "<p>x</p>", "x"));
        Assert.Contains(fake.Sent, m => m.To == email && m.Subject == "Conferma");
    }

    [Fact]
    public async Task EmailCommerciale_Inviata_SiRegistraComeAttivitaCollegataAContattoEAzienda()
    {
        var c = await App.ClientAsync();
        var az = await c.CreaAziendaAsync($"Invio attivita {Guid.NewGuid():N}");
        var email = $"invio-att-{Guid.NewGuid():N}@example.com";
        var ct = await c.CreaContattoAsync(az, "Nico Invio", new() { ["email"] = email });
        var estraneo = $"estraneo-{Guid.NewGuid():N}@example.com";
        var blocco = new BloccoEmailCommerciali(App.Mail, App.Services.GetRequiredService<IServiceScopeFactory>(),
            App.Services.GetRequiredService<ILogger<BloccoEmailCommerciali>>());

        await blocco.SendAsync(new MailMessage(email, "Proposta", "<p>x</p>", "x", CategoriaEmail.Commerciale));
        await blocco.SendAsync(new MailMessage(email, "Servizio", "<p>x</p>", "x"));
        await blocco.SendAsync(new MailMessage(estraneo, "Promo", "<p>x</p>", "x", CategoriaEmail.Commerciale));

        var attivita = App.WithDb(db => db.RecordOggetto.Join(db.OggettiCustom, x => x.OggettoCustomId, o => o.Id, (x, o) => new { x, o })
            .Where(y => y.o.Codice == "attivita" && (y.x.CustomFields.Contains(email) || y.x.CustomFields.Contains(estraneo))).Select(y => y.x).ToList());
        // Solo l'email commerciale a un contatto: né quella di servizio né quella a un indirizzo che non è un contatto.
        var rec = Assert.Single(attivita);
        var campi = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, System.Text.Json.JsonElement>>(rec.CustomFields)!;
        Assert.Equal("Inviata", campi["stato"].GetString());
        Assert.Equal("Proposta", campi["oggettoEmail"].GetString());
        Assert.Equal("Email", campi["tipo"].GetString());
        Assert.True(App.WithDb(db => db.RelazioniOggetto.Any(x => x.SorgenteRecordId == rec.Id && x.DestinazioneAziendaId == az)));
        Assert.True(App.WithDb(db => db.RelazioniOggetto.Any(x => x.SorgenteRecordId == rec.Id && x.DestinazioneContattoId == ct)));
    }
}
