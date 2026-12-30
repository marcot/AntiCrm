using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.BlackList;

/// <summary>Esito di una modifica a una voce dell'elenco: la voce aggiornata e i campi che sono cambiati.</summary>
public sealed record EsitoModificaVoce(VoceBlackList Voce, IReadOnlyList<string> Cambi);

/// <summary>Gestione compatibile delle esclusioni business e proiezione delle opposizioni GDPR.</summary>
public sealed class BlackListService(AppDbContext db, ChiaveBlackList hasher)
{
    /// <summary>Aggiunge esclusivamente un'esclusione business. Non sovrascrive mai un opt-out o una proiezione GDPR.</summary>
    public async Task<VoceBlackList> AggiungiAsync(LivelloBlackList livello, string valore, MotivoBlackList motivo, OrigineBlackList origine,
        string? note = null, int? contattoId = null, int? aziendaId = null, int? richiestaId = null, bool sovrascriviOptOut = false,
        string? nome = null, CancellationToken ct = default)
    {
        if (motivo == MotivoBlackList.OptOut)
            throw new ArgumentException("L'opposizione dell'interessato appartiene al registro Consensi e alla proiezione GDPR");
        var chiave = ChiaveBlackList.Normalizza(livello, valore)
            ?? throw new ArgumentException("Chiave non valida per la lista di esclusione");
        var hash = hasher.Hash(livello, chiave);
        nome = Pulisci(nome) ?? await NomeDelRecordAsync(contattoId, aziendaId, ct);
        var esistente = await db.BlackList.FirstOrDefaultAsync(x => x.Livello == livello
            && x.TipoLista == TipoListaEsclusione.Business && x.ValoreHash == hash && x.RimossaIl == null, ct);
        if (esistente is not null)
        {
            esistente.ContattoId ??= contattoId;
            esistente.AziendaId ??= aziendaId;
            esistente.Nome ??= nome;
            await db.SaveChangesAsync(ct);
            return esistente;
        }
        var voce = new VoceBlackList
        {
            Livello = livello, TipoLista = TipoListaEsclusione.Business, ValoreHash = hash, Valore = chiave,
            Nome = nome, Motivo = motivo, Note = Pulisci(note), Origine = origine, ContattoId = contattoId,
            AziendaId = aziendaId, RichiestaInteressatoId = richiestaId,
        };
        db.BlackList.Add(voce);
        try
        {
            await db.SaveChangesAsync(ct);
            return voce;
        }
        catch (DbUpdateException)
        {
            // L'indice unico è l'arbitro dell'upsert: due richieste simultanee possono arrivare
            // entrambe dopo il controllo precedente, ma una sola inserisce la voce.
            db.Entry(voce).State = EntityState.Detached;
            return await db.BlackList.FirstAsync(x => x.Livello == livello
                && x.TipoLista == TipoListaEsclusione.Business && x.ValoreHash == hash && x.RimossaIl == null, ct);
        }
    }

    /// <summary>
    /// Registra una revoca/opposizione come proiezione HMAC. La chiave in chiaro non viene persistita e la proiezione
    /// scade dopo tre anni di calendario. Il registro Consensi resta la fonte giuridica immutabile.
    /// </summary>
    public async Task<VoceBlackList?> AggiungiOptOutAsync(string? email, OrigineBlackList origine, int? richiestaId = null, CancellationToken ct = default)
    {
        var normalizzata = KeyNormalizer.Email(email);
        if (normalizzata is null) return null;
        var contattoId = await db.Contatti.AsNoTracking().Where(x => x.Email == normalizzata)
            .Select(x => (int?)x.Id).FirstOrDefaultAsync(ct);
        // Senza una finalità esplicita la richiesta è una opposizione generale. Non usare
        // l'ultimo consenso globale: potrebbe appartenere a una finalità diversa.
        await ProiettaGdprAsync(LivelloBlackList.Contatto, normalizzata, origine, null,
            contattoId, null, richiestaId, ct);
        // La firma resta per compatibilità con i chiamanti storici; le nuove righe non sono VoceBlackList.
        return null;
    }

