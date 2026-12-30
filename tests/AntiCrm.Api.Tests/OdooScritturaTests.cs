using System.Net;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Odoo;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Tests;

/// <summary>
/// Scrittura verso Odoo: confronto, scelta dei campi, lock sul write_date, creazione del partner,
/// permessi, interruttore e storico. Usa l'Odoo simulato di <see cref="OdooFinto"/>.
/// </summary>
public partial class OdooTests
{
    private const string PasswordScrittura = "password-utente-123";

    /// <summary>Scrittura attiva con le mappature di test: azienda (telefono, sito, città, nome) e contatto (telefono, ruolo).</summary>
    private static readonly object[] MappatureDiTest =
    [
        new { entita = "azienda", sorgente = "telefono", destinazione = "phone" },
        new { entita = "azienda", sorgente = "sito", destinazione = "website" },
        new { entita = "azienda", sorgente = "citta", destinazione = "city" },
        new { entita = "azienda", sorgente = "ragioneSociale", destinazione = "name" },
        new { entita = "contatto", sorgente = "telefono", destinazione = "phone" },
        new { entita = "contatto", sorgente = "ruolo", destinazione = "function" },
        new { entita = "contatto", sorgente = "nomeCompleto", destinazione = "name" },
    ];

    /// <summary>Un'azienda con una P.IVA univoca, così ogni test ha il suo partner in Odoo.</summary>
    private static string PivaUnica() => $"{Random.Shared.NextInt64(10_000_000_000, 99_999_999_999)}";

    private static async Task<int> AziendaConCampiAsync(ApiClient c, string piva, Dictionary<string, string?> campi)
    {
        var tutti = new Dictionary<string, string?>(campi) { ["partitaIva"] = piva };
        return await c.CreaAziendaAsync("Acme Srl", tutti);
    }

    /// <summary>Attiva la scrittura con la mappatura di test (il PUT sostituisce la configurazione, quindi ripete url e database).</summary>
    private async Task AbilitaScritturaAsync(ApiClient admin, bool abilitata = true)
    {
        var r = await admin.PutAsync("/api/admin/odoo", new { url = Url, database = Database, scritturaAbilitata = abilitata, mappature = MappatureDiTest });
        r.EnsureSuccessStatusCode();
    }

    /// <summary>Un partner in Odoo con la P.IVA dell'azienda, già valorizzato. Restituisce l'id.</summary>
    private int PartnerAzienda(string piva, string telefono, string sito, string? citta = null, int id = 500) =>
        AggiungiPartner(new()
        {
            ["id"] = id,
            ["name"] = "Acme Srl",
            ["vat"] = "IT" + piva,
            ["is_company"] = true,
            ["phone"] = telefono,
            ["website"] = sito,
            ["city"] = citta ?? (object)false,
            ["parent_id"] = (object)false,
            ["customer_rank"] = 0,
            ["supplier_rank"] = 0,
            ["write_date"] = "2026-10-13 10:00:00",
        });

    private int AggiungiPartner(Dictionary<string, object?> partner)
    {
        Odoo.Partner.Add(partner);
        return (int)partner["id"]!;
    }

    private async Task<ApiClient> AdminScritturaAsync()
    {
        var admin = await PreparaAsync();
        Odoo.Utenti[Login] = Chiave;
        admin = await ConCredenzialiAsync(admin);
        return admin;
    }

    [Fact]
    public async Task Confronto_Azienda_ClassificaDiversiUgualiEVuoti()
    {
        var admin = await AdminScritturaAsync();
        await AbilitaScritturaAsync(admin);
        var piva = PivaUnica();
        var id = await AziendaConCampiAsync(admin, piva, new() { ["telefono"] = "02 111", ["sito"] = "acme.it" });
        PartnerAzienda(piva, telefono: "02 999", sito: "acme.it", citta: "Torino", id: 501);

        var c = await PrendiAsync(admin, $"/api/aziende/{id}/odoo/confronto");

        Assert.Equal("aggiorna", c.GetProperty("modo").GetString());
        Assert.Equal(501, c.GetProperty("partnerId").GetInt32());
        var esiti = c.GetProperty("righe").EnumerateArray()
            .ToDictionary(r => r.GetProperty("destinazione").GetString()!, r => r.GetProperty("esito").GetString());
        Assert.Equal("diverso", esiti["phone"]);
        Assert.Equal("uguale", esiti["website"]);
        // Il valore esiste in Odoo ma è vuoto in AntiCRM: scriverlo cancellerebbe il dato, quindi è un caso a parte.
        Assert.Equal("vuotoInAntiCrm", esiti["city"]);
    }

