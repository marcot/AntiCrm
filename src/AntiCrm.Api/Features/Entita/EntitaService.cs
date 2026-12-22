using AntiCrm.Api.Data;
using AntiCrm.Api.Features.Sicurezza;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Arricchimento;
using AntiCrm.Api.Features.Query;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Entita;

public sealed record AuditDto(DateTime CreatedAt, string? CreatedBy, DateTime UpdatedAt, string? UpdatedBy)
{
    public static AuditDto Da(IAuditable e) => new(e.CreatedAt, e.CreatedBy, e.UpdatedAt, e.UpdatedBy);
}

public sealed record ChiaveDto(string Codice, string Nome, string Valore);

/// <summary>
/// CategoriaRuolo: categoria generale del Ruolo. RuoloCercato: categoria dei Ruoli cercati. PrioritaRuolo: posizione
/// del RuoloCercato nell'ordine corrente dei Ruoli cercati (1 = più importante).
/// </summary>
public sealed record ContattoSintesi(int Id, string CrmKey, string Nome, string? Cognome, string? Ruolo, string? Email,
    string? Telefono, string? LinkedIn, bool? Principale, bool? Attivo, string? EsitoVerificaEmail, string? StatoImpiego, int Version,
    string? CategoriaRuolo = null, int? PrioritaRuolo = null, string? RuoloCercato = null);

public sealed record AziendaDettaglio(int Id, string CrmKey, int Version, Dictionary<string, object?> Campi,
    Dictionary<string, object?> CustomFields, List<ChiaveDto> Chiavi, List<ContattoSintesi> Contatti, AuditDto Audit);

public sealed record AziendaRif(int Id, string CrmKey, string RagioneSociale, string Qualifica, string? Sito);

public sealed record EsperienzaDto(string Azienda, string? AziendaLinkedInUrl, string? Ruolo, string? Inizio, string? Fine, bool Attuale);

public sealed record ContattoDettaglio(int Id, string CrmKey, int Version, AziendaRif Azienda, Dictionary<string, object?> Campi,
    Dictionary<string, object?> CustomFields, List<EsperienzaDto> Esperienze, IReadOnlyList<string> EmailEscluse, AuditDto Audit);

/// <summary>Modifica parziale: solo i campi presenti vengono toccati. Version è obbligatoria in modifica.</summary>
public sealed record ModificaRequest(int? Version, Dictionary<string, string?> Campi, string? AzioneContesto = null);

public sealed record NuovoContattoRequest(int AziendaId, Dictionary<string, string?> Campi, string? AzioneContesto = null);

public sealed class ValidazioneException(ErroriValidazione errori)
    : Exception(string.Join(" ", errori.SelectMany(e => e.Value)))
{
    public ErroriValidazione Errori { get; } = errori;
}

public sealed class EntitaService(AppDbContext db, DefaultCampiService defaults, RegoleValidazioneService regole, IVisibilitaContext vis)
{
    public Task<Azienda?> CaricaAziendaAsync(int id, CancellationToken ct) =>
        db.Aziende.Include(a => a.Qualifica).Include(a => a.ChiaviEsterne).ThenInclude(k => k.Tipo)
            .FirstOrDefaultAsync(a => a.Id == id, ct);

