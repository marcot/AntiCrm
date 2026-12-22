using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AntiCrm.Api.Features.Assistente;

/// <summary>
/// Rende leggibili su WhatsApp i dati e le anteprime che l'assistente web mostra come tabelle: righe numerate, niente JSON.
/// Chat di testo: poche righe, il resto si vede in AntiCrm.
/// </summary>
public static partial class WhatsAppFormattazione
{
    public const int MaxRighe = 10;
    private const int MaxValore = 80;
    private const int MaxCorpoEmail = 600;

    /// <summary>
    /// Link breve alla scheda di un record (vedi <see cref="AntiCrm.Api.Infrastructure.LinkBrevi"/>): indirizzo dell'app più
    /// un percorso di pochi caratteri, per esempio <c>https://crm.example.it/c/3278</c>. Tipi sconosciuti non hanno link.
    /// Il tipo è quello dei dati dell'assistente: Azienda, Contatto, Oggetto (con il codice dell'oggetto custom) o Job.
    /// </summary>
    public static string? UrlRecord(string? baseUrl, string? tipo, long id, string? oggetto = null)
    {
        if (string.IsNullOrWhiteSpace(baseUrl)) return null;
        return AntiCrm.Api.Infrastructure.LinkBrevi.Percorso(tipo, id, oggetto) is { } percorso ? baseUrl.TrimEnd('/') + percorso : null;
    }

    public static string Dati(string? datiJson, string? baseUrl = null)
    {
        if (string.IsNullOrWhiteSpace(datiJson)) return "";
        try { return Elenco(JsonDocument.Parse(datiJson).RootElement, baseUrl); }
        catch (JsonException) { return ""; }
    }

    /// <summary>Anteprima di una proposta, in base al tipo. Un tipo o una forma che non si conoscono non producono testo.</summary>
    public static string Proposta(string tipo, string? anteprimaJson, string? baseUrl = null)
    {
        if (string.IsNullOrWhiteSpace(anteprimaJson)) return "";
        try
        {
            var radice = JsonDocument.Parse(anteprimaJson).RootElement;
            return tipo switch
            {
                "report" or "vista" => Elenco(radice, baseUrl),
                "aggiornamento_massivo" => Massivo(radice),
                "email" => Email(radice),
                _ => "",
            };
        }
        catch (JsonException) { return ""; }
    }

    public static string Conferma(int id) =>
        $"Per confermare scrivi CONFERMA {id} seguito dal tuo PIN di sei cifre, per esempio: CONFERMA {id} 123456. "
        + $"La proposta scade tra {(int)AssistenteService.DurataConferma.TotalMinutes} minuti; se non la vuoi, ignorala e non cambia nulla.";

    private static string Elenco(JsonElement radice, string? baseUrl)
    {
        if (radice.ValueKind != JsonValueKind.Object) return "";
        var colonne = Colonne(radice);
        if (!Prendi(radice, "rows", "righe", out var righe) || righe.ValueKind != JsonValueKind.Array) return "";
        var totale = Prendi(radice, "total", "Total", out var t) && t.ValueKind == JsonValueKind.Number ? t.GetInt64() : righe.GetArrayLength();
        var sb = new StringBuilder();
        var n = 0;
        var indice = -1;
        foreach (var riga in righe.EnumerateArray())
        {
            indice++;
            if (n == MaxRighe) break;
            var valori = Valori(riga, colonne);
            if (valori.Count == 0) continue;
            n++;
            sb.Append(n).Append(". *").Append(valori[0].Valore).Append('*');
            var altri = valori.Skip(1).Where(v => v.Valore != "-").Select(v => $"{v.Etichetta}: {v.Valore}").ToList();
            if (altri.Count > 0) sb.Append(" — ").Append(string.Join(" · ", altri));
            sb.Append('\n');
            if (LinkDellaRiga(radice, riga, indice, valori[0].Etichetta, baseUrl) is { } url) sb.Append("   ").Append(url).Append('\n');
        }
        if (n == 0) return totale == 0 ? "Nessun risultato." : "";
        if (totale > n) sb.Append($"…e altri {totale - n} (totale {totale}). L'elenco completo è in AntiCrm.");
        return sb.ToString().TrimEnd();
    }