    [Fact]
    public async Task Aggiorna_ScriveSoloICampiScelti()
    {
        var admin = await AdminScritturaAsync();
        await AbilitaScritturaAsync(admin);
        var piva = PivaUnica();
        var id = await AziendaConCampiAsync(admin, piva, new() { ["telefono"] = "02 111", ["sito"] = "acme.it" });
        PartnerAzienda(piva, telefono: "02 999", sito: "vecchio.it", id: 502);

        var r = await PostJsonAsync(admin, $"/api/aziende/{id}/odoo/aggiorna", new { partnerId = 502, campi = new[] { "phone" } });

        Assert.Equal(1, r.GetProperty("scritti").GetInt32());
        var partner = Odoo.Partner.Single(p => (int)p["id"]! == 502);
        Assert.Equal("02 111", partner["phone"]);
        // Il sito è diverso, ma non era tra i campi scelti: resta quello di Odoo.
        Assert.Equal("vecchio.it", partner["website"]);
    }

    [Fact]
    public async Task Aggiorna_ValoreVuotoSolaSeSelezionato_CancellaIlCampoInOdoo()
    {
        var admin = await AdminScritturaAsync();
        await AbilitaScritturaAsync(admin);
        var piva = PivaUnica();
        var id = await AziendaConCampiAsync(admin, piva, new() { ["telefono"] = "02 111" });
        PartnerAzienda(piva, telefono: "02 111", sito: "acme.it", citta: "Torino", id: 503);

        // Senza la città scelta il campo resta com'è.
        await PostJsonAsync(admin, $"/api/aziende/{id}/odoo/aggiorna", new { partnerId = 503, campi = new[] { "phone" } });
        Assert.Equal("Torino", Odoo.Partner.Single(p => (int)p["id"]! == 503)["city"]);

        // Scelta esplicitamente: la città viene svuotata (false in XML-RPC).
        await PostJsonAsync(admin, $"/api/aziende/{id}/odoo/aggiorna", new { partnerId = 503, campi = new[] { "city" } });
        Assert.Equal(false, Odoo.Partner.Single(p => (int)p["id"]! == 503)["city"]);
    }

    [Fact]
    public async Task Aggiorna_SeOdooEMutatoNelFrattempo_RispondeConflitto()
    {
        var admin = await AdminScritturaAsync();
        await AbilitaScritturaAsync(admin);
        var piva = PivaUnica();
        var id = await AziendaConCampiAsync(admin, piva, new() { ["telefono"] = "02 111" });
        PartnerAzienda(piva, telefono: "02 999", sito: "acme.it", id: 504);

        // Il confronto legge il write_date; poi qualcuno modifica il partner in Odoo.
        var c = await PrendiAsync(admin, $"/api/aziende/{id}/odoo/confronto");
        var writeDate = c.GetProperty("writeDate").GetString();
        Odoo.Partner.Single(p => (int)p["id"]! == 504)["write_date"] = "2026-10-13 11:00:00";

        var r = await admin.PostAsync($"/api/aziende/{id}/odoo/aggiorna",
            new { partnerId = 504, writeDate, campi = new[] { "phone" } });

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Equal("02 999", Odoo.Partner.Single(p => (int)p["id"]! == 504)["phone"]);
    }

    [Fact]
    public async Task Confronto_PiuPartnerTrovati_ChiedeLaSceltaEPoiAccettaSoloUnoDeiTrovati()
    {
        var admin = await AdminScritturaAsync();
        await AbilitaScritturaAsync(admin);
        var piva = PivaUnica();
        var id = await AziendaConCampiAsync(admin, piva, new() { ["telefono"] = "02 111" });
        PartnerAzienda(piva, telefono: "02 999", sito: "a.it", id: 505);
        PartnerAzienda(piva, telefono: "02 888", sito: "b.it", id: 506);

        var c = await PrendiAsync(admin, $"/api/aziende/{id}/odoo/confronto");
        Assert.Equal("scelta", c.GetProperty("modo").GetString());
        Assert.Equal(2, c.GetProperty("candidati").GetArrayLength());

        // Senza una scelta esplicita non si scrive.
        var senza = await admin.PostAsync($"/api/aziende/{id}/odoo/aggiorna", new { campi = new[] { "phone" } });
        Assert.Equal(HttpStatusCode.BadRequest, senza.StatusCode);

        // Un partner che la chiave non individua non si può scegliere.
        var estraneo = await admin.PostAsync($"/api/aziende/{id}/odoo/aggiorna", new { partnerId = 999, campi = new[] { "phone" } });
        Assert.Equal(HttpStatusCode.NotFound, estraneo.StatusCode);
    }

    [Fact]
    public async Task Aggiorna_SenzaPartnerInOdoo_CreaLAziendaConLaPartitaIva()
    {
        var admin = await AdminScritturaAsync();
        await AbilitaScritturaAsync(admin);
        var piva = PivaUnica();
        var id = await AziendaConCampiAsync(admin, piva, new() { ["telefono"] = "02 555", ["ragioneSociale"] = "Nuova Srl" });

        var c = await PrendiAsync(admin, $"/api/aziende/{id}/odoo/confronto");
        Assert.Equal("crea", c.GetProperty("modo").GetString());

        var r = await PostJsonAsync(admin, $"/api/aziende/{id}/odoo/aggiorna", new { campi = new[] { "name", "phone" } });

        Assert.True(r.GetProperty("creato").GetBoolean());
        var creato = Odoo.Partner.Single(p => p["vat"] as string == "IT" + piva);
        Assert.Equal(true, creato["is_company"]);
        Assert.Equal("02 555", creato["phone"]);
        Assert.Equal("Acme Srl", creato["name"]);
        Assert.Equal("IT" + piva, creato["vat"]);
        AssertMany2Many(creato, "account_type_ids", 1);
        AssertMany2Many(creato, "category_id", 2);
    }