    public async Task<AziendaDettaglio?> DettaglioAziendaAsync(int id, CancellationToken ct)
    {
        var a = await db.Aziende.AsNoTracking().Include(x => x.Qualifica).Include(x => x.ChiaviEsterne).ThenInclude(k => k.Tipo)
            .Include(x => x.Contatti).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (a is null) return null;
        var categorie = (await Arricchimento.RuoliCercati.InOrdineAsync(db, ct)).ToList();
        int? Priorita(Contatto c) => c.RuoloCercato is { } cat && categorie.IndexOf(cat) is var i and >= 0 ? i + 1 : null;
        var campi = new Dictionary<string, object?>
        {
            ["partitaIva"] = a.PartitaIva, ["ragioneSociale"] = a.RagioneSociale, ["qualifica"] = a.Qualifica!.Nome,
            [CatalogoBuilder.ChiaveOrdineQualifica] = a.Qualifica!.Ordine,
            ["fatturato"] = a.Fatturato, ["sito"] = a.Sito, ["telefono"] = a.Telefono, ["citta"] = a.Citta,
            ["provincia"] = a.Provincia, ["regione"] = a.Regione, ["nazione"] = a.Nazione,
            ["paese"] = a.Paese, ["settore"] = a.Settore,
            ["linkedInAzienda"] = a.LinkedInAzienda, ["confidenza"] = a.Confidenza,
            ["fontePrincipale"] = a.FontePrincipale, ["note"] = a.Note, ["tipoAzienda"] = a.TipoAzienda?.ToString(),
        };
        // Fase 7: i campi nascosti al ruolo di chi legge non escono (core, custom, chiavi esterne, contatti).
        var livelli = await LivelliCampi.PerUtenteAsync(db, vis, ct);
        campi = campi.Where(x => livelli.Leggibile(LivelliCampi.Azienda,
            x.Key == CatalogoBuilder.ChiaveOrdineQualifica ? "qualifica" : x.Key)).ToDictionary(x => x.Key, x => x.Value);
        return new AziendaDettaglio(a.Id, a.CrmKey, a.Version, campi,
            EntityWriter.CustomComeDizionario(a.CustomFields).Where(x => livelli.Leggibile(LivelliCampi.Azienda, $"custom.{x.Key}"))
                .ToDictionary(x => x.Key, x => x.Value),
            a.ChiaviEsterne.Where(k => livelli.Leggibile(LivelliCampi.Azienda, $"chiave.{k.Tipo!.Codice}"))
                .OrderBy(k => k.Tipo!.Codice).Select(k => new ChiaveDto(k.Tipo!.Codice, k.Tipo.Nome, k.Valore)).ToList(),
            // Principale, poi i Ruoli cercati per priorità, poi gli altri; a parità per nome.
            a.Contatti.OrderByDescending(c => c.Principale).ThenBy(c => Priorita(c) ?? int.MaxValue).ThenBy(c => c.Nome).ThenBy(c => c.Cognome)
                .Select(c => SintesiVisibile(c, livelli) with { PrioritaRuolo = Priorita(c) }).ToList(),
            AuditDto.Da(a));
    }

    public static ContattoSintesi Sintesi(Contatto c) => new(c.Id, c.CrmKey, c.Nome, c.Cognome, c.Ruolo, c.Email, c.Telefono,
        c.LinkedIn, c.Principale, c.Attivo, c.EsitoVerificaEmail, c.StatoImpiego, c.Version, c.CategoriaRuolo, RuoloCercato: c.RuoloCercato);

    /// <summary>Sintesi di un contatto con i soli campi che il ruolo può leggere (fase 7, sicurezza di campo).</summary>
    private static ContattoSintesi SintesiVisibile(Contatto c, LivelliCampi livelli)
    {
        const string s = LivelliCampi.Contatto;
        var s2 = Sintesi(c);
        return s2 with
        {
            Ruolo = livelli.Leggibile(s, "ruolo") ? s2.Ruolo : null,
            Email = livelli.Leggibile(s, "email") ? s2.Email : null,
            Telefono = livelli.Leggibile(s, "telefono") ? s2.Telefono : null,
            LinkedIn = livelli.Leggibile(s, "linkedIn") ? s2.LinkedIn : null,
            EsitoVerificaEmail = livelli.Leggibile(s, "esitoVerificaEmail") ? s2.EsitoVerificaEmail : null,
            CategoriaRuolo = livelli.Leggibile(s, "categoriaRuolo") ? s2.CategoriaRuolo : null,
            RuoloCercato = livelli.Leggibile(s, "ruoloCercato") ? s2.RuoloCercato : null,
            StatoImpiego = livelli.Leggibile(s, "statoImpiego") ? s2.StatoImpiego : null,
            Principale = livelli.Leggibile(s, "principale") ? s2.Principale : null,
            Attivo = livelli.Leggibile(s, "attivo") ? s2.Attivo : null,
        };
    }

