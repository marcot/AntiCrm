using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Query;
using Microsoft.EntityFrameworkCore;
using AntiCrm.Api.Features.Arricchimento;

namespace AntiCrm.Api.Features.Entita;

/// <summary>Dati di riferimento (qualifiche, campi custom, tipi chiave) caricati una volta per operazione.</summary>
public sealed class Riferimenti
{
    public required Dictionary<string, Qualifica> QualifichePerNome { get; init; }
    public required Dictionary<int, Qualifica> QualifichePerId { get; init; }
    public required Dictionary<(EntitaTipo, string), CampoCustom> Campi { get; init; }
    public required Dictionary<string, TipoChiaveEsterna> Tipi { get; init; }

    public static async Task<Riferimenti> LoadAsync(AppDbContext db, CancellationToken ct = default)
    {
        var q = await db.Qualifiche.ToListAsync(ct);
        var c = await db.CampiCustom.ToListAsync(ct);
        var t = await db.TipiChiaveEsterna.ToListAsync(ct);
        return new Riferimenti
        {
            QualifichePerNome = q.ToDictionary(x => KeyNormalizer.Nome(x.Nome)!, x => x),
            QualifichePerId = q.ToDictionary(x => x.Id),
            Campi = c.ToDictionary(x => (x.Entita, x.Chiave), x => x),
            Tipi = t.ToDictionary(x => x.Codice, x => x),
        };
    }

    public Qualifica? Qualifica(string? nome) =>
        KeyNormalizer.Nome(nome) is { } n ? QualifichePerNome.GetValueOrDefault(n) : null;
}

/// <summary>Record esistente che ha bloccato una scrittura per unicità: l'interfaccia ne offre il link di verifica.
/// <paramref name="Entita"/> è «Azienda», «Contatto» oppure il Developer Name di un oggetto custom.</summary>
public sealed record RecordInConflitto(string Entita, int Id, string Etichetta)
{
    public RecordInConflitto(EntitaTipo entita, int id, string etichetta) : this(entita.ToString(), id, etichetta) { }
}

public sealed class ErroriValidazione : Dictionary<string, string[]>
{
    /// <summary>Per gli errori di unicità, il record esistente da collegare (campo → record), così l'utente può verificarlo.</summary>
    public Dictionary<string, RecordInConflitto> Conflitti { get; } = [];

    public void Add(string campo, string messaggio) =>
        this[campo] = TryGetValue(campo, out var esistenti) ? [.. esistenti, messaggio] : [messaggio];

    /// <summary>Errore di unicità con il record esistente che l'ha causato, per le entità core.</summary>
    public void Conflitto(string campo, string messaggio, EntitaTipo entita, int id, string etichetta) =>
        Conflitto(campo, messaggio, entita.ToString(), id, etichetta);

    /// <summary>Errore di unicità con il record esistente che l'ha causato. Per gli oggetti custom
    /// <paramref name="entita"/> è il Developer Name, cioè il segmento di percorso della scheda.</summary>
    public void Conflitto(string campo, string messaggio, string entita, int id, string etichetta)
    {
        Add(campo, messaggio);
        Conflitti[campo] = new(entita, id, etichetta);
    }
}

/// <summary>
/// Imposta un campo (chiave del catalogo: "ragioneSociale", "custom.x", "chiave.codice"…) a partire da un valore testuale,
/// con normalizzazione e validazione. Le chiavi esterne sono gestite a parte (<see cref="ImpostaChiaveEsterna"/>).
/// </summary>
public static class EntityWriter
{
    public static readonly string[] CampiAzienda =
    [
        "partitaIva", "ragioneSociale", "qualifica", "fatturato", "sito", "telefono", "citta", "provincia",
        "linkedInAzienda", "confidenza", "fontePrincipale", "note", "paese", "regione", "nazione", "settore", "tipoAzienda",
    ];

    public static readonly string[] CampiContatto =
    [
        "nomeCompleto", "nome", "cognome", "ruolo", "email", "tipoEmail", "telefono", "linkedIn", "principale", "attivo", "note",
        "esitoVerificaEmail", "confidenzaEmail", "linkedInHeadline", "linkedInLocalita", "statoImpiego", "aziendaAttualeDichiarata",
    ];