    [Fact]
    public async Task CreaAziendaESuoContattoPrincipale_InOdoo()
    {
        var admin = await AdminScritturaAsync();
        await AbilitaScritturaAsync(admin);
        var piva = PivaUnica();
        var id = await AziendaConCampiAsync(admin, piva, new() { ["ragioneSociale"] = "Nuova Srl" });
        var contatto = await admin.CreaContattoAsync(id, "Mario Rossi", new()
        {
            ["email"] = "mario.rossi@esempio.it",
            ["telefono"] = "333 111",
            ["ruolo"] = "Direttore",
        });

        var confronto = await PrendiAsync(admin, $"/api/aziende/{id}/odoo/confronto");
        Assert.Equal("crea", confronto.GetProperty("modo").GetString());
        Assert.Equal(contatto, confronto.GetProperty("contattoPrincipale").GetProperty("id").GetInt32());
        Assert.Equal("Mario Rossi", confronto.GetProperty("contattoPrincipale").GetProperty("nome").GetString());

        var r = await PostJsonAsync(admin, $"/api/aziende/{id}/odoo/aggiorna",
            new { campi = new[] { "name" }, creaContattoPrincipale = true });

        Assert.True(r.GetProperty("creato").GetBoolean());
        Assert.True(r.GetProperty("contattoCreato").GetInt32() > 0);
        var aziendaOdoo = Odoo.Partner.Single(p => p["vat"] as string == "IT" + piva && (bool)p["is_company"]!);
        var persona = Odoo.Partner.Single(p => (bool)p["is_company"]! == false);
        Assert.Equal(aziendaOdoo["id"], persona["parent_id"]);
        Assert.Equal("Mario Rossi", persona["name"]);
        Assert.Equal("mario.rossi@esempio.it", persona["email"]);
        Assert.Equal("333 111", persona["phone"]);
        Assert.Equal("Direttore", persona["function"]);
        Assert.Equal("IT" + piva, persona["vat"]);
        Assert.Equal("Mass mailing", persona["x_studio_source"]);
        AssertMany2Many(persona, "account_type_ids", 1);
        AssertMany2Many(persona, "category_id", 2);
    }

    [Fact]
    public async Task CreaContattoDiretto_AssegnaMetadatiEPivaItaliana()
    {
        var admin = await AdminScritturaAsync();
        await AbilitaScritturaAsync(admin);
        var piva = PivaUnica();
        var azienda = await admin.CreaAziendaAsync("Acme Srl", new() { ["partitaIva"] = piva });
        var contatto = await admin.CreaContattoAsync(azienda, "Luca Bianchi", new() { ["email"] = "luca@esempio.it" });

        await PostJsonAsync(admin, $"/api/contatti/{contatto}/odoo/aggiorna", new { campi = new[] { "name" } });

        var persona = Odoo.Partner.Single(p => p["email"] as string == "luca@esempio.it");
        Assert.Equal("IT" + piva, persona["vat"]);
        Assert.Equal("Mass mailing", persona["x_studio_source"]);
        AssertMany2Many(persona, "account_type_ids", 1);
        AssertMany2Many(persona, "category_id", 2);
    }

    [Fact]
    public async Task CreaAzienda_AssegnaMassMailingEScriveLeNoteValorizzate()
    {
        var admin = await AdminScritturaAsync();
        await AbilitaScritturaAsync(admin);
        var piva = PivaUnica();
        var id = await AziendaConCampiAsync(admin, piva, new() { ["ragioneSociale"] = "Nuova Srl" });
        // Note e Descrizione servizi valorizzate, Competenze vuota: la sezione vuota non entra nelle note.
        app.WithDb(db =>
        {
            var a = db.Aziende.IgnoreQueryFilters().Single(x => x.Id == id);
            a.Note = "Cliente storico";
            a.CustomFields = """{"descrizione_servizi":"Sviluppo software","competenze_data_database":"  "}""";
            return db.SaveChanges();
        });

        var confronto = await PrendiAsync(admin, $"/api/aziende/{id}/odoo/confronto");
        Assert.Equal("Note:\nCliente storico\n\nDescrizione servizi:\nSviluppo software", confronto.GetProperty("note").GetString());

        await PostJsonAsync(admin, $"/api/aziende/{id}/odoo/aggiorna", new { campi = new[] { "name" } });

        var creato = Odoo.Partner.Single(p => p["vat"] as string == "IT" + piva);
        Assert.Equal("Mass mailing", creato["x_studio_source"]);
        Assert.Equal("Note:\nCliente storico\n\nDescrizione servizi:\nSviluppo software", creato["comment"]);
    }