    /// <summary>Motivo business attivo per l'email; le proiezioni GDPR non sono esposte come motivo business.</summary>
    public async Task<string?> MotivoBusinessAsync(string? email, CancellationToken ct = default)
    {
        var normalizzata = KeyNormalizer.Email(email);
        if (normalizzata is null) return null;
        var hash = hasher.Hash(LivelloBlackList.Contatto, normalizzata);
        var motivo = await db.BlackList.AsNoTracking()
            .Where(x => x.RimossaIl == null && x.TipoLista == TipoListaEsclusione.Business
                && x.Livello == LivelloBlackList.Contatto && x.ValoreHash == hash)
            .Select(x => (MotivoBlackList?)x.Motivo).FirstOrDefaultAsync(ct);
        return motivo is null ? null : ContattabilitaService.EtichettaMotivo(motivo.Value);
    }

    /// <summary>Rimozione logica di una voce business. Non tocca mai le proiezioni GDPR.</summary>
    public async Task RimuoviAsync(int id, string motivo, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(motivo)) throw new ArgumentException("Il motivo della rimozione è obbligatorio");
        var voce = await db.BlackList.FirstOrDefaultAsync(x => x.Id == id && x.RimossaIl == null, ct)
            ?? throw new KeyNotFoundException("Voce non trovata");
        voce.RimossaIl = DateTime.UtcNow;
        voce.RimossaDa = db.Audit.UtenteId;
        voce.MotivoRimozione = motivo.Trim();
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Modifica una voce business attiva: motivo, note e, se serve, livello e chiave. La chiave si corregge
    /// ricalcolando l'hash business e risolvendo di nuovo i collegamenti sui record esistenti; provenienza e data
    /// di creazione restano della voce originale, e la modifica finisce nel log di sistema. Le voci rimosse non si
    /// modificano: la rimozione è storia.
    /// </summary>
    public async Task<EsitoModificaVoce> ModificaAsync(int id, LivelloBlackList? livello, string? valore,
        MotivoBlackList? motivo, string? note, string? nome = null, CancellationToken ct = default)
    {
        if (motivo == MotivoBlackList.OptOut)
            throw new ArgumentException("L'opposizione dell'interessato appartiene al registro Consensi e alla proiezione GDPR");
        var voce = await db.BlackList.FirstOrDefaultAsync(x => x.Id == id && x.TipoLista == TipoListaEsclusione.Business, ct)
            ?? throw new KeyNotFoundException("Voce non trovata");
        if (voce.RimossaIl is not null)
            throw new ArgumentException("La voce è rimossa: non si modifica, si aggiunge di nuovo");
        var cambi = new List<string>();
        if (motivo is { } nuovoMotivo && nuovoMotivo != voce.Motivo)
        {
            cambi.Add($"motivo {voce.Motivo} → {nuovoMotivo}");
            voce.Motivo = nuovoMotivo;
        }
        if (note is not null)
        {
            var nuovaNota = Pulisci(note);
            if (nuovaNota != voce.Note)
            {
                cambi.Add(nuovaNota is null ? "note svuotate" : voce.Note is null ? "note aggiunte" : "note aggiornate");
                voce.Note = nuovaNota;
            }
        }
        if (nome is not null)
        {
            var nuovoNome = Pulisci(nome);
            if (nuovoNome != voce.Nome)
            {
                cambi.Add(nuovoNome is null ? "nome svuotato" : voce.Nome is null ? "nome aggiunto" : "nome aggiornato");
                voce.Nome = nuovoNome;
            }
        }
        if (livello is not null || !string.IsNullOrWhiteSpace(valore))
            await CambiaChiaveAsync(voce, livello, valore, cambi, ct);
        if (cambi.Count > 0) await db.SaveChangesAsync(ct);
        return new EsitoModificaVoce(voce, cambi);
    }

