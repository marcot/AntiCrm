using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Admin;
using AntiCrm.Api.Features.Query;
using AntiCrm.Api.Features.Report;
using AntiCrm.Api.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Data;

public static class Seeder
{
    public static readonly (string Nome, string Colore)[] Qualifiche =
    [
        (Qualifica.DaValutare, "slate"),
        (Qualifica.DaRivalutare, "orange"),
        ("Poco probabile", "amber"),
        (Qualifica.BozzaEmailCreata, "sky"),
        (Qualifica.ContattatoViaEmail, "blue"),
        ("Già in contatto", "green"),
        (Qualifica.NonContattabile, "red"),
    ];

    public static readonly (string Codice, string Nome, Normalizzazione N)[] TipiChiave =
    [
        ("reportaziende_url", "Scheda reportaziende.it", Normalizzazione.Url),
        ("dominio_sito", "Dominio del sito", Normalizzazione.Dominio),
    ];

    public static readonly (EntitaTipo E, string Chiave, string Etichetta, TipoCampo Tipo, string? Opzioni)[] CampiCustom =
    [
        (EntitaTipo.Azienda, "stato_verifica_sito", "Stato verifica sito", TipoCampo.Testo, null),
        // Domini annotati dalle ricerche precedenti (note della pipeline storica): sono candidati da verificare,
        // letti da azienda.verifica-sito senza consumare query ai motori.
        (EntitaTipo.Azienda, "siti_candidati", "Siti candidati", TipoCampo.Testo, null),
        (EntitaTipo.Azienda, "ragione_sociale_verificata", "Ragione sociale verificata", TipoCampo.Testo, null),
        (EntitaTipo.Azienda, "localita_verificata", "Località verificata", TipoCampo.Testo, null),
        (EntitaTipo.Azienda, "descrizione_servizi", "Descrizione servizi", TipoCampo.TestoLungo, null),
        (EntitaTipo.Azienda, "competenze_data_database", "Competenze data e database", TipoCampo.TestoLungo, null),
        (EntitaTipo.Azienda, "partnership_tecnologiche", "Partnership tecnologiche", TipoCampo.TestoLungo, null),
        (EntitaTipo.Azienda, "appartenenza_gruppo", "Appartenenza gruppo", TipoCampo.Testo, null),
        (EntitaTipo.Azienda, "fonti", "Fonti", TipoCampo.TestoLungo, null),
        (EntitaTipo.Azienda, "tipo_account", "Tipo account", TipoCampo.Testo, null),
        (EntitaTipo.Azienda, "dipendenti", "Dipendenti", TipoCampo.Numero, null),
        (EntitaTipo.Azienda, "utile", "Utile", TipoCampo.Numero, null),
        (EntitaTipo.Azienda, "anno_bilancio", "Anno bilancio", TipoCampo.Numero, null),
        (EntitaTipo.Contatto, "email_costruita", "Email costruita", TipoCampo.Testo, null),
        (EntitaTipo.Contatto, "email_candidata", "Email candidata (da verificare)", TipoCampo.Testo, null),
    ];

    public static readonly (string Codice, string Nome, bool Chiuso, bool Convertito)[] StatiLead =
    [
        ("nuovo", "Nuovo", false, false),
        ("in-lavorazione", "In lavorazione", false, false),
        ("qualificato", "Qualificato", false, false),
        ("non-qualificato", "Non qualificato", true, false),
        ("convertito", "Convertito", true, true),
    ];

    public static readonly (string Codice, string Nome, int Probabilita, bool Chiusa, bool Vinta)[] FasiOpportunita =
    [
        ("qualificazione", "Qualificazione", 10, false, false),
        ("proposta", "Proposta", 40, false, false),
        ("negoziazione", "Negoziazione", 70, false, false),
        ("vinta", "Vinta", 100, true, true),
        ("persa", "Persa", 0, true, false),
    ];

    public static readonly (string Codice, string Nome, string Descrizione, BaseGiuridica Base, bool Obbligatoria)[] Finalita =
    [
        ("gestione-richiesta", "Gestione della richiesta", "Rispondere alla richiesta inviata tramite il modulo.", BaseGiuridica.Consenso, true),
        ("ricontatto-commerciale", "Ricontatto commerciale", "Ricontattare l'interessato per la richiesta commerciale.", BaseGiuridica.Consenso, false),
        ("marketing", "Comunicazioni marketing", "Inviare comunicazioni commerciali e aggiornamenti.", BaseGiuridica.Consenso, false),
        ("profilazione", "Profilazione e scoring", "Valutare la pertinenza della richiesta con regole di scoring.", BaseGiuridica.Consenso, false),
    ];