    [Fact]
    public void NoteInHtml_QuandoInOdooCommentEHtml()
    {
        var html = OdooClient.TestoNote([new("Note", "A & B\nriga 2"), new("Descrizione servizi", "<b>x</b>")], html: true);
        Assert.Equal("<p><strong>Note</strong><br>A &amp; B<br>riga 2</p><p><strong>Descrizione servizi</strong><br>&lt;b&gt;x&lt;/b&gt;</p>", html);
    }

    [Fact]
    public async Task AziendaGiaInOdoo_CreaIlContattoPrincipaleMancanteSottoIlPartner()
    {
        var admin = await AdminScritturaAsync();
        await AbilitaScritturaAsync(admin);
        var piva = PivaUnica();
        var id = await AziendaConCampiAsync(admin, piva, new() { ["telefono"] = "02 111" });
        PartnerAzienda(piva, telefono: "02 111", sito: "acme.it", id: 520);
        await admin.CreaContattoAsync(id, "Giulia Verdi", new() { ["email"] = "giulia.verdi@esempio.it" });

        var confronto = await PrendiAsync(admin, $"/api/aziende/{id}/odoo/confronto");
        Assert.Equal("aggiorna", confronto.GetProperty("modo").GetString());
        Assert.False(confronto.GetProperty("contattoPrincipaleInOdoo").GetBoolean());

        var r = await PostJsonAsync(admin, $"/api/aziende/{id}/odoo/aggiorna",
            new { partnerId = 520, campi = Array.Empty<string>(), creaContattoPrincipale = true });

        Assert.False(r.GetProperty("creato").GetBoolean());
        Assert.True(r.GetProperty("contattoCreato").GetInt32() > 0);
        var persona = Odoo.Partner.Single(p => p.GetValueOrDefault("email") as string == "giulia.verdi@esempio.it");
        Assert.Equal(520, persona["parent_id"]);
        Assert.Equal("Mass mailing", persona["x_studio_source"]);

        // Ora c'è: il confronto non lo propone più e una seconda creazione è rifiutata.
        var dopo = await PrendiAsync(admin, $"/api/aziende/{id}/odoo/confronto");
        Assert.True(dopo.GetProperty("contattoPrincipaleInOdoo").GetBoolean());
        var ancora = await admin.PostAsync($"/api/aziende/{id}/odoo/aggiorna",
            new { partnerId = 520, campi = Array.Empty<string>(), creaContattoPrincipale = true });
        Assert.Equal(HttpStatusCode.Conflict, ancora.StatusCode);
        Assert.Single(Odoo.Partner, p => p.GetValueOrDefault("email") as string == "giulia.verdi@esempio.it");
    }

    [Fact]
    public async Task AggiornaAzienda_AggiungeLeNoteInCodaUnaSolaVolta()
    {
        var admin = await AdminScritturaAsync();
        await AbilitaScritturaAsync(admin);
        var piva = PivaUnica();
        var id = await AziendaConCampiAsync(admin, piva, new() { ["telefono"] = "02 111" });
        PartnerAzienda(piva, telefono: "02 111", sito: "acme.it", id: 530);
        Odoo.Partner.Single(p => (int)p["id"]! == 530)["comment"] = "Nota scritta in Odoo";
        app.WithDb(db =>
        {
            db.Aziende.IgnoreQueryFilters().Single(x => x.Id == id).Note = "Cliente storico";
            return db.SaveChanges();
        });

        var confronto = await PrendiAsync(admin, $"/api/aziende/{id}/odoo/confronto");
        Assert.Equal("aggiorna", confronto.GetProperty("modo").GetString());
        Assert.Equal("Note:\nCliente storico", confronto.GetProperty("note").GetString());
        Assert.False(confronto.GetProperty("noteInOdoo").GetBoolean());

        var r = await PostJsonAsync(admin, $"/api/aziende/{id}/odoo/aggiorna",
            new { partnerId = 530, campi = Array.Empty<string>(), scriviNote = true });
        Assert.True(r.GetProperty("noteScritte").GetBoolean());
        Assert.Equal(0, r.GetProperty("scritti").GetInt32());
        Assert.Equal("Nota scritta in Odoo\n\nNote:\nCliente storico", Odoo.Partner.Single(p => (int)p["id"]! == 530)["comment"]);

        // Ora ci sono: il confronto lo dice e una seconda scrittura non le ripete.
        var dopo = await PrendiAsync(admin, $"/api/aziende/{id}/odoo/confronto");
        Assert.True(dopo.GetProperty("noteInOdoo").GetBoolean());
        var ancora = await PostJsonAsync(admin, $"/api/aziende/{id}/odoo/aggiorna",
            new { partnerId = 530, campi = Array.Empty<string>(), scriviNote = true });
        Assert.False(ancora.GetProperty("noteScritte").GetBoolean());
        Assert.Equal("Nota scritta in Odoo\n\nNote:\nCliente storico", Odoo.Partner.Single(p => (int)p["id"]! == 530)["comment"]);
    }

