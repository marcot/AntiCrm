using System.Globalization;
using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Sicurezza;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Entita;

/// <summary>Il record non è scrivibile: campi non validi, oppure un valore Unico già usato (<see cref="Conflitto"/>).</summary>
public sealed class OggettoException(string messaggio, bool conflitto = false, string? campo = null,
    int conflittoId = 0, string? conflittoEtichetta = null) : Exception(messaggio)
{
    public bool Conflitto { get; } = conflitto;
    /// <summary>Campo Unico che ha causato il conflitto: l'interfaccia mostra il link sotto quel campo.</summary>
    public string? Campo { get; } = campo;
    public int ConflittoId { get; } = conflittoId;
    public string? ConflittoEtichetta { get; } = conflittoEtichetta;
}

/// <summary>
/// Scrittura di un record di oggetto custom, usata da creazione, modifica e aggiornamento massivo: unisce i campi omessi
/// (PUT parziale), valida per tipo, controlla i campi Unico, esegue le regole e assegna gli AutoNumero.
/// Non salva: transazione e relazioni restano al chiamante.
/// </summary>
public sealed class RecordOggettoWriter(AppDbContext db, RegoleValidazioneService regole, IVisibilitaContext vis)
{
    /// <summary>"nome" è l'alias legacy di "name": va normalizzato prima della scrittura.</summary>
    public static Dictionary<string, JsonElement> Normalizza(Dictionary<string, JsonElement> campi)
    {
        var input = new Dictionary<string, JsonElement>(campi, StringComparer.OrdinalIgnoreCase);
        if (!input.ContainsKey("name") && input.TryGetValue("nome", out var legacyName)) input["name"] = legacyName;
        input.Remove("nome");
        return input;
    }

    public async Task ApplicaAsync(int tipo, RecordOggetto record, Dictionary<string, JsonElement> campi, List<CampoOggetto> fields, CancellationToken ct, bool allowUnknownFields = false)
    {
        var precedenti = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(record.CustomFields) ?? [];
        // Fase 7, sicurezza di campo: un campo nascosto o in sola lettura per il ruolo di chi scrive non cambia.
        // Un valore uguale a quello attuale non è una modifica.
        var livelli = await LivelliCampi.PerUtenteAsync(db, vis, ct);
        var scope = LivelliCampi.ScopeOggetto(tipo);
        foreach (var (chiaveRicevuta, nuovo) in campi)
        {
            // La chiave si risolve sul campo reale: una chiave che non corrisponde a un campo è rifiutata dalla validazione sotto.
            if (fields.FirstOrDefault(f => string.Equals(f.Chiave, chiaveRicevuta, StringComparison.OrdinalIgnoreCase)) is not { } campo) continue;
            var chiave = campo.Chiave;
            var permesso = LivelliCampi.ChiaveCampoOggetto(chiave);
            if (livelli.Modificabile(scope, permesso)) continue;
            var attuale = precedenti.TryGetValue(chiave, out var vecchio) ? vecchio.GetRawText() : "null";
            if (nuovo.GetRawText() == attuale) continue;
            if (livelli.RifiutoScrittura(scope, permesso, campo.Etichetta) is { } rifiuto) throw new OggettoException(rifiuto, campo: chiave);
        }
        var input = new Dictionary<string, JsonElement>(campi, StringComparer.OrdinalIgnoreCase);
        // Un PUT può essere parziale: le regole devono vedere lo stato finale, non NULL per ogni campo omesso.
        foreach (var old in precedenti.Where(x => fields.Any(f => f.Chiave == x.Key)))
            if (!input.ContainsKey(old.Key)) input[old.Key] = old.Value.Clone();
        if (Validazione(input, fields, "name", allowUnknownFields) is not { } dati) throw new OggettoException("Campi mancanti, sconosciuti o non validi");
        if (await DuplicatoAsync(tipo, record.Id, fields, dati, ct) is { } doppio)
            throw new OggettoException(doppio.Messaggio, conflitto: true, doppio.Campo, doppio.Id, doppio.Etichetta);
        var regolaErrori = new ErroriValidazione();
        await regole.VerificaOggettoAsync(tipo, record.Id, Convert.ToString(dati["name"], CultureInfo.InvariantCulture)!, dati, regolaErrori, ct);
        if (regolaErrori.Count > 0) throw new ValidazioneException(regolaErrori);
        foreach (var old in precedenti.Where(x => !fields.Any(f => f.Chiave == x.Key))) dati[old.Key] = old.Value;
        ApplicaAutoNumeri(fields, dati, precedenti);
        record.CustomFields = JsonSerializer.Serialize(dati);
        record.Titolo = dati["name"]!.ToString()!;
    }