    public static async Task SeedAsync(IServiceProvider sp, AppSettings settings, ILogger logger, CancellationToken ct = default)
    {
        var db = sp.GetRequiredService<AppDbContext>();
        db.Audit.Imposta(AuditContext.Sistema, Origine.Sistema);

        var esistenti = await db.Qualifiche.Select(q => q.Nome).ToListAsync(ct);
        var ordine = 0;
        foreach (var (nome, colore) in Qualifiche)
        {
            ordine += 10;
            if (!esistenti.Contains(nome)) db.Qualifiche.Add(new Qualifica { Nome = nome, Colore = colore, Ordine = ordine });
        }

        var codici = await db.TipiChiaveEsterna.Select(t => t.Codice).ToListAsync(ct);
        foreach (var (codice, nome, n) in TipiChiave)
            if (!codici.Contains(codice)) db.TipiChiaveEsterna.Add(new TipoChiaveEsterna { Codice = codice, Nome = nome, Normalizzazione = n });

        await MigraChiaveLinkedInAsync(db, ct);

        // Un campo per volta: su un database già avviato si aggiungono solo i campi introdotti dopo la prima
        // installazione (il blocco precedente non basta, perché popolava soltanto un database vuoto).
        var campiPresenti = await db.CampiCustom.Select(c => new { c.Entita, c.Chiave }).ToListAsync(ct);
        var prossimoOrdine = campiPresenti.Count == 0 ? 0 : await db.CampiCustom.MaxAsync(c => c.Ordine, ct);
        foreach (var (e, k, l, t, opz) in CampiCustom)
            if (!campiPresenti.Any(x => x.Entita == e && x.Chiave == k))
                db.CampiCustom.Add(new CampoCustom { Entita = e, Chiave = k, Etichetta = l, Tipo = t, Opzioni = opz, Ordine = prossimoOrdine += 10 });
        await db.SaveChangesAsync(ct);

        await EnsureSalesDefaultsAsync(db, ct);
        await EnsureOggettiSistemaAsync(db, ct);
        await EnsureEmailGenericaAsync(db, ct);
        await EnsureEmailNonCorrispondenteAsync(db, ct);
        await EnsureEmailValidaAsync(db, ct);

        var roles = sp.GetRequiredService<RoleManager<IdentityRole>>();
        foreach (var r in new[] { Ruoli.Admin, Ruoli.User })
            if (!await roles.RoleExistsAsync(r)) await roles.CreateAsync(new IdentityRole(r));

        var users = sp.GetRequiredService<UserManager<AppUser>>();
        var adminUtente = (await users.GetUsersInRoleAsync(Ruoli.Admin)).FirstOrDefault();
        if (adminUtente is null)
        {
            if (settings.AdminEmail is null || settings.AdminPassword is null)
            {
                logger.LogWarning("Nessun Admin presente: impostare ADMIN_EMAIL e ADMIN_PASSWORD per crearne uno");
                return;
            }
            var admin = await users.FindByEmailAsync(settings.AdminEmail);
            if (admin is null)
            {
                admin = new AppUser { UserName = settings.AdminEmail, Email = settings.AdminEmail, EmailConfirmed = true, NomeVisualizzato = "Amministratore" };
                var res = await users.CreateAsync(admin, settings.AdminPassword);
                if (!res.Succeeded)
                {
                    logger.LogError("Creazione Admin fallita: {Errori}", string.Join("; ", res.Errors.Select(e => e.Description)));
                    return;
                }
            }
            await users.AddToRoleAsync(admin, Ruoli.Admin);
            adminUtente = admin;
            logger.LogInformation("Creato l'Admin {Email}", settings.AdminEmail);
        }

        await EnsureMarketingReportsAsync(db, adminUtente, ct);
    }

    /// <summary>Parti locali (prima della @) degli indirizzi non nominali, cioè di una funzione o di una casella condivisa.</summary>
    internal const string PartiLocaliGeneriche =
        "info,informazioni,contatti,contatto,contact,contacts,hello,ciao,mail,email,posta,office,ufficio,segreteria,reception,"
        + "amministrazione,admin,accounting,contabilita,fatture,fatturazione,billing,sales,vendite,commerciale,marketing,comunicazione,"
        + "press,stampa,ordini,orders,acquisti,purchasing,logistica,magazzino,spedizioni,produzione,qualita,hr,personale,lavoro,jobs,"
        + "careers,recruiting,selezione,cv,support,supporto,assistenza,help,service,clienti,customercare,tecnico,it,webmaster,web,"
        + "direzione,management,sito,shop,store,booking,prenotazioni,preventivi,pec,legale,privacy,dpo,noreply,no-reply,team,staff,"
        + "azienda,company,export,estero,newsletter";

