using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Features.Sicurezza;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.BlackList;
using AntiCrm.Api.Features.Entita;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Import;

public sealed record MappingColonna(int Colonna, string Target);

/// <summary>
/// Campo calcolato creato dalla fase di mapping: la colonna del foglio contiene una formula Excel,
/// che diventa l'espressione del campo. Non importa valori: crea (o aggiorna) la definizione.
/// </summary>
public sealed record CampoDaCreare(int Colonna, EntitaTipo Entita, string Chiave, string Etichetta,
    TipoCampoCalcolato Tipo, string Espressione, bool VisibileInLista = false);

/// <summary>Sostituzione di valori di una colonna (es. "NO" → "Non contattabile"). AltriVuoti: i valori non in mappa diventano vuoti.</summary>
public sealed record Trasformazione(int Colonna, Dictionary<string, string?> Mappa, bool AltriVuoti);

public sealed record ImportConfig(
    string FileId,
    string NomeFile,
    string? Foglio,
    List<MappingColonna> Mapping,
    List<Trasformazione>? Trasformazioni,
    string Chiave,
    ModalitaImport Modalita,
    bool SvuotaCelleVuote,
    bool CreaQualifiche,
    /// <summary>Campi calcolati da creare dalle colonne con formula (non importano valori).</summary>
    List<CampoDaCreare>? Calcolati = null,
    /// <summary>Per colonna: true svuota il campo con una cella vuota, false lo lascia invariato. Senza voce vale SvuotaCelleVuote.</summary>
    Dictionary<int, bool>? SvuotaVuotiPerColonna = null,
    /// <summary>Per colonna: true sovrascrive un valore già presente, false lo lascia invariato. Senza voce sovrascrive.</summary>
    Dictionary<int, bool>? SovrascriviSeValorizzatoPerColonna = null);

public sealed record Differenza(string Campo, string? Vecchio, string? Nuovo);

public sealed record EsitoRigaImport(int NumeroRiga, string? Chiave, EsitoRiga Esito, string? Messaggio, List<Differenza> Differenze,
    Azienda? Azienda, Contatto? Contatto)
{
    /// <summary>Record già a database citato da un conflitto di P.IVA, chiave esterna o email: il report ne offre il link.</summary>
    public RecordInConflitto? Conflitto { get; init; }
}

public sealed class RisultatoImport
{
    public List<EsitoRigaImport> Righe { get; } = [];
    public int Conta(EsitoRiga e) => Righe.Count(r => r.Esito == e);
}

/// <summary>
/// Applica le righe di un file ad Aziende e Contatti. Lavora sempre su entità tracciate:
/// nel dry-run il contesto viene scartato senza salvare, nel commit viene salvato in un'unica transazione.
/// </summary>
public sealed class ImportEngine(AppDbContext db, IVisibilitaContext vis, ChiaveBlackList hasher)
{
    private static readonly HashSet<string> CampiBloccanti = ["ragioneSociale", "partitaIva", "qualifica"];

    /// <summary>
    /// Fase 7, sicurezza di campo: una colonna mappata su un campo nascosto o in sola lettura per il ruolo di chi importa
    /// è un errore di validazione, non una riga scartata a metà import.
    /// </summary>
    public static async Task<string?> ValidaPermessiAsync(AppDbContext db, IVisibilitaContext vis, ImportConfig cfg, CancellationToken ct)
    {
        var livelli = await LivelliCampi.PerUtenteAsync(db, vis, ct);
        foreach (var m in cfg.Mapping)
        {
            string? scope = m.Target.StartsWith("azienda.", StringComparison.Ordinal) ? LivelliCampi.Azienda
                : m.Target.StartsWith("contatto.", StringComparison.Ordinal) ? LivelliCampi.Contatto : null;
            if (scope is null) continue;
            var chiave = m.Target[(scope.Length + 1)..];
            if (livelli.RifiutoScrittura(scope, chiave, chiave) is { } rifiuto) return $"Colonna {m.Colonna + 1}: {rifiuto}";
        }
        return null;
    }