    /// <summary>
    /// Link alla scheda della riga: dai <c>links</c> di un'analisi (di preferenza quello della prima colonna) oppure
    /// dall'<c>id</c> della riga di una ricerca. Le righe senza un record riconoscibile restano senza link.
    /// </summary>
    private static string? LinkDellaRiga(JsonElement radice, JsonElement riga, int indice, string primaColonna, string? baseUrl)
    {
        if (Prendi(radice, "links", "links", out var links) && links.ValueKind == JsonValueKind.Array && indice < links.GetArrayLength())
        {
            var perRiga = links[indice];
            if (perRiga.ValueKind == JsonValueKind.Object)
            {
                JsonElement? scelto = Prendi(perRiga, primaColonna, primaColonna, out var primo) ? primo : null;
                if (scelto is null) foreach (var p in perRiga.EnumerateObject()) { scelto = p.Value; break; }
                if (scelto is { ValueKind: JsonValueKind.Object } l
                    && Prendi(l, "id", "id", out var id) && id.ValueKind == JsonValueKind.Number)
                    return UrlRecord(baseUrl,
                        Prendi(l, "tipo", "tipo", out var t) ? t.GetString() : null, id.GetInt64(),
                        Prendi(l, "oggetto", "oggetto", out var o) && o.ValueKind == JsonValueKind.String ? o.GetString() : null);
            }
        }
        if (riga.ValueKind == JsonValueKind.Object && Prendi(riga, "id", "id", out var idRiga) && idRiga.ValueKind == JsonValueKind.Number
            && Prendi(radice, "entita", "entita", out var entita) && entita.ValueKind == JsonValueKind.String)
            return UrlRecord(baseUrl, entita.GetString(), idRiga.GetInt64());
        return null;
    }

