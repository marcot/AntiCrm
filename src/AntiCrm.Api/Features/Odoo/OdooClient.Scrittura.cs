using System.Net;
using System.Text.RegularExpressions;
using AntiCrm.Api.Domain;

namespace AntiCrm.Api.Features.Odoo;

/// <summary>Errore della scrittura verso Odoo, con lo stato HTTP da restituire.</summary>
public sealed class OdooScritturaException(int stato, string messaggio) : Exception(messaggio)
{
    public int Stato { get; } = stato;
}

public sealed record CandidatoOdoo(int Id, string? Nome, string? Email, string? Vat);

public sealed record ContattoPrincipaleOdoo(int Id, string Nome, string? Email, string? Telefono, string? Ruolo);

/// <summary>
/// Il Contatto principale già presente in Odoo: il partner persona, il write_date per il lock e il confronto dei suoi campi.
/// Con <see cref="AltraAzienda"/> la persona sta sotto un'altra azienda in Odoo: nessun confronto, non si modifica da qui.
/// </summary>
public sealed record ContattoInOdoo(int PartnerId, string? WriteDate, List<RigaConfronto> Righe, string? AltraAzienda = null);

/// <summary>Un campo mappato: il valore in AntiCRM, quello in Odoo e l'esito del confronto (uguale, diverso, vuotoInAntiCrm, nuovo).</summary>
public sealed record RigaConfronto(string Destinazione, string Etichetta, string? ValoreAntiCrm, string? ValoreOdoo, string Esito);

/// <summary>
/// Modo: «aggiorna» (partner trovato), «crea» (nessun partner), «scelta» (più partner: l'utente ne sceglie uno).
/// <see cref="ContattoPrincipaleInOdoo"/> dice se il Contatto principale c'è già in Odoo: se sì, non si propone di crearlo.
/// <see cref="Note"/> è il testo delle note di AntiCRM per il campo comment del partner: in creazione è il contenuto,
/// in aggiornamento va in coda alle note già presenti. <see cref="NoteInOdoo"/> dice se il partner le ha già.
/// <see cref="ContattoInOdoo"/>, solo in aggiornamento, è il confronto del Contatto principale già presente in Odoo.
/// </summary>
public sealed record ConfrontoOdoo(string Modo, int? PartnerId, string? WriteDate, List<RigaConfronto> Righe, List<CandidatoOdoo> Candidati,
    ContattoPrincipaleOdoo? ContattoPrincipale = null, bool ContattoPrincipaleInOdoo = false, string? Note = null,
    bool NoteInOdoo = false, ContattoInOdoo? ContattoInOdoo = null);

/// <summary>Una sezione delle note scritte in Odoo alla creazione dell'azienda: etichetta e testo, già non vuoto.</summary>
public sealed record SezioneNotaOdoo(string Etichetta, string Testo);

public sealed record ModificaOdoo(string Campo, string? ValoreVecchio, string? ValoreNuovo);

public sealed record EsitoScrittura(int PartnerId, bool Creato, List<ModificaOdoo> Modifiche, int? ContattoPartnerId = null,
    List<ModificaOdoo>? ModificheContatto = null, bool NoteScritte = false);

/// <summary>
/// Il record AntiCRM da confrontare o scrivere: entità, chiave con cui si trova il partner (P.IVA o email), campi
/// mappati, valori letti dal server e, per il contatto, la P.IVA dell'azienda (per collegare il partner creato).
/// Per l'azienda porta anche il Contatto principale, le sezioni delle note e i campi del Contatto principale
/// leggibili per il ruolo (destinazioni Odoo: name, email, phone, function).
/// </summary>
public sealed record ContestoScrittura(
    string Entita,
    string Chiave,
    IReadOnlyList<MappaCampoOdoo> Mappature,
    IReadOnlyDictionary<string, string?> Valori,
    string? PartitaIvaAzienda,
    ContattoPrincipaleOdoo? ContattoPrincipale = null,
    IReadOnlyList<SezioneNotaOdoo>? Note = null,
    IReadOnlyList<string>? CampiContatto = null);

/// <summary>
/// Cosa scrivere: partner (nullo = quello trovato), write_date letto nel confronto, campi del partner, creazione del
/// Contatto principale, note in coda al partner e campi del Contatto principale già in Odoo con il suo write_date.
/// </summary>
public sealed record RichiestaScrittura(
    int? PartnerId,
    string? WriteDate,
    IReadOnlyList<string> Campi,
    bool CreaContattoPrincipale = false,
    bool ScriviNote = false,
    IReadOnlyList<string>? CampiContatto = null,
    string? ContattoWriteDate = null);

/// <summary>
/// Confronto e scrittura verso Odoo. Il flusso è a due passi: prima il confronto in sola lettura, poi la
/// scrittura dei soli campi scelti, con i valori riletti dal server e il lock sul write_date del partner.
/// </summary>
public sealed partial class OdooClient
{
    public const string EsitoUguale = "uguale";
    public const string EsitoDiverso = "diverso";
    public const string EsitoVuotoInAntiCrm = "vuotoInAntiCrm";
    public const string EsitoNuovo = "nuovo";