    public async Task<ContattoDettaglio?> DettaglioContattoAsync(int id, CancellationToken ct)
    {
        var c = await db.Contatti.AsNoTracking().Include(x => x.Azienda).ThenInclude(a => a!.Qualifica)
            .Include(x => x.Esperienze).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return null;
        var campi = new Dictionary<string, object?>
        {
            ["nome"] = c.Nome, ["cognome"] = c.Cognome, ["ruolo"] = c.Ruolo, ["email"] = c.Email, ["tipoEmail"] = c.TipoEmail,
            ["telefono"] = c.Telefono, ["linkedIn"] = c.LinkedIn, ["principale"] = c.Principale, ["attivo"] = c.Attivo,
            ["note"] = c.Note, ["esitoVerificaEmail"] = c.EsitoVerificaEmail, ["confidenzaEmail"] = c.ConfidenzaEmail,
            ["emailVerificataIl"] = c.EmailVerificataIl, ["linkedInProfileId"] = c.LinkedInProfileId,
            ["linkedInAgganciatoIl"] = c.LinkedInAgganciatoIl, ["linkedInHeadline"] = c.LinkedInHeadline,
            ["linkedInLocalita"] = c.LinkedInLocalita, ["profiloImportatoIl"] = c.ProfiloImportatoIl,
            ["statoImpiego"] = c.StatoImpiego, ["aziendaAttualeDichiarata"] = c.AziendaAttualeDichiarata,
            ["impiegoVerificatoIl"] = c.ImpiegoVerificatoIl, ["cancellazioneGdprIl"] = c.CancellazioneGdprIl,
        };
        var a = c.Azienda!;
        var livelli = await LivelliCampi.PerUtenteAsync(db, vis, ct);
        campi = campi.Where(x => livelli.Leggibile(LivelliCampi.Contatto, x.Key)).ToDictionary(x => x.Key, x => x.Value);
        var emailEscluse = livelli.Leggibile(LivelliCampi.Contatto, "email")
            ? (await db.Proposte.AsNoTracking()
                .Where(p => p.Entita == EntitaTipo.Contatto && p.EntitaId == c.Id && p.Campo == "email"
                    && p.Tipo == CampiSpeciali.TipoEsclusioneEmailManuale && p.Stato == StatoProposta.Rifiutata
                    && p.ValoreProposto != null)
                .OrderBy(p => p.Id).Select(p => p.ValoreProposto!).ToListAsync(ct)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()
            : [];
        var aziendaVisibile = new AziendaRif(a.Id, a.CrmKey, a.RagioneSociale,
            livelli.Leggibile(LivelliCampi.Azienda, "qualifica") ? a.Qualifica!.Nome : "",
            livelli.Leggibile(LivelliCampi.Azienda, "sito") ? a.Sito : null);
        return new ContattoDettaglio(c.Id, c.CrmKey, c.Version, aziendaVisibile,
            campi, EntityWriter.CustomComeDizionario(c.CustomFields).Where(x => livelli.Leggibile(LivelliCampi.Contatto, $"custom.{x.Key}"))
                .ToDictionary(x => x.Key, x => x.Value),
            c.Esperienze.OrderByDescending(e => e.Attuale).ThenByDescending(e => e.Inizio)
                .Select(e => new EsperienzaDto(e.Azienda, e.AziendaLinkedInUrl, e.Ruolo, e.Inizio, e.Fine, e.Attuale)).ToList(),
            emailEscluse,
            AuditDto.Da(c));
    }

    /// <summary>Registra l'esclusione dell'email con la relativa evidenza e rimuove il valore attivo dal contatto.</summary>
    public async Task EscludiEmailAsync(Contatto c, string utenteId, CancellationToken ct,
        string evidenze = "Esclusa manualmente dall'utente")
    {
        if (string.IsNullOrWhiteSpace(c.Email)) throw new ArgumentException("Il contatto non ha un'email da escludere");
        var email = c.Email;
        await db.Proposte
            .Where(p => p.Entita == EntitaTipo.Contatto && p.EntitaId == c.Id && p.Campo == "email" && p.Stato == StatoProposta.InAttesa)
            .ExecuteUpdateAsync(u => u.SetProperty(p => p.Stato, StatoProposta.Superata).SetProperty(p => p.DecisaIl, DateTime.UtcNow), ct);
        db.Proposte.Add(new Proposta
        {
            Entita = EntitaTipo.Contatto, EntitaId = c.Id, AziendaId = c.AziendaId,
            Tipo = CampiSpeciali.TipoEsclusioneEmailManuale, Campo = "email", ValoreAttuale = email,
            ValoreProposto = email, Confidenza = 0, Evidenze = evidenze,
            Stato = StatoProposta.Rifiutata, CreataIl = DateTime.UtcNow, DecisaIl = DateTime.UtcNow, DecisaDa = utenteId,
        });
        c.Email = null;
        c.TipoEmail = null;
        c.EsitoVerificaEmail = null;
        c.ConfidenzaEmail = null;
        c.EmailVerificataIl = null;
    }

    /// <summary>Applica i campi all'Azienda (core, custom, chiave.*) e verifica l'unicità di P.IVA e chiavi esterne.</summary>
    public async Task ApplicaAziendaAsync(Azienda a, Dictionary<string, string?> campi, Riferimenti rif, CancellationToken ct,
        bool creaQualifica = false)
    {
        var err = new ErroriValidazione();
        await VerificaPermessiAsync(LivelliCampi.Azienda, campi, k => a.Id == 0 ? null : EntityWriter.LeggiAzienda(a, k, rif), err, ct);
        if (a.Id == 0) await defaults.ApplicaAziendaAsync(a, rif, err, ct);
        if (a.Id == 0) GeneraAutoNumeri(a, EntitaTipo.Azienda, rif, err);
        foreach (var (k, v) in campi)
        {
            // In creazione un valore vuoto equivale a campo non specificato: il default già applicato resta attivo.
            if (a.Id == 0 && string.IsNullOrWhiteSpace(v)) continue;
            if (k.StartsWith("chiave.")) EntityWriter.ImpostaChiaveEsterna(a, k[7..], v, rif, err);
            else EntityWriter.ImpostaAzienda(a, k, v, rif, err, creaQualifica, db);
        }
        if (a.QualificaId == 0 && a.Qualifica is null)
            EntityWriter.ImpostaAzienda(a, "qualifica", null, rif, err);
        if (string.IsNullOrWhiteSpace(a.RagioneSociale) && !err.ContainsKey("ragioneSociale"))
            err.Add("ragioneSociale", "La ragione sociale è obbligatoria");
        await VerificaUnicitaAziendaAsync(a, err, ct);
        await regole.VerificaAziendaAsync(a, rif, err, ct);
        if (err.Count > 0) throw new ValidazioneException(err);
    }

    /// <summary>
    /// Fase 7, sicurezza di campo: un campo nascosto o in sola lettura per il ruolo di chi scrive non cambia. Un valore
    /// uguale a quello attuale non è una modifica e passa. Il controllo è sul valore, non sulla presenza della chiave.
    /// </summary>
    private async Task VerificaPermessiAsync(string scope, Dictionary<string, string?> campi, Func<string, string?> attuale,
        ErroriValidazione err, CancellationToken ct)
    {
        var livelli = await LivelliCampi.PerUtenteAsync(db, vis, ct);
        foreach (var (k, v) in campi)
        {
            if (livelli.Modificabile(scope, k)) continue;
            if (string.Equals((attuale(k) ?? "").Trim(), (v ?? "").Trim(), StringComparison.Ordinal)) continue;
            if (livelli.RifiutoScrittura(scope, k, k) is { } rifiuto) err.Add(k, rifiuto);
        }
    }

    public Task VerificaUnicitaAziendaAsync(Azienda a, ErroriValidazione err, CancellationToken ct) =>
        ConflittiUnicita.VerificaAziendaAsync(db, a, err, ct);

    public async Task ApplicaContattoAsync(Contatto c, Dictionary<string, string?> campi, Riferimenti rif, CancellationToken ct)
    {
        var err = new ErroriValidazione();
        await VerificaPermessiAsync(LivelliCampi.Contatto, campi, k => c.Id == 0 ? null : EntityWriter.LeggiContatto(c, k), err, ct);
        if (c.Id == 0) await defaults.ApplicaContattoAsync(c, rif, err, ct);
        if (c.Id == 0) GeneraAutoNumeri(c, EntitaTipo.Contatto, rif, err);
        foreach (var (k, v) in campi.Where(x => x.Key != "principale"))
        {
            // In creazione un valore vuoto equivale a campo non specificato: il default già applicato resta attivo.
            if (c.Id == 0 && string.IsNullOrWhiteSpace(v)) continue;
            EntityWriter.ImpostaContatto(c, k, v, rif, err);
        }
        if (string.IsNullOrWhiteSpace(c.Nome) && !err.ContainsKey("nome") && !err.ContainsKey("nomeCompleto"))
            err.Add("nome", "Il nome è obbligatorio");
        await VerificaUnicitaContattoAsync(c, err, ct);
        await regole.VerificaContattoAsync(c, err, ct);
        if (err.Count > 0) throw new ValidazioneException(err);
    }

    public Task VerificaUnicitaContattoAsync(Contatto c, ErroriValidazione err, CancellationToken ct) =>
        ConflittiUnicita.VerificaContattoAsync(db, c, err, ct);

    private static void GeneraAutoNumeri(object entity, EntitaTipo entita, Riferimenti rif, ErroriValidazione err)
    {
        foreach (var (key, field) in rif.Campi.Where(x => x.Key.Item1 == entita && x.Value.Tipo == TipoCampo.AutoNumero))
        {
            var numero = field.ProssimoAutoNumero ?? 1;
            field.ProssimoAutoNumero = numero + 1;
            var formato = string.IsNullOrWhiteSpace(field.FormatoAutoNumero) ? "{0}" : field.FormatoAutoNumero;
            var valore = string.Format(System.Globalization.CultureInfo.InvariantCulture, formato, numero);
            if (entity is Azienda azienda) EntityWriter.ImpostaAutoNumero(azienda, key.Item2, valore);
            else if (entity is Contatto contatto) EntityWriter.ImpostaAutoNumero(contatto, key.Item2, valore);
        }
    }

    /// <summary>Identifica il miglior candidato a essere Contatto Principale per un'Azienda, usando un sistema di punteggio.
    /// Se il punteggio massimo non supera la soglia, cade sul primo contatto inserito. Restituisce l'Id del contato,
    /// o null se l'azienda non ha contatti.</summary>
    public async Task<int?> IdentificaPrincipaleAsync(int aziendaId, CancellationToken ct)
    {
        var contatti = await db.Contatti
            .Where(c => c.AziendaId == aziendaId)
            .OrderBy(c => c.CreatedAt)
            .ToListAsync(ct);
        if (contatti.Count == 0) return null;

        // Se c'è già un principale, non intervengo.
        var attuale = contatti.FirstOrDefault(c => c.Principale);
        if (attuale is not null) return attuale.Id;

        // Ordine dei Ruoli cercati per calcolare la priorità.
        var ordine = (await Arricchimento.RuoliCercati.InOrdineAsync(db, ct)).ToList();

        var miglioreContatto = (Contatto?)null;
        var miglioreScore = 0;
        const int soglia = 3; // punteggio minimo per essere eletto

        foreach (var c in contatti)
        {
            var punteggio = 0;

            // LinkedIn agganciato: segnale forte
            if (c.LinkedInAgganciatoIl is not null) punteggio += 2;

            // Impiego confermato al LinkedIn: segnale fortissimo
            if (c.StatoImpiego == StatiImpiego.Confermato) punteggio += 2;

            // Contatto attivo: segnale positivo
            if (c.Attivo) punteggio += 1;

            // Categoria ruolo e priorità: segnale buono
            if (c.RuoloCercato is { } cat)
            {
                var idx = ordine.IndexOf(cat);
                if (idx >= 0)
                {
                    var p = idx + 1;
                    punteggio += 4 - p; // priorità 1 = 3 punti, 2 = 2, 3 = 1
                }
            }

            if (punteggio > miglioreScore)
            {
                miglioreContatto = c;
                miglioreScore = punteggio;
            }
        }

        // Se nessuno supera la soglia, cade sul primo contatto inserito.
        var candidato = miglioreScore >= soglia ? miglioreContatto : contatti[0];
        return candidato?.Id;
    }

    /// <summary>Rende principale un Contatto, togliendo il flag agli altri della stessa Azienda (due salvataggi, una transazione).</summary>
    public async Task ImpostaPrincipaleAsync(Contatto c, CancellationToken ct)
    {
        var altri = await db.Contatti.Where(x => x.AziendaId == c.AziendaId && x.Principale && x.Id != c.Id).ToListAsync(ct);
        await using var tx = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        if (altri.Count > 0)
        {
            foreach (var x in altri) x.Principale = false;
            await db.SaveChangesAsync(ct);
        }
        c.Principale = true;
        await db.SaveChangesAsync(ct);
        // Una scelta (a mano o da proposta accettata) chiude le proposte aperte di altri principali per l'Azienda:
        // accettarle dopo annullerebbe questa scelta.
        await db.Proposte.Where(p => p.Entita == EntitaTipo.Contatto && p.AziendaId == c.AziendaId && p.Campo == "principale"
                && p.EntitaId != c.Id && p.Stato == StatoProposta.InAttesa)
            .ExecuteUpdateAsync(u => u.SetProperty(p => p.Stato, StatoProposta.Superata).SetProperty(p => p.DecisaIl, DateTime.UtcNow), ct);
        if (tx is not null) await tx.CommitAsync(ct);
    }

    /// <summary>
    /// Cancellazione su richiesta dell'interessato (eccezione GDPR). Si tolgono solo i dati personali di
    /// contatto (email, telefono e ciò che ne deriva). Il record resta nel CRM con la data della cancellazione: così si
    /// sa che la persona non va ricontattata. Lo storico conserva l'evento e oscura i valori precedenti di quei campi.
    /// </summary>
    public async Task CancellaGdprAsync(Contatto c, CancellationToken ct)
    {
        const string oscurato = "[cancellato su richiesta]";
        var ora = DateTime.UtcNow;
        var audit = db.Audit;
        await using var tx = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        c.Email = null; c.Telefono = null; c.TipoEmail = null;
        c.EsitoVerificaEmail = null; c.ConfidenzaEmail = null; c.EmailVerificataIl = null;
        c.CancellazioneGdprIl = ora;
        db.Storico.Add(new StoricoModifica
        {
            Entita = nameof(Contatto), EntitaId = c.Id, AziendaId = c.AziendaId,
            Operazione = Operazione.Evento, Livello = Livelli.Info, Campo = "cancellazioneGdpr", ValoreNuovo = "cancellazione su richiesta",
            UtenteId = audit.UtenteId, Data = ora, Origine = audit.Origine, OrigineId = audit.OrigineId,
        });
        await db.SaveChangesAsync(ct);
        // Le risposte LinkedIn in cache del suo profilo: non servono più e sono dati personali.
        await CacheLinkedInDb.DimenticaProfiliAsync(db, [c.LinkedIn], ct);
        // Le proposte ancora in attesa su email o telefono riporterebbero i dati cancellati: si chiudono.
        var campiProposte = EntityWriter.CampiPersonaliContatto;
        await db.Proposte
            .Where(p => p.Entita == EntitaTipo.Contatto && p.EntitaId == c.Id && p.Stato == StatoProposta.InAttesa && campiProposte.Contains(p.Campo))
            .ExecuteUpdateAsync(u => u.SetProperty(p => p.Stato, StatoProposta.Superata).SetProperty(p => p.DecisaIl, ora), ct);
        await db.Proposte
            .Where(p => p.Entita == EntitaTipo.Contatto && p.EntitaId == c.Id && p.Tipo == CampiSpeciali.TipoEsclusioneEmailManuale)
            .ExecuteDeleteAsync(ct);
        await db.Storico
            .Where(s => s.Entita == nameof(Contatto) && s.EntitaId == c.Id && s.Operazione != Operazione.Evento && CampiPersonaliContatto.Contains(s.Campo))
            .ExecuteUpdateAsync(u => u
                .SetProperty(s => s.ValoreVecchio, s => s.ValoreVecchio == null ? null : oscurato)
                .SetProperty(s => s.ValoreNuovo, s => s.ValoreNuovo == null ? null : oscurato), ct);
        if (tx is not null) await tx.CommitAsync(ct);
    }

    /// <summary>Campi del Contatto che identificano la persona per contatto: sono oscurati nello storico alla cancellazione.
    /// Nello storico il nome è quello della proprietà C# (vedi Audit.NomeCampo).</summary>
    private static readonly string[] CampiPersonaliContatto = [nameof(Contatto.Email), nameof(Contatto.Telefono), nameof(Contatto.TipoEmail),
        nameof(Contatto.EsitoVerificaEmail), nameof(Contatto.ConfidenzaEmail)];
}