    public static string? ValidaConfig(ImportConfig cfg, Riferimenti rif)
    {
        if (cfg.Mapping.Count == 0) return "Nessuna colonna associata";
        if (cfg.Chiave is not ("crmKey" or "partitaIva") && !(cfg.Chiave.StartsWith("chiave.") && rif.Tipi.ContainsKey(cfg.Chiave[7..])))
            return $"Chiave di corrispondenza non valida: {cfg.Chiave}";
        var targetChiave = cfg.Chiave == "crmKey" ? "azienda.crmKey" : $"azienda.{cfg.Chiave}";
        if (cfg.Mapping.All(m => m.Target != targetChiave))
            return "La colonna della chiave di corrispondenza non è associata";
        foreach (var m in cfg.Mapping)
        {
            if (string.IsNullOrEmpty(m.Target)) return $"Colonna {m.Colonna + 1} senza destinazione: rimuovila dalla mappatura";
            var ok = m.Target switch
            {
                "azienda.crmKey" or "contatto.crmKey" => true,
                _ when m.Target.StartsWith("azienda.custom.") => rif.Campi.ContainsKey((EntitaTipo.Azienda, m.Target[15..])),
                _ when m.Target.StartsWith("contatto.custom.") => rif.Campi.ContainsKey((EntitaTipo.Contatto, m.Target[16..])),
                _ when m.Target.StartsWith("azienda.chiave.") => rif.Tipi.ContainsKey(m.Target[15..]),
                _ when m.Target.StartsWith("azienda.") => EntityWriter.CampiAzienda.Contains(m.Target[8..]),
                _ when m.Target.StartsWith("contatto.") => EntityWriter.CampiContatto.Contains(m.Target[9..]) && m.Target != "contatto.principale",
                _ => false,
            };
            if (!ok) return $"Destinazione non valida: {m.Target}";
        }
        return null;
    }

    // Hash della lista di esclusione, letti una volta per esecuzione: il controllo per riga avviene in memoria.
    // Stessi filtri delle query per riga che sostituiscono: RimossaIl null; per la lista GDPR ScadeIl nullo o futuro.
    private HashSet<string> _hashBlackList = [];
    private HashSet<(LivelloBlackList Livello, string Hash)> _hashEsclusioniGdpr = [];

    // Voci business di Azienda senza nome: se il file ne cita una, se ne impara la ragione sociale (la salva solo l'applicazione
    // dell'import, che chiama SaveChanges; l'analisi scarta il contesto). Così la ricerca la ritrova anche per nome.
    private Dictionary<string, VoceBlackList> _vociAziendaSenzaNome = [];

    private async Task CaricaBlackListAsync(CancellationToken ct)
    {
        _vociAziendaSenzaNome = (await db.BlackList.Where(x => x.RimossaIl == null && x.TipoLista == TipoListaEsclusione.Business
                && x.Livello == LivelloBlackList.Azienda && x.Nome == null).ToListAsync(ct))
            .GroupBy(x => x.ValoreHash).ToDictionary(g => g.Key, g => g.First());
        var now = DateTime.UtcNow;
        // Gli hash business e GDPR hanno HMAC con prefisso diverso: possono stare nello stesso insieme senza collidere.
        // La lista GDPR di BlackList è confrontata con l'hash business, come faceva la query precedente (vedi InBlackList).
        _hashBlackList = (await db.BlackList.Where(x => x.RimossaIl == null &&
                (x.TipoLista == TipoListaEsclusione.Business
                    || (x.TipoLista == TipoListaEsclusione.Gdpr && (x.ScadeIl == null || x.ScadeIl > now))))
            .Select(x => x.ValoreHash).ToListAsync(ct)).ToHashSet();
        _hashEsclusioniGdpr = (await db.EsclusioniGdpr.Where(x => x.RimossaIl == null && x.ScadeIl > now)
            .Select(x => new { x.Livello, x.ValoreHash }).ToListAsync(ct))
            .Select(x => (x.Livello, x.ValoreHash)).ToHashSet();
    }

    private bool InBlackList(LivelloBlackList livello, string chiaveNormalizzata)
    {
        var businessHash = hasher.Hash(livello, chiaveNormalizzata);
        // Come la query precedente: la lista GDPR di BlackList usa l'hash business, non quello GDPR (legacy: hash business, vedi migrazione 20261014144613; non corretto qui).
        if (_hashBlackList.Contains(businessHash)) return true;
        var gdprHash = hasher.HashGdpr(livello, chiaveNormalizzata);
        return _hashEsclusioniGdpr.Contains((livello, gdprHash));
    }