    /// <summary>
    /// Campo calcolato «Email Generica» del Contatto (Sì se l'Email è valorizzata e non nominale: info@, sales@…). Lo crea
    /// una volta sola, anche se è nel cestino: chi lo elimina o lo modifica poi non se lo ritrova rifatto. Alla creazione lo
    /// aggiunge anche al layout del Contatto, se ne esiste uno salvato (altrimenti la scheda usa quello di default).
    /// </summary>
    private static async Task EnsureEmailGenericaAsync(AppDbContext db, CancellationToken ct)
    {
        const string chiave = "email_generica";
        if (await db.CampiCalcolati.IgnoreQueryFilters().AnyAsync(c => c.Entita == EntitaTipo.Contatto && c.OggettoCustomId == null && c.Chiave == chiave, ct))
            return;
        var ordine = await db.CampiCalcolati.IgnoreQueryFilters().Where(c => c.Entita == EntitaTipo.Contatto).Select(c => (int?)c.Ordine).MaxAsync(ct) ?? 0;
        db.CampiCalcolati.Add(new CampoCalcolato
        {
            Entita = EntitaTipo.Contatto, Chiave = chiave, Etichetta = "Email Generica", Tipo = TipoCampoCalcolato.Booleano, Ordine = ordine + 1,
            Espressione = "AND(NOT(ISBLANK([email]));FIND(\"@\";[email])>1;FIND(\",\"&LEFT(LOWER(TRIM([email]));FIND(\"@\";TRIM([email]))-1)&\",\";\","
                + PartiLocaliGeneriche + ",\")>0)",
        });

        await AggiungiAlLayoutContattoAsync(db, chiave, ct);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Aggiunge il campo calcolato al layout salvato del Contatto, dopo il tipo email (se non c'è un layout, la scheda usa il default).</summary>
    private static async Task AggiungiAlLayoutContattoAsync(AppDbContext db, string chiave, CancellationToken ct)
    {
        var layout = await db.LayoutOggetti.FirstOrDefaultAsync(l => l.Oggetto == "contatto", ct);
        var sezioni = layout is null ? null : JsonSerializer.Deserialize<List<SezioneLayoutDto>>(layout.Sezioni);
        if (layout is not null && sezioni is { Count: > 0 } && !sezioni.Any(s => s.Campi.Contains("custom." + chiave)))
        {
            var sezione = sezioni.FirstOrDefault(s => s.Campi.Contains("tipoEmail")) ?? sezioni.FirstOrDefault(s => s.Campi.Contains("email")) ?? sezioni[0];
            var dopo = sezione.Campi.IndexOf("tipoEmail");
            if (dopo < 0) dopo = sezione.Campi.IndexOf("email");
            sezione.Campi.Insert(dopo < 0 ? sezione.Campi.Count : dopo + 1, "custom." + chiave);
            layout.Sezioni = JsonSerializer.Serialize(sezioni);
        }
    }

    /// <summary>
    /// Campo calcolato «Email corrisponde al nome» del Contatto: «Email non corrispondente» (in rosso) quando la parte prima
    /// della @ non è nome e cognome (nome.cognome, n.cognome, cognome.nome, ncognome…), altrimenti «Sembra corrispondere».
    /// Vuoto se mancano email, nome o cognome. Come «Email Generica» si crea una sola volta, anche se poi è nel cestino.
    /// </summary>
    private static async Task EnsureEmailNonCorrispondenteAsync(AppDbContext db, CancellationToken ct)
    {
        const string chiave = "email_corrisponde_nome";
        if (await db.CampiCalcolati.IgnoreQueryFilters().AnyAsync(c => c.Entita == EntitaTipo.Contatto && c.OggettoCustomId == null && c.Chiave == chiave, ct))
            return;
        var ordine = await db.CampiCalcolati.IgnoreQueryFilters().Where(c => c.Entita == EntitaTipo.Contatto).Select(c => (int?)c.Ordine).MaxAsync(ct) ?? 0;

        db.CampiCalcolati.Add(new CampoCalcolato
        {
            Entita = EntitaTipo.Contatto, Chiave = chiave, Etichetta = "Email corrisponde al nome", Tipo = TipoCampoCalcolato.Testo, Ordine = ordine + 1,
            Colore = "red", ColoreSeValore = "Email non corrispondente",
            // Le forme ammesse (nome+cognome, primo nome+cognome, iniziale+cognome, anche invertiti) sono una lista fra virgole in cui cercare la parte locale.
            Espressione = "IF(OR(ISBLANK([email]);ISBLANK([nome]);ISBLANK([cognome]));\"\";IF(FIND(\",\"&SLUG(LEFT([email];FIND(\"@\";[email])-1))&\",\";"
                + "SLUG(\",\"&[nome]&[cognome]&\",\"&[cognome]&[nome]"
                + "&\",\"&LEFT(TRIM([nome]);FIND(\" \";TRIM([nome])&\" \")-1)&[cognome]&\",\"&[cognome]&LEFT(TRIM([nome]);FIND(\" \";TRIM([nome])&\" \")-1)"
                + "&\",\"&LEFT(TRIM([nome]);1)&[cognome]&\",\"&[cognome]&LEFT(TRIM([nome]);1)&\",\"))>0;"
                + "\"Sembra corrispondere\";\"Email non corrispondente\"))",
        });
        await AggiungiAlLayoutContattoAsync(db, chiave, ct);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Campo calcolato «Email valida» del Contatto: «Sì» se l'indirizzo ha un formato plausibile (una sola @, niente spazi, parte locale
    /// non vuota, dominio con un punto interno e suffisso di almeno due caratteri), altrimenti «No» (anche se l'email manca).
    /// Controlla solo il formato, non l'esito della verifica. Come gli altri campi di sistema si crea una sola volta.
    /// </summary>
    private static async Task EnsureEmailValidaAsync(AppDbContext db, CancellationToken ct)
    {
        const string chiave = "email_valida";
        if (await db.CampiCalcolati.IgnoreQueryFilters().AnyAsync(c => c.Entita == EntitaTipo.Contatto && c.OggettoCustomId == null && c.Chiave == chiave, ct))
            return;
        var ordine = await db.CampiCalcolati.IgnoreQueryFilters().Where(c => c.Entita == EntitaTipo.Contatto).Select(c => (int?)c.Ordine).MaxAsync(ct) ?? 0;

        const string e = "TRIM([email])";
        const string dominio = "MID(" + e + ";FIND(\"@\";" + e + ")+1;LEN(" + e + "))";
        db.CampiCalcolati.Add(new CampoCalcolato
        {
            Entita = EntitaTipo.Contatto, Chiave = chiave, Etichetta = "Email valida", Tipo = TipoCampoCalcolato.Testo, Ordine = ordine + 1,
            Espressione = "IF(AND(NOT(ISBLANK([email]));FIND(\" \";" + e + ")=0;FIND(\"@\";" + e + ")>1;FIND(\"@\";" + dominio + ")=0;"
                + "FIND(\"..\";" + e + ")=0;FIND(\".\";" + dominio + ")>1;LEFT(" + dominio + ";1)<>\".\";"
                + "RIGHT(" + e + ";1)<>\".\";FIND(\".\";RIGHT(" + e + ";2))=0);\"Sì\";\"No\")",
        });
        await AggiungiAlLayoutContattoAsync(db, chiave, ct);
        await db.SaveChangesAsync(ct);
    }

    private static async Task EnsureMarketingReportsAsync(AppDbContext db, AppUser admin, CancellationToken ct)
    {
        var opzioniJson = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var nomi = new[]
        {
            "Privacy · Marketing · Contatti senza consenso",
            "Privacy · Marketing · Contatti esclusi",
            "Privacy · Marketing · Aziende da non contattare",
        };
        var presenti = await db.ReportSalvati.Where(x => x.OwnerId == admin.Id && nomi.Contains(x.Nome)).Select(x => x.Nome).ToListAsync(ct);
        var definizioni = new (string Nome, DefinizioneReport Definizione)[]
        {
            (
                nomi[0],
                new DefinizioneReport
                {
                    Radice = new("contatto", null),
                    Join = [new("azienda", "radice", null, "azienda", false, true)],
                    Colonne =
                    [
                        new("radice", "nomeCompleto"), new("radice", "email"), new("azienda", "ragioneSociale"),
                        new("radice", "marketingStato"), new("radice", "marketingUltimaScelta"), new("radice", "marketingUltimaSceltaIl"),
                    ],
                    Filtri = [new("radice", "marketingStato", "eq", JsonSerializer.SerializeToElement("senza consenso"))],
                }
            ),
            (
                nomi[1],
                new DefinizioneReport
                {
                    Radice = new("contatto", null),
                    Join = [new("azienda", "radice", null, "azienda", false, true)],
                    Colonne =
                    [
                        new("radice", "nomeCompleto"), new("radice", "email"), new("azienda", "ragioneSociale"),
                        new("radice", "marketingStato"), new("radice", "marketingEsclusioneTipo"),
                        new("radice", "marketingEsclusioneMotivo"), new("radice", "marketingEsclusioneOrigine"),
                        new("radice", "marketingEsclusioneDal"), new("radice", "marketingEsclusioneScadeIl"),
                    ],
                    Filtri = [new("radice", "marketingStato", "eq", JsonSerializer.SerializeToElement("escluso"))],
                }
            ),
            (
                nomi[2],
                new DefinizioneReport
                {
                    Radice = new("azienda", null),
                    Colonne = [new("radice", "ragioneSociale"), new("radice", "partitaIva"), new("radice", "marketingStato"), new("radice", "numeroContatti")],
                    Filtri = [new("radice", "marketingStato", "eq", JsonSerializer.SerializeToElement("da non contattare"))],
                }
            ),
        };
        foreach (var (nome, definizione) in definizioni)
            if (!presenti.Contains(nome))
                db.ReportSalvati.Add(new ReportSalvato
                {
                    Nome = nome,
                    OwnerId = admin.Id,
                    Condiviso = false,
                    Definizione = JsonSerializer.Serialize(definizione, opzioniJson),
                });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Migrazione: la chiave «Pagina LinkedIn aziendale» è stata sostituita dal campo core linkedInAzienda.
    /// Se il campo è vuoto il valore della chiave viene copiato lì; poi chiave e tipo vengono rimossi.
    /// Idempotente: senza il tipo il metodo esce subito.
    /// </summary>
    private static async Task MigraChiaveLinkedInAsync(AppDbContext db, CancellationToken ct)
    {
        var tipo = await db.TipiChiaveEsterna.FirstOrDefaultAsync(t => t.Codice == "linkedin_company", ct);
        if (tipo is null) return;
        var chiavi = await db.ChiaviEsterne.Where(k => k.TipoId == tipo.Id).ToListAsync(ct);
        var aziendaIds = chiavi.Select(k => k.AziendaId).ToList();
        var aziende = await db.Aziende.Where(a => aziendaIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
        foreach (var k in chiavi)
        {
            if (aziende.TryGetValue(k.AziendaId, out var a)
                && !string.IsNullOrWhiteSpace(k.Valore)
                && string.IsNullOrWhiteSpace(a.LinkedInAzienda))
                a.LinkedInAzienda = k.Valore;
            db.ChiaviEsterne.Remove(k);
        }
        db.TipiChiaveEsterna.Remove(tipo);
    }

    /// <summary>Developer Name degli oggetti di sistema: un oggetto custom non può usarli.</summary>
    public static readonly string[] NomiSistema = ["lead", "opportunita", "attivita"];

    /// <summary>
    /// Lead e Opportunità come oggetti custom di sistema (Object Manager). Idempotente: crea l'oggetto e i campi core
    /// che mancano, senza toccare i record. I dati esistenti nelle tabelle Lead e Opportunità non si migrano.
    /// </summary>
    private static async Task EnsureOggettiSistemaAsync(AppDbContext db, CancellationToken ct)
    {
        var sistema = new (string Codice, string Nome, string Plurale, (string Chiave, string Etichetta, TipoCampo Tipo)[] Campi)[]
        {
            ("lead", "Lead", "Lead",
            [
                ("nome", "Nome", TipoCampo.Testo), ("cognome", "Cognome", TipoCampo.Testo), ("email", "Email", TipoCampo.Email),
                ("telefono", "Telefono", TipoCampo.Telefono), ("aziendaDichiarata", "Azienda dichiarata", TipoCampo.Testo),
                ("fonte", "Fonte", TipoCampo.Testo), ("moduloWeb", "Modulo web", TipoCampo.Testo),
                ("punteggio", "Punteggio", TipoCampo.Numero), ("convertitoIl", "Convertito il", TipoCampo.Data),
                ("stato", "Stato", TipoCampo.Lista), ("motivazionePunteggio", "Motivazione punteggio", TipoCampo.TestoLungo),
                ("avvisoBlackList", "Avviso lista di esclusione", TipoCampo.Testo), ("submissionId", "Submission", TipoCampo.Testo),
                ("payloadOriginale", "Payload originale", TipoCampo.TestoLungo), ("anonimizzatoIl", "Anonimizzato il", TipoCampo.DataOra),
            ]),
            ("opportunita", "Opportunità", "Opportunità",
            [
                ("nome", "Nome", TipoCampo.Testo), ("valore", "Valore", TipoCampo.Valuta), ("valuta", "Valuta (codice)", TipoCampo.Testo),
                ("fase", "Fase", TipoCampo.Lista), ("probabilita", "Probabilità", TipoCampo.Percentuale),
                ("chiusuraPrevista", "Chiusura prevista", TipoCampo.Data), ("note", "Note", TipoCampo.TestoLungo),
            ]),
            ("attivita", "Attività", "Attività",
            [
                ("tipo", "Tipo", TipoCampo.Lista), ("scadenza", "Scadenza", TipoCampo.DataOra),
                ("stato", "Stato", TipoCampo.Lista), ("consegnaControllata", "Consegna controllata", TipoCampo.Booleano),
                ("inviataIl", "Inviata il", TipoCampo.DataOra), ("note", "Note", TipoCampo.TestoLungo),
                ("destinatario", "Destinatario", TipoCampo.Email), ("oggettoEmail", "Oggetto email", TipoCampo.Testo),
                ("corpoHtml", "Corpo HTML", TipoCampo.TestoLungo), ("corpoTesto", "Corpo testo", TipoCampo.TestoLungo),
                ("templateId", "Template", TipoCampo.Numero), ("templateVersione", "Versione template", TipoCampo.Numero),
                ("outlookWebUrl", "Bozza Outlook", TipoCampo.Url), ("outlookMessageId", "ID messaggio Outlook", TipoCampo.Testo),
                ("errore", "Errore", TipoCampo.TestoLungo),
            ]),
        };
        foreach (var (codice, nome, plurale, campi) in sistema)
        {
            var oggetto = await db.OggettiCustom.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Codice == codice, ct);
            if (oggetto is null)
            {
                oggetto = new OggettoCustom { Codice = codice, Nome = nome, Plurale = plurale, CampoTitolo = "name", Attivo = true, Sistema = true };
                db.OggettiCustom.Add(oggetto);
                await db.SaveChangesAsync(ct);
            }
            else if (!oggetto.Sistema)
            {
                oggetto.Sistema = true;
                await db.SaveChangesAsync(ct);
            }
            // I campi su cui poggiano i flussi esistenti sono di sistema: struttura bloccata, contenuto modificabile.
            var esistenti = await db.CampiOggetto.Where(x => x.OggettoCustomId == oggetto.Id).ToListAsync(ct);
            foreach (var f in esistenti.Where(f => !f.Sistema && campi.Any(c => c.Chiave == f.Chiave)))
                f.Sistema = true;
            var presenti = esistenti.Select(x => x.Chiave).ToList();
            if (!presenti.Contains("name"))
                db.CampiOggetto.Add(new CampoOggetto { OggettoCustomId = oggetto.Id, Chiave = "name", Etichetta = "Name", Tipo = TipoCampo.Testo,
                    Sistema = true, Obbligatorio = true, Attivo = true, Ordine = -100 });
            var ordine = 0;
            foreach (var (chiave, etichetta, tipo) in campi)
            {
                ordine += 10;
                if (presenti.Contains(chiave)) continue;
                db.CampiOggetto.Add(new CampoOggetto
                {
                    OggettoCustomId = oggetto.Id, Chiave = chiave, Etichetta = etichetta, Tipo = tipo, Ordine = ordine,
                    Attivo = true, VisibileInLista = true, Sistema = true,
                    CodiceValuta = tipo == TipoCampo.Valuta ? "EUR" : null, Scala = tipo is TipoCampo.Valuta or TipoCampo.Percentuale ? 2 : null,
                });
            }
            await db.SaveChangesAsync(ct);
        }
        await SincronizzaFaseOpportunitaAsync(db, ct);
        await EnsureRelazioniOpportunitaAsync(db, ct);
        await SincronizzaStatoLeadAsync(db, ct);
        await EnsureRelazioniLeadAsync(db, ct);
        await ImpostaOpzioniAttivitaAsync(db, ct);
        await EnsureRelazioniAttivitaAsync(db, ct);
    }

    /// <summary>Opzioni iniziali dei campi Tipo e Stato dell'Attività: si impostano solo se mancano, così l'Admin può cambiarle.</summary>
    private static async Task ImpostaOpzioniAttivitaAsync(AppDbContext db, CancellationToken ct)
    {
        var oggetto = await db.OggettiCustom.FirstOrDefaultAsync(x => x.Codice == "attivita", ct);
        if (oggetto is null) return;
        var opzioni = new Dictionary<string, string[]>
        {
            ["tipo"] = ["Chiamata", "Email", "Riunione", "Attività"],
            ["stato"] = ["Da fare", "In corso", "Completata", "Annullata", "Creata", "Bozza in Outlook", "Inviata", "Errore"],
        };
        var campi = await db.CampiOggetto.Where(x => x.OggettoCustomId == oggetto.Id && opzioni.Keys.Contains(x.Chiave)).ToListAsync(ct);
        foreach (var campo in campi)
        {
            var esistenti = campo.Opzioni is null
                ? Array.Empty<string>()
                : System.Text.Json.JsonSerializer.Deserialize<string[]>(campo.Opzioni) ?? [];
            var aggiornate = esistenti.Concat(opzioni[campo.Chiave]).Distinct(StringComparer.Ordinal).ToArray();
            var serializzate = System.Text.Json.JsonSerializer.Serialize(aggiornate);
            if (campo.Opzioni != serializzate) campo.Opzioni = serializzate;
        }
        if (db.ChangeTracker.HasChanges()) await db.SaveChangesAsync(ct);
    }

    /// <summary>Attività collegata ad Azienda e Contatto: le relazioni in uscita fanno comparire la lista nelle loro schede (idempotente).</summary>
    private static async Task EnsureRelazioniAttivitaAsync(AppDbContext db, CancellationToken ct)
    {
        var oggetto = await db.OggettiCustom.FirstOrDefaultAsync(x => x.Codice == "attivita", ct);
        if (oggetto is null) return;
        foreach (var (tipo, chiave, etichetta) in new[] { ("azienda", "azienda", "Azienda"), ("contatto", "contatto", "Contatto") })
        {
            if (await db.DefinizioniRelazione.IgnoreQueryFilters().AnyAsync(x => x.SorgenteOggettoId == oggetto.Id && x.Chiave == chiave, ct)) continue;
            db.DefinizioniRelazione.Add(new DefinizioneRelazione
            {
                SorgenteTipo = "oggetto", SorgenteOggettoId = oggetto.Id, DestinazioneTipo = tipo, Chiave = chiave,
                Etichetta = etichetta, EtichettaInversa = "Attività", Obbligatoria = false, Attiva = true,
            });
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Le opzioni del campo Fase sono le fasi attive della pipeline: si riallineano a ogni avvio.</summary>
    private static async Task SincronizzaFaseOpportunitaAsync(AppDbContext db, CancellationToken ct)
    {
        var oggetto = await db.OggettiCustom.FirstOrDefaultAsync(x => x.Codice == "opportunita", ct);
        if (oggetto is null) return;
        var campo = await db.CampiOggetto.FirstOrDefaultAsync(x => x.OggettoCustomId == oggetto.Id && x.Chiave == "fase", ct);
        if (campo is null) return;
        var nomi = await db.FasiOpportunita.Where(x => x.Attiva).OrderBy(x => x.Ordine).Select(x => x.Nome).ToArrayAsync(ct);
        var opzioni = System.Text.Json.JsonSerializer.Serialize(nomi);
        if (campo.Opzioni != opzioni) { campo.Opzioni = opzioni; await db.SaveChangesAsync(ct); }
    }

    /// <summary>Le opzioni del campo Stato sono gli stati attivi del lead: si riallineano a ogni avvio.</summary>
    private static async Task SincronizzaStatoLeadAsync(AppDbContext db, CancellationToken ct)
    {
        var oggetto = await db.OggettiCustom.FirstOrDefaultAsync(x => x.Codice == "lead", ct);
        if (oggetto is null) return;
        var campo = await db.CampiOggetto.FirstOrDefaultAsync(x => x.OggettoCustomId == oggetto.Id && x.Chiave == "stato", ct);
        if (campo is null) return;
        var nomi = await db.StatiLead.Where(x => x.Attivo).OrderBy(x => x.Ordine).Select(x => x.Nome).ToArrayAsync(ct);
        var opzioni = System.Text.Json.JsonSerializer.Serialize(nomi);
        if (campo.Opzioni != opzioni) { campo.Opzioni = opzioni; await db.SaveChangesAsync(ct); }
    }

    /// <summary>Lead collegato ad Azienda, Contatto e Opportunità con relazioni tra oggetti (idempotente).</summary>
    private static async Task EnsureRelazioniLeadAsync(AppDbContext db, CancellationToken ct)
    {
        var lead = await db.OggettiCustom.FirstOrDefaultAsync(x => x.Codice == "lead", ct);
        var opp = await db.OggettiCustom.FirstOrDefaultAsync(x => x.Codice == "opportunita", ct);
        if (lead is null || opp is null) return;
        var voci = new (string Chiave, string Tipo, int? OggettoId, string Etichetta)[]
        {
            ("azienda", "azienda", null, "Azienda"),
            ("contatto", "contatto", null, "Contatto"),
            ("opportunita", "oggetto", opp.Id, "Opportunità"),
        };
        foreach (var (chiave, tipo, oggettoId, etichetta) in voci)
        {
            if (await db.DefinizioniRelazione.IgnoreQueryFilters().AnyAsync(x => x.SorgenteOggettoId == lead.Id && x.Chiave == chiave, ct)) continue;
            db.DefinizioniRelazione.Add(new DefinizioneRelazione
            {
                SorgenteTipo = "oggetto", SorgenteOggettoId = lead.Id, DestinazioneTipo = tipo, DestinazioneOggettoId = oggettoId,
                Chiave = chiave, Etichetta = etichetta, EtichettaInversa = "Lead", Obbligatoria = false, Attiva = true,
            });
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Opportunità collegata a Azienda e Contatto con relazioni tra oggetti (idempotente).</summary>
    private static async Task EnsureRelazioniOpportunitaAsync(AppDbContext db, CancellationToken ct)
    {
        var oggetto = await db.OggettiCustom.FirstOrDefaultAsync(x => x.Codice == "opportunita", ct);
        if (oggetto is null) return;
        foreach (var (tipo, chiave, etichetta, inversa) in new[]
        {
            ("azienda", "azienda", "Azienda", "Opportunità"),
            ("contatto", "contatto", "Contatto", "Opportunità"),
        })
        {
            if (await db.DefinizioniRelazione.IgnoreQueryFilters().AnyAsync(x => x.SorgenteOggettoId == oggetto.Id && x.Chiave == chiave, ct)) continue;
            db.DefinizioniRelazione.Add(new DefinizioneRelazione
            {
                SorgenteTipo = "oggetto", SorgenteOggettoId = oggetto.Id, DestinazioneTipo = tipo, Chiave = chiave,
                Etichetta = etichetta, EtichettaInversa = inversa, Obbligatoria = false, Attiva = true,
            });
        }
        await db.SaveChangesAsync(ct);
    }

    private static async Task EnsureSalesDefaultsAsync(AppDbContext db, CancellationToken ct)
    {
        var stati = await db.StatiLead.ToDictionaryAsync(x => x.Codice, ct);
        var ordine = stati.Count * 10;
        foreach (var (codice, nome, chiuso, convertito) in StatiLead)
            if (!stati.ContainsKey(codice)) db.StatiLead.Add(new StatoLead { Codice = codice, Nome = nome, Ordine = ordine += 10, Chiuso = chiuso, Convertito = convertito });

        var fasi = await db.FasiOpportunita.ToDictionaryAsync(x => x.Codice, ct);
        ordine = fasi.Count * 10;
        foreach (var (codice, nome, probabilita, chiusa, vinta) in FasiOpportunita)
            if (!fasi.ContainsKey(codice)) db.FasiOpportunita.Add(new FaseOpportunita { Codice = codice, Nome = nome, Ordine = ordine += 10, Probabilita = probabilita, Chiusa = chiusa, Vinta = vinta });

        var finalita = await db.FinalitaTrattamenti.ToDictionaryAsync(x => x.Codice, ct);
        foreach (var (codice, nome, descrizione, baseGiuridica, obbligatoria) in Finalita)
            if (!finalita.TryGetValue(codice, out var finalitaEsistente))
                db.FinalitaTrattamenti.Add(new FinalitaTrattamento { Codice = codice, Nome = nome, Descrizione = descrizione, BaseGiuridica = baseGiuridica, Obbligatoria = obbligatoria, RichiedeDoubleOptIn = codice == "marketing" });
            else
                finalitaEsistente.RichiedeDoubleOptIn = codice == "marketing";

        if (!await db.VersioniInformativa.AnyAsync(x => x.Codice == "privacy" && x.Numero == "1.0", ct))
        {
            const string testo = "Informativa privacy predefinita: sostituire con il testo approvato dal titolare del trattamento.";
            db.VersioniInformativa.Add(new VersioneInformativa
            {
                Codice = "privacy", Lingua = "it", Numero = "1.0", Testo = testo,
                Hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(testo))), PubblicataIl = DateTime.UtcNow,
            });
        }

        await db.SaveChangesAsync(ct);
    }
}