    private static Dictionary<string, object?>? Validazione(Dictionary<string, JsonElement> input, List<CampoOggetto> fields, string titolo, bool allowUnknownFields = false)
    {
        var defs = fields.ToDictionary(x => x.Chiave);
        if (!allowUnknownFields && input.Keys.Any(k => !defs.ContainsKey(k))) return null;
        var output = new Dictionary<string, object?>();
        foreach (var c in fields)
        {
            var has = input.TryGetValue(c.Chiave, out var value) && value.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined);
            if (!has || value.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(value.GetString()))
            {
                if (c.Tipo == TipoCampo.AutoNumero) continue;
                if (c.Obbligatorio) return null;
                continue;
            }
            if (!Converti(c, value, out var convertito)) return null;
            output[c.Chiave] = convertito;
        }
        // Campi custom (non definiti nel tipo) vengono mantenuti solo per oggetti di sistema (Lead/Opportunità)
        if (allowUnknownFields)
        {
            foreach (var k in input.Keys.Where(k => !defs.ContainsKey(k)))
            {
                var v = input[k];
                output[k] = v.ValueKind == JsonValueKind.String ? v.GetString()!
                    : v.ValueKind is JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False
                        ? Convert.ToString(v.GetRawText(), CultureInfo.InvariantCulture)
                        : v.ToString();
            }
        }
        return output.TryGetValue(titolo, out var title) && title is string { Length: > 0 } ? output : null;
    }

    /// <summary>Valore di un campo nel formato salvato nel JSON del record, o false se non è valido per il tipo.</summary>
    internal static bool Converti(CampoOggetto c, JsonElement value, out object? v)
    {
        v = null;
        switch (c.Tipo)
        {
            case TipoCampo.Numero:
            case TipoCampo.Valuta:
            case TipoCampo.Percentuale:
                if (value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var d)) v = d;
                else if (value.ValueKind == JsonValueKind.String && decimal.TryParse(value.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var n)) v = n;
                // Una percentuale fuori da 0–100 non è un valore valido (come nel vecchio percorso delle opportunità).
                if (c.Tipo == TipoCampo.Percentuale && v is decimal pct && pct is < 0 or > 100) return false;
                break;
            case TipoCampo.Lista:
                if (value.ValueKind == JsonValueKind.String && c.Opzioni is not null && JsonSerializer.Deserialize<string[]>(c.Opzioni)!.Contains(value.GetString())) v = value.GetString()!;
                break;
            case TipoCampo.ListaMultipla:
                if (value.ValueKind == JsonValueKind.Array)
                {
                    var valori = value.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToArray();
                    var opzioni = c.Opzioni is null ? [] : JsonSerializer.Deserialize<string[]>(c.Opzioni) ?? [];
                    if (valori.Distinct(StringComparer.OrdinalIgnoreCase).Count() == valori.Length && valori.All(x => opzioni.Contains(x))) v = valori;
                }
                else if (value.ValueKind == JsonValueKind.String)
                {
                    var opzioni = c.Opzioni is null ? null : JsonSerializer.Deserialize<string[]>(c.Opzioni);
                    if (ValoriCampo.ListaMultipla(value.GetString(), opzioni) is { } lista) v = JsonSerializer.Deserialize<string[]>(lista);
                }
                break;
            case TipoCampo.Geolocalizzazione:
                if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty("latitude", out var lat) && value.TryGetProperty("longitude", out var lon)
                    && lat.TryGetDouble(out var latitude) && lon.TryGetDouble(out var longitude) && latitude is >= -90 and <= 90 && longitude is >= -180 and <= 180)
                    v = new { latitude, longitude };
                else if (value.ValueKind == JsonValueKind.String && ValoriCampo.Geolocalizzazione(value.GetString()) is { } posizione) v = JsonSerializer.Deserialize<JsonElement>(posizione);
                break;
            case TipoCampo.Booleano:
                if (value.ValueKind is JsonValueKind.True or JsonValueKind.False) v = value.GetBoolean();
                else if (value.ValueKind == JsonValueKind.String && ValoriCampo.Booleano(value.GetString()) is { } b) v = b;
                break;
            case TipoCampo.Data:
                if (value.ValueKind == JsonValueKind.String) v = ValoriCampo.Data(value.GetString());
                break;
            case TipoCampo.DataOra:
                if (value.ValueKind == JsonValueKind.String) v = ValoriCampo.DataOra(value.GetString());
                break;
            case TipoCampo.Ora:
                if (value.ValueKind == JsonValueKind.String) v = ValoriCampo.Ora(value.GetString());
                break;
            case TipoCampo.AutoNumero:
                break;
            case TipoCampo.TestoArea:
                if (value.ValueKind == JsonValueKind.String && value.GetString()!.Length <= 255) v = value.GetString()!.Trim();
                break;
            case TipoCampo.TestoRich:
                if (value.ValueKind == JsonValueKind.String) v = ValoriCampo.SanitizzaRichText(value.GetString()!.Trim());
                break;
            case TipoCampo.Email:
                if (value.ValueKind == JsonValueKind.String) v = ValoriCampo.Email(value.GetString());
                break;
            default:
                if (value.ValueKind == JsonValueKind.String) v = value.GetString()!.Trim();
                break;
        }
        return v is not null;
    }

    private static void ApplicaAutoNumeri(List<CampoOggetto> fields, Dictionary<string, object?> dati,
        Dictionary<string, JsonElement>? precedenti = null)
    {
        foreach (var field in fields.Where(x => x.Tipo == TipoCampo.AutoNumero && (precedenti is null || !precedenti.ContainsKey(x.Chiave))))
        {
            var numero = field.ProssimoAutoNumero ?? 1;
            field.ProssimoAutoNumero = numero + 1;
            var formato = string.IsNullOrWhiteSpace(field.FormatoAutoNumero) ? "{0}" : field.FormatoAutoNumero;
            dati[field.Chiave] = string.Format(CultureInfo.InvariantCulture, formato, numero);
        }
    }

    /// <summary>Record esistente che ha già il valore di un campo Unico: messaggio e riferimento per il link.</summary>
    private sealed record Duplicato(string Messaggio, string Campo, int Id, string Etichetta);

    /// <summary>Record esistente se un campo Unico ha già lo stesso valore su un altro record del tipo.</summary>
    private async Task<Duplicato?> DuplicatoAsync(int tipo, int escludi, List<CampoOggetto> fields,
        Dictionary<string, object?> dati, CancellationToken ct)
    {
        foreach (var c in fields.Where(f => f.Unico && dati.GetValueOrDefault(f.Chiave) is not null))
        {
            var path = $"$.\"{c.Chiave}\"";
            var valore = Convert.ToString(dati[c.Chiave], CultureInfo.InvariantCulture)!;
            var id = await db.Database.SqlQuery<int>($"""
                SELECT Id AS Value FROM RecordOggetto
                WHERE OggettoCustomId = {tipo} AND Id <> {escludi} AND lower(CAST(json_extract(CustomFields, {path}) AS TEXT)) = lower({valore})
                """).FirstOrDefaultAsync(ct);
            if (id != 0)
            {
                var altro = await db.RecordOggetto.AsNoTracking().Where(x => x.Id == id)
                    .Select(x => new { x.Id, x.Titolo }).FirstOrDefaultAsync(ct);
                if (altro is null)
                    return new($"{c.Etichetta} «{valore}» è già usato da un altro record", c.Chiave, 0, "");
                return new($"{c.Etichetta} «{valore}» è già usato da «{altro.Titolo}»", c.Chiave, altro.Id, altro.Titolo);
            }
        }
        return null;
    }
}