    public async Task<ConfrontoOdoo> ConfrontaAsync(string utenteId, ContestoScrittura ctx, int? partnerId, CancellationToken ct)
    {
        var (cfg, cred) = await CaricaAsync(utenteId, scrittura: false, ct);
        var (_, trovati) = await CercaGrezzoAsync(cfg, cred, RicercaContesto(cfg, ctx), ct);
        var candidati = Candidati(ctx, trovati);
        var (modo, partner) = Scelta(candidati, partnerId);
        var contatto = modo == "scelta" ? null : await TrovaContattoPrincipaleAsync(cfg, cred, ctx, partner, ct);
        return Confronto(ctx, modo, partner, candidati, contatto);
    }

    /// <summary>Scrive i campi scelti. Il write_date, se passato, deve essere ancora quello letto nel confronto.</summary>
    public async Task<EsitoScrittura> ScriviAsync(string utenteId, ContestoScrittura ctx, RichiestaScrittura r, CancellationToken ct)
    {
        var (cfg, cred) = await CaricaAsync(utenteId, scrittura: true, ct);
        var (uid, trovati) = await CercaGrezzoAsync(cfg, cred, RicercaContesto(cfg, ctx), ct);
        var candidati = Candidati(ctx, trovati);
        var (modo, partner) = Scelta(candidati, r.PartnerId);
        if (modo == "scelta") throw new OdooScritturaException(400, "Scegli il partner da aggiornare tra quelli trovati in Odoo");
        if (r.CreaContattoPrincipale && (ctx.Entita != SorgentiOdoo.Azienda || ctx.ContattoPrincipale is null))
            throw new OdooScritturaException(400, "Il contatto principale non è disponibile per la creazione in Odoo");
        // I controlli sul Contatto principale si ripetono qui: tra il confronto e la scrittura Odoo può essere cambiato.
        var contatto = await TrovaContattoPrincipaleAsync(cfg, cred, ctx, partner, ct);
        if (r.CreaContattoPrincipale && contatto is not null)
            throw new OdooScritturaException(409, "Il contatto principale è già in Odoo: ricarica il confronto");

        var fuori = r.Campi.Where(c => ctx.Mappature.All(m => m.Destinazione != c)).ToList();
        if (fuori.Count > 0) throw new OdooScritturaException(400, $"Campi non mappati verso Odoo: {string.Join(", ", fuori)}");

        var confronto = Confronto(ctx, modo, partner, candidati, contatto);
        var campiContatto = r.CampiContatto ?? [];
        if (campiContatto.Count > 0)
        {
            if (confronto.ContattoInOdoo is null)
                throw new OdooScritturaException(409, "Il contatto principale non è più in Odoo: ricarica il confronto");
            var fuoriContatto = campiContatto.Where(c => confronto.ContattoInOdoo.Righe.All(riga => riga.Destinazione != c)).ToList();
            if (fuoriContatto.Count > 0)
                throw new OdooScritturaException(400, $"Campi del contatto non previsti: {string.Join(", ", fuoriContatto)}");
        }
        if (modo == "crea") return await CreaPartnerAsync(cfg, cred, uid, ctx, confronto, r.Campi, r.CreaContattoPrincipale, ct);
        // Tutti i lock prima di scrivere: un 409 sul contatto dopo la write del partner lascerebbe Odoo cambiato senza storico.
        if (campiContatto.Count > 0 && r.ContattoWriteDate is not null
            && ValoreTesto(contatto!.GetValueOrDefault("write_date")) != r.ContattoWriteDate)
            throw new OdooScritturaException(409, "Il contatto principale è cambiato in Odoo dopo la lettura: ricarica il confronto");

        var note = r.ScriviNote && ctx.Note is { Count: > 0 } sezioni
            ? SezioniMancanti(ValoreTesto(partner!.GetValueOrDefault("comment")), sezioni)
            : null;
        var esito = await AggiornaPartnerAsync(cfg, cred, uid, partner!, r.WriteDate, confronto, r.Campi, note, ct);
        if (r.CreaContattoPrincipale)
        {
            var metadati = await MetadatiCreazioneAsync(cfg, cred, uid, ct);
            esito = esito with { ContattoPartnerId = await CreaContattoPrincipaleAsync(cfg, cred, uid, ctx, esito.PartnerId, metadati, ct) };
        }
        if (campiContatto.Count > 0)
            esito = esito with
            {
                ModificheContatto = await AggiornaContattoAsync(cfg, cred, uid, contatto!, r.ContattoWriteDate, confronto.ContattoInOdoo!,
                    campiContatto, esito.PartnerId, ct),
            };
        return esito;
    }

