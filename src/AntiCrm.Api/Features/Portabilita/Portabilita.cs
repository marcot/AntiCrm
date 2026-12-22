using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Portabilita;

/// <summary>Errore dell'import o dell'export. <see cref="Mancanti"/> elenca gli oggetti o le relazioni assenti nell'ambiente.</summary>
public sealed class PortabilitaException(string messaggio, IReadOnlyList<string>? mancanti = null) : Exception(messaggio)
{
    public IReadOnlyList<string> Mancanti { get; } = mancanti ?? [];
}

public sealed record BustaPortabile(string Formato, string Nome, bool Condiviso, JsonNode Definizione);

/// <summary>
/// Esportazione e importazione di report e dashboard tra ambienti. Gli id del database locale (oggetti custom,
/// relazioni, record nei filtri) non sono portabili: nel file diventano nomi stabili, e l'import li risolve
/// nell'ambiente di destinazione. Il file è dato non fidato: la validazione è quella dei salvataggi normali.
/// </summary>
public static class ScambioPortabile
{
    public const int Versione = 1;
    public const string FormatoReport = "anticrm.report";
    public const string FormatoDashboard = "anticrm.dashboard";
    public const int MaxByte = 1_000_000;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Sostituisce gli id con i nomi (oggetto «oggetto», relazione «relazione») e rimuove gli id di record dai filtri.</summary>
    public static async Task<JsonNode> EsportaAsync(AppDbContext db, JsonNode definizione, CancellationToken ct)
    {
        var oggetti = await db.OggettiCustom.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Codice, ct);
        var relazioni = await db.DefinizioniRelazione.AsNoTracking().ToDictionaryAsync(x => x.Id, ct);
        var nodo = definizione.DeepClone();
        Esporta(nodo, oggetti, relazioni);
        return nodo;
    }

    /// <summary>Risolve i nomi nei id dell'ambiente di destinazione. Se manca qualcosa, elenca tutto in una volta.</summary>
    public static async Task<JsonNode> RisolviAsync(AppDbContext db, JsonNode definizione, CancellationToken ct)
    {
        var oggetti = await db.OggettiCustom.AsNoTracking().Where(x => x.Attivo && x.EliminatoIl == null).ToListAsync(ct);
        var idPerCodice = oggetti.GroupBy(x => x.Codice).ToDictionary(g => g.Key, g => g.First().Id);
        var codicePerId = oggetti.GroupBy(x => x.Id).ToDictionary(g => g.Key, g => g.First().Codice);
        var relazioni = await db.DefinizioniRelazione.AsNoTracking().Where(x => x.Attiva && x.EliminatoIl == null).ToListAsync(ct);
        var mancanti = new List<string>();
        var nodo = definizione.DeepClone();
        Risolvi(nodo, idPerCodice, codicePerId, relazioni, mancanti);
        if (mancanti.Count > 0)
            throw new PortabilitaException("Questo ambiente non ha tutti gli oggetti o le relazioni del file: creali prima dell'import", mancanti.Distinct().ToList());
        return nodo;
    }

    /// <summary>Legge e verifica la busta: formato, versione, nome e definizione.</summary>
    public static BustaPortabile Leggi(JsonElement corpo, string formatoAtteso)
    {
        if (corpo.GetRawText().Length > MaxByte) throw new PortabilitaException("Il file è troppo grande");
        if (corpo.ValueKind != JsonValueKind.Object) throw new PortabilitaException("Il file non è un'esportazione di AntiCrm");
        var formato = corpo.TryGetProperty("formato", out var f) && f.ValueKind == JsonValueKind.String ? f.GetString() : null;
        if (formato != formatoAtteso)
            throw new PortabilitaException($"Il file non è un {(formatoAtteso == FormatoReport ? "report" : "dashboard")} di AntiCrm");
        var versione = corpo.TryGetProperty("versione", out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 0;
        if (versione != Versione) throw new PortabilitaException("Versione del file non supportata");
        var nome = corpo.TryGetProperty("nome", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString()?.Trim() : null;
        if (string.IsNullOrEmpty(nome)) throw new PortabilitaException("Il file non ha un nome");
        var condiviso = corpo.TryGetProperty("condiviso", out var c) && c.ValueKind == JsonValueKind.True;
        if (!corpo.TryGetProperty("definizione", out var d) || d.ValueKind != JsonValueKind.Object)
            throw new PortabilitaException("Il file non contiene una definizione");
        return new BustaPortabile(formato, nome, condiviso, JsonNode.Parse(d.GetRawText())!);
    }

    /// <summary>Primo nome libero: il nome, poi «nome (importato)», poi «nome (importato N)».</summary>
    public static async Task<string> NomeLiberoAsync(Func<string, Task<bool>> esiste, string nome)
    {
        var candidato = nome;
        var n = 1;
        while (await esiste(candidato))
        {
            n++;
            candidato = n == 2 ? $"{nome} (importato)" : $"{nome} (importato {n - 1})";
        }
        return candidato;
    }

    /// <summary>File JSON scaricabile: busta con formato, versione, data di export e definizione.</summary>
    public static IResult Risposta(string formato, string nome, bool condiviso, JsonNode definizione)
    {
        var busta = new JsonObject
        {
            ["formato"] = formato,
            ["versione"] = Versione,
            ["esportatoIl"] = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
            ["nome"] = nome,
            ["condiviso"] = condiviso,
            ["definizione"] = definizione,
        };
        var bytes = Encoding.UTF8.GetBytes(busta.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        var tipo = formato == FormatoReport ? "report" : "dashboard";
        var nomeFile = new string(nome.Normalize(NormalizationForm.FormD).Where(c => char.IsAsciiLetterOrDigit(c) || c == '-').Take(40).ToArray());
        return Results.File(bytes, "application/json; charset=utf-8", $"anticrm-{tipo}-{(nomeFile.Length == 0 ? tipo : nomeFile)}.json");
    }

    private static void Esporta(JsonNode? nodo, Dictionary<int, string> oggetti, Dictionary<int, DefinizioneRelazione> relazioni)
    {
        switch (nodo)
        {
            case JsonArray arr:
                foreach (var figlio in arr.ToList()) Esporta(figlio, oggetti, relazioni);
                return;
            case JsonObject obj:
                // Id di record: non hanno senso in un altro ambiente.
                if (obj["ids"] is JsonArray) obj.Remove("ids");
                // Riferimenti vuoti (null) non servono nel file.
                foreach (var vuoto in new[] { "oggettoId", "relazioneId" })
                    if (obj.ContainsKey(vuoto) && obj[vuoto] is null) obj.Remove(vuoto);
                if (obj["oggettoId"] is JsonValue ov && ov.TryGetValue<int>(out var oid))
                {
                    if (!oggetti.TryGetValue(oid, out var codice))
                        throw new PortabilitaException("Il report o la dashboard usa un oggetto che non esiste più");
                    obj.Remove("oggettoId");
                    obj["oggetto"] = codice;
                }
                if (obj["relazioneId"] is JsonValue rv && rv.TryGetValue<int>(out var rid))
                {
                    if (!relazioni.TryGetValue(rid, out var r))
                        throw new PortabilitaException("Il report usa una relazione che non esiste più");
                    obj.Remove("relazioneId");
                    obj["relazione"] = new JsonObject
                    {
                        ["chiave"] = r.Chiave,
                        ["sorgenteTipo"] = r.SorgenteTipo,
                        ["sorgenteOggetto"] = NomeOggettoEsportato(r.SorgenteOggettoId, oggetti),
                        ["destinazioneTipo"] = r.DestinazioneTipo,
                        ["destinazioneOggetto"] = NomeOggettoEsportato(r.DestinazioneOggettoId, oggetti),
                    };
                }
                foreach (var figlio in obj.Select(p => p.Value).ToList()) Esporta(figlio, oggetti, relazioni);
                return;
        }
    }

    private static string? NomeOggettoEsportato(int? id, Dictionary<int, string> oggetti) =>
        id is { } i && oggetti.TryGetValue(i, out var codice) ? codice : null;

    private static void Risolvi(JsonNode? nodo, Dictionary<string, int> idPerCodice, Dictionary<int, string> codicePerId,
        List<DefinizioneRelazione> relazioni, List<string> mancanti)
    {
        switch (nodo)
        {
            case JsonArray arr:
                foreach (var figlio in arr.ToList()) Risolvi(figlio, idPerCodice, codicePerId, relazioni, mancanti);
                return;
            case JsonObject obj:
                obj.Remove("ids");
                if (obj["oggetto"] is JsonValue ov && ov.TryGetValue<string>(out var codice))
                {
                    if (idPerCodice.TryGetValue(codice, out var id))
                    {
                        obj.Remove("oggetto");
                        obj["oggettoId"] = id;
                    }
                    else mancanti.Add($"Oggetto «{codice}»");
                }
                if (obj["relazione"] is JsonObject ro)
                {
                    var chiave = ro["chiave"]?.GetValue<string>();
                    var sTipo = ro["sorgenteTipo"]?.GetValue<string>();
                    var sOgg = ro["sorgenteOggetto"]?.GetValue<string>();
                    var dTipo = ro["destinazioneTipo"]?.GetValue<string>();
                    var dOgg = ro["destinazioneOggetto"]?.GetValue<string>();
                    var trovata = relazioni.FirstOrDefault(r => r.Chiave == chiave && r.SorgenteTipo == sTipo && r.DestinazioneTipo == dTipo
                        && NomeOggettoEsportato(r.SorgenteOggettoId, codicePerId) == sOgg
                        && NomeOggettoEsportato(r.DestinazioneOggettoId, codicePerId) == dOgg);
                    if (trovata is not null)
                    {
                        obj.Remove("relazione");
                        obj["relazioneId"] = trovata.Id;
                    }
                    else mancanti.Add($"Relazione «{chiave}» ({sTipo} → {dTipo})");
                }
                foreach (var figlio in obj.Select(p => p.Value).ToList()) Risolvi(figlio, idPerCodice, codicePerId, relazioni, mancanti);
                return;
        }
    }
}
