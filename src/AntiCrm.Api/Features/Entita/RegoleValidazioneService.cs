using System.Globalization;
using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Query;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Entita;

/// <summary>
/// Regole attive e catalogo di un tipo, letti una volta per esecuzione di import (ImportEngine). Non va tenuto oltre
/// l'esecuzione: fuori dall'import ogni verifica rilegge lo stato. Il catalogo è quello senza restrizioni di campo
/// (LivelliCampi.Liberi, come in <see cref="RegoleValidazioneService"/>): non dipende dai permessi di chi importa.
/// Vale solo per le regole di oggetto null (Azienda e Contatto standard).
/// </summary>
public sealed class SnapshotRegole
{
    internal SnapshotRegole(EntitaTipo entita, List<RegolaValidazione> regole, Catalogo? catalogo)
    {
        Entita = entita;
        Regole = regole;
        Catalogo = catalogo;
    }

    public EntitaTipo Entita { get; }
    internal List<RegolaValidazione> Regole { get; }
    /// <summary>Null quando non ci sono regole: il catalogo non serve.</summary>
    internal Catalogo? Catalogo { get; }
}

/// <summary>Valuta le regole contro lo stato finale del record, prima di ogni salvataggio.</summary>
public sealed class RegoleValidazioneService(AppDbContext db, IVisibilitaContext vis)
{
    /// <summary>
    /// Legge le regole e il catalogo di un tipo (oggetto null) una volta sola. Usato dall'import per non ricostruire
    /// il catalogo a ogni riga; con <c>snapshot</c> la verifica usa questi dati invece di rileggerli.
    /// </summary>
    public async Task<SnapshotRegole> CreaSnapshotAsync(EntitaTipo entita, CancellationToken ct)
    {
        var regole = await CaricaRegoleAsync(entita, null, ct);
        return new SnapshotRegole(entita, regole, regole.Count == 0 ? null : await CatalogoAsync(entita, null, ct));
    }