    /// <summary>
    /// Scrive i campi scelti del partner. Le note di AntiCRM, se passate, vanno in coda al comment già presente
    /// (o al valore mappato su comment, se scelto): non sostituiscono mai quello che c'è in Odoo.
    /// </summary>
    private async Task<EsitoScrittura> AggiornaPartnerAsync(ConfigOdoo cfg, (string Login, string Chiave) cred, int uid,
        Dictionary<string, object?> partner, string? writeDate, ConfrontoOdoo confronto, IReadOnlyList<string> campi,
        IReadOnlyList<SezioneNotaOdoo>? note, CancellationToken ct)
    {
        var id = IdPartner(partner);
        if (writeDate is not null && ValoreTesto(partner.GetValueOrDefault("write_date")) != writeDate)
            throw new OdooScritturaException(409, "Il partner è cambiato in Odoo dopo la lettura: ricarica il confronto");

        var valori = new Dictionary<string, object?>();
        var modifiche = new List<ModificaOdoo>();
        foreach (var campo in campi)
        {
            var riga = confronto.Righe.FirstOrDefault(r => r.Destinazione == campo);
            if (riga is null || riga.Esito == EsitoUguale) continue;
            // Un valore vuoto in AntiCRM si scrive come false, che è come Odoo svuota un campo testuale.
            valori[campo] = riga.ValoreAntiCrm is { } v ? v : false;
            modifiche.Add(new ModificaOdoo(campo, riga.ValoreOdoo, riga.ValoreAntiCrm));
        }

        var noteScritte = false;
        if (note is { Count: > 0 })
        {
            var html = await CommentHtmlAsync(cfg, cred, uid, ct);
            var attuale = ValoreTesto(partner.GetValueOrDefault("comment"));
            var partenza = valori.GetValueOrDefault("comment") as string ?? attuale;
            var testo = TestoNote(note, html);
            var nuovo = string.IsNullOrWhiteSpace(partenza) ? testo : partenza + (html ? "" : "\n\n") + testo;
            valori["comment"] = nuovo;
            modifiche.RemoveAll(m => m.Campo == "comment");
            modifiche.Add(new ModificaOdoo("comment", attuale, nuovo));
            noteScritte = true;
        }

        if (valori.Count > 0)
            await ChiamaAsync(cfg.Url!, "object", "execute_kw",
                [cfg.Database!, uid, cred.Chiave, "res.partner", "write", new object[] { new object[] { id }, valori }], ct);
        return new EsitoScrittura(id, false, modifiche, NoteScritte: noteScritte);
    }

    /// <summary>Scrive i campi scelti del Contatto principale già in Odoo, con il lock sul suo write_date.</summary>
    private async Task<List<ModificaOdoo>> AggiornaContattoAsync(ConfigOdoo cfg, (string Login, string Chiave) cred, int uid,
        Dictionary<string, object?> contatto, string? writeDate, ContattoInOdoo confronto, IReadOnlyList<string> campi,
        int partnerAziendaId, CancellationToken ct)
    {
        if (writeDate is not null && ValoreTesto(contatto.GetValueOrDefault("write_date")) != writeDate)
            throw new OdooScritturaException(409, "Il contatto principale è cambiato in Odoo dopo la lettura: ricarica il confronto");

        var valori = new Dictionary<string, object?>();
        var modifiche = new List<ModificaOdoo>();
        foreach (var campo in campi)
        {
            var riga = confronto.Righe.First(x => x.Destinazione == campo);
            if (riga.Esito == EsitoUguale) continue;
            // Il nome è obbligatorio in Odoo: un nome vuoto in AntiCRM non si scrive.
            if (campo == "name" && riga.ValoreAntiCrm is null) continue;
            valori[campo] = campo == "parent_id" ? partnerAziendaId : riga.ValoreAntiCrm is { } v ? v : false;
            modifiche.Add(new ModificaOdoo(campo, riga.ValoreOdoo, riga.ValoreAntiCrm));
        }
        if (valori.Count > 0)
            await ChiamaAsync(cfg.Url!, "object", "execute_kw",
                [cfg.Database!, uid, cred.Chiave, "res.partner", "write", new object[] { new object[] { confronto.PartnerId }, valori }], ct);
        return modifiche;
    }