    private static string Massivo(JsonElement d)
    {
        if (d.ValueKind != JsonValueKind.Object) return "";
        int N(string nome) => Prendi(d, nome, nome, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 0;
        var righe = new List<string> { $"Record trovati: {N("trovate")}", $"Da modificare: {N("modificate")}" };
        if (N("invariate") > 0) righe.Add($"Già a posto: {N("invariate")}");
        if (N("saltate") > 0) righe.Add($"Saltati (permessi): {N("saltate")}");
        if (N("conflitti") > 0) righe.Add($"In conflitto: {N("conflitti")}");
        if (N("errori") > 0) righe.Add($"Con errore: {N("errori")}");
        return string.Join("\n", righe);
    }

    private static string Email(JsonElement d)
    {
        if (d.ValueKind != JsonValueKind.Object) return "";
        string? S(string nome) => Prendi(d, nome, nome, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        var corpo = SoloTesto(S("body") ?? "");
        if (corpo.Length > MaxCorpoEmail) corpo = corpo[..MaxCorpoEmail].TrimEnd() + "…";
        var sb = new StringBuilder();
        if (S("a") is { } a) sb.Append("A: ").Append(a).Append('\n');
        if (S("oggetto") is { } o) sb.Append("Oggetto: ").Append(o).Append('\n');
        if (corpo.Length > 0) sb.Append('\n').Append(corpo);
        return sb.ToString().TrimEnd();
    }

    private static List<(string Chiave, string Etichetta)> Colonne(JsonElement radice)
    {
        var colonne = new List<(string, string)>();
        if (!Prendi(radice, "columns", "colonne", out var c) || c.ValueKind != JsonValueKind.Array) return colonne;
        foreach (var x in c.EnumerateArray())
        {
            if (x.ValueKind == JsonValueKind.String) colonne.Add((x.GetString() ?? "", Umana(x.GetString() ?? "")));
            else if (x.ValueKind == JsonValueKind.Object)
            {
                var etichetta = Prendi(x, "etichetta", "label", out var l) && l.ValueKind == JsonValueKind.String ? l.GetString() : null;
                var chiave = Prendi(x, "campo", "key", out var k) && k.ValueKind == JsonValueKind.String ? k.GetString() : null;
                colonne.Add((chiave ?? etichetta ?? "", etichetta ?? Umana(chiave ?? "")));
            }
        }
        return colonne;
    }

    private static List<(string Etichetta, string Valore)> Valori(JsonElement riga, List<(string Chiave, string Etichetta)> colonne)
    {
        var valori = new List<(string, string)>();
        if (riga.ValueKind == JsonValueKind.Array)
        {
            var i = 0;
            foreach (var v in riga.EnumerateArray())
            {
                valori.Add((i < colonne.Count ? colonne[i].Etichetta : $"Colonna {i + 1}", Testo(v)));
                i++;
            }
        }
        else if (riga.ValueKind == JsonValueKind.Object)
        {
            // Le colonne dichiarate fissano l'ordine; senza elenco si usano le proprietà della riga.
            if (colonne.Count > 0)
                foreach (var (chiave, etichetta) in colonne)
                    valori.Add((etichetta, riga.TryGetProperty(chiave, out var v) ? Testo(v) : "-"));
            else
                foreach (var p in riga.EnumerateObject()) valori.Add((Umana(p.Name), Testo(p.Value)));
        }
        return valori;
    }

    private static string Testo(JsonElement v)
    {
        var s = v.ValueKind switch
        {
            JsonValueKind.Null or JsonValueKind.Undefined => "-",
            JsonValueKind.True => "sì",
            JsonValueKind.False => "no",
            JsonValueKind.String => v.GetString() ?? "-",
            JsonValueKind.Number => v.GetRawText(),
            _ => "-",
        };
        if (DataIso().IsMatch(s) && DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var d))
            s = d.ToString(s.Contains('T') ? "dd/MM/yyyy HH:mm" : "dd/MM/yyyy", CultureInfo.InvariantCulture);
        s = SpaziUnici().Replace(s, " ").Trim();
        if (s.Length == 0) return "-";
        return s.Length > MaxValore ? s[..MaxValore].TrimEnd() + "…" : s;
    }

    /// <summary>«azienda.ragioneSociale» diventa «Ragione sociale»: l'ultimo pezzo della chiave, a parole.</summary>
    private static string Umana(string chiave)
    {
        var ultimo = chiave[(chiave.LastIndexOf('.') + 1)..];
        if (ultimo.Length == 0) return chiave;
        var parole = MaiuscolaInterna().Replace(ultimo, " $1").ToLowerInvariant();
        return char.ToUpperInvariant(parole[0]) + parole[1..];
    }

    private static string SoloTesto(string html)
    {
        var s = Regex.Replace(html, @"<\s*(br|/p|/div|/li)\s*/?>", "\n", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, "<[^>]+>", "");
        s = System.Net.WebUtility.HtmlDecode(s);
        return Regex.Replace(s, @"\n{3,}", "\n\n").Trim();
    }

    private static bool Prendi(JsonElement o, string a, string b, out JsonElement valore)
    {
        if (o.ValueKind == JsonValueKind.Object)
            foreach (var p in o.EnumerateObject())
                if (string.Equals(p.Name, a, StringComparison.OrdinalIgnoreCase) || string.Equals(p.Name, b, StringComparison.OrdinalIgnoreCase))
                { valore = p.Value; return true; }
        valore = default;
        return false;
    }

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}(T\d{2}:\d{2}(:\d{2}(\.\d+)?)?(Z|[+-]\d{2}:\d{2})?)?$")]
    private static partial Regex DataIso();
    [GeneratedRegex(@"\s+")]
    private static partial Regex SpaziUnici();
    [GeneratedRegex(@"(?<=[a-z])([A-Z])")]
    private static partial Regex MaiuscolaInterna();
}
