using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Entita;

/// <summary>Metadati minimi dei campi core che possono ricevere un valore in scrittura.</summary>
public static class CampiCore
{
    public static readonly IReadOnlyDictionary<string, TipoCampo> Azienda = new Dictionary<string, TipoCampo>(StringComparer.OrdinalIgnoreCase)
    {
        ["partitaIva"] = TipoCampo.Testo, ["ragioneSociale"] = TipoCampo.Testo, ["qualifica"] = TipoCampo.Lista,
        ["fatturato"] = TipoCampo.Numero, ["sito"] = TipoCampo.Url, ["telefono"] = TipoCampo.Testo,
        ["citta"] = TipoCampo.Testo, ["provincia"] = TipoCampo.Testo, ["regione"] = TipoCampo.Testo,
        ["nazione"] = TipoCampo.Testo, ["paese"] = TipoCampo.Testo,
        ["settore"] = TipoCampo.Testo, ["linkedInAzienda"] = TipoCampo.Url, ["tipoAzienda"] = TipoCampo.Lista,
        ["confidenza"] = TipoCampo.Lista, ["fontePrincipale"] = TipoCampo.Url, ["note"] = TipoCampo.TestoLungo,
    };

    public static readonly IReadOnlyDictionary<string, TipoCampo> Contatto = new Dictionary<string, TipoCampo>(StringComparer.OrdinalIgnoreCase)
    {
        ["nomeCompleto"] = TipoCampo.Testo, ["nome"] = TipoCampo.Testo, ["cognome"] = TipoCampo.Testo,
        ["ruolo"] = TipoCampo.Testo, ["email"] = TipoCampo.Email, ["tipoEmail"] = TipoCampo.Lista,
        ["telefono"] = TipoCampo.Testo, ["linkedIn"] = TipoCampo.Url, ["principale"] = TipoCampo.Booleano,
        ["attivo"] = TipoCampo.Booleano, ["note"] = TipoCampo.TestoLungo, ["esitoVerificaEmail"] = TipoCampo.Testo,
        ["confidenzaEmail"] = TipoCampo.Numero, ["linkedInHeadline"] = TipoCampo.Testo,
        ["linkedInLocalita"] = TipoCampo.Testo, ["statoImpiego"] = TipoCampo.Lista,
        ["aziendaAttualeDichiarata"] = TipoCampo.Testo,
    };

    public static IReadOnlyDictionary<string, TipoCampo> Per(EntitaTipo entita)
    {
        EntitaTipoSupporto.Verifica(entita, "Campi core");
        return entita == EntitaTipo.Azienda ? Azienda : Contatto;
    }

    public static string[]? Opzioni(string key) => key switch
    {
        "confidenza" or "confidenzaEmail" => ["Alta", "Media", "Bassa"],
        "tipoEmail" => ["nominativa verificata", "generica aziendale", "pubblicata ma non personale", "Non trovato"],
        "statoImpiego" => [StatiImpiego.NonVerificato, StatiImpiego.Confermato, StatiImpiego.Cambiato, StatiImpiego.Incerto],
        "tipoAzienda" => Enum.GetNames<TipoAzienda>(),
        _ => null,
    };
}

/// <summary>
/// Applica i default lato server prima dei valori ricevuti. Il form li mostra in anticipo, ma il server resta la
/// fonte di verità per API, import, Actions e batch.
/// </summary>
public sealed class DefaultCampiService(AppDbContext db)
{
    public async Task ApplicaAziendaAsync(Azienda azienda, Riferimenti rif, ErroriValidazione err, CancellationToken ct)
    {
        var defaults = await db.DefaultCampi.AsNoTracking().Where(x => x.Entita == EntitaTipo.Azienda).ToDictionaryAsync(x => x.Chiave, x => x.Valore, StringComparer.OrdinalIgnoreCase, ct);
        defaults.TryAdd("nazione", "Italia");
        var custom = await db.CampiCustom.AsNoTracking().Where(x => x.Entita == EntitaTipo.Azienda && x.Attivo && x.Default != null).ToListAsync(ct);
        foreach (var c in custom) defaults[$"custom.{c.Chiave}"] = ValoriCampo.ValutaDefault(c.Tipo, c.Default);
        foreach (var (campo, valore) in defaults)
        {
            if (string.IsNullOrWhiteSpace(valore)) continue;
            EntityWriter.ImpostaAzienda(azienda, campo, valore, rif, err);
        }
    }

    public async Task ApplicaContattoAsync(Contatto contatto, Riferimenti rif, ErroriValidazione err, CancellationToken ct)
    {
        var defaults = await db.DefaultCampi.AsNoTracking().Where(x => x.Entita == EntitaTipo.Contatto).ToDictionaryAsync(x => x.Chiave, x => x.Valore, StringComparer.OrdinalIgnoreCase, ct);
        var custom = await db.CampiCustom.AsNoTracking().Where(x => x.Entita == EntitaTipo.Contatto && x.Attivo && x.Default != null).ToListAsync(ct);
        foreach (var c in custom) defaults[$"custom.{c.Chiave}"] = ValoriCampo.ValutaDefault(c.Tipo, c.Default);
        foreach (var (campo, valore) in defaults)
        {
            if (string.IsNullOrWhiteSpace(valore)) continue;
            EntityWriter.ImpostaContatto(contatto, campo, valore, rif, err);
        }
    }

    /// <summary>Default di un campo custom di un oggetto, già convertiti in JsonElement canonici.</summary>
    public static void ApplicaOggetto(Dictionary<string, JsonElement> input, IEnumerable<CampoOggetto> fields)
    {
        foreach (var field in fields.Where(x => x.Attivo && x.Default is not null))
        {
            if (input.TryGetValue(field.Chiave, out var current) && current.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined)
                && !(current.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(current.GetString()))) continue;
            var value = ValoriCampo.ValutaDefault(field.Tipo, field.Default);
            if (value is null) continue;
            input[field.Chiave] = JsonSerializer.SerializeToElement(value);
        }
    }
}