    private async Task<EsitoScrittura> CreaPartnerAsync(ConfigOdoo cfg, (string Login, string Chiave) cred, int uid,
        ContestoScrittura ctx, ConfrontoOdoo confronto, IReadOnlyList<string> campi, bool creaContattoPrincipale, CancellationToken ct)
    {
        if (!campi.Contains("name")) throw new OdooScritturaException(400, "Per creare il partner in Odoo serve il campo name tra quelli scelti");

        var valori = new Dictionary<string, object?>();
        var modifiche = new List<ModificaOdoo>();
        foreach (var campo in campi)
        {
            var valore = confronto.Righe.FirstOrDefault(r => r.Destinazione == campo)?.ValoreAntiCrm;
            if (valore is null) continue;
            valori[campo] = valore;
            modifiche.Add(new ModificaOdoo(campo, null, valore));
        }
        if (!valori.ContainsKey("name")) throw new OdooScritturaException(400, "Il campo name è vuoto in AntiCRM: non si può creare il partner");

        var metadati = await MetadatiCreazioneAsync(cfg, cred, uid, ct);
        valori["account_type_ids"] = ComandoMany2Many(metadati.AccountTypeId);
        valori["category_id"] = ComandoMany2Many(metadati.CategoryId);
        // Ogni partner creato da AntiCRM ha la fonte «Mass mailing», azienda compresa.
        valori["x_studio_source"] = metadati.FonteMassMailing;
        valori["is_company"] = ctx.Entita == SorgentiOdoo.Azienda;
        if (ctx.Entita == SorgentiOdoo.Azienda)
        {
            valori["vat"] = PartitaIvaOdoo(ctx.Chiave);
            // Le note dell'azienda vanno in coda a un eventuale valore mappato su comment, senza sostituirlo.
            if (ctx.Note is { Count: > 0 } note)
            {
                var testo = TestoNote(note, metadati.CommentHtml);
                valori["comment"] = valori.GetValueOrDefault("comment") is string mappato
                    ? mappato + (metadati.CommentHtml ? "" : "\n\n") + testo
                    : testo;
            }
        }
        else
        {
            valori["email"] = ctx.Chiave;
            if (ctx.PartitaIvaAzienda is { } piva)
                valori["vat"] = PartitaIvaOdoo(piva);
            // Collegamento all'azienda: best effort, se Odoo ha un partner con la stessa P.IVA.
            if (ctx.PartitaIvaAzienda is { } pivaAzienda)
            {
                var (_, padri) = await CercaGrezzoAsync(cfg, cred, RicercaAzienda(cfg, pivaAzienda), ct);
                if (padri.Count > 0) valori["parent_id"] = IdPartner(padri[0]);
            }
        }

        var risposta = await ChiamaAsync(cfg.Url!, "object", "execute_kw",
            [cfg.Database!, uid, cred.Chiave, "res.partner", "create", new object[] { valori }], ct);
        if (risposta is not int id) throw new OdooScritturaException(400, "Odoo non ha restituito il partner creato");

        int? contattoId = creaContattoPrincipale
            ? await CreaContattoPrincipaleAsync(cfg, cred, uid, ctx, id, metadati, ct)
            : null;
        return new EsitoScrittura(id, true, modifiche, contattoId);
    }

    /// <summary>Crea in Odoo la persona del Contatto principale, figlia del partner azienda, con gli stessi metadati.</summary>
    private async Task<int> CreaContattoPrincipaleAsync(ConfigOdoo cfg, (string Login, string Chiave) cred, int uid,
        ContestoScrittura ctx, int partnerAziendaId, MetadatiCreazione metadati, CancellationToken ct)
    {
        var principale = ctx.ContattoPrincipale!;
        var valoriContatto = new Dictionary<string, object?>
        {
            ["name"] = principale.Nome,
            ["is_company"] = false,
            ["parent_id"] = partnerAziendaId,
            ["vat"] = PartitaIvaOdoo(ctx.Chiave),
            ["account_type_ids"] = ComandoMany2Many(metadati.AccountTypeId),
            ["category_id"] = ComandoMany2Many(metadati.CategoryId),
            ["x_studio_source"] = metadati.FonteMassMailing,
        };
        if (principale.Email is { Length: > 0 } email) valoriContatto["email"] = email.Trim();
        if (principale.Telefono is { Length: > 0 } telefono) valoriContatto["phone"] = telefono;
        if (principale.Ruolo is { Length: > 0 } ruolo) valoriContatto["function"] = ruolo;
        var risposta = await ChiamaAsync(cfg.Url!, "object", "execute_kw",
            [cfg.Database!, uid, cred.Chiave, "res.partner", "create", new object[] { valoriContatto }], ct);
        return risposta is int idContatto
            ? idContatto
            : throw new OdooScritturaException(400, "Odoo non ha restituito il contatto principale creato");
    }

    /// <summary>
    /// Il Contatto principale in Odoo, se c'è. Con l'email si cerca la persona per email, come la scheda contatto
    /// (tra più persone si preferisce quella sotto il partner azienda); senza, si cerca per nome tra i figli del
    /// partner azienda (se esiste). Senza email né partner: non c'è.
    /// </summary>
    private async Task<Dictionary<string, object?>?> TrovaContattoPrincipaleAsync(ConfigOdoo cfg, (string Login, string Chiave) cred,
        ContestoScrittura ctx, Dictionary<string, object?>? partner, CancellationToken ct)
    {
        if (ctx.Entita != SorgentiOdoo.Azienda || ctx.ContattoPrincipale is not { } principale) return null;
        int? idAzienda = partner is null ? null : IdPartner(partner);
        if (principale.Email?.Trim() is { Length: > 0 } email)
        {
            var (_, perEmail) = await CercaGrezzoAsync(cfg, cred, RicercaPersona(email), ct);
            return perEmail.OrderBy(d => idAzienda is not null && IdGenitore(d) == idAzienda ? 0 : 1).FirstOrDefault();
        }
        if (idAzienda is not { } id) return null;
        // In =ilike «%» e «_» sono jolly: il dominio restringe, il nome si riconfronta qui per intero. Con più omonimi
        // sotto la stessa azienda non se ne sceglie nessuno, per non scrivere sulla persona sbagliata.
        var nome = principale.Nome.Trim();
        var perNome = new Ricerca(
            [new object[] { "name", "=ilike", nome }, new object[] { "parent_id", "=", id }],
            d => ValoreTesto(d.GetValueOrDefault("name"))?.Trim() is { } n && string.Equals(n, nome, StringComparison.OrdinalIgnoreCase)
                && IdGenitore(d) == id,
            _ => 0, CampiPersona);
        var (_, trovati) = await CercaGrezzoAsync(cfg, cred, perNome, ct);
        return trovati.Count == 1 ? trovati[0] : null;
    }