    public async Task<RisultatoImport> EseguiAsync(ImportConfig cfg, Tabella tab, Riferimenti rif,
        DefaultCampiService defaults, RegoleValidazioneService regole, CancellationToken ct)
    {
        await CaricaBlackListAsync(ct);
        // Regole e catalogo di Azienda letti una volta: il catalogo non cambia durante l'import (vedi SnapshotRegole).
        var snapshotAziende = await regole.CreaSnapshotAsync(EntitaTipo.Azienda, ct);
        var aziende = await db.Aziende.Include(a => a.Contatti).Include(a => a.ChiaviEsterne).ThenInclude(k => k.Tipo)
            .AsSplitQuery().ToListAsync(ct);
        // Un record visibile ma condiviso in sola lettura si trova, ma non si aggiorna.
        var modificabili = (await PermessiModifica.Aziende(db, vis).Select(a => a.Id).ToListAsync(ct)).ToHashSet();
        var perCrm = aziende.ToDictionary(a => a.CrmKey);
        var perPiva = aziende.Where(a => a.PartitaIva is not null).ToDictionary(a => a.PartitaIva!);
        var perChiave = aziende.SelectMany(a => a.ChiaviEsterne.Select(k => (a, k)))
            .ToDictionary(x => (x.k.TipoId, x.k.Valore), x => x.a);
        var perEmail = aziende.SelectMany(a => a.Contatti).Where(c => c.Email is not null).ToDictionary(c => c.Email!);
        var perRagione = aziende.GroupBy(a => KeyNormalizer.Nome(a.RagioneSociale)!).ToDictionary(g => g.Key, g => g.First());
        var colRagione = cfg.Mapping.FirstOrDefault(m => m.Target == "azienda.ragioneSociale")?.Colonna;

        TipoChiaveEsterna? tipoChiave = cfg.Chiave.StartsWith("chiave.") ? rif.Tipi[cfg.Chiave[7..]] : null;
        var colChiave = cfg.Mapping.First(m => m.Target == (cfg.Chiave == "crmKey" ? "azienda.crmKey" : $"azienda.{cfg.Chiave}")).Colonna;
        var trasf = (cfg.Trasformazioni ?? []).ToDictionary(t => t.Colonna);
        var targetAzienda = cfg.Mapping.Where(m => m.Target.StartsWith("azienda.") && m.Target != "azienda.crmKey").ToList();
        var targetContatto = cfg.Mapping.Where(m => m.Target.StartsWith("contatto.") && m.Target != "contatto.crmKey").ToList();
        var colCrmContatto = cfg.Mapping.FirstOrDefault(m => m.Target == "contatto.crmKey")?.Colonna;
        // Cella vuota: la colonna decide se il campo si svuota o resta com'è. Le colonne che identificano
        // il record (chiave di corrispondenza, chiave CRM del Contatto) non si svuotano mai.
        bool SvuotaVuoto(int colonna)
        {
            if (colonna == colChiave || colonna == colCrmContatto) return false;
            return cfg.SvuotaVuotiPerColonna is { } perColonna && perColonna.TryGetValue(colonna, out var svuota)
                ? svuota
                : cfg.SvuotaCelleVuote;
        }
        bool SovrascriviSeValorizzato(int colonna) =>
            cfg.SovrascriviSeValorizzatoPerColonna is { } perColonna && perColonna.TryGetValue(colonna, out var sovrascrivi)
                ? sovrascrivi
                : true;
        var visti = new Dictionary<string, int>();
        var result = new RisultatoImport();

        for (var i = 0; i < tab.Righe.Count; i++)
        {
            var numero = i + 2; // riga del foglio (1 = intestazione)
            string? Val(int col)
            {
                var raw = col < tab.Righe[i].Length ? tab.Righe[i][col] : null;
                if (!trasf.TryGetValue(col, out var t)) return raw;
                var key = t.Mappa.Keys.FirstOrDefault(k => string.Equals(k.Trim(), raw?.Trim() ?? "", StringComparison.OrdinalIgnoreCase));
                return key is not null ? t.Mappa[key] : t.AltriVuoti ? null : raw;
            }

            var chiaveRaw = Val(colChiave);
            var chiave = cfg.Chiave switch
            {
                "crmKey" => chiaveRaw?.Trim().ToUpperInvariant(),
                "partitaIva" => KeyNormalizer.PartitaIva(chiaveRaw),
                _ => KeyNormalizer.Applica(tipoChiave!.Normalizzazione, chiaveRaw),
            };

            if (cfg.Chiave == "partitaIva" && chiave is not null && !EntityWriter.IsPartitaIvaAccettabile(chiave))
            {
                result.Righe.Add(new(numero, chiave, EsitoRiga.Errore, $"Partita IVA non valida: {chiaveRaw}", [], null, null));
                continue;
            }
            // Un'Azienda nella lista di esclusione non si importa: la riga resta visibile nel report, mai importata in silenzio.
            if (cfg.Chiave == "partitaIva" && chiave is not null && InBlackList(LivelloBlackList.Azienda, chiave))
            {
                if (colRagione is { } colNome && Val(colNome)?.Trim() is { Length: > 0 } nomeEscluso
                    && _vociAziendaSenzaNome.Remove(hasher.Hash(LivelloBlackList.Azienda, chiave), out var voceSenzaNome))
                    voceSenzaNome.Nome = nomeEscluso.Length > 300 ? nomeEscluso[..300] : nomeEscluso;
                result.Righe.Add(new(numero, chiave, EsitoRiga.Errore, "Azienda nella lista di esclusione: riga non importata", [], null, null));
                continue;
            }

            if (chiave is not null)
            {
                if (visti.TryGetValue(chiave, out var primaRiga))
                {
                    result.Righe.Add(new(numero, chiave, EsitoRiga.Conflitto, $"Chiave duplicata nel file (già alla riga {primaRiga})", [], null, null));
                    continue;
                }
                visti[chiave] = numero;
            }

            Azienda? esistente = chiave is null ? null : cfg.Chiave switch
            {
                "crmKey" => perCrm.GetValueOrDefault(chiave),
                "partitaIva" => perPiva.GetValueOrDefault(chiave),
                _ => perChiave.GetValueOrDefault((tipoChiave!.Id, chiave)),
            };

            if (esistente is null && cfg.Modalita == ModalitaImport.SoloAggiornamento)
            {
                result.Righe.Add(new(numero, chiave, EsitoRiga.Saltato, chiave is null ? "Chiave mancante" : "Nessuna corrispondenza", [], null, null));
                continue;
            }
            if (esistente is not null && cfg.Modalita == ModalitaImport.SoloInserimento)
            {
                result.Righe.Add(new(numero, chiave, EsitoRiga.Saltato, $"Esiste già ({esistente.CrmKey})", [], esistente, null));
                continue;
            }
            if (esistente is not null && !modificabili.Contains(esistente.Id))
            {
                result.Righe.Add(new(numero, chiave, EsitoRiga.Saltato, $"Record condiviso in sola lettura ({esistente.CrmKey})", [], esistente, null));
                continue;
            }
            if (esistente is null && cfg.Chiave == "crmKey" && chiave is not null)
            {
                result.Righe.Add(new(numero, chiave, EsitoRiga.Errore, $"Chiave CRM inesistente: {chiave}", [], null, null));
                continue;
            }

            // Senza chiave non c'è modo di riconoscere l'Azienda: meglio un conflitto che un doppione.
            if (esistente is null && chiave is null && colRagione is { } cr && KeyNormalizer.Nome(Val(cr)) is { } rs
                && perRagione.TryGetValue(rs, out var omonima))
            {
                result.Righe.Add(new(numero, null, EsitoRiga.Conflitto,
                    $"Riga senza chiave: esiste già un'Azienda con la stessa ragione sociale ({omonima.CrmKey})", [], omonima, null));
                continue;
            }

            var nuova = esistente is null;
            var a = esistente ?? new Azienda();
            var diff = new List<Differenza>();
            var err = new ErroriValidazione();
            var avvisi = new List<string>();
            // Record già a database che ha causato il conflitto: se esiste, il report del lotto ne offre il link.
            // Si tengono distinti il conflitto che blocca la riga e quello che genera solo un avviso (chiave/email).
            RecordInConflitto? conflittoBloccante = null;
            RecordInConflitto? conflittoAvviso = null;
            if (cfg.Chiave == "partitaIva" && chiave is not null && chiave.All(char.IsAsciiDigit) && !KeyNormalizer.IsPartitaIvaValida(chiave))
                avvisi.Add($"Cifra di controllo della Partita IVA non valida ({chiave})");
            var pivaPrima = a.PartitaIva;

            // ---- Azienda
            if (nuova) await defaults.ApplicaAziendaAsync(a, rif, err, ct);
            foreach (var m in targetAzienda)
            {
                var v = Val(m.Colonna);
                // Su un'Azienda nuova non c'è un valore precedente da svuotare: resta il default.
                if (v is null && (nuova || !SvuotaVuoto(m.Colonna))) continue;
                var campo = m.Target[8..];
                if (campo.StartsWith("chiave."))
                {
                    var codice = campo[7..];
                    var prima = a.ChiaviEsterne.FirstOrDefault(k => k.Tipo?.Codice == codice || (rif.Tipi.TryGetValue(codice, out var tt) && k.TipoId == tt.Id))?.Valore;
                    if (!nuova && v is not null && !SovrascriviSeValorizzato(m.Colonna) && !string.IsNullOrWhiteSpace(prima)) continue;
                    EntityWriter.ImpostaChiaveEsterna(a, codice, v, rif, err);
                    var dopo = a.ChiaviEsterne.FirstOrDefault(k => k.TipoId == rif.Tipi[codice].Id)?.Valore;
                    if (prima != dopo) diff.Add(new(campo, prima, dopo));
                    if (dopo is not null && perChiave.TryGetValue((rif.Tipi[codice].Id, dopo), out var altra) && !ReferenceEquals(altra, a))
                    {
                        // Pagine o domini condivisi da aziende dello stesso gruppo: la chiave resta a chi l'ha già.
                        EntityWriter.ImpostaChiaveEsterna(a, codice, prima, rif, err);
                        diff.RemoveAll(d => d.Campo == campo);
                        avvisi.Add($"Chiave {dopo} non assegnata: già usata da {Descr(altra)}");
                        // Le Aziende "nuove in questo file" non sono ancora salvate: solo quelle esistenti hanno una scheda da aprire.
                        if (altra.Id > 0) conflittoAvviso = new(EntitaTipo.Azienda, altra.Id, altra.CrmKey);
                    }
                    continue;
                }
                var before = EntityWriter.LeggiAzienda(a, campo, rif);
                if (!nuova && v is not null && !SovrascriviSeValorizzato(m.Colonna) && !string.IsNullOrWhiteSpace(before)) continue;
                var errCampo = new ErroriValidazione();
                EntityWriter.ImpostaAzienda(a, campo, v, rif, errCampo, cfg.CreaQualifiche, db);
                // Solo i campi essenziali bloccano la riga; per gli altri il valore resta com'era e si segnala.
                foreach (var (k, msgs) in errCampo)
                    if (CampiBloccanti.Contains(k)) foreach (var m2 in msgs) err.Add(k, m2);
                    else avvisi.AddRange(msgs);
                var after = EntityWriter.LeggiAzienda(a, campo, rif);
                if (before != after && !(nuova && after is null)) diff.Add(new(campo, before, after));
            }
            if (nuova)
            {
                if (a.Qualifica is null && a.QualificaId == 0) EntityWriter.ImpostaAzienda(a, "qualifica", null, rif, err);
                if (string.IsNullOrWhiteSpace(a.RagioneSociale) && !err.ContainsKey("ragioneSociale"))
                    err.Add("ragioneSociale", "Ragione sociale mancante");
                if (cfg.Chiave == "partitaIva" && chiave is not null && a.PartitaIva is null) a.PartitaIva = chiave;
            }
            if (a.PartitaIva is not null && a.PartitaIva != pivaPrima
                && perPiva.TryGetValue(a.PartitaIva, out var conPiva) && !ReferenceEquals(conPiva, a))
            {
                err.Add("partitaIva", $"Partita IVA già usata da {Descr(conPiva)}");
                if (conPiva.Id > 0) conflittoBloccante = new(EntitaTipo.Azienda, conPiva.Id, conPiva.CrmKey);
            }

            // ---- Contatto: un problema del Contatto non blocca l'Azienda, diventa un avviso.
            Contatto? contatto = null;
            var nuovoContatto = false;
            var errC = new ErroriValidazione();
            var diffC = new List<Differenza>();
            var valoriContatto = targetContatto.Select(m => (Campo: m.Target[9..], Colonna: m.Colonna, Valore: Val(m.Colonna))).ToList();
            var crmContatto = colCrmContatto is { } cc ? Val(cc)?.Trim().ToUpperInvariant() : null;
            // Un Contatto nella lista di esclusione non viene creato né aggiornato: il resto della riga (Azienda) si importa.
            var emailImport = KeyNormalizer.Email(valoriContatto.FirstOrDefault(x => x.Campo == "email").Valore);
            if (emailImport is not null && InBlackList(LivelloBlackList.Contatto, emailImport))
            {
                avvisi.Add($"Contatto nella lista di esclusione ({emailImport}): contatto non importato");
                valoriContatto = [];
                crmContatto = null;
            }
            if (valoriContatto.Any(x => x.Valore is not null) || crmContatto is not null)
            {
                var email = KeyNormalizer.Email(valoriContatto.FirstOrDefault(x => x.Campo == "email").Valore);
                var nome = valoriContatto.FirstOrDefault(x => x.Campo == "nomeCompleto").Valore
                    ?? string.Join(' ', new[] { valoriContatto.FirstOrDefault(x => x.Campo == "nome").Valore,
                        valoriContatto.FirstOrDefault(x => x.Campo == "cognome").Valore }.Where(s => s is not null));
                contatto = (crmContatto is null ? null : a.Contatti.FirstOrDefault(c => c.CrmKey == crmContatto))
                    ?? (email is null ? null : a.Contatti.FirstOrDefault(c => c.Email == email))
                    ?? (string.IsNullOrWhiteSpace(nome) ? null : a.Contatti.FirstOrDefault(c => KeyNormalizer.Nome(c.NomeCompleto) == KeyNormalizer.Nome(nome)));
                if (crmContatto is not null && contatto is null)
                    errC.Add("contatto.crmKey", $"Contatto {crmContatto} non trovato in questa Azienda");
                else if (contatto is null && string.IsNullOrWhiteSpace(nome) && email is null)
                    avvisi.Add("Dati del contatto ignorati: mancano nome ed email");
                else
                {
                    nuovoContatto = contatto is null;
                    contatto ??= new Contatto { Principale = a.Contatti.Count == 0 };
                    if (nuovoContatto) await defaults.ApplicaContattoAsync(contatto, rif, errC, ct);
                    var emailPrima = contatto.Email;
                    foreach (var (campo, colonna, v) in valoriContatto)
                    {
                        if (v is null && (nuovoContatto || !SvuotaVuoto(colonna))) continue;
                        var before = EntityWriter.LeggiContatto(contatto, campo);
                        if (!nuovoContatto && v is not null && !SovrascriviSeValorizzato(colonna) && !string.IsNullOrWhiteSpace(before)) continue;
                        EntityWriter.ImpostaContatto(contatto, campo, v, rif, errC);
                        var after = EntityWriter.LeggiContatto(contatto, campo);
                        if (before != after && !(nuovoContatto && after is null) && campo != "nomeCompleto")
                            diffC.Add(new($"contatto.{campo}", before, after));
                        if (campo == "nomeCompleto" && before != after && !nuovoContatto)
                            diffC.Add(new("contatto.nome", before, after));
                    }
                    // Senza nome (es. email generica info@) il Contatto prende l'email come nome
                    if (nuovoContatto && string.IsNullOrWhiteSpace(contatto.Nome) && contatto.Email is not null)
                    {
                        contatto.Nome = contatto.Email;
                        errC.Remove("nome");
                        errC.Remove("nomeCompleto");
                    }
                    if (nuovoContatto) diffC.Add(new("contatto", null, contatto.NomeCompleto));
                    if (contatto.Email is not null && contatto.Email != emailPrima
                        && perEmail.TryGetValue(contatto.Email, out var altro) && !ReferenceEquals(altro, contatto))
                    {
                        errC.Add("contatto.email", $"Email {contatto.Email} già usata da {Descr(altro)}");
                        if (altro.Id > 0) conflittoAvviso = new(EntitaTipo.Contatto, altro.Id, altro.CrmKey);
                    }
                }
                if (errC.Count > 0)
                {
                    avvisi.Add("Contatto non importato: " + string.Join("; ", errC.SelectMany(e => e.Value)));
                    if (contatto is not null && !nuovoContatto) Ripristina(contatto);
                    contatto = null;
                    nuovoContatto = false;
                    diffC.Clear();
                }
            }
            diff.AddRange(diffC);

            await regole.VerificaAziendaAsync(a, rif, err, ct, snapshotAziende);
            if (contatto is not null)
            {
                var erroriRegolaContatto = new ErroriValidazione();
                await regole.VerificaContattoAsync(contatto, erroriRegolaContatto, ct);
                foreach (var (campo, messaggi) in erroriRegolaContatto)
                    foreach (var messaggio in messaggi) err.Add($"contatto.{campo}", messaggio);
            }

            if (err.Count > 0)
            {
                Ripristina(a, nuova);
                if (contatto is not null && !nuovoContatto) Ripristina(contatto);
                var esitoConflitto = err.Values.SelectMany(v => v).Any(m => m.Contains("già usata"));
                result.Righe.Add(new(numero, chiave, esitoConflitto ? EsitoRiga.Conflitto : EsitoRiga.Errore,
                    string.Join("; ", err.SelectMany(e => e.Value)), [], esistente, null) { Conflitto = conflittoBloccante });
                continue;
            }

            // ---- Accettata: aggiorna indici e contesto
            if (nuova) db.Aziende.Add(a);
            if (nuovoContatto && contatto is not null) a.Contatti.Add(contatto);
            if (a.PartitaIva is not null) perPiva[a.PartitaIva] = a;
            foreach (var k in a.ChiaviEsterne) perChiave[(k.TipoId, k.Valore)] = a;
            if (contatto?.Email is not null) perEmail[contatto.Email] = contatto;
            if (nuova && chiave is not null && cfg.Chiave == "crmKey") perCrm[chiave] = a;
            if (nuova) perRagione.TryAdd(KeyNormalizer.Nome(a.RagioneSociale)!, a);

            var esito = nuova ? EsitoRiga.Nuovo : diff.Count > 0 ? EsitoRiga.Aggiornato : EsitoRiga.Invariato;
            result.Righe.Add(new(numero, chiave, esito, avvisi.Count == 0 ? null : string.Join("; ", avvisi), diff, a, contatto)
            { Conflitto = conflittoAvviso });
        }
        return result;
    }