    /// <summary>
    /// P.IVA italiana (11 cifre) oppure estera (prefisso paese + 2–13 caratteri). La cifra di controllo non è
    /// bloccante: i dati delle estrazioni contengono qualche errore, segnalato come avviso dall'import.
    /// </summary>
    public static bool IsPartitaIvaAccettabile(string normalizzata) =>
        normalizzata.All(char.IsAsciiDigit)
            ? normalizzata.Length == 11
            : normalizzata.Length is >= 4 and <= 15 && char.IsAsciiLetterUpper(normalizzata[0]) && char.IsAsciiLetterUpper(normalizzata[1]);

    private static string? Pulisci(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();

    public static void ImpostaAzienda(Azienda a, string campo, string? valore, Riferimenti rif, ErroriValidazione err,
        bool creaQualifica = false, AppDbContext? db = null)
    {
        var v = Pulisci(valore);
        switch (campo)
        {
            case "partitaIva":
                var piva = KeyNormalizer.PartitaIva(v);
                if (piva is not null && !IsPartitaIvaAccettabile(piva)) err.Add(campo, $"Partita IVA non valida: {v}");
                else a.PartitaIva = piva;
                break;
            case "ragioneSociale":
                if (v is null) err.Add(campo, "La ragione sociale è obbligatoria");
                else a.RagioneSociale = v;
                break;
            case "qualifica":
                var q = v is null ? rif.Qualifica(Domain.Qualifica.DaValutare) : rif.Qualifica(v);
                if (q is null && creaQualifica && db is not null && v is not null)
                {
                    q = new Qualifica { Nome = v, Ordine = rif.QualifichePerNome.Values.Max(x => x.Ordine) + 10 };
                    db.Qualifiche.Add(q);
                    rif.QualifichePerNome[KeyNormalizer.Nome(v)!] = q;
                }
                if (q is null) err.Add(campo, $"Qualifica sconosciuta: {v}");
                // Già quella: l'Azienda caricata traccia la sua Qualifica, e un'altra istanza con lo stesso Id non si può agganciare.
                else if (q.Id != 0 && q.Id == a.QualificaId) { }
                else if (q.Id == 0) a.Qualifica = q;
                else { a.QualificaId = q.Id; a.Qualifica = q; }
                break;
            case "fatturato":
                if (v is null) a.Fatturato = null;
                else if (NumeriItaliani.Parse(v) is { } f) a.Fatturato = f;
                else err.Add(campo, $"Numero non valido: {v}");
                break;
            case "sito": a.Sito = v; break;
            case "telefono": a.Telefono = v; break;
            case "citta": a.Citta = v; break;
            case "provincia":
                var sigla = Province.Sigla(v);
                if (v is not null && sigla is null) err.Add(campo, $"Provincia non riconosciuta: {v}");
                else
                {
                    a.Provincia = sigla;
                    a.Regione = Province.RegioneDaSigla(sigla);
                }
                break;
            case "regione": a.Regione = v; break;
            case "nazione": a.Nazione = v ?? "Italia"; break;
            case "paese":
                if (v is not null && (v.Length != 2 || v.Any(ch => !char.IsLetter(ch)))) err.Add(campo, "Il Paese deve essere un codice ISO di due lettere");
                else a.Paese = v?.ToUpperInvariant();
                break;
            case "settore": a.Settore = v; break;
            case "tipoAzienda":
                if (v is null) a.TipoAzienda = null;
                else if (TipoAziendaParser.TryParse(v, out var tipo)) a.TipoAzienda = tipo;
                else err.Add(campo, $"Tipo Azienda non valido: {v}");
                break;
            case "linkedInAzienda": a.LinkedInAzienda = v; break;
            case "confidenza":
                var c = v is null ? null : CultureInfo.GetCultureInfo("it-IT").TextInfo.ToTitleCase(v.ToLowerInvariant());
                if (c is not null and not ("Alta" or "Media" or "Bassa")) err.Add(campo, $"Confidenza non valida: {v}");
                else a.Confidenza = c;
                break;
            case "fontePrincipale": a.FontePrincipale = v; break;
            case "note": a.Note = v; break;
            default:
                if (campo.StartsWith("custom."))
                    a.CustomFields = ImpostaCustom(a.CustomFields, EntitaTipo.Azienda, campo[7..], v, rif, err, campo);
                else err.Add(campo, $"Campo sconosciuto: {campo}");
                break;
        }
    }

    /// <summary>Campi del Contatto (chiavi del writer) che la cancellazione GDPR rimuove: non si possono reinserire.</summary>
    public static readonly string[] CampiPersonaliContatto = ["email", "telefono", "tipoEmail", "esitoVerificaEmail", "confidenzaEmail"];

    public static void ImpostaContatto(Contatto c, string campo, string? valore, Riferimenti rif, ErroriValidazione err)
    {
        var v = Pulisci(valore);
        if (v is not null && c.CancellazioneGdprIl is not null && CampiPersonaliContatto.Contains(campo))
        {
            err.Add(campo, "Contatto cancellato su richiesta dell'interessato: non si possono reinserire i dati di contatto");
            return;
        }
        switch (campo)
        {
            case "nomeCompleto":
                if (v is null) { err.Add(campo, "Il nome è obbligatorio"); break; }
                var (n, cg) = KeyNormalizer.SeparaNome(v);
                c.Nome = n;
                c.Cognome = cg;
                break;
            case "nome":
                if (v is null) err.Add(campo, "Il nome è obbligatorio");
                else c.Nome = v;
                break;
            case "cognome": c.Cognome = v; break;
            case "ruolo":
                c.Ruolo = v;
                c.CategoriaRuolo = CategorieRuolo.Di(v);
                c.RuoloCercato = Arricchimento.RuoliCercati.Di(v);
                break;
            case "email":
                var e = ValoriCampo.Email(v);
                if (!string.IsNullOrWhiteSpace(v) && e is null)
                    err.Add(campo, $"Email non valida: {v}");
                else c.Email = e;
                break;
            case "tipoEmail": c.TipoEmail = v; break;
            case "telefono": c.Telefono = v; break;
            case "linkedIn": c.LinkedIn = v; break;
            case "principale": c.Principale = Bool(v) ?? false; break;
            case "attivo": c.Attivo = Bool(v) ?? true; break;
            case "note": c.Note = v; break;
            case "esitoVerificaEmail": c.EsitoVerificaEmail = v?.ToLowerInvariant(); break;
            case "confidenzaEmail":
                if (v is null) c.ConfidenzaEmail = null;
                else if (int.TryParse(v, out var ce) && ce is >= 0 and <= 100) c.ConfidenzaEmail = ce;
                else err.Add(campo, $"Confidenza non valida: {v}");
                break;
            case "linkedInHeadline": c.LinkedInHeadline = v; break;
            case "linkedInLocalita": c.LinkedInLocalita = v; break;
            case "statoImpiego":
                var s = v ?? StatiImpiego.NonVerificato;
                if (s is not (StatiImpiego.NonVerificato or StatiImpiego.Confermato or StatiImpiego.Cambiato or StatiImpiego.Incerto))
                    err.Add(campo, $"Stato impiego non valido: {v}");
                else c.StatoImpiego = s;
                break;
            case "aziendaAttualeDichiarata": c.AziendaAttualeDichiarata = v; break;
            default:
                if (campo.StartsWith("custom."))
                    c.CustomFields = ImpostaCustom(c.CustomFields, EntitaTipo.Contatto, campo[7..], v, rif, err, campo);
                else err.Add(campo, $"Campo sconosciuto: {campo}");
                break;
        }
    }

    public static string? LeggiAzienda(Azienda a, string campo, Riferimenti rif) => campo switch
    {
        "partitaIva" => a.PartitaIva,
        "ragioneSociale" => a.RagioneSociale,
        "qualifica" => a.Qualifica?.Nome ?? rif.QualifichePerId.GetValueOrDefault(a.QualificaId)?.Nome,
        "fatturato" => a.Fatturato?.ToString(CultureInfo.InvariantCulture),
        "sito" => a.Sito,
        "telefono" => a.Telefono,
        "citta" => a.Citta,
        "provincia" => a.Provincia,
        "regione" => a.Regione,
        "nazione" => a.Nazione,
        "paese" => a.Paese,
        "settore" => a.Settore,
        "tipoAzienda" => a.TipoAzienda?.ToString(),
        "linkedInAzienda" => a.LinkedInAzienda,
        "confidenza" => a.Confidenza,
        "fontePrincipale" => a.FontePrincipale,
        "note" => a.Note,
        _ when campo.StartsWith("custom.") => LeggiCustom(a.CustomFields, campo[7..]),
        _ => null,
    };

    public static string? LeggiContatto(Contatto c, string campo) => campo switch
    {
        "nomeCompleto" => c.NomeCompleto,
        "nome" => c.Nome,
        "cognome" => c.Cognome,
        "ruolo" => c.Ruolo,
        "email" => c.Email,
        "tipoEmail" => c.TipoEmail,
        "telefono" => c.Telefono,
        "linkedIn" => c.LinkedIn,
        "principale" => c.Principale ? "true" : "false",
        "attivo" => c.Attivo ? "true" : "false",
        "note" => c.Note,
        "esitoVerificaEmail" => c.EsitoVerificaEmail,
        "confidenzaEmail" => c.ConfidenzaEmail?.ToString(CultureInfo.InvariantCulture),
        "linkedInHeadline" => c.LinkedInHeadline,
        "linkedInLocalita" => c.LinkedInLocalita,
        "statoImpiego" => c.StatoImpiego,
        "aziendaAttualeDichiarata" => c.AziendaAttualeDichiarata,
        _ when campo.StartsWith("custom.") => LeggiCustom(c.CustomFields, campo[7..]),
        _ => null,
    };

    private static bool? Bool(string? v) => v?.ToLowerInvariant() switch
    {
        null => null,
        "true" or "1" or "sì" or "si" or "yes" or "x" => true,
        _ => false,
    };

    public static string? LeggiCustom(string json, string chiave)
    {
        try
        {
            var o = JsonNode.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json) as JsonObject;
            return o?[chiave] switch
            {
                null => null,
                JsonValue jv when jv.GetValueKind() == JsonValueKind.String => jv.GetValue<string>(),
                var n => n.ToJsonString(),
            };
        }
        catch (JsonException) { return null; }
    }

