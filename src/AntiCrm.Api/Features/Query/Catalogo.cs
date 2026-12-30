using System.Text.Json;
using System.Text.RegularExpressions;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Sicurezza;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Query;

public enum TipoColonna { Testo, TestoLungo, Numero, Data, Booleano, Lista, Utente, Url, Valuta, Percentuale, DataOra, Ora, ListaMultipla, Geolocalizzazione, Telefono, RichText, Email }

/// <summary>
/// Colonna esposta a lista, filtri, viste ed export. <see cref="Sql"/> è un'espressione SQL fissa (whitelist):
/// i valori dell'utente non finiscono mai nel testo SQL.
/// </summary>
public sealed record Colonna(
    string Key,
    string Label,
    TipoColonna Tipo,
    string Sql,
    string Gruppo,
    bool DefaultVisibile = false,
    string[]? Opzioni = null,
    /// <summary>Colonna di un campo calcolato: non corrisponde a un valore memorizzato.</summary>
    bool Calcolata = false,
    /// <summary>Valore calcolato in C# sulla pagina di risultati (es. contattabilità): si mostra, non si filtra né si ordina.</summary>
    bool Virtuale = false,
    /// <summary>Colore con cui la colonna evidenzia i suoi valori nelle liste (chiave di <see cref="ColoriEvidenza"/>); null = standard.</summary>
    string? Evidenza = null,
    /// <summary>Se valorizzato, l'<see cref="Evidenza"/> vale solo per i valori uguali a questo testo (campi calcolati).</summary>
    string? EvidenzaSeValore = null)
{
    /// <summary>Il valore è un istante UTC mostrato e filtrato come giorno nel fuso locale.</summary>
    internal bool UsaFusoLocalePerData { get; init; }

    /// <summary>Colore da mostrare per un valore: quello della colonna, salvo che sia limitato a un valore diverso.</summary>
    public string? EvidenzaPer(object? valore) =>
        EvidenzaSeValore is null || string.Equals(valore?.ToString()?.Trim(), EvidenzaSeValore, StringComparison.OrdinalIgnoreCase) ? Evidenza : null;

    public bool IsTesto => Tipo is TipoColonna.Testo or TipoColonna.TestoLungo or TipoColonna.Url or TipoColonna.Lista or TipoColonna.Utente or TipoColonna.ListaMultipla or TipoColonna.Telefono or TipoColonna.RichText or TipoColonna.Email;
}

public sealed record ErroreCalcolato(string Chiave, string Etichetta, string Messaggio);

public sealed class Catalogo
{
    public Catalogo(IReadOnlyList<Colonna> colonne, IReadOnlyList<ErroreCalcolato>? errori = null)
    {
        Colonne = colonne;
        ErroriCalcolati = errori ?? [];
        _byKey = new Dictionary<string, Colonna>(StringComparer.OrdinalIgnoreCase);
        // La prima colonna con una chiave vince: un campo calcolato non può oscurare un campo esistente.
        foreach (var c in colonne) _byKey.TryAdd(c.Key, c);
    }

    public IReadOnlyList<Colonna> Colonne { get; }
    /// <summary>Campi calcolati che non compilano: non entrano nel catalogo, ma l'Admin deve vederne il motivo.</summary>
    public IReadOnlyList<ErroreCalcolato> ErroriCalcolati { get; }
    /// <summary>Il ruolo di chi legge non vede alcuni campi di base: la ricerca testuale non può usare l'indice FTS, che è unico per tutti.</summary>
    public bool CampiNascosti { get; init; }
    private readonly Dictionary<string, Colonna> _byKey;
    public Colonna? Trova(string key) => _byKey.GetValueOrDefault(key);
}

public static partial class CatalogoBuilder
{
    /// <summary>Campi calcolati di sistema (gruppo Privacy): non hanno una definizione salvata, ma come i core si possono colorare.</summary>
    private static readonly HashSet<string> ChiaviPrivacyAzienda = new(StringComparer.OrdinalIgnoreCase)
        { "marketingStato", "marketingStatoCompleto", "marketingEsclusioneMotivo", "marketingEsclusioneNote" };
    private static readonly HashSet<string> ChiaviPrivacyContatto = new(StringComparer.OrdinalIgnoreCase)
    {
        "marketingConsenso", "marketingEsclusione", "marketingStato", "marketingStatoCompleto", "marketingUltimaScelta",
        "marketingUltimaSceltaIl", "marketingEsclusioneTipo", "marketingEsclusioneMotivo", "marketingEsclusioneOrigine",
        "marketingEsclusioneDal", "marketingEsclusioneScadeIl", "marketingEsclusioneNote",
    };

    /// <summary>Campi derivati di sistema dai dati del Contatto (es. Categoria di ruolo dal Ruolo): si vedono, non si scrivono.</summary>
    private static readonly HashSet<string> ChiaviDerivateContatto = new(StringComparer.OrdinalIgnoreCase)
        { "categoriaRuolo", "numeroEmailEscluse", "emailEscluse", ChiaveQualificaAzienda, $"azienda.{ChiaveOrdineQualifica}" };

    /// <summary>
    /// Qualifica dell'Azienda del Contatto come campo proprio del Contatto: si legge senza la relazione Azienda nel report
    /// e segue la visibilità del campo Qualifica dell'Azienda.
    /// </summary>
    public const string ChiaveQualificaAzienda = "qualificaAzienda";

    /// <summary>Posizione della Qualifica dell'Azienda, calcolata e non modificabile.</summary>
    public const string ChiaveOrdineQualifica = "qualificaOrdine";