    /// <summary>Annulla le modifiche di una riga scartata (ogni Azienda è toccata da una sola riga: le chiavi duplicate sono conflitti).</summary>
    private void Ripristina(Contatto c)
    {
        var ce = db.Entry(c);
        ce.CurrentValues.SetValues(ce.OriginalValues);
    }

    private void Ripristina(Azienda a, bool nuova)
    {
        if (!nuova)
        {
            var entry = db.Entry(a);
            entry.CurrentValues.SetValues(entry.OriginalValues);
            a.Qualifica = db.Qualifiche.Local.FirstOrDefault(q => q.Id == a.QualificaId);
            foreach (var k in a.ChiaviEsterne.Where(k => k.Id == 0).ToList()) a.ChiaviEsterne.Remove(k);
            foreach (var k in a.ChiaviEsterne)
            {
                var ke = db.Entry(k);
                ke.CurrentValues.SetValues(ke.OriginalValues);
            }
            // Chiavi rimosse dalla collezione: rimettile
            foreach (var k in db.ChangeTracker.Entries<ChiaveEsterna>().Where(e => e.Entity.AziendaId == a.Id && !a.ChiaviEsterne.Contains(e.Entity)).ToList())
                a.ChiaviEsterne.Add(k.Entity);
        }
    }

    private static string Descr(Azienda a) => a.CrmKey != "" ? a.CrmKey : $"\"{a.RagioneSociale}\" (nuova in questo file)";

    private static string Descr(Contatto c) => c.CrmKey != "" ? c.CrmKey : $"\"{c.NomeCompleto}\" (nuovo in questo file)";

    public static List<RigaImport> RigheDettaglio(int lottoId, RisultatoImport r) =>
        r.Righe.Select(x =>
        {
            // Solo i record già salvati hanno una scheda da aprire: quelli "nuovi in questo file" non ne hanno una.
            var c = x.Conflitto is { Id: > 0 } v ? v : null;
            return new RigaImport
            {
                LottoImportId = lottoId,
                NumeroRiga = x.NumeroRiga,
                Chiave = x.Chiave,
                Esito = x.Esito,
                Messaggio = x.Messaggio,
                Differenze = x.Differenze.Count == 0 ? null : JsonSerializer.Serialize(x.Differenze, JsonSerializerOptions.Web),
                AziendaId = x.Azienda?.Id is > 0 ? x.Azienda.Id : null,
                ContattoId = x.Contatto?.Id is > 0 ? x.Contatto.Id : null,
                ConflittoEntita = c?.Entita,
                ConflittoId = c?.Id,
                ConflittoEtichetta = c?.Etichetta,
            };
        }).ToList();
}