    [Fact]
    public void NoteGiaPresenti_IgnoraMarkupESpazi()
    {
        var sezioni = new List<SezioneNotaOdoo> { new("Note", "Cliente  storico\nda anni") };
        Assert.True(OdooClient.NoteGiaPresenti("<p>Altro</p><p><strong>Note</strong><br>Cliente storico<br>da anni</p>", sezioni));
        Assert.False(OdooClient.NoteGiaPresenti("<p>Cliente storico</p>", sezioni));
        Assert.False(OdooClient.NoteGiaPresenti(null, sezioni));
    }

    [Fact]
    public void SezioniMancanti_SoloQuelleNonPresenti_EMinoreMaggioreSonoTestoNeiCampiText()
    {
        var sezioni = new List<SezioneNotaOdoo> { new("Note", "Nuova nota"), new("Descrizione servizi", "Sviluppo software") };
        var mancanti = OdooClient.SezioniMancanti("Note:\nVecchia nota\n\nDescrizione servizi:\nSviluppo software", sezioni);
        Assert.Equal("Note", Assert.Single(mancanti).Etichetta);

        // In un comment text «<» e «>» non sono tag: la nota già scritta si riconosce e non si ripete.
        var conSimboli = new List<SezioneNotaOdoo> { new("Note", "fatturato < 1M, dipendenti > 10") };
        Assert.Empty(OdooClient.SezioniMancanti("Note:\nfatturato < 1M, dipendenti > 10", conSimboli));
    }

    [Fact]
    public async Task AggiornaAzienda_ConLockDelContattoScaduto_NonScriveNeancheIlPartner()
    {
        var admin = await AdminScritturaAsync();
        await AbilitaScritturaAsync(admin);
        var piva = PivaUnica();
        var id = await AziendaConCampiAsync(admin, piva, new() { ["telefono"] = "02 222" });
        PartnerAzienda(piva, telefono: "02 111", sito: "acme.it", id: 560);
        AggiungiPartner(new()
        {
            ["id"] = 561, ["name"] = "Paolo Blu", ["email"] = "paolo.lock@esempio.it", ["is_company"] = false,
            ["parent_id"] = 560, ["write_date"] = "2026-10-14 09:00:00",
        });
        await admin.CreaContattoAsync(id, "Paolo Blu", new() { ["email"] = "paolo.lock@esempio.it", ["ruolo"] = "CFO" });
        app.WithDb(db =>
        {
            db.Aziende.IgnoreQueryFilters().Single(x => x.Id == id).Note = "Nota da non scrivere";
            return db.SaveChanges();
        });

        var r = await admin.PostAsync($"/api/aziende/{id}/odoo/aggiorna", new
        {
            partnerId = 560, campi = new[] { "phone" }, scriviNote = true, campiContatto = new[] { "function" },
            contattoWriteDate = "2026-10-13 10:00:00",
        });

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        var azienda = Odoo.Partner.Single(p => (int)p["id"]! == 560);
        Assert.Equal("02 111", azienda["phone"]);
        Assert.False(azienda.ContainsKey("comment"));
    }

    [Fact]
    public async Task AggiornaAzienda_ContattoSottoUnAltraAzienda_NonSiConfrontaNeSiModifica()
    {
        var admin = await AdminScritturaAsync();
        await AbilitaScritturaAsync(admin);
        var piva = PivaUnica();
        var id = await AziendaConCampiAsync(admin, piva, new() { ["telefono"] = "02 111" });
        PartnerAzienda(piva, telefono: "02 111", sito: "acme.it", id: 570);
        AggiungiPartner(new()
        {
            ["id"] = 571, ["name"] = "Mario Rossi", ["email"] = "info.condivisa@esempio.it", ["is_company"] = false,
            ["parent_id"] = new List<object?> { 999, "Beta S.r.l." }, ["write_date"] = "2026-10-13 10:00:00",
        });
        await admin.CreaContattoAsync(id, "Laura Gialli", new() { ["email"] = "info.condivisa@esempio.it" });

        var confronto = await PrendiAsync(admin, $"/api/aziende/{id}/odoo/confronto");
        var contatto = confronto.GetProperty("contattoInOdoo");
        Assert.Equal("Beta S.r.l.", contatto.GetProperty("altraAzienda").GetString());
        Assert.Equal(0, contatto.GetProperty("righe").GetArrayLength());
        Assert.True(confronto.GetProperty("contattoPrincipaleInOdoo").GetBoolean());

        var r = await admin.PostAsync($"/api/aziende/{id}/odoo/aggiorna", new
        {
            partnerId = 570, campi = Array.Empty<string>(), campiContatto = new[] { "name" },
            contattoWriteDate = "2026-10-13 10:00:00",
        });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal("Mario Rossi", Odoo.Partner.Single(p => (int)p["id"]! == 571)["name"]);
    }