    /// <summary>
    /// La persona sotto un'altra azienda non si confronta: con un'email condivisa o una persona che ha cambiato azienda,
    /// le scelte di default rinominerebbero il contatto di un altro cliente.
    /// </summary>
    private static ContattoInOdoo ContattoInOdooDi(ContestoScrittura ctx, Dictionary<string, object?> contatto,
        Dictionary<string, object?>? partner)
    {
        var writeDate = ValoreTesto(contatto.GetValueOrDefault("write_date"));
        if (partner is not null && IdGenitore(contatto) is { } genitore && genitore != IdPartner(partner))
        {
            var nome = contatto.GetValueOrDefault("parent_id") is List<object?> { Count: > 1 } l ? ValoreTesto(l[1]) : null;
            return new ContattoInOdoo(IdPartner(contatto), writeDate, [], nome ?? $"Partner #{genitore}");
        }
        return new ContattoInOdoo(IdPartner(contatto), writeDate, RigheContatto(ctx, contatto, partner));
    }

    /// <summary>
    /// Il confronto del Contatto principale già in Odoo: nome, email, telefono e ruolo leggibili per il ruolo. Se in
    /// Odoo la persona non ha un'azienda, si propone di collegarla al partner; se è sotto un'altra, non si sposta.
    /// </summary>
    private static List<RigaConfronto> RigheContatto(ContestoScrittura ctx, Dictionary<string, object?> contatto,
        Dictionary<string, object?>? partner)
    {
        var principale = ctx.ContattoPrincipale!;
        var consentiti = ctx.CampiContatto ?? ["name", "email", "phone", "function"];
        var righe = new List<RigaConfronto>();
        foreach (var (destinazione, etichetta, valore) in new[]
        {
            ("name", "Nome", principale.Nome), ("email", "Email", principale.Email),
            ("phone", "Telefono", principale.Telefono), ("function", "Ruolo", principale.Ruolo),
        })
        {
            if (!consentiti.Contains(destinazione)) continue;
            var antiCrm = SorgentiOdoo.Pulito(valore);
            var odoo = ValoreTesto(contatto.GetValueOrDefault(destinazione));
            var esito = destinazione == "email" && antiCrm is not null && string.Equals(antiCrm, odoo, StringComparison.OrdinalIgnoreCase)
                ? EsitoUguale
                : Esito(antiCrm, odoo);
            righe.Add(new RigaConfronto(destinazione, etichetta, antiCrm, odoo, esito));
        }
        if (partner is not null && IdGenitore(contatto) is null)
            righe.Add(new RigaConfronto("parent_id", "Azienda",
                ValoreTesto(partner.GetValueOrDefault("name")) ?? $"Partner #{IdPartner(partner)}", null, EsitoNuovo));
        return righe;
    }

    /// <summary>L'id dell'azienda genitore: Odoo restituisce [id, nome], un many2one scritto può essere solo l'id.</summary>
    private static int? IdGenitore(Dictionary<string, object?> partner) => partner.GetValueOrDefault("parent_id") switch
    {
        List<object?> { Count: > 0 } l when l[0] is int id => id,
        int id => id,
        _ => null,
    };

    /// <summary>
    /// Le note di AntiCRM sono già nel comment del partner? Si confronta il testo, senza markup e spazi: ogni sezione
    /// deve comparire. Così un aggiornamento ripetuto non le aggiunge di nuovo.
    /// </summary>
    public static bool NoteGiaPresenti(string? comment, IReadOnlyList<SezioneNotaOdoo> sezioni) =>
        SezioniMancanti(comment, sezioni).Count == 0;

    /// <summary>
    /// Le sezioni il cui testo non è ancora nel comment: solo queste si accodano, così cambiare una sezione in
    /// AntiCRM non ripete le altre. Il markup si toglie solo se il comment è HTML: in un campo text «<» e «>» sono testo.
    /// </summary>
    public static List<SezioneNotaOdoo> SezioniMancanti(string? comment, IReadOnlyList<SezioneNotaOdoo> sezioni)
    {
        if (string.IsNullOrWhiteSpace(comment)) return [.. sezioni];
        var html = Regex.IsMatch(comment, @"<\s*(p|br|div|strong|span|ul|li)\b|</\w+>", RegexOptions.IgnoreCase);
        var testo = Normalizza(html ? WebUtility.HtmlDecode(Regex.Replace(comment, "<[^>]+>", " ")) : comment);
        return sezioni.Where(s => !testo.Contains(Normalizza(s.Testo), StringComparison.OrdinalIgnoreCase)).ToList();
    }