    public async Task VerificaAziendaAsync(Azienda a, Riferimenti rif, ErroriValidazione errori, CancellationToken ct, SnapshotRegole? snapshot = null)
    {
        var valori = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["id"] = a.Id, ["crmKey"] = a.CrmKey, ["createdAt"] = a.CreatedAt, ["createdBy"] = a.CreatedBy,
            ["updatedAt"] = a.UpdatedAt, ["updatedBy"] = a.UpdatedBy,
        };
        foreach (var campo in CampiCore.Azienda.Keys) valori[campo] = EntityWriter.LeggiAzienda(a, campo, rif);
        foreach (var (key, value) in EntityWriter.CustomComeDizionario(a.CustomFields)) valori[$"custom.{key}"] = Valore(value);
        await VerificaAsync(EntitaTipo.Azienda, null, valori, errori, ct, snapshot);
    }

    public async Task VerificaContattoAsync(Contatto c, ErroriValidazione errori, CancellationToken ct)
    {
        var valori = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["id"] = c.Id, ["crmKey"] = c.CrmKey, ["createdAt"] = c.CreatedAt, ["createdBy"] = c.CreatedBy,
            ["updatedAt"] = c.UpdatedAt, ["updatedBy"] = c.UpdatedBy, ["aziendaId"] = c.AziendaId,
        };
        foreach (var campo in CampiCore.Contatto.Keys) valori[campo] = EntityWriter.LeggiContatto(c, campo);
        foreach (var (key, value) in EntityWriter.CustomComeDizionario(c.CustomFields)) valori[$"custom.{key}"] = Valore(value);
        await VerificaAsync(EntitaTipo.Contatto, null, valori, errori, ct);
    }

    public async Task VerificaOggettoAsync(int oggettoId, int recordId, string titolo, Dictionary<string, object?> campi,
        ErroriValidazione errori, CancellationToken ct)
    {
        var valori = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["id"] = recordId, ["name"] = titolo, ["titolo"] = titolo, // compatibilità con le formule e le viste precedenti.
        };
        foreach (var (key, value) in campi) valori[$"custom.{key}"] = Valore(value);
        valori["custom.nome"] = titolo; // alias di lettura per le formule precedenti a Name.
        await VerificaAsync(EntitaTipo.Azienda, oggettoId, valori, errori, ct);
    }

    /// <summary>Controlla la sintassi e i riferimenti di una regola senza salvarla.</summary>
    public async Task<string?> ValidaAsync(EntitaTipo entita, int? oggettoId, string espressione, string? campoMessaggio,
        PosizioneMessaggio posizione, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(espressione)) return "La formula è obbligatoria";
        if (posizione == PosizioneMessaggio.Campo && string.IsNullOrWhiteSpace(campoMessaggio))
            return "Scegli il campo a cui associare il messaggio";
        var catalogo = await CatalogoAsync(entita, oggettoId, ct);
        if (posizione == PosizioneMessaggio.Campo && (catalogo.Trova(campoMessaggio!) is not { } campo || !CampoValorizzabile(entita, oggettoId, campo.Key)))
            return "Il campo del messaggio non è valorizzabile";
        var riferimenti = Espressione.Riferimenti(espressione);
        foreach (var riferimento in riferimenti)
        {
            var colonna = catalogo.Trova(riferimento);
            if (colonna is null) return $"Campo sconosciuto: [{riferimento}]";
            if (colonna.Calcolata || colonna.Gruppo == "Relazioni")
                return $"Il campo [{riferimento}] non è disponibile nelle regole di validazione";
        }
        try
        {
            _ = Espressione.Compila(espressione, catalogo, TipoCampoCalcolato.Booleano);
            return null;
        }
        catch (EspressioneException ex) { return ex.Message; }
    }

    private async Task VerificaAsync(EntitaTipo entita, int? oggettoId, IReadOnlyDictionary<string, object?> valori,
        ErroriValidazione errori, CancellationToken ct, SnapshotRegole? snapshot = null)
    {
        var usaSnapshot = snapshot is not null && snapshot.Entita == entita && oggettoId is null;
        var regole = usaSnapshot ? snapshot!.Regole : await CaricaRegoleAsync(entita, oggettoId, ct);
        if (regole.Count == 0) return;
        var catalogo = usaSnapshot ? snapshot!.Catalogo! : await CatalogoAsync(entita, oggettoId, ct);
        var conValori = new Catalogo(catalogo.Colonne.Select(c => c with { Sql = Letterale(c.Tipo, valori.GetValueOrDefault(c.Key)) }).ToList());
        foreach (var regola in regole)
        {
            try
            {
                var sql = Espressione.Compila(regola.Espressione, conValori, TipoCampoCalcolato.Booleano);
#pragma warning disable EF1002 // formula SQL generata dal compilatore con colonne e valori già sanitizzati.
                var blocca = await db.Database.SqlQueryRaw<int>($"SELECT CASE WHEN ({sql}) THEN 1 ELSE 0 END AS Value").SingleAsync(ct);
#pragma warning restore EF1002
                if (blocca != 0)
                    errori.Add(regola.PosizioneMessaggio == PosizioneMessaggio.Campo && !string.IsNullOrWhiteSpace(regola.CampoMessaggio)
                        ? regola.CampoMessaggio! : "__record", $"{regola.Nome}: {regola.Messaggio}");
            }
            catch (EspressioneException ex)
            {
                // Una regola salvata non dovrebbe arrivare qui: se i metadati sono cambiati, il salvataggio resta sicuro.
                errori.Add("__record", $"Regola «{regola.Nome}» non valida: {ex.Message}");
            }
        }
    }

    private async Task<List<RegolaValidazione>> CaricaRegoleAsync(EntitaTipo entita, int? oggettoId, CancellationToken ct) =>
        await db.RegoleValidazione.AsNoTracking()
            .Where(x => x.Attiva && x.Entita == entita && x.OggettoCustomId == oggettoId)
            .OrderBy(x => x.Ordine).ThenBy(x => x.Id).ToListAsync(ct);

    private static bool CampoValorizzabile(EntitaTipo entita, int? oggettoId, string key) =>
        oggettoId is not null
            ? key.Equals("name", StringComparison.OrdinalIgnoreCase)
                || (key.StartsWith("custom.", StringComparison.OrdinalIgnoreCase) && !key.Equals("custom.nome", StringComparison.OrdinalIgnoreCase))
            : CampiCore.Per(entita).ContainsKey(key) || key.StartsWith("custom.", StringComparison.OrdinalIgnoreCase);

    private async Task<Catalogo> CatalogoAsync(EntitaTipo entita, int? oggettoId, CancellationToken ct) =>
        oggettoId is { } id
            ? await CatalogoBuilder.BuildCustomSenzaRestrizioniAsync(db, id, vis, ct: ct)
            : await CatalogoBuilder.BuildAsync(db, entita, ct);

    private static object? Valore(object? value) => value switch
    {
        JsonElement e when e.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined => null,
        JsonElement e when e.ValueKind == JsonValueKind.String => e.GetString(),
        JsonElement e when e.ValueKind == JsonValueKind.Number && e.TryGetDecimal(out var n) => n,
        JsonElement e when e.ValueKind is JsonValueKind.True or JsonValueKind.False => e.GetBoolean(),
        _ => value,
    };

    private static string Letterale(TipoColonna tipo, object? value)
    {
        if (value is null) return "NULL";
        if (value is JsonElement e) value = Valore(e);
        if (tipo == TipoColonna.Booleano)
        {
            var b = value is bool flag ? flag : ValoriCampo.Booleano(Convert.ToString(value, CultureInfo.InvariantCulture));
            return b == true ? "1" : "0";
        }
        if (tipo == TipoColonna.Numero)
        {
            if (value is decimal d) return d.ToString(CultureInfo.InvariantCulture);
            if (decimal.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Number, CultureInfo.InvariantCulture, out var n))
                return n.ToString(CultureInfo.InvariantCulture);
            return "NULL";
        }
        if (tipo == TipoColonna.Data && value is DateTime dt)
            return "'" + dt.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture) + "'";
        if (tipo == TipoColonna.Data && value is DateTimeOffset dto)
            return "'" + dto.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture) + "'";
        var testo = Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
        return "'" + testo.Replace("'", "''") + "'";
    }
}