    public static Dictionary<string, object?> CustomComeDizionario(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, object?>>(string.IsNullOrWhiteSpace(json) ? "{}" : json) ?? [];
        }
        catch (JsonException) { return []; }
    }

    public static void ImpostaAutoNumero(Azienda a, string chiave, string valore) => a.CustomFields = ImpostaAuto(a.CustomFields, chiave, valore);
    public static void ImpostaAutoNumero(Contatto c, string chiave, string valore) => c.CustomFields = ImpostaAuto(c.CustomFields, chiave, valore);

    private static string ImpostaAuto(string json, string chiave, string valore)
    {
        var obj = JsonNode.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json) as JsonObject ?? [];
        obj[chiave] = valore;
        return obj.ToJsonString();
    }

    private static string ImpostaCustom(string json, EntitaTipo entita, string chiave, string? v, Riferimenti rif,
        ErroriValidazione err, string campo)
    {
        if (!rif.Campi.TryGetValue((entita, chiave), out var def))
        {
            err.Add(campo, $"Campo custom sconosciuto: {chiave}");
            return json;
        }
        JsonObject o;
        try { o = JsonNode.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json) as JsonObject ?? []; }
        catch (JsonException) { o = []; }
        if (v is null) { o.Remove(chiave); return o.ToJsonString(); }
        switch (def.Tipo)
        {
            case TipoCampo.Numero:
                if (NumeriItaliani.Parse(v) is { } d) o[chiave] = d;
                else { err.Add(campo, $"{def.Etichetta}: numero non valido ({v})"); return json; }
                break;
            case TipoCampo.Valuta:
            case TipoCampo.Percentuale:
                if (NumeriItaliani.Parse(v) is { } amount) o[chiave] = amount;
                else { err.Add(campo, $"{def.Etichetta}: numero non valido ({v})"); return json; }
                break;
            case TipoCampo.Lista:
                var opzioni = def.Opzioni is null ? [] : JsonSerializer.Deserialize<string[]>(def.Opzioni) ?? [];
                var match = opzioni.FirstOrDefault(x => string.Equals(x, v, StringComparison.OrdinalIgnoreCase));
                if (opzioni.Length > 0 && match is null) { err.Add(campo, $"{def.Etichetta}: valore non ammesso ({v})"); return json; }
                o[chiave] = match ?? v;
                break;
            case TipoCampo.Data:
                if (ValoriCampo.Data(v) is { } data) o[chiave] = data;
                else { err.Add(campo, $"{def.Etichetta}: data non valida ({v}), usa GG/MM/AAAA"); return json; }
                break;
            case TipoCampo.Booleano:
                if (ValoriCampo.Booleano(v) is { } b) o[chiave] = b;
                else { err.Add(campo, $"{def.Etichetta}: usa Sì o No ({v})"); return json; }
                break;
            case TipoCampo.Email:
                if (ValoriCampo.Email(v) is { } email) o[chiave] = email;
                else { err.Add(campo, $"{def.Etichetta}: email non valida ({v})"); return json; }
                break;
            case TipoCampo.DataOra:
                if (ValoriCampo.DataOra(v) is { } dataOra) o[chiave] = dataOra;
                else { err.Add(campo, $"{def.Etichetta}: data e ora non valide ({v})"); return json; }
                break;
            case TipoCampo.Ora:
                if (ValoriCampo.Ora(v) is { } ora) o[chiave] = ora;
                else { err.Add(campo, $"{def.Etichetta}: ora non valida ({v})"); return json; }
                break;
            case TipoCampo.ListaMultipla:
                var valori = def.Opzioni is null ? null : JsonSerializer.Deserialize<string[]>(def.Opzioni);
                if (ValoriCampo.ListaMultipla(v, valori) is { } multi) o[chiave] = JsonNode.Parse(multi);
                else { err.Add(campo, $"{def.Etichetta}: selezioni non valide ({v})"); return json; }
                break;
            case TipoCampo.Geolocalizzazione:
                if (ValoriCampo.Geolocalizzazione(v) is { } posizione) o[chiave] = JsonNode.Parse(posizione);
                else { err.Add(campo, $"{def.Etichetta}: usa latitudine,longitudine ({v})"); return json; }
                break;
            case TipoCampo.AutoNumero:
                err.Add(campo, $"{def.Etichetta}: il valore è generato dal sistema");
                return json;
            case TipoCampo.TestoArea when v.Length > 255:
                err.Add(campo, $"{def.Etichetta}: massimo 255 caratteri");
                return json;
            case TipoCampo.TestoRich:
                o[chiave] = ValoriCampo.SanitizzaRichText(v);
                break;
            default:
                o[chiave] = v;
                break;
        }
        return o.ToJsonString();
    }

    /// <summary>Imposta (o rimuove se vuota) la chiave esterna di un tipo, normalizzata secondo il tipo.</summary>
    public static void ImpostaChiaveEsterna(Azienda a, string codice, string? valore, Riferimenti rif, ErroriValidazione err)
    {
        if (!rif.Tipi.TryGetValue(codice, out var tipo)) { err.Add($"chiave.{codice}", $"Tipo di chiave esterna sconosciuto: {codice}"); return; }
        var norm = KeyNormalizer.Applica(tipo.Normalizzazione, valore);
        var esistente = a.ChiaviEsterne.FirstOrDefault(k => k.TipoId == tipo.Id);
        if (norm is null)
        {
            if (esistente is not null) a.ChiaviEsterne.Remove(esistente);
            return;
        }
        if (esistente is null) a.ChiaviEsterne.Add(new ChiaveEsterna { TipoId = tipo.Id, Tipo = tipo, Valore = norm });
        else esistente.Valore = norm;
    }
}