    private static string Normalizza(string testo) => Regex.Replace(testo, @"\s+", " ").Trim();

    /// <summary>Il campo comment è html nelle versioni recenti di Odoo, text nelle precedenti.</summary>
    private async Task<bool> CommentHtmlAsync(ConfigOdoo cfg, (string Login, string Chiave) cred, int uid, CancellationToken ct)
    {
        var opzioni = new Dictionary<string, object?> { ["attributes"] = new object[] { "type" } };
        var risposta = await ChiamaAsync(cfg.Url!, "object", "execute_kw",
            [cfg.Database!, uid, cred.Chiave, "res.partner", "fields_get", new object[] { new object[] { "comment" } }, opzioni], ct);
        var campo = (risposta as Dictionary<string, object?>)?.GetValueOrDefault("comment") as Dictionary<string, object?>;
        return ValoreTesto(campo?.GetValueOrDefault("type")) == "html";
    }

    /// <summary>Metadati di ogni partner creato: Account Type «Partner», etichetta «OiERRE», fonte «Mass mailing» e
    /// il tipo del campo comment (html nelle versioni recenti di Odoo, text nelle precedenti).</summary>
    private sealed record MetadatiCreazione(int AccountTypeId, int CategoryId, string FonteMassMailing, bool CommentHtml);

    private async Task<MetadatiCreazione> MetadatiCreazioneAsync(ConfigOdoo cfg, (string Login, string Chiave) cred, int uid, CancellationToken ct)
    {
        var accountType = await TrovaOCreaIdAsync(cfg, cred, uid, "res.partner.account.type", "Partner", ct);
        var categoria = await TrovaOCreaIdAsync(cfg, cred, uid, "res.partner.category", "OiERRE", ct);

        var opzioni = new Dictionary<string, object?> { ["attributes"] = new object[] { "type", "selection" } };
        var risposta = await ChiamaAsync(cfg.Url!, "object", "execute_kw",
            [cfg.Database!, uid, cred.Chiave, "res.partner", "fields_get", new object[] { new object[] { "x_studio_source", "comment" } }, opzioni], ct);
        var campi = risposta as Dictionary<string, object?>;
        var campo = campi?.GetValueOrDefault("x_studio_source") as Dictionary<string, object?>;
        var selezioni = campo?.GetValueOrDefault("selection") as List<object?>;
        var scelta = selezioni?.OfType<List<object?>>().FirstOrDefault(s =>
            string.Equals(ValoreTesto(s.ElementAtOrDefault(1)), "Mass mailing", StringComparison.OrdinalIgnoreCase)
            || string.Equals(ValoreTesto(s.ElementAtOrDefault(0)), "Mass mailing", StringComparison.OrdinalIgnoreCase));
        if (scelta is null || ValoreTesto(scelta.ElementAtOrDefault(0)) is not { } fonte)
            throw new OdooScritturaException(400, "Odoo non espone l'opzione «Mass mailing» per il campo x_studio_source");
        var tipoComment = ValoreTesto((campi?.GetValueOrDefault("comment") as Dictionary<string, object?>)?.GetValueOrDefault("type"));
        return new MetadatiCreazione(accountType, categoria, fonte, tipoComment == "html");
    }

    /// <summary>Il testo delle note: una sezione per campo valorizzato, con l'etichetta in testa.</summary>
    public static string TestoNote(IReadOnlyList<SezioneNotaOdoo> sezioni, bool html) => html
        ? string.Concat(sezioni.Select(s =>
            $"<p><strong>{System.Net.WebUtility.HtmlEncode(s.Etichetta)}</strong><br>" +
            System.Net.WebUtility.HtmlEncode(s.Testo).ReplaceLineEndings("<br>") + "</p>"))
        : string.Join("\n\n", sezioni.Select(s => $"{s.Etichetta}:\n{s.Testo}"));

    private async Task<int> TrovaOCreaIdAsync(ConfigOdoo cfg, (string Login, string Chiave) cred, int uid,
        string modello, string nome, CancellationToken ct)
    {
        var dominio = new object[] { new object[] { "name", "=", nome } };
        var opzioni = new Dictionary<string, object?> { ["fields"] = new object[] { "id", "name" }, ["limit"] = 1 };
        var risposta = await ChiamaAsync(cfg.Url!, "object", "execute_kw",
            [cfg.Database!, uid, cred.Chiave, modello, "search_read", new object[] { dominio }, opzioni], ct);
        if (risposta is List<object?> righe && righe.OfType<Dictionary<string, object?>>().FirstOrDefault() is { } trovato
            && trovato.GetValueOrDefault("id") is int id)
            return id;

        var creato = await ChiamaAsync(cfg.Url!, "object", "execute_kw",
            [cfg.Database!, uid, cred.Chiave, modello, "create", new object[] { new Dictionary<string, object?> { ["name"] = nome } }], ct);
        if (creato is not int nuovoId) throw new OdooScritturaException(400, $"Odoo non ha restituito l'ID di {nome}");
        return nuovoId;
    }