    /// <summary>
    /// Colonne sulle email escluse a mano dalle proposte future («Escludi email»): seguono la visibilità del campo Email e
    /// non hanno un livello proprio. La scheda del Contatto mostra già l'elenco sotto l'email, quindi non le ripete fra i calcolati.
    /// </summary>
    public static readonly HashSet<string> ChiaviEmailEscluse = new(StringComparer.OrdinalIgnoreCase) { "numeroEmailEscluse", "emailEscluse" };

    /// <summary>Vero se la chiave è un campo calcolato di sistema (gruppo Privacy o derivato) dell'entità.</summary>
    public static bool EChiaveCalcolataSistema(EntitaTipo entita, string chiave) => entita == EntitaTipo.Contatto
        ? ChiaviPrivacyContatto.Contains(chiave) || ChiaviDerivateContatto.Contains(chiave)
        : ChiaviPrivacyAzienda.Contains(chiave) || string.Equals(chiave, ChiaveOrdineQualifica, StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"\A[a-z0-9_]{1,64}\z")] public static partial Regex ChiaveSicura();

    // Alcuni campi di sistema già presenti usano camelCase, ma i nuovi Developer Name restano minuscoli.
    [GeneratedRegex(@"\A[A-Za-z0-9_]{1,64}\z")] public static partial Regex ChiaveCampoCatalogoSicura();

    /// <summary>Catalogo senza restrizioni di campo: configurazione (Object Manager, regole, azioni) e sistema.</summary>
    public static async Task<Catalogo> BuildAsync(AppDbContext db, EntitaTipo entita, CancellationToken ct = default) =>
        await BuildAsync(db, entita, LivelliCampi.Liberi, null, ct);

    /// <summary>Catalogo di chi sta operando: i campi nascosti al suo ruolo non compaiono.</summary>
    public static async Task<Catalogo> BuildAsync(AppDbContext db, EntitaTipo entita, IVisibilitaContext vis, CancellationToken ct = default) =>
        await BuildAsync(db, entita, await LivelliCampi.PerUtenteAsync(db, vis, ct), null, ct);

    /// <summary>
    /// Con <paramref name="definizioni"/> si compila su un elenco di campi calcolati diverso da quello salvato:
    /// serve a validare (o a mostrarne l'anteprima) prima di salvare, con i cicli visti come li vedrà la lettura.
    /// </summary>
    public static async Task<Catalogo> BuildAsync(AppDbContext db, EntitaTipo entita, LivelliCampi livelli, List<CampoCalcolato>? definizioni, CancellationToken ct = default)
    {
        EntitaTipoSupporto.Verifica(entita, "Catalogo");
        var qualifiche = await db.Qualifiche.OrderBy(q => q.Ordine).Select(q => q.Nome).ToArrayAsync(ct);
        var campi = await db.CampiCustom.Where(c => c.Attivo).OrderBy(c => c.Ordine).ToListAsync(ct);
        var tipi = await db.TipiChiaveEsterna.OrderBy(t => t.Codice).ToListAsync(ct);
        var colonne = entita == EntitaTipo.Azienda
            ? Aziende(qualifiche, campi, tipi, "a", prefix: "", gruppo: "Azienda", conContatti: true, Entita.CategorieRuolo.Nomi)
            : Contatti(qualifiche, campi, tipi, await Arricchimento.RuoliCercati.InOrdineAsync(db, ct), Entita.CategorieRuolo.Nomi);
        colonne.Add(new Colonna("contattabilita", "Contattabilità", TipoColonna.Testo, "NULL",
            entita == EntitaTipo.Azienda ? "Azienda" : "Contatto", Virtuale: true));
        // I campi di dettaglio privacy sono disponibili solo all'Admin: contengono l'esito della finalità marketing
        // e sono pensati per i report/export, non per diventare una scorciatoia per gli utenti ordinari.
        if (livelli.Ruolo is null or Ruoli.Admin)
        {
            if (entita == EntitaTipo.Contatto)
            {
                var senzaConsenso = MarketingReportSql.SenzaConsensoMarketing("c");
                var escluso = MarketingReportSql.EsclusoContatto("c");
                colonne.AddRange(
                [
                    new("marketingConsenso", "Consenso marketing valido", TipoColonna.Booleano, $"NOT {senzaConsenso}", "Privacy"),
                    new("marketingEsclusione", "Esclusione marketing attiva", TipoColonna.Booleano, escluso, "Privacy"),
                    new("marketingStato", "Stato marketing", TipoColonna.Lista,
                        $"CASE WHEN {escluso} THEN 'escluso' WHEN {senzaConsenso} THEN 'senza consenso' ELSE 'consenso valido' END",
                        "Privacy", false, ["consenso valido", "senza consenso", "escluso"], Calcolata: true),
                    new("marketingStatoCompleto", "Stato Marketing Completo", TipoColonna.TestoLungo,
                        MarketingReportSql.StatoMarketingCompletoContatto("c"), "Privacy", Calcolata: true),
                    new("marketingUltimaScelta", "Ultima scelta marketing", TipoColonna.Lista,
                        MarketingReportSql.UltimaSceltaMarketing("c", data: false), "Privacy", false,
                        ["concesso", "revocato", "in attesa verifica", "negato"]),
                    new("marketingUltimaSceltaIl", "Ultima scelta marketing il", TipoColonna.Data,
                        MarketingReportSql.UltimaSceltaMarketing("c", data: true), "Privacy"),
                    new("marketingEsclusioneTipo", "Tipo esclusione marketing", TipoColonna.Lista,
                        MarketingReportSql.DettaglioEsclusioneContatto("c", "Tipo"), "Privacy", false, ["business", "gdpr"]),
                    new("marketingEsclusioneMotivo", "Motivo esclusione marketing", TipoColonna.Testo,
                        MarketingReportSql.DettaglioEsclusioneContatto("c", "Motivo"), "Privacy"),
                    new("marketingEsclusioneOrigine", "Origine esclusione marketing", TipoColonna.Testo,
                        MarketingReportSql.DettaglioEsclusioneContatto("c", "Origine"), "Privacy"),
                    new("marketingEsclusioneNote", "Note esclusione marketing", TipoColonna.Testo,
                        MarketingReportSql.DettaglioEsclusioneContatto("c", "Note"), "Privacy"),
                    new("marketingEsclusioneDal", "Esclusione marketing dal", TipoColonna.Data,
                        MarketingReportSql.DettaglioEsclusioneContatto("c", "CreatedAt"), "Privacy"),
                    new("marketingEsclusioneScadeIl", "Esclusione marketing scade il", TipoColonna.Data,
                        MarketingReportSql.DettaglioEsclusioneContatto("c", "ScadeIl"), "Privacy"),
                ]);
            }
            else
            {
                colonne.Add(new Colonna("marketingEsclusione", "Esclusione marketing attiva", TipoColonna.Booleano,
                    MarketingReportSql.EsclusoAzienda("a"), "Privacy"));
                var stato = MarketingReportSql.DaNonContattareAzienda("a");
                colonne.Add(new Colonna("marketingStato", "Stato marketing", TipoColonna.Lista,
                    $"CASE WHEN {stato} THEN 'da non contattare' ELSE 'contattabile' END",
                    "Privacy", false, ["contattabile", "da non contattare"], Calcolata: true));
                colonne.Add(new Colonna("marketingStatoCompleto", "Stato Marketing Completo", TipoColonna.TestoLungo,
                    MarketingReportSql.StatoMarketingCompletoAzienda("a"), "Privacy", Calcolata: true));
                colonne.Add(new Colonna("marketingEsclusioneMotivo", "Motivo esclusione marketing", TipoColonna.Testo,
                    MarketingReportSql.DettaglioEsclusioneAzienda("a", "Motivo"), "Privacy"));
                colonne.Add(new Colonna("marketingEsclusioneNote", "Note esclusione marketing", TipoColonna.Testo,
                    MarketingReportSql.DettaglioEsclusioneAzienda("a", "Note"), "Privacy"));
            }
        }
        // Prima dei campi calcolati: un campo calcolato che legge un campo nascosto non compila, quindi non esce.
        var nascosti = FiltraNascosti(colonne, entita == EntitaTipo.Azienda ? LivelliCampi.Azienda : LivelliCampi.Contatto, livelli);
        // Etichetta e visibilità dei campi core cambiate dall'Admin (Object Manager).
        var sovrascritti = await db.EtichetteCampiCore.AsNoTracking().Where(x => x.Entita == entita)
            .ToDictionaryAsync(x => x.Chiave, x => x, StringComparer.OrdinalIgnoreCase, ct);
        for (var i = 0; i < colonne.Count; i++)
            if (sovrascritti.TryGetValue(colonne[i].Key, out var o))
                colonne[i] = colonne[i] with { Label = o.Etichetta ?? colonne[i].Label, DefaultVisibile = o.VisibileInLista ?? colonne[i].DefaultVisibile, Evidenza = o.Colore ?? colonne[i].Evidenza };
        definizioni ??= await db.CampiCalcolati.Where(c => c.Attivo && c.OggettoCustomId == null && c.Entita == entita)
            .OrderBy(c => c.Ordine).ThenBy(c => c.Id).ToListAsync(ct);
        var catalogo = Calcola(colonne, definizioni, nascosti);
        return entita == EntitaTipo.Azienda ? await ConColonneDelContattoPrincipaleAsync(db, catalogo, livelli, ct) : catalogo;
    }

    /// <summary>
    /// Colonne dell'Azienda che riportano un campo calcolato del Contatto principale. Riusano l'SQL già compilato dal catalogo
    /// del Contatto (stessa formula, stesso colore, stessa visibilità), quindi seguono le modifiche dell'Admin; se il campo
    /// manca, è disattivato o non compila, la colonna non c'è.
    /// </summary>
    private static async Task<Catalogo> ConColonneDelContattoPrincipaleAsync(AppDbContext db, Catalogo azienda, LivelliCampi livelli, CancellationToken ct)
    {
        var contatto = await BuildAsync(db, EntitaTipo.Contatto, livelli, null, ct);
        var extra = new List<Colonna>();
        if (contatto.Trova("custom.email_corrisponde_nome") is { } c)
            extra.Add(new Colonna("contattoEmailCorrispondeNome", "Email contatto principale corrisponde al nome", TipoColonna.Testo,
                $"(SELECT {c.Sql} FROM Contatti c WHERE c.AziendaId = a.Id AND c.Principale = 1)", "Contatti",
                Evidenza: c.Evidenza, EvidenzaSeValore: c.EvidenzaSeValore));
        if (extra.Count == 0) return azienda;
        return new Catalogo([.. azienda.Colonne, .. extra], azienda.ErroriCalcolati) { CampiNascosti = azienda.CampiNascosti };
    }

    /// <summary>
    /// La visibilità è obbligatoria: le colonne di relazione leggono i nomi dei record collegati, che l'utente
    /// potrebbe non vedere (piano permessi per record).
    /// </summary>
    public static async Task<Catalogo> BuildCustomAsync(AppDbContext db, int id, IVisibilitaContext vis, List<CampoCalcolato>? definizioni = null, CancellationToken ct = default) =>
        await BuildCustomCoreAsync(db, id, vis, await LivelliCampi.PerUtenteAsync(db, vis, ct), definizioni, ct);

    /// <summary>Come sopra, senza restrizioni di campo: configurazione dell'oggetto (Object Manager, campi calcolati).</summary>
    public static async Task<Catalogo> BuildCustomSenzaRestrizioniAsync(AppDbContext db, int id, IVisibilitaContext vis, List<CampoCalcolato>? definizioni = null, CancellationToken ct = default) =>
        await BuildCustomCoreAsync(db, id, vis, LivelliCampi.Liberi, definizioni, ct);

    internal static async Task<Catalogo> BuildCustomCoreAsync(AppDbContext db, int id, IVisibilitaContext vis, LivelliCampi livelli, List<CampoCalcolato>? definizioni, CancellationToken ct)
    {
        var campi = await db.CampiOggetto.Where(x => x.OggettoCustomId == id && x.Attivo).OrderBy(x => x.Ordine).ToListAsync(ct);
        var colonne = new List<Colonna>
        {
            new("id", "ID", TipoColonna.Numero, "r.Id", "Record"),
            new("name", "Name", TipoColonna.Testo, "r.Titolo", "Record", true),
            // Alias di query mantenuto per le viste e le integrazioni create prima del campo Name.
            new("titolo", "Titolo (compatibilità)", TipoColonna.Testo, "r.Titolo", "Record"),
            new("custom.nome", "Nome", TipoColonna.Testo, "r.Titolo", "Campi custom", true),
            new("createdAt", "Inserito il", TipoColonna.Data, "r.CreatedAt", "Audit") { UsaFusoLocalePerData = true },
            new("updatedAt", "Aggiornato il", TipoColonna.Data, "r.UpdatedAt", "Audit", true) { UsaFusoLocalePerData = true },
        };
        // Name ha già la sua colonna («name»): gli altri campi di sistema (flussi) restano nel catalogo.
        foreach (var field in campi.Where(x => x.Chiave != "name" && ChiaveCampoCatalogoSicura().IsMatch(x.Chiave)))
        {
            var path = $"json_extract(r.CustomFields, '$.\"{field.Chiave}\"')";
            var tipo = TipoColonnaDi(field.Tipo);
            colonne.Add(new Colonna($"custom.{field.Chiave}", field.Etichetta, tipo,
                tipo is TipoColonna.Numero or TipoColonna.Valuta or TipoColonna.Percentuale ? $"CAST({path} AS REAL)" : path, "Campi custom", field.VisibileInLista,
                field.Opzioni is null ? null : JsonSerializer.Deserialize<string[]>(field.Opzioni), Evidenza: field.Colore));
        }
        var nascosti = FiltraNascosti(colonne, LivelliCampi.ScopeOggetto(id), livelli);
        var defs = await db.DefinizioniRelazione.Where(x => x.Attiva && x.SorgenteTipo == "oggetto" && x.SorgenteOggettoId == id).ToListAsync(ct);
        foreach (var def in defs.Where(x => ChiaveSicura().IsMatch(x.Chiave)))
        {
            var expr = def.DestinazioneTipo switch
            {
                "azienda" => $"(SELECT a.RagioneSociale FROM RelazioniOggetto l JOIN Aziende a ON a.Id = l.DestinazioneAziendaId WHERE l.DefinizioneRelazioneId = {def.Id} AND l.SorgenteRecordId = r.Id AND {PermessiModifica.SqlVisibilita(vis, "azienda", "a")})",
                "contatto" => $"(SELECT trim(c.Nome || ' ' || coalesce(c.Cognome, '')) FROM RelazioniOggetto l JOIN Contatti c ON c.Id = l.DestinazioneContattoId WHERE l.DefinizioneRelazioneId = {def.Id} AND l.SorgenteRecordId = r.Id AND {PermessiModifica.SqlVisibilita(vis, "contatto", "c")})",
                _ => $"(SELECT p.Titolo FROM RelazioniOggetto l JOIN RecordOggetto p ON p.Id = l.DestinazioneRecordId WHERE l.DefinizioneRelazioneId = {def.Id} AND l.SorgenteRecordId = r.Id AND {PermessiModifica.SqlVisibilita(vis, "oggetto", "p")})",
            };
            colonne.Add(new Colonna($"{def.Chiave}.titolo", def.Etichetta, TipoColonna.Testo, expr, "Relazioni"));
            if (def.DestinazioneTipo is "azienda" or "contatto")
            {
                var cat = await BuildAsync(db, def.DestinazioneTipo == "azienda" ? EntitaTipo.Azienda : EntitaTipo.Contatto, livelli, null, ct);
                var locali = cat.Colonne.Where(c => def.DestinazioneTipo == "azienda"
                    ? c.Gruppo is "Azienda" or "Campi custom" && !c.Key.Contains('.')
                    : c.Gruppo is "Contatto" or "Verifiche" or "Campi custom" && !c.Key.Contains('.'));
                foreach (var field in locali)
                {
                    var select = def.DestinazioneTipo == "azienda"
                        ? $"SELECT {field.Sql} FROM RelazioniOggetto l JOIN Aziende a ON a.Id = l.DestinazioneAziendaId JOIN Qualifiche q ON q.Id = a.QualificaId"
                        : $"SELECT {field.Sql} FROM RelazioniOggetto l JOIN Contatti c ON c.Id = l.DestinazioneContattoId JOIN Aziende a ON a.Id = c.AziendaId JOIN Qualifiche q ON q.Id = a.QualificaId";
                    colonne.Add(new Colonna($"{def.Chiave}.{field.Key}", $"{def.Etichetta} · {field.Label}", field.Tipo,
                        $"({select} WHERE l.DefinizioneRelazioneId = {def.Id} AND l.SorgenteRecordId = r.Id AND {PermessiModifica.SqlVisibilita(vis, def.DestinazioneTipo, def.DestinazioneTipo == "azienda" ? "a" : "c")})", "Relazioni"));
                }
            }
            else
            {
                var parentFields = await db.CampiOggetto.Where(x => x.OggettoCustomId == def.DestinazioneOggettoId && x.Attivo).ToListAsync(ct);
                foreach (var field in parentFields.Where(x => ChiaveCampoCatalogoSicura().IsMatch(x.Chiave)
                    && !livelli.Nascosto(LivelliCampi.ScopeOggetto(def.DestinazioneOggettoId ?? 0), $"custom.{x.Chiave}")))
                {
                    // Una Lista del record collegato si filtra come testo: le sue opzioni non viaggiano nel catalogo.
                    var kind = field.Tipo == TipoCampo.Lista ? TipoColonna.Testo : TipoColonnaDi(field.Tipo);
                    var path = $"json_extract(p.CustomFields, '$.\"{field.Chiave}\"')";
                    colonne.Add(new Colonna($"{def.Chiave}.custom.{field.Chiave}", $"{def.Etichetta} · {field.Etichetta}", kind,
                        $"(SELECT {path} FROM RelazioniOggetto l JOIN RecordOggetto p ON p.Id = l.DestinazioneRecordId WHERE l.DefinizioneRelazioneId = {def.Id} AND l.SorgenteRecordId = r.Id AND {PermessiModifica.SqlVisibilita(vis, "oggetto", "p")})", "Relazioni"));
                }
            }
        }
        definizioni ??= await db.CampiCalcolati.Where(x => x.Attivo && x.OggettoCustomId == id).OrderBy(x => x.Ordine).ToListAsync(ct);
        return Calcola(colonne, definizioni, nascosti);
    }

    /// <summary>
    /// Toglie dal catalogo le colonne di base che il ruolo non può leggere. La chiave di permesso è quella del campo
    /// dell'entità; le colonne di relazione (con un punto, tranne custom.*) non hanno un proprio permesso: li eredita
    /// il record collegato, filtrato al momento della sua costruzione.
    /// </summary>
    private static bool FiltraNascosti(List<Colonna> colonne, string scope, LivelliCampi livelli)
    {
        var prima = colonne.Count;
        colonne.RemoveAll(c => PermessoDi(c.Key, scope) is { } p && !livelli.Leggibile(p.Oggetto, p.Chiave));
        return colonne.Count < prima;
    }

    private static (string Oggetto, string Chiave)? PermessoDi(string colonna, string scope)
    {
        if (scope == LivelliCampi.Azienda) return (LivelliCampi.Azienda,
            string.Equals(colonna, ChiaveOrdineQualifica, StringComparison.OrdinalIgnoreCase) ? "qualifica" : colonna);
        if (scope == LivelliCampi.Contatto)
            return colonna.StartsWith("azienda.", StringComparison.Ordinal)
                ? PermessoDi(colonna["azienda.".Length..], LivelliCampi.Azienda)
                : ChiaviEmailEscluse.Contains(colonna) ? (LivelliCampi.Contatto, "email")
                : string.Equals(colonna, ChiaveQualificaAzienda, StringComparison.OrdinalIgnoreCase) ? (LivelliCampi.Azienda, "qualifica")
                : (LivelliCampi.Contatto, colonna);
        return colonna.Contains('.') && !colonna.StartsWith("custom.", StringComparison.Ordinal) ? null : (scope, colonna);
    }

    /// <summary>
    /// Aggiunge i campi calcolati al catalogo, compilando le espressioni in ordine di dipendenza.
    /// Un campo che non compila — riferimento mancante, ciclo, funzione non supportata — non entra nel catalogo e
    /// finisce in <see cref="Catalogo.ErroriCalcolati"/>: liste, filtri ed export restano utilizzabili e l'Admin
    /// vede il motivo nella pagina Campi calcolati.
    /// </summary>
    private static Catalogo Calcola(List<Colonna> colonne, List<CampoCalcolato> definizioni, bool nascosti)
    {
        var errori = new List<ErroreCalcolato>();
        // I riferimenti sono le chiavi di colonna complete (custom.<chiave>), come le scrive l'utente.
        var perColonna = definizioni.ToDictionary(d => $"custom.{d.Chiave}", d => d.Chiave, StringComparer.OrdinalIgnoreCase);
        var dipendenze = definizioni.ToDictionary(d => d.Chiave,
            d => Espressione.Riferimenti(d.Espressione).Where(perColonna.ContainsKey).Select(r => perColonna[r])
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            StringComparer.OrdinalIgnoreCase);

        var ordinate = new List<CampoCalcolato>();
        var pronte = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var rimaste = new List<CampoCalcolato>(definizioni);
        while (rimaste.Count > 0)
        {
            var giro = rimaste.Where(d => dipendenze[d.Chiave].All(pronte.Contains)).ToList();
            if (giro.Count == 0) break;
            foreach (var d in giro) { ordinate.Add(d); pronte.Add(d.Chiave); rimaste.Remove(d); }
        }
        foreach (var d in rimaste)
            errori.Add(new ErroreCalcolato(d.Chiave, d.Etichetta,
                $"Ciclo fra campi calcolati: {string.Join(" → ", dipendenze[d.Chiave].Append(d.Chiave).Select(x => $"custom.{x}"))}"));

        var livello = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var esistenti = colonne.Select(c => c.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var d in ordinate)
        {
            var chiave = $"custom.{d.Chiave}";
            var suo = dipendenze[d.Chiave].Select(x => livello.GetValueOrDefault(x)).DefaultIfEmpty(0).Max() + 1;
            if (esistenti.Contains(chiave))
                errori.Add(new ErroreCalcolato(d.Chiave, d.Etichetta, $"Esiste già una colonna «{chiave}»: cambia la chiave"));
            else if (suo > Espressione.LivelliMassimi)
                errori.Add(new ErroreCalcolato(d.Chiave, d.Etichetta, $"Troppi campi calcolati incatenati (massimo {Espressione.LivelliMassimi})"));
            else
            {
                try
                {
                    var sql = Espressione.Compila(d.Espressione, new Catalogo([.. colonne]), d.Tipo);
                    colonne.Add(new Colonna(chiave, d.Etichetta, Mappa(d.Tipo), sql, "Campi calcolati", d.VisibileInLista, null, true, Evidenza: d.Colore, EvidenzaSeValore: d.ColoreSeValore));
                    esistenti.Add(chiave);
                    livello[d.Chiave] = suo;
                }
                catch (EspressioneException ex)
                {
                    errori.Add(new ErroreCalcolato(d.Chiave, d.Etichetta, ex.Message));
                }
            }
        }
        return new Catalogo(colonne, errori) { CampiNascosti = nascosti };
    }

    private static TipoColonna Mappa(TipoCampoCalcolato t) => t switch
    {
        TipoCampoCalcolato.Numero => TipoColonna.Numero,
        TipoCampoCalcolato.Data => TipoColonna.Data,
        TipoCampoCalcolato.Booleano => TipoColonna.Booleano,
        TipoCampoCalcolato.Url => TipoColonna.Url,
        TipoCampoCalcolato.Lista => TipoColonna.Lista,
        TipoCampoCalcolato.TestoLungo => TipoColonna.TestoLungo,
        TipoCampoCalcolato.Valuta => TipoColonna.Valuta,
        TipoCampoCalcolato.Percentuale => TipoColonna.Percentuale,
        TipoCampoCalcolato.DataOra => TipoColonna.DataOra,
        TipoCampoCalcolato.Ora => TipoColonna.Ora,
        _ => TipoColonna.Testo,
    };

    private static List<Colonna> Aziende(string[] qualifiche, List<CampoCustom> campi, List<TipoChiaveEsterna> tipi,
        string a, string prefix, string gruppo, bool conContatti, IReadOnlyList<string>? categorieRuolo = null)
    {
        string K(string k) => prefix + k;
        string L(string l) => prefix == "" ? l : $"{l} (azienda)";
        var cols = new List<Colonna>
        {
            new(K("crmKey"), L("Chiave CRM"), TipoColonna.Testo, $"{a}.CrmKey", gruppo, prefix == ""),
            new(K("ragioneSociale"), L("Ragione sociale"), TipoColonna.Testo, $"{a}.RagioneSociale", gruppo, true),
            new(K("partitaIva"), L("Partita IVA"), TipoColonna.Testo, $"{a}.PartitaIva", gruppo, prefix == ""),
            new(K("qualifica"), L("Qualifica"), TipoColonna.Lista, "q.Nome", gruppo, prefix == "", qualifiche),
            new(K(ChiaveOrdineQualifica), L("Ordine qualifica"), TipoColonna.Numero, "q.Ordine", gruppo,
                prefix == "", Calcolata: true),
            new(K("tipoAzienda"), L("Tipo Azienda"), TipoColonna.Lista, $"{a}.TipoAzienda", gruppo, prefix == "", Enum.GetNames<TipoAzienda>()),
            new(K("fatturato"), L("Fatturato"), TipoColonna.Numero, $"{a}.Fatturato", gruppo, prefix == ""),
            new(K("sito"), L("Sito"), TipoColonna.Url, $"{a}.Sito", gruppo, prefix == ""),
            new(K("telefono"), L("Telefono"), TipoColonna.Testo, $"{a}.Telefono", gruppo),
            new(K("citta"), L("Città"), TipoColonna.Testo, $"{a}.Citta", gruppo, prefix == ""),
            new(K("provincia"), L("Provincia"), TipoColonna.Testo, $"{a}.Provincia", gruppo, prefix == ""),
            new(K("regione"), L("Regione"), TipoColonna.Testo, $"{a}.Regione", gruppo),
            new(K("nazione"), L("Nazione"), TipoColonna.Testo, $"{a}.Nazione", gruppo),
            new(K("paese"), L("Paese"), TipoColonna.Testo, $"{a}.Paese", gruppo),
            new(K("settore"), L("Settore"), TipoColonna.Testo, $"{a}.Settore", gruppo),
            new(K("linkedInAzienda"), L("LinkedIn aziendale"), TipoColonna.Url, $"{a}.LinkedInAzienda", gruppo),
            new(K("confidenza"), L("Confidenza"), TipoColonna.Lista, $"{a}.Confidenza", gruppo, false, ["Alta", "Media", "Bassa"]),
            new(K("fontePrincipale"), L("Fonte principale"), TipoColonna.Url, $"{a}.FontePrincipale", gruppo),
            new(K("note"), L("Note"), TipoColonna.TestoLungo, $"{a}.Note", gruppo),
        };
        foreach (var t in tipi.Where(t => ChiaveSicura().IsMatch(t.Codice)))
            cols.Add(new(K($"chiave.{t.Codice}"), L(t.Nome), TipoColonna.Testo,
                $"(SELECT k.Valore FROM ChiaviEsterne k WHERE k.AziendaId = {a}.Id AND k.TipoId = {t.Id})", "Chiavi esterne"));
        foreach (var c in campi.Where(c => c.Entita == EntitaTipo.Azienda && ChiaveCampoCatalogoSicura().IsMatch(c.Chiave)))
            cols.Add(Custom(c, a, K($"custom.{c.Chiave}"), L(c.Etichetta), prefix == "" ? "Campi custom" : gruppo));
        if (conContatti)
        {
            cols.AddRange(
            [
                new("numeroContatti", "N. contatti", TipoColonna.Numero, $"(SELECT count(*) FROM Contatti c WHERE c.AziendaId = {a}.Id)", "Contatti", true),
                new("contattoPrincipale", "Contatto principale", TipoColonna.Testo,
                    $"(SELECT trim(c.Nome || ' ' || coalesce(c.Cognome, '')) FROM Contatti c WHERE c.AziendaId = {a}.Id AND c.Principale = 1)", "Contatti", true),
                new("contattoPrincipaleId", "Id contatto principale", TipoColonna.Numero,
                    $"(SELECT c.Id FROM Contatti c WHERE c.AziendaId = {a}.Id AND c.Principale = 1)", "Contatti"),
                new("contattoRuolo", "Ruolo contatto principale", TipoColonna.Testo,
                    $"(SELECT c.Ruolo FROM Contatti c WHERE c.AziendaId = {a}.Id AND c.Principale = 1)", "Contatti"),
                // Categoria di ruolo già derivata e salvata sul Contatto (CEO, CFO, IT…): si filtra come lista invece che sul testo del Ruolo.
                new("contattoCategoriaRuolo", "Categoria di ruolo contatto principale", TipoColonna.Lista,
                    $"(SELECT c.CategoriaRuolo FROM Contatti c WHERE c.AziendaId = {a}.Id AND c.Principale = 1)", "Contatti", false,
                    categorieRuolo is null ? null : [.. categorieRuolo]),
                new("contattoEmail", "Email contatto principale", TipoColonna.Email,
                    $"(SELECT c.Email FROM Contatti c WHERE c.AziendaId = {a}.Id AND c.Principale = 1)", "Contatti", true),
                // Stessa regola del campo calcolato «Email Generica» del Contatto: parte locale (prima della @) nell'elenco delle
                // caselle di funzione. Falso se manca il principale o la sua email.
                new("contattoEmailGenerica", "Email contatto principale generica", TipoColonna.Booleano,
                    $"COALESCE((SELECT COALESCE(c.Email, '') <> '' AND instr(c.Email, '@') > 1 AND instr(',{Data.Seeder.PartiLocaliGeneriche},', ',' || lower(substr(trim(c.Email), 1, instr(trim(c.Email), '@') - 1)) || ',') > 0 "
                    + $"FROM Contatti c WHERE c.AziendaId = {a}.Id AND c.Principale = 1), 0)", "Contatti"),
                new("haEmail", "Ha un contatto con email", TipoColonna.Booleano,
                    $"EXISTS (SELECT 1 FROM Contatti c WHERE c.AziendaId = {a}.Id AND c.Email IS NOT NULL)", "Contatti"),
            ]);
            cols.AddRange(Audit(a, "Audit"));
        }
        return cols;
    }

    private static List<Colonna> Contatti(string[] qualifiche, List<CampoCustom> campi, List<TipoChiaveEsterna> tipi,
        IReadOnlyList<string> ruoliCercati, IReadOnlyList<string> categorie)
    {
        // La priorità è la posizione del Ruolo cercato nell'ordine corrente dei Ruoli cercati: si calcola qui, non si salva.
        var priorita = "CASE c.RuoloCercato " + string.Concat(ruoliCercati.Select((n, i) => $"WHEN '{n.Replace("'", "''")}' THEN {i + 1} ")) + "END";
        const string c = "c";
        const string g = "Contatto";
        var colonneAzienda = Aziende(qualifiche, campi, tipi, "a", prefix: "azienda.", gruppo: "Azienda", conContatti: false);
        var azienda = colonneAzienda.Single(x => x.Key == "azienda.ragioneSociale") with { Label = "Azienda" };
        var cols = new List<Colonna>
        {
            new("crmKey", "Chiave CRM", TipoColonna.Testo, "c.CrmKey", g, true),
            new("nomeCompleto", "Nome e cognome", TipoColonna.Testo, "trim(c.Nome || ' ' || coalesce(c.Cognome, ''))", g, true),
            azienda,
            // Sottoquery su c.AziendaId con alias propri: il report riscrive solo c., quindi non serve l'Azienda come istanza.
            new(ChiaveQualificaAzienda, "Qualifica azienda", TipoColonna.Lista,
                "(SELECT qz.Nome FROM Aziende az JOIN Qualifiche qz ON qz.Id = az.QualificaId WHERE az.Id = c.AziendaId)", g, true,
                qualifiche, Calcolata: true),
            new("azienda.id", "Id azienda", TipoColonna.Numero, "a.Id", "Azienda"),
            new("nome", "Nome", TipoColonna.Testo, "c.Nome", g),
            new("cognome", "Cognome", TipoColonna.Testo, "c.Cognome", g),
            new("ruolo", "Ruolo", TipoColonna.Testo, "c.Ruolo", g, true),
            new("email", "Email", TipoColonna.Email, "c.Email", g, true),
            new("tipoEmail", "Tipo email", TipoColonna.Testo, "c.TipoEmail", g),
            new("telefono", "Telefono", TipoColonna.Testo, "c.Telefono", g),
            new("linkedIn", "LinkedIn", TipoColonna.Url, "c.LinkedIn", g),
            new("principale", "Principale", TipoColonna.Booleano, "c.Principale", g),
            new("categoriaRuolo", "Categoria di ruolo", TipoColonna.Lista, "c.CategoriaRuolo", g, false, [.. categorie], Calcolata: true),
            new("ruoloCercato", "Ruolo cercato", TipoColonna.Lista, "c.RuoloCercato", g, false, [.. ruoliCercati]),
            new("prioritaRuolo", "Priorità di ruolo", TipoColonna.Numero, priorita, g),
            new("attivo", "Attivo", TipoColonna.Booleano, "c.Attivo", g),
            new("note", "Note", TipoColonna.TestoLungo, "c.Note", g),
            new("esitoVerificaEmail", "Esito verifica email", TipoColonna.Lista, "c.EsitoVerificaEmail", "Verifiche", true,
                ["safe", "risky", "catch-all", "invalid", "unknown"]),
            new("confidenzaEmail", "Confidenza email", TipoColonna.Numero, "c.ConfidenzaEmail", "Verifiche"),
            new("emailVerificataIl", "Email verificata il", TipoColonna.Data, "c.EmailVerificataIl", "Verifiche"),
            new("linkedInHeadline", "Headline LinkedIn", TipoColonna.Testo, "c.LinkedInHeadline", "Verifiche"),
            new("linkedInLocalita", "Località LinkedIn", TipoColonna.Testo, "c.LinkedInLocalita", "Verifiche"),
            new("linkedInAgganciatoIl", "Agganciato a LinkedIn il", TipoColonna.Data, "c.LinkedInAgganciatoIl", "Verifiche"),
            new("statoImpiego", "Stato impiego", TipoColonna.Lista, "c.StatoImpiego", "Verifiche", false,
                [StatiImpiego.NonVerificato, StatiImpiego.Confermato, StatiImpiego.Cambiato, StatiImpiego.Incerto]),
            new("aziendaAttualeDichiarata", "Azienda attuale dichiarata", TipoColonna.Testo, "c.AziendaAttualeDichiarata", "Verifiche"),
            new("impiegoVerificatoIl", "Impiego verificato il", TipoColonna.Data, "c.ImpiegoVerificatoIl", "Verifiche"),
            new("numeroEmailEscluse", "N. email escluse", TipoColonna.Numero,
                EmailEscluseSql("count(DISTINCT lower(pe.ValoreProposto))"), "Verifiche", Calcolata: true),
            new("emailEscluse", "Email escluse", TipoColonna.Testo,
                $"replace({EmailEscluseSql("group_concat(DISTINCT lower(pe.ValoreProposto))")}, ',', ', ')", "Verifiche", Calcolata: true),
        };
        foreach (var cc in campi.Where(x => x.Entita == EntitaTipo.Contatto && ChiaveCampoCatalogoSicura().IsMatch(x.Chiave)))
            cols.Add(Custom(cc, c, $"custom.{cc.Chiave}", cc.Etichetta, "Campi custom"));
        cols.AddRange(colonneAzienda.Where(x => x.Key != azienda.Key));
        cols.AddRange(Audit(c, "Audit"));
        return cols;
    }

    /// <summary>
    /// Aggregato sulle email escluse a mano dal Contatto: righe di Proposta rifiutate di tipo esclusione manuale, come le legge
    /// la scheda. Gli indirizzi si contano una volta sola senza distinguere maiuscole e minuscole. L'alias <c>pe</c> non
    /// collide con <c>c</c>/<c>a</c>, che il report riscrive.
    /// </summary>
    private static string EmailEscluseSql(string aggregato) =>
        $"(SELECT {aggregato} FROM Proposte pe WHERE pe.Entita = {(int)EntitaTipo.Contatto} AND pe.EntitaId = c.Id " +
        $"AND pe.Campo = 'email' AND pe.Tipo = '{Arricchimento.CampiSpeciali.TipoEsclusioneEmailManuale}' " +
        $"AND pe.Stato = {(int)StatoProposta.Rifiutata} AND pe.ValoreProposto IS NOT NULL)";

    private static Colonna Custom(CampoCustom c, string alias, string key, string label, string gruppo)
    {
        var path = $"json_extract({alias}.CustomFields, '$.\"{c.Chiave}\"')";
        var tipo = TipoColonnaDi(c.Tipo);
        string[]? opzioni = null;
        if (c.Opzioni is not null)
            try { opzioni = JsonSerializer.Deserialize<string[]>(c.Opzioni); } catch (JsonException) { }
        return new Colonna(key, label, tipo, tipo is TipoColonna.Numero or TipoColonna.Valuta or TipoColonna.Percentuale ? $"CAST({path} AS REAL)" : path, gruppo, c.VisibileInLista, opzioni, Evidenza: c.Colore);
    }

    /// <summary>Tipo di colonna (filtri, ordinamento, export) di un campo memorizzato.</summary>
    public static TipoColonna TipoColonnaDi(TipoCampo tipo) => tipo switch
    {
        TipoCampo.Numero => TipoColonna.Numero,
        TipoCampo.TestoLungo => TipoColonna.TestoLungo,
        TipoCampo.Url => TipoColonna.Url,
        TipoCampo.Email => TipoColonna.Email,
        TipoCampo.Lista => TipoColonna.Lista,
        TipoCampo.Data => TipoColonna.Data,
        TipoCampo.Booleano => TipoColonna.Booleano,
        TipoCampo.Valuta => TipoColonna.Valuta,
        TipoCampo.Percentuale => TipoColonna.Percentuale,
        TipoCampo.DataOra => TipoColonna.DataOra,
        TipoCampo.Ora => TipoColonna.Ora,
        TipoCampo.ListaMultipla => TipoColonna.ListaMultipla,
        TipoCampo.Geolocalizzazione => TipoColonna.Geolocalizzazione,
        TipoCampo.Telefono => TipoColonna.Telefono,
        TipoCampo.TestoArea => TipoColonna.TestoLungo,
        TipoCampo.TestoRich => TipoColonna.RichText,
        _ => TipoColonna.Testo,
    };

    private static IEnumerable<Colonna> Audit(string alias, string g) =>
    [
        new("createdAt", "Inserito il", TipoColonna.Data, $"{alias}.CreatedAt", g) { UsaFusoLocalePerData = true },
        new("createdBy", "Inserito da", TipoColonna.Utente, $"{alias}.CreatedBy", g),
        new("updatedAt", "Aggiornato il", TipoColonna.Data, $"{alias}.UpdatedAt", g, true) { UsaFusoLocalePerData = true },
        new("updatedBy", "Aggiornato da", TipoColonna.Utente, $"{alias}.UpdatedBy", g),
    ];
}