    /// <summary>Corregge livello e chiave di una voce attiva, senza mai sovrapporre due esclusioni attive.</summary>
    private async Task CambiaChiaveAsync(VoceBlackList voce, LivelloBlackList? livello, string? valore, List<string> cambi, CancellationToken ct)
    {
        var nuovoLivello = livello ?? voce.Livello;
        if (livello is not null && livello != voce.Livello && string.IsNullOrWhiteSpace(valore))
            throw new ArgumentException("Per cambiare livello serve la nuova chiave (email o Partita IVA)");
        var nuovaChiave = ChiaveBlackList.Normalizza(nuovoLivello, valore ?? voce.Valore ?? "")
            ?? throw new ArgumentException("Chiave non valida per la lista di esclusione");
        if (nuovoLivello == voce.Livello && nuovaChiave == voce.Valore) return;
        var nuovoHash = hasher.Hash(nuovoLivello, nuovaChiave);
        var sovrapposta = await db.BlackList.AsNoTracking().AnyAsync(x => x.Id != voce.Id && x.Livello == nuovoLivello
            && x.TipoLista == TipoListaEsclusione.Business && x.ValoreHash == nuovoHash && x.RimossaIl == null, ct);
        if (sovrapposta)
            throw new InvalidOperationException("Un'altra voce attiva copre già questa chiave: correggi quella, oppure rimuovila prima");
        cambi.Add(nuovoLivello == voce.Livello ? $"chiave {voce.Valore} → {nuovaChiave}" : $"livello e chiave {voce.Livello} {voce.Valore} → {nuovoLivello} {nuovaChiave}");
        voce.Livello = nuovoLivello;
        voce.Valore = nuovaChiave;
        voce.ValoreHash = nuovoHash;
        // I collegamenti seguono la chiave: si risolvono di nuovo sui record esistenti, o si azzerano se non ci sono.
        if (nuovoLivello == LivelloBlackList.Contatto)
        {
            var contatto = await db.Contatti.AsNoTracking().Where(x => x.Email != null && x.Email.ToLower() == nuovaChiave)
                .Select(x => new { x.Id, x.AziendaId }).FirstOrDefaultAsync(ct);
            voce.ContattoId = contatto?.Id;
            voce.AziendaId = contatto?.AziendaId;
        }
        else
        {
            voce.ContattoId = null;
            var aziende = await db.Aziende.AsNoTracking().Where(x => x.PartitaIva != null)
                .Select(x => new { x.Id, x.PartitaIva }).ToListAsync(ct);
            voce.AziendaId = aziende.FirstOrDefault(x => KeyNormalizer.PartitaIva(x.PartitaIva) == nuovaChiave)?.Id;
        }
    }

    /// <summary>Compatibilità della vecchia API: rimuove solo una proiezione compatibile e verificata.</summary>
    public async Task RimuoviOptOutPerNuovoConsensoAsync(string? email, CancellationToken ct = default)
    {
        var normalizzata = KeyNormalizer.Email(email);
        if (normalizzata is null) return;
        var consenso = await db.Consensi
            .Where(x => x.EmailNormalizzata == normalizzata && x.Concesso && x.RevocatoIl == null
                && x.VerificatoIl != null && x.AnonimizzatoIl == null)
            .OrderByDescending(x => x.VerificatoIl).ThenByDescending(x => x.Id).FirstOrDefaultAsync(ct);
        if (consenso is not null) await RimuoviProiezioneGdprCompatibileAsync(consenso, ct);
    }

    /// <summary>Un consenso positivo verificato supera esclusivamente la proiezione della stessa finalità.</summary>
    public async Task RimuoviProiezioneGdprCompatibileAsync(Consenso consenso, CancellationToken ct = default)
    {
        if (!consenso.Concesso || consenso.VerificatoIl is null || string.IsNullOrWhiteSpace(consenso.EmailNormalizzata)) return;
        var hash = hasher.HashGdpr(LivelloBlackList.Contatto, consenso.EmailNormalizzata);
        var proiezione = await db.EsclusioniGdpr.FirstOrDefaultAsync(x => x.RimossaIl == null
            && x.Livello == LivelloBlackList.Contatto && x.ValoreHash == hash
            && x.FinalitaTrattamentoId == consenso.FinalitaTrattamentoId
            && x.Origine != OrigineBlackList.CancellazioneGdpr && x.ScadeIl > DateTime.UtcNow, ct);
        if (proiezione is null) return;
        proiezione.RimossaIl = DateTime.UtcNow;
        proiezione.RimossaDa = "nuovo consenso verificato";
        proiezione.MotivoRimozione = "Consenso verificato per la stessa finalità";
        await db.SaveChangesAsync(ct);
    }