    [Fact]
    public async Task AggiornaAzienda_AggiornaIlContattoPrincipaleGiaInOdooELoCollega()
    {
        var admin = await AdminScritturaAsync();
        await AbilitaScritturaAsync(admin);
        var piva = PivaUnica();
        var id = await AziendaConCampiAsync(admin, piva, new() { ["telefono"] = "02 111" });
        PartnerAzienda(piva, telefono: "02 111", sito: "acme.it", id: 540);
        AggiungiPartner(new()
        {
            ["id"] = 541, ["name"] = "G. Verdi", ["email"] = "Giulia.Aggiorna@esempio.it", ["is_company"] = false,
            ["phone"] = "333 000", ["function"] = (object)false, ["parent_id"] = (object)false,
            ["write_date"] = "2026-10-13 10:00:00",
        });
        await admin.CreaContattoAsync(id, "Giulia Verdi",
            new() { ["email"] = "giulia.aggiorna@esempio.it", ["telefono"] = "", ["ruolo"] = "CTO" });

        var confronto = await PrendiAsync(admin, $"/api/aziende/{id}/odoo/confronto");
        Assert.True(confronto.GetProperty("contattoPrincipaleInOdoo").GetBoolean());
        var contatto = confronto.GetProperty("contattoInOdoo");
        Assert.Equal(541, contatto.GetProperty("partnerId").GetInt32());
        var esiti = contatto.GetProperty("righe").EnumerateArray()
            .ToDictionary(x => x.GetProperty("destinazione").GetString()!, x => x.GetProperty("esito").GetString());
        Assert.Equal("diverso", esiti["name"]);
        Assert.Equal("uguale", esiti["email"]);
        Assert.Equal("vuotoInAntiCrm", esiti["phone"]);
        Assert.Equal("diverso", esiti["function"]);
        Assert.Equal("nuovo", esiti["parent_id"]);

        var r = await PostJsonAsync(admin, $"/api/aziende/{id}/odoo/aggiorna", new
        {
            partnerId = 540, campi = Array.Empty<string>(),
            campiContatto = new[] { "name", "function", "parent_id" },
            contattoWriteDate = contatto.GetProperty("writeDate").GetString(),
        });
        Assert.Equal(3, r.GetProperty("contattoAggiornato").GetInt32());
        var persona = Odoo.Partner.Single(p => (int)p["id"]! == 541);
        Assert.Equal("Giulia Verdi", persona["name"]);
        Assert.Equal("CTO", persona["function"]);
        Assert.Equal(540, persona["parent_id"]);
        Assert.Equal("333 000", persona["phone"]);
    }

    [Fact]
    public async Task AggiornaContatto_ConWriteDateVecchio_RispondeConflict()
    {
        var admin = await AdminScritturaAsync();
        await AbilitaScritturaAsync(admin);
        var piva = PivaUnica();
        var id = await AziendaConCampiAsync(admin, piva, new() { ["telefono"] = "02 111" });
        PartnerAzienda(piva, telefono: "02 111", sito: "acme.it", id: 550);
        AggiungiPartner(new()
        {
            ["id"] = 551, ["name"] = "Anna Neri", ["email"] = "anna.conflitto@esempio.it", ["is_company"] = false,
            ["parent_id"] = 550, ["write_date"] = "2026-10-14 09:00:00",
        });
        await admin.CreaContattoAsync(id, "Anna Neri", new() { ["email"] = "anna.conflitto@esempio.it", ["ruolo"] = "CEO" });

        var r = await admin.PostAsync($"/api/aziende/{id}/odoo/aggiorna", new
        {
            partnerId = 550, campi = Array.Empty<string>(), campiContatto = new[] { "function" },
            contattoWriteDate = "2026-10-13 10:00:00",
        });
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.False(Odoo.Partner.Single(p => (int)p["id"]! == 551).ContainsKey("function"));
    }