    private static object ComandoMany2Many(int id) => new object[] { new object[] { 6, 0, new object[] { id } } };

    private static string PartitaIvaOdoo(string piva) => piva.StartsWith("IT", StringComparison.OrdinalIgnoreCase) ? piva : "IT" + piva;

    /// <summary>
    /// Controlla su Odoo i campi della mappatura salvata: devono esistere in res.partner, essere scrivibili e testuali.
    /// Restituisce i problemi trovati; lista vuota = mappatura valida.
    /// </summary>
    public async Task<List<string>> VerificaMappatureAsync(string utenteId, CancellationToken ct)
    {
        var (cfg, cred) = await CaricaAsync(utenteId, scrittura: false, ct);
        var uid = await AutenticaAsync(cfg, cred.Login, cred.Chiave, ct)
            ?? throw new OdooScritturaException(400, "Login o chiave Odoo non validi");
        var opzioni = new Dictionary<string, object?> { ["attributes"] = new object[] { "type", "readonly" } };
        var risposta = await ChiamaAsync(cfg.Url!, "object", "execute_kw",
            [cfg.Database!, uid, cred.Chiave, "res.partner", "fields_get", new object[] { }, opzioni], ct);
        var campi = risposta as Dictionary<string, object?> ?? new Dictionary<string, object?>();

        var problemi = new List<string>();
        foreach (var destinazione in cfg.Mappature.Select(m => m.Destinazione).Distinct())
        {
            if (campi.GetValueOrDefault(destinazione) is not Dictionary<string, object?> attributi)
            {
                problemi.Add($"«{destinazione}» non esiste in res.partner");
                continue;
            }
            if (attributi.GetValueOrDefault("readonly") is true)
                problemi.Add($"«{destinazione}» è di sola lettura in Odoo");
            var tipo = ValoreTesto(attributi.GetValueOrDefault("type"));
            var valoreFisso = cfg.Mappature.Any(m => m.Destinazione == destinazione && string.IsNullOrEmpty(m.Sorgente));
            if (tipo is not ("char" or "text") && !(valoreFisso && tipo == "selection"))
                problemi.Add($"«{destinazione}» è di tipo {tipo ?? "sconosciuto"}: nel primo rilascio si scrivono solo campi testuali o selection a valore fisso");
        }
        return problemi;
    }

    private async Task<(ConfigOdoo Cfg, (string Login, string Chiave) Cred)> CaricaAsync(string utenteId, bool scrittura, CancellationToken ct)
    {
        var cfg = await store.ConfigAsync(ct);
        if (!cfg.Configurata) throw new OdooScritturaException(400, "Odoo non è configurato");
        if (scrittura && !cfg.ScritturaAbilitata) throw new OdooScritturaException(403, "La scrittura verso Odoo è disattivata dall'amministratore");
        var cred = await store.CredenzialiAsync(utenteId, ct);
        if (cred is null) throw new OdooScritturaException(400, "Imposta la tua chiave API Odoo nelle impostazioni personali");
        return (cfg, cred.Value);
    }

    /// <summary>Autentica e cerca i partner che corrispondono alla chiave. Restituisce anche l'uid, per le scritture.</summary>
    private async Task<(int Uid, List<Dictionary<string, object?>> Trovati)> CercaGrezzoAsync(ConfigOdoo cfg,
        (string Login, string Chiave) cred, Ricerca ricerca, CancellationToken ct)
    {
        var uid = await AutenticaAsync(cfg, cred.Login, cred.Chiave, ct)
            ?? throw new OdooScritturaException(400, "Login o chiave Odoo non validi");
        var opzioni = new Dictionary<string, object?>
        {
            ["fields"] = CampiDaLeggere(ricerca.Righe),
            ["limit"] = 20,
            ["context"] = new Dictionary<string, object?> { ["active_test"] = true },
        };
        var risposta = await ChiamaAsync(cfg.Url!, "object", "execute_kw",
            [cfg.Database!, uid, cred.Chiave, "res.partner", "search_read", new object[] { ricerca.Dominio }, opzioni], ct);
        var trovati = (risposta as List<object?> ?? new List<object?>())
            .OfType<Dictionary<string, object?>>()
            .Where(ricerca.Corrisponde)
            .OrderBy(ricerca.Ordine)
            .ToList();
        return (uid, trovati);
    }