    public async Task ProiettaGdprAsync(LivelloBlackList livello, string valore, OrigineBlackList origine,
        Consenso? consenso = null, int? contattoId = null, int? aziendaId = null, int? richiestaId = null,
        CancellationToken ct = default)
    {
        var chiave = ChiaveBlackList.Normalizza(livello, valore)
            ?? throw new ArgumentException("Chiave non valida per la proiezione GDPR");
        if (livello == LivelloBlackList.Contatto && contattoId is null)
            contattoId = await db.Contatti.AsNoTracking().Where(x => x.Email == chiave).Select(x => (int?)x.Id).FirstOrDefaultAsync(ct);
        if (livello == LivelloBlackList.Azienda && aziendaId is null)
            aziendaId = await db.Aziende.AsNoTracking().Where(x => x.PartitaIva == chiave).Select(x => (int?)x.Id).FirstOrDefaultAsync(ct);
        // Una cancellazione GDPR non lascia istantanee del cestino con i dati della persona.
        if (livello == LivelloBlackList.Contatto && origine == OrigineBlackList.CancellazioneGdpr)
            await Cestino.CestinoRecordService.DimenticaEmailAsync(db, chiave, contattoId, ct);
        var ora = consenso?.RegistratoIl ?? DateTime.UtcNow;
        var finalitaId = consenso?.FinalitaTrattamentoId;
        var hash = hasher.HashGdpr(livello, chiave);
        var proiezione = await db.EsclusioniGdpr.FirstOrDefaultAsync(x => x.RimossaIl == null
            && x.Livello == livello && x.ValoreHash == hash && x.FinalitaTrattamentoId == finalitaId, ct);
        if (proiezione is null)
        {
            proiezione = new EsclusioneGdpr
            {
                Livello = livello, ValoreHash = hash, ContattoId = contattoId, AziendaId = aziendaId,
                ConsensoId = consenso?.Id, FinalitaTrattamentoId = finalitaId, Origine = origine,
                RichiestaInteressatoId = richiestaId, GenerataIl = ora, ScadeIl = ora.AddYears(3),
            };
            db.EsclusioniGdpr.Add(proiezione);
        }
        else
        {
            // Una nuova opposizione rinnova la proiezione senza creare duplicati attivi.
            proiezione.ScadeIl = ora.AddYears(3);
            proiezione.GenerataIl = ora;
            proiezione.ConsensoId = consenso?.Id ?? proiezione.ConsensoId;
            proiezione.RichiestaInteressatoId = richiestaId ?? proiezione.RichiestaInteressatoId;
            // Una cancellazione è una barriera più forte: una successiva opposizione non la degrada.
            if (proiezione.Origine != OrigineBlackList.CancellazioneGdpr || origine == OrigineBlackList.CancellazioneGdpr)
                proiezione.Origine = origine;
            proiezione.ContattoId ??= contattoId;
            proiezione.AziendaId ??= aziendaId;
        }
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Un altro writer può aver creato la stessa proiezione fra SELECT e INSERT.
            // Ricaricarla rende l'operazione un upsert idempotente; l'indice separato per
            // finalità nulla/non nulla impedisce duplicati anche su SQLite.
            if (proiezione.Id == 0) db.Entry(proiezione).State = EntityState.Detached;
            var concorrente = await db.EsclusioniGdpr.FirstOrDefaultAsync(x => x.RimossaIl == null
                && x.Livello == livello && x.ValoreHash == hash && x.FinalitaTrattamentoId == finalitaId, ct);
            if (concorrente is null) throw;
            concorrente.GenerataIl = ora;
            concorrente.ScadeIl = ora.AddYears(3);
            await db.SaveChangesAsync(ct);
        }
    }

    /// <summary>Nome del record collegato alla voce (ragione sociale o nome e cognome), se esiste.</summary>
    private async Task<string?> NomeDelRecordAsync(int? contattoId, int? aziendaId, CancellationToken ct)
    {
        if (aziendaId is { } a)
            return Pulisci(await db.Aziende.AsNoTracking().Where(x => x.Id == a).Select(x => x.RagioneSociale).FirstOrDefaultAsync(ct));
        if (contattoId is { } c)
        {
            var persona = await db.Contatti.AsNoTracking().Where(x => x.Id == c).Select(x => new { x.Nome, x.Cognome }).FirstOrDefaultAsync(ct);
            return persona is null ? null : Pulisci($"{persona.Nome} {persona.Cognome}");
        }
        return null;
    }

    private static string? Pulisci(string? valore) => string.IsNullOrWhiteSpace(valore) ? null : valore.Trim();
}