    [Fact]
    public async Task ContattoSenzaEmail_SiCercaPerNomeEsatto_IJollyNonAgganciano()
    {
        var admin = await AdminScritturaAsync();
        await AbilitaScritturaAsync(admin);
        var piva = PivaUnica();
        var id = await AziendaConCampiAsync(admin, piva, new() { ["telefono"] = "02 111" });
        PartnerAzienda(piva, telefono: "02 111", sito: "acme.it", id: 580);
        AggiungiPartner(new()
        {
            ["id"] = 581, ["name"] = "Maria Rossi", ["is_company"] = false, ["parent_id"] = 580,
            ["write_date"] = "2026-10-13 10:00:00",
        });
        // «_» in =ilike è un jolly: senza il confronto esatto «Mari_ Rossi» aggancerebbe «Maria Rossi».
        await admin.CreaContattoAsync(id, "Mari_ Rossi", new());

        var confronto = await PrendiAsync(admin, $"/api/aziende/{id}/odoo/confronto");
        Assert.False(confronto.GetProperty("contattoPrincipaleInOdoo").GetBoolean());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, confronto.GetProperty("contattoInOdoo").ValueKind);
    }

    private static void AssertMany2Many(Dictionary<string, object?> partner, string campo, int id)
    {
        var comando = Assert.Single((List<object?>)partner[campo]!);
        var valori = (List<object?>)comando!;
        Assert.Equal(6, valori[0]);
        Assert.Equal(0, valori[1]);
        Assert.Equal(id, Assert.Single((List<object?>)valori[2]!));
    }

    [Fact]
    public async Task Crea_SenzaCampoName_RispondeBadRequest()
    {
        var admin = await AdminScritturaAsync();
        await AbilitaScritturaAsync(admin);
        var piva = PivaUnica();
        var id = await AziendaConCampiAsync(admin, piva, new() { ["telefono"] = "02 555" });

        var r = await admin.PostAsync($"/api/aziende/{id}/odoo/aggiorna", new { campi = new[] { "phone" } });

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.DoesNotContain(Odoo.Partner, p => p["vat"] as string == "IT" + piva);
    }

    [Fact]
    public async Task Aggiorna_CampoNonMappato_RispondeBadRequest()
    {
        var admin = await AdminScritturaAsync();
        await AbilitaScritturaAsync(admin);
        var piva = PivaUnica();
        var id = await AziendaConCampiAsync(admin, piva, new() { ["telefono"] = "02 111" });
        PartnerAzienda(piva, telefono: "02 999", sito: "acme.it", id: 507);

        // «vat» è la chiave con cui si trova il partner: non è scrivibile, né mappabile.
        var r = await admin.PostAsync($"/api/aziende/{id}/odoo/aggiorna", new { partnerId = 507, campi = new[] { "vat" } });

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Aggiorna_ScritturaDisattivata_RispondeForbidden()
    {
        var admin = await AdminScritturaAsync();
        await AbilitaScritturaAsync(admin, abilitata: false);
        var piva = PivaUnica();
        var id = await AziendaConCampiAsync(admin, piva, new() { ["telefono"] = "02 111" });
        PartnerAzienda(piva, telefono: "02 999", sito: "acme.it", id: 508);

        var r = await admin.PostAsync($"/api/aziende/{id}/odoo/aggiorna", new { partnerId = 508, campi = new[] { "phone" } });

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.Equal("02 999", Odoo.Partner.Single(p => (int)p["id"]! == 508)["phone"]);
    }

    [Fact]
    public async Task Aggiorna_UtenteSenzaDirittoDiModifica_RispondeForbidden()
    {
        var admin = await AdminScritturaAsync();
        await AbilitaScritturaAsync(admin);
        var piva = PivaUnica();
        var proprietario = await NuovoUtenteAsync();
        var id = await AziendaConCampiAsync(proprietario, piva, new() { ["telefono"] = "02 111" });
        PartnerAzienda(piva, telefono: "02 999", sito: "acme.it", id: 509);

        var altro = await NuovoUtenteAsync();
        var r = await altro.PostAsync($"/api/aziende/{id}/odoo/aggiorna", new { partnerId = 509, campi = new[] { "phone" } });

        // Il record non è visibile all'altro utente: il filtro di visibilità lo rende inesistente, come nel dettaglio.
        Assert.Contains(r.StatusCode, new[] { HttpStatusCode.NotFound, HttpStatusCode.Forbidden });
        Assert.Equal("02 999", Odoo.Partner.Single(p => (int)p["id"]! == 509)["phone"]);
    }

    [Fact]
    public async Task Aggiorna_RegistraOgniCampoNelloStoricoConOrigineOdoo()
    {
        var admin = await AdminScritturaAsync();
        await AbilitaScritturaAsync(admin);
        var piva = PivaUnica();
        var id = await AziendaConCampiAsync(admin, piva, new() { ["telefono"] = "02 111" });
        PartnerAzienda(piva, telefono: "02 999", sito: "acme.it", id: 510);

        await PostJsonAsync(admin, $"/api/aziende/{id}/odoo/aggiorna", new { partnerId = 510, campi = new[] { "phone" } });

        var voce = app.WithDb(db => db.Storico.AsNoTracking()
            .Where(s => s.Entita == nameof(Azienda) && s.EntitaId == id && s.Origine == Origine.Odoo)
            .Select(s => new { s.Campo, s.ValoreVecchio, s.ValoreNuovo, s.Operazione }).ToList());
        var riga = Assert.Single(voce);
        Assert.Equal("odoo.phone", riga.Campo);
        Assert.Equal("02 999", riga.ValoreVecchio);
        Assert.Equal("02 111", riga.ValoreNuovo);
        Assert.Equal(Operazione.Evento, riga.Operazione);
    }

    [Fact]
    public async Task Contatto_AggiornaLaPersonaTrovataPerEmail()
    {
        var admin = await AdminScritturaAsync();
        await AbilitaScritturaAsync(admin);
        var email = $"mario{Guid.NewGuid():N}@acme.it";
        var azienda = await admin.CreaAziendaAsync("Acme Srl", new Dictionary<string, string?> { ["partitaIva"] = PivaUnica() });
        var contatto = await admin.CreaContattoAsync(azienda, "Mario Rossi", new() { ["email"] = email, ["telefono"] = "333 111", ["ruolo"] = "Direttore" });
        AggiungiPartner(new()
        {
            ["id"] = 520,
            ["name"] = "Mario Rossi",
            ["email"] = email,
            ["phone"] = "333 000",
            ["function"] = "Direttore",
            ["is_company"] = false,
            ["parent_id"] = (object)false,
            ["customer_rank"] = 0,
            ["supplier_rank"] = 0,
            ["write_date"] = "2026-10-13 10:00:00",
        });

        var c = await PrendiAsync(admin, $"/api/contatti/{contatto}/odoo/confronto");
        Assert.Equal("aggiorna", c.GetProperty("modo").GetString());

        await PostJsonAsync(admin, $"/api/contatti/{contatto}/odoo/aggiorna", new { partnerId = 520, campi = new[] { "phone" } });
        Assert.Equal("333 111", Odoo.Partner.Single(p => (int)p["id"]! == 520)["phone"]);
    }

    [Fact]
    public async Task Verifica_SegnalaCampiInesistentiDiSolaLettura_EDiTipoNonTestuale()
    {
        var admin = await AdminScritturaAsync();
        await admin.PutAsync("/api/admin/odoo", new
        {
            url = Url, database = Database, scritturaAbilitata = true,
            mappature = new[]
            {
                new { entita = "azienda", sorgente = "telefono", destinazione = "phone" },
                new { entita = "azienda", sorgente = "sito", destinazione = "campo_inesistente" },
                new { entita = "azienda", sorgente = "note", destinazione = "x_sola_lettura" },
                new { entita = "azienda", sorgente = "citta", destinazione = "credit_limit" },
            },
        });

        var r = await PostJsonAsync(admin, "/api/admin/odoo/mappature/verifica", new { });

        var problemi = r.GetProperty("problemi").EnumerateArray().Select(x => x.GetString()!).ToList();
        Assert.Equal(3, problemi.Count);
        Assert.Contains(problemi, p => p.Contains("campo_inesistente"));
        Assert.Contains(problemi, p => p.Contains("sola lettura"));
        Assert.Contains(problemi, p => p.Contains("credit_limit"));
    }

    [Fact]
    public async Task Scrittura_UsaUnValoreFissoDellaMappatura()
    {
        var admin = await AdminScritturaAsync();
        var rConfig = await admin.PutAsync("/api/admin/odoo", new
        {
            url = Url, database = Database, scritturaAbilitata = true,
            mappature = new[]
            {
                new { entita = "azienda", sorgente = "ragioneSociale", valoreFisso = (string?)null, destinazione = "name" },
                new { entita = "azienda", sorgente = "", valoreFisso = (string?)"Mass mailing", destinazione = "function" },
            },
        });
        rConfig.EnsureSuccessStatusCode();
        var piva = PivaUnica();
        var id = await AziendaConCampiAsync(admin, piva, new() { ["ragioneSociale"] = "Acme Fissa" });

        var r = await PostJsonAsync(admin, $"/api/aziende/{id}/odoo/aggiorna",
            new { campi = new[] { "name", "function" } });

        Assert.True(r.GetProperty("creato").GetBoolean());
        Assert.Equal("Mass mailing", Odoo.Partner.Single(p => p["vat"] as string == "IT" + piva)["function"]);
    }

    [Fact]
    public async Task Configurazione_RifiutaMappaturaConCampoChiaveOSconosciuto()
    {
        var admin = await PreparaAsync();
        var r = await admin.PutAsync("/api/admin/odoo", new
        {
            url = Url, database = Database,
            mappature = new[] { new { entita = "azienda", sorgente = "partitaIva", destinazione = "phone" } },
        });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);

        var chiave = await admin.PutAsync("/api/admin/odoo", new
        {
            url = Url, database = Database,
            mappature = new[] { new { entita = "azienda", sorgente = "telefono", destinazione = "vat" } },
        });
        Assert.Equal(HttpStatusCode.BadRequest, chiave.StatusCode);

        // Il comment dell'azienda è delle note di AntiCRM; quello del contatto resta mappabile.
        var comment = await admin.PutAsync("/api/admin/odoo", new
        {
            url = Url, database = Database,
            mappature = new[] { new { entita = "azienda", sorgente = "note", destinazione = "comment" } },
        });
        Assert.Equal(HttpStatusCode.BadRequest, comment.StatusCode);
        var commentContatto = await admin.PutAsync("/api/admin/odoo", new
        {
            url = Url, database = Database,
            mappature = new[] { new { entita = "contatto", sorgente = "ruolo", destinazione = "comment" } },
        });
        commentContatto.EnsureSuccessStatusCode();
    }

    private static async Task<System.Text.Json.JsonElement> PostJsonAsync(ApiClient c, string url, object corpo)
    {
        var r = await c.PostAsync(url, corpo);
        r.EnsureSuccessStatusCode();
        return System.Text.Json.JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();
    }
}