    /// <summary>La ricerca della chiave, con i campi da leggere presi dalla mappatura (oltre a quelli fissi).</summary>
    private static Ricerca RicercaContesto(ConfigOdoo cfg, ContestoScrittura ctx)
    {
        var righe = ctx.Mappature.Select(m => new CampoOdoo(m.Destinazione, m.Destinazione, OdooStore.ResaTesto)).ToList();
        // Per l'azienda si legge anche comment: l'aggiornamento controlla se le note di AntiCRM ci sono già.
        if (ctx.Entita == SorgentiOdoo.Azienda && righe.All(c => c.Campo != "comment"))
            righe.Add(new CampoOdoo("comment", "comment", OdooStore.ResaTesto));
        var ricerca = ctx.Entita == SorgentiOdoo.Azienda ? RicercaAzienda(cfg, ctx.Chiave) : RicercaPersona(ctx.Chiave);
        return ricerca with { Righe = righe };
    }

    /// <summary>
    /// Per l'azienda contano le società senza genitore, se ce ne sono: in Odoo i contatti figli ereditano la P.IVA,
    /// e senza questo filtro un'azienda con i suoi contatti chiederebbe ogni volta di scegliere il partner.
    /// </summary>
    private static List<Dictionary<string, object?>> Candidati(ContestoScrittura ctx, List<Dictionary<string, object?>> trovati)
    {
        if (ctx.Entita != SorgentiOdoo.Azienda) return trovati;
        var societa = trovati.Where(d => d.GetValueOrDefault("is_company") is true && !HaGenitore(d)).ToList();
        return societa.Count > 0 ? societa : trovati;
    }

    /// <summary>
    /// Con un partnerId deve essere tra i trovati: così non si scrive su un partner che la chiave non individua.
    /// Senza scelta: nessun partner crea, uno solo si usa, più di uno chiede all'utente.
    /// </summary>
    private static (string Modo, Dictionary<string, object?>? Partner) Scelta(List<Dictionary<string, object?>> candidati, int? partnerId)
    {
        if (partnerId is int id)
        {
            var scelto = candidati.FirstOrDefault(d => IdPartner(d) == id)
                ?? throw new OdooScritturaException(404, "Il partner scelto non corrisponde più alla Partita IVA o all'email");
            return ("aggiorna", scelto);
        }
        return candidati.Count switch
        {
            0 => ("crea", null),
            1 => ("aggiorna", candidati[0]),
            _ => ("scelta", null),
        };
    }

    private static ConfrontoOdoo Confronto(ContestoScrittura ctx, string modo, Dictionary<string, object?>? partner,
        List<Dictionary<string, object?>> candidati, Dictionary<string, object?>? contatto)
    {
        var righe = new List<RigaConfronto>();
        foreach (var m in ctx.Mappature)
        {
            var antiCrm = ValoreMappa(ctx, m);
            var etichetta = string.IsNullOrEmpty(m.Sorgente) ? "Valore fisso" : SorgentiOdoo.Etichetta(m.Entita, m.Sorgente) ?? m.Sorgente;
            if (modo == "crea")
            {
                // Nella creazione si scrivono solo i campi che hanno un valore: non c'è nulla da cancellare.
                if (antiCrm is not null) righe.Add(new RigaConfronto(m.Destinazione, etichetta, antiCrm, null, EsitoNuovo));
            }
            else if (modo == "aggiorna" && partner is not null)
            {
                var odoo = ValoreTesto(partner.GetValueOrDefault(m.Destinazione));
                righe.Add(new RigaConfronto(m.Destinazione, etichetta, antiCrm, odoo, Esito(antiCrm, odoo)));
            }
        }

        var candidatiDto = candidati.Select(d => new CandidatoOdoo(
            IdPartner(d), ValoreTesto(d.GetValueOrDefault("name")), ValoreTesto(d.GetValueOrDefault("email")), ValoreTesto(d.GetValueOrDefault("vat")))).ToList();
        var note = modo != "scelta" && ctx.Note is { Count: > 0 } sezioni ? sezioni : null;
        var noteInOdoo = modo == "aggiorna" && note is not null && partner is not null
            && NoteGiaPresenti(ValoreTesto(partner.GetValueOrDefault("comment")), note);
        var contattoInOdoo = modo == "aggiorna" && contatto is not null ? ContattoInOdooDi(ctx, contatto, partner) : null;
        return new ConfrontoOdoo(modo, partner is null ? null : IdPartner(partner),
            partner is null ? null : ValoreTesto(partner.GetValueOrDefault("write_date")), righe, candidatiDto, ctx.ContattoPrincipale,
            contatto is not null, note is null ? null : TestoNote(note, html: false), noteInOdoo, contattoInOdoo);
    }

    private static string? ValoreMappa(ContestoScrittura ctx, MappaCampoOdoo m) =>
        m.ValoreFisso is not null ? m.ValoreFisso : SorgentiOdoo.Pulito(ctx.Valori.GetValueOrDefault(m.Sorgente));

    private static string Esito(string? antiCrm, string? odoo)
    {
        if (antiCrm is null && odoo is null) return EsitoUguale;
        if (antiCrm is null) return EsitoVuotoInAntiCrm;
        return string.Equals(antiCrm, odoo, StringComparison.Ordinal) ? EsitoUguale : EsitoDiverso;
    }

    private static int IdPartner(Dictionary<string, object?> partner) => partner.GetValueOrDefault("id") is int i ? i : 0;
}
