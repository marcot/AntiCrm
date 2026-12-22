using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Cestino;

/// <summary>Contenuto di una voce del cestino dei record. Le liste sono vuote quando non servono.</summary>
public sealed class Istantanea
{
    public List<Azienda> Aziende { get; set; } = [];
    public List<ChiaveEsterna> ChiaviEsterne { get; set; } = [];
    public List<Contatto> Contatti { get; set; } = [];
    public List<EsperienzaLinkedIn> Esperienze { get; set; } = [];
    public List<RecordOggetto> Record { get; set; } = [];
    public List<CondivisioneRecord> Condivisioni { get; set; } = [];
    public List<RelazioneOggetto> Relazioni { get; set; } = [];
}

/// <summary>
/// Cestino dei record (Aziende, Contatti, record di oggetti custom): all'eliminazione si salva un'istantanea JSON con
/// i dati che spariscono, poi la cancellazione resta fisica come prima. Nessuna query esistente cambia: un record nel
/// cestino è fuori da liste, ricerca, report ed export. Il ripristino ricrea le righe con gli stessi Id.
/// Non si ripristinano i dati derivati (eventi del Feed, Proposte, job, righe di import, snapshot, cache LinkedIn):
/// la cascata di cancellazione li toglie già oggi. Lo Storico non si tocca.
/// </summary>
public static class CestinoRecordService
{
    public const int GiorniConservazione = Admin.ObjectManagerCestino.GiorniConservazione;

    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles,
    };

    private const int Blocco = 500;

    // ---- Salvataggio: si legge PRIMA di scollegare le relazioni, si scrive nella stessa transazione della cancellazione.

    /// <summary>Istantanee delle Aziende (con Contatti, chiavi esterne, esperienze, condivisioni e collegamenti in uscita).</summary>
    public static async Task<List<CestinoRecord>> PreparaAziendeAsync(AppDbContext db, IReadOnlyCollection<int> aziendeIds, CancellationToken ct)
    {
        var aziende = await Leggi(aziendeIds, ids => db.Aziende.IgnoreQueryFilters().AsNoTracking().Where(x => ids.Contains(x.Id)));
        var contatti = await Leggi(aziendeIds, ids => db.Contatti.IgnoreQueryFilters().AsNoTracking().Where(x => ids.Contains(x.AziendaId)));
        var contattiIds = contatti.Select(x => x.Id).ToList();
        var chiavi = await Leggi(aziendeIds, ids => db.ChiaviEsterne.AsNoTracking().Where(x => ids.Contains(x.AziendaId)));
        var esperienze = await Leggi(contattiIds, ids => db.Esperienze.AsNoTracking().Where(x => ids.Contains(x.ContattoId)));
        var condivisioni = await Leggi(aziendeIds, ids => db.CondivisioniRecord.AsNoTracking()
            .Where(x => x.Entita == EntitaCondivisibili.Azienda && ids.Contains(x.RecordId)));
        var relazioni = new List<RelazioneOggetto>();
        relazioni.AddRange(await Leggi(aziendeIds, ids => db.RelazioniOggetto.AsNoTracking().Where(x => x.SorgenteAziendaId != null && ids.Contains(x.SorgenteAziendaId.Value))));
        relazioni.AddRange(await Leggi(contattiIds, ids => db.RelazioniOggetto.AsNoTracking().Where(x => x.SorgenteContattoId != null && ids.Contains(x.SorgenteContattoId.Value))));

        var ora = DateTime.UtcNow;
        var utente = db.Audit.UtenteId;
        return aziende.Select(a =>
        {
            var suoi = contatti.Where(c => c.AziendaId == a.Id).ToList();
            var suoiIds = suoi.Select(c => c.Id).ToHashSet();
            var i = new Istantanea
            {
                Aziende = [a],
                Contatti = suoi,
                ChiaviEsterne = chiavi.Where(x => x.AziendaId == a.Id).ToList(),
                Esperienze = esperienze.Where(x => suoiIds.Contains(x.ContattoId)).ToList(),
                Condivisioni = condivisioni.Where(x => x.RecordId == a.Id).ToList(),
                Relazioni = relazioni.Where(x => x.SorgenteAziendaId == a.Id || (x.SorgenteContattoId != null && suoiIds.Contains(x.SorgenteContattoId.Value))).ToList(),
            };
            return Voce("azienda", null, a.Id, a.RagioneSociale, a.ProprietarioId, ora, utente, i);
        }).ToList();
    }

    /// <summary>Istantanee dei Contatti, con i record correlati che vanno via insieme (attribuiti al primo Contatto).</summary>
    public static async Task<List<CestinoRecord>> PreparaContattiAsync(AppDbContext db, IReadOnlyCollection<int> contattiIds,
        IReadOnlyCollection<int> correlatiIds, CancellationToken ct)
    {
        var contatti = await Leggi(contattiIds, ids => db.Contatti.IgnoreQueryFilters().AsNoTracking().Where(x => ids.Contains(x.Id)));
        if (contatti.Count == 0) return [];
        var aziendeIds = contatti.Select(c => c.AziendaId).Distinct().ToList();
        var proprietari = (await Leggi(aziendeIds, ids => db.Aziende.IgnoreQueryFilters().AsNoTracking().Where(x => ids.Contains(x.Id))))
            .ToDictionary(a => a.Id, a => a.ProprietarioId);
        var esperienze = await Leggi(contattiIds, ids => db.Esperienze.AsNoTracking().Where(x => ids.Contains(x.ContattoId)));
        var relazioniContatti = await Leggi(contattiIds, ids => db.RelazioniOggetto.AsNoTracking().Where(x => x.SorgenteContattoId != null && ids.Contains(x.SorgenteContattoId.Value)));
        var correlati = await Leggi(correlatiIds, ids => db.RecordOggetto.IgnoreQueryFilters().AsNoTracking().Where(x => ids.Contains(x.Id)));
        var condivisioniCorrelati = await Leggi(correlatiIds, ids => db.CondivisioniRecord.AsNoTracking()
            .Where(x => x.Entita == EntitaCondivisibili.Oggetto && ids.Contains(x.RecordId)));
        var relazioniCorrelati = await Leggi(correlatiIds, ids => db.RelazioniOggetto.AsNoTracking().Where(x => x.SorgenteRecordId != null && ids.Contains(x.SorgenteRecordId.Value)));

        var ora = DateTime.UtcNow;
        var utente = db.Audit.UtenteId;
        var voci = new List<CestinoRecord>();
        foreach (var (c, indice) in contatti.Select((c, i) => (c, i)))
        {
            var i = new Istantanea
            {
                Contatti = [c],
                Esperienze = esperienze.Where(x => x.ContattoId == c.Id).ToList(),
                Relazioni = relazioniContatti.Where(x => x.SorgenteContattoId == c.Id).ToList(),
            };
            if (indice == 0)
            {
                i.Record = correlati;
                i.Condivisioni = condivisioniCorrelati;
                i.Relazioni.AddRange(relazioniCorrelati);
            }
            var titolo = string.IsNullOrWhiteSpace(c.Cognome) ? c.Nome : $"{c.Nome} {c.Cognome}";
            voci.Add(Voce("contatto", null, c.Id, titolo, proprietari.GetValueOrDefault(c.AziendaId), ora, utente, i));
        }
        return voci;
    }

    /// <summary>Istantanee di record di oggetti custom (con condivisioni e collegamenti in uscita).</summary>
    public static async Task<List<CestinoRecord>> PreparaRecordAsync(AppDbContext db, IReadOnlyCollection<int> recordIds, CancellationToken ct)
    {
        var record = await Leggi(recordIds, ids => db.RecordOggetto.IgnoreQueryFilters().AsNoTracking().Where(x => ids.Contains(x.Id)));
        var condivisioni = await Leggi(recordIds, ids => db.CondivisioniRecord.AsNoTracking()
            .Where(x => x.Entita == EntitaCondivisibili.Oggetto && ids.Contains(x.RecordId)));
        var relazioni = await Leggi(recordIds, ids => db.RelazioniOggetto.AsNoTracking().Where(x => x.SorgenteRecordId != null && ids.Contains(x.SorgenteRecordId.Value)));
        var ora = DateTime.UtcNow;
        var utente = db.Audit.UtenteId;
        return record.Select(r => Voce("record-oggetto", r.OggettoCustomId, r.Id, r.Titolo, r.ProprietarioId, ora, utente, new Istantanea
        {
            Record = [r],
            Condivisioni = condivisioni.Where(x => x.RecordId == r.Id).ToList(),
            Relazioni = relazioni.Where(x => x.SorgenteRecordId == r.Id).ToList(),
        })).ToList();
    }

    private static CestinoRecord Voce(string tipo, int? oggettoId, int recordId, string titolo, string? proprietario, DateTime ora, string utente, Istantanea i)
    {
        var payload = JsonSerializer.Serialize(i, Json);
        var riferimenti = new List<string>();
        riferimenti.AddRange(i.Aziende.Select(x => $"a{x.Id}"));
        riferimenti.AddRange(i.Contatti.Select(x => $"c{x.Id}"));
        riferimenti.AddRange(i.Record.Select(x => $"r{x.Id}"));
        return new CestinoRecord
        {
            Tipo = tipo, OggettoCustomId = oggettoId, RecordId = recordId, Titolo = titolo.Length > 500 ? titolo[..500] : titolo,
            ProprietarioId = proprietario, EliminatoIl = ora, EliminatoDa = utente,
            NContatti = tipo == "azienda" ? i.Contatti.Count : 0,
            NCorrelati = tipo == "contatto" ? i.Record.Count : 0,
            Riferimenti = "," + string.Join(",", riferimenti) + ",",
            Emails = EmailDi(payload),
            Payload = payload,
        };
    }

    // Parte locale come nell'atext di RFC 5322 (stessa ampiezza di ValoriCampo.EmailValida). NonBacktracking e un timeout:
    // il testo scansionato è controllato dagli utenti e non deve poter consumare CPU.
    private static readonly System.Text.RegularExpressions.Regex IndirizzoEmail = new(
        @"[A-Za-z0-9!#$%&'*+/=?^_`{|}~.\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}",
        System.Text.RegularExpressions.RegexOptions.NonBacktracking, TimeSpan.FromMilliseconds(100));

    // Variante stretta (lettere, cifre, . _ % + -): trova l'indirizzo pulito anche quando la regola larga si porta dietro
    // un apice o un altro segno attaccato davanti (es. 'mario@x.it' tra apici).
    private static readonly System.Text.RegularExpressions.Regex IndirizzoEmailStretto = new(
        @"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}",
        System.Text.RegularExpressions.RegexOptions.NonBacktracking, TimeSpan.FromMilliseconds(100));

    /// <summary>
    /// Email normalizzate di tutta l'istantanea, nella forma <c>,a,b,</c>: ogni stringa di ogni entità (anche nei JSON
    /// annidati, nelle note e nei campi con più indirizzi) viene cercata con un'espressione regolare. Largo apposta:
    /// una email in più nell'elenco costa solo una cancellazione GDPR in più, una in meno lascia un dato da dimenticare.
    /// </summary>
    private static string EmailDi(string payload)
    {
        var email = new HashSet<string>();
        using var doc = JsonDocument.Parse(payload);
        Visita(doc.RootElement, email);
        return email.Count == 0 ? "" : "," + string.Join(",", email) + ",";
    }

    private static void Visita(JsonElement e, HashSet<string> email)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.String:
                var testo = e.GetString();
                if (testo is null || !testo.Contains('@')) break;
                // Anche una stringa che contiene JSON (i campi custom sono salvati come testo JSON).
                if (testo.Length > 1 && testo[0] is '{' or '[')
                {
                    try { using var annidato = JsonDocument.Parse(testo); Visita(annidato.RootElement, email); }
                    catch (JsonException) { }
                }
                // Il valore intero, come per i campi email strutturati; poi ogni indirizzo dentro un testo libero.
                Aggiungi(email, testo);
                foreach (var token in Indirizzi(testo))
                    Aggiungi(email, token);
                break;
            case JsonValueKind.Object:
                foreach (var p in e.EnumerateObject()) Visita(p.Value, email);
                break;
            case JsonValueKind.Array:
                foreach (var v in e.EnumerateArray()) Visita(v, email);
                break;
        }
    }

    private static void Aggiungi(HashSet<string> email, string? valore)
    {
        if (string.IsNullOrWhiteSpace(valore)) return;
        var n = KeyNormalizer.Email(valore);
        // Se la normalizzazione rifiuta il valore, si tiene comunque il pezzo in minuscolo (mai con virgole o spazi, che
        // spezzerebbero il formato dell'elenco): meglio una voce in più che un dato da dimenticare che sfugge.
        n ??= valore.Trim().ToLowerInvariant();
        if (n.Contains('@') && n.IndexOfAny([',', ' ', '\t', '\r', '\n']) < 0) email.Add(n);
    }

    /// <summary>Indirizzi in un testo libero. Se l'espressione va in timeout si ripiega sui pezzi attorno alle chiocciole.</summary>
    private static IEnumerable<string> Indirizzi(string testo)
    {
        var trovati = new List<string>();
        try
        {
            // Tutta la stringa, senza troncare: la ricerca è a tempo lineare.
            foreach (System.Text.RegularExpressions.Match m in IndirizzoEmail.Matches(testo))
            {
                trovati.Add(m.Value);
                // Anche la versione senza segni attaccati ai bordi (apici, punti, ecc.).
                var pulito = m.Value.Trim(PuntiteggiaturaDiBordo);
                if (pulito != m.Value) trovati.Add(pulito);
            }
            foreach (System.Text.RegularExpressions.Match m in IndirizzoEmailStretto.Matches(testo)) trovati.Add(m.Value);
        }
        catch (System.Text.RegularExpressions.RegexMatchTimeoutException)
        {
            // Ripiego: ogni pezzo attorno a una chiocciola, anche con i segni ai bordi tolti.
            foreach (var t in testo.Split([' ', '\t', '\r', '\n', '<', '>', '"', ',', ';', '(', ')'], StringSplitOptions.RemoveEmptyEntries).Where(t => t.Contains('@')))
            {
                trovati.Add(t);
                trovati.Add(t.Trim(PuntiteggiaturaDiBordo));
            }
        }
        return trovati;
    }

    private static readonly char[] PuntiteggiaturaDiBordo = ['\'', '`', '.', '-', '_', '%', '+', '!', '#', '$', '&', '*', '/', '=', '?', '^', '{', '|', '}', '~'];

    /// <summary>Le email dell'istantanea, come salvate.</summary>
    public static IEnumerable<string> EmailDiVoce(CestinoRecord v) =>
        v.Emails.Split(',', StringSplitOptions.RemoveEmptyEntries);

    private static async Task<List<T>> Leggi<T>(IReadOnlyCollection<int> ids, Func<List<int>, IQueryable<T>> query)
    {
        var risultato = new List<T>();
        foreach (var blocco in ids.Distinct().Chunk(Blocco))
            risultato.AddRange(await query(blocco.ToList()).ToListAsync());
        return risultato;
    }

    // ---- GDPR e azzeramenti: un dato da dimenticare non resta nel cestino.

    /// <summary>Toglie dal cestino le voci che contengono il Contatto (la sua e quelle dell'Azienda con lui dentro).</summary>
    public static async Task DimenticaContattoAsync(AppDbContext db, int contattoId, CancellationToken ct) =>
        await db.RecordNelCestino.Where(x => x.Riferimenti.Contains("," + "c" + contattoId + ",")).ExecuteDeleteAsync(ct);

    /// <summary>
    /// GDPR: toglie dal cestino le voci che contengono l'email (anche di un Contatto già nel cestino, che non esiste più
    /// in tabella) e quelle del Contatto con quell'Id. Va chiamata da ogni percorso che registra una cancellazione GDPR.
    /// </summary>
    public static async Task DimenticaEmailAsync(AppDbContext db, string? email, int? contattoId, CancellationToken ct)
    {
        var normalizzata = KeyNormalizer.Email(email);
        if (normalizzata is not null)
        {
            var chiave = "," + normalizzata + ",";
            await db.RecordNelCestino.Where(x => x.Emails.Contains(chiave)).ExecuteDeleteAsync(ct);
        }
        if (contattoId is { } id) await DimenticaContattoAsync(db, id, ct);
    }

    /// <summary>Svuota il cestino dei record (azzeramento dei dati dalla Danger Zone).</summary>
    public static async Task SvuotaTuttoAsync(AppDbContext db, CancellationToken ct) => await db.RecordNelCestino.ExecuteDeleteAsync(ct);

    /// <summary>Purge: cancella le voci con più di 15 giorni.</summary>
    public static async Task<int> PurgaScaduteAsync(AppDbContext db, DateTime ora, CancellationToken ct)
    {
        var soglia = ora.AddDays(-GiorniConservazione);
        return await db.RecordNelCestino.Where(x => x.EliminatoIl < soglia).ExecuteDeleteAsync(ct);
    }
}
