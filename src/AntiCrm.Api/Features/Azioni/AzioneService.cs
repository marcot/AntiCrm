using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Entita;
using AntiCrm.Api.Features.Query;
using AntiCrm.Api.Infrastructure;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Azioni;

public sealed record MappaturaAzione(string Sorgente, string Destinazione);
public sealed record ConfigurazioneCreateRecord(int Versione, List<MappaturaAzione> Mappature, int? AziendaContattoId = null);
public sealed record RiferimentoRecord(string Tipo, int? OggettoId, int Id);
public sealed record CampoAzione(string Key, string Label, TipoColonna Tipo, bool Obbligatorio, string[]? Opzioni);
public sealed record AzioneRequest(TipoAzione Tipo, string Etichetta, string SorgenteTipo, int? SorgenteOggettoId,
    string DestinazioneTipo, int? DestinazioneOggettoId, int Ordine, bool Attiva,
    List<MappaturaAzione>? Mappature, int? AziendaContattoId = null);

public sealed record AzionePreparata(
    int Id, string Etichetta, TipoAzione Tipo, string DestinazioneTipo, int? DestinazioneOggettoId,
    string DestinazioneNome, string DestinazionePlurale, Dictionary<string, string?> Campi,
    Dictionary<int, int?> Relazioni, int? AziendaId, string Contesto);

public sealed class AzioneService
{
    private readonly AppDbContext _db;
    private readonly IVisibilitaContext _vis;
    private readonly IHttpContextAccessor _http;
    private readonly IDataProtector _protector;

    public AzioneService(AppDbContext db, IVisibilitaContext vis, IHttpContextAccessor http, IDataProtectionProvider protection)
    {
        _db = db;
        _vis = vis;
        _http = http;
        _protector = protection.CreateProtector("anticrm.azione-contesto.v1");
    }

    public async Task<List<object>> ElencoAsync(string tipo, int? oggettoId, CancellationToken ct)
    {
        var azioni = await _db.Azioni.AsNoTracking()
            .Where(x => x.Attiva && x.SorgenteTipo == tipo && x.SorgenteOggettoId == oggettoId)
            .OrderBy(x => x.Ordine).ThenBy(x => x.Id).ToListAsync(ct);
        var oggetti = await _db.OggettiCustom.AsNoTracking().ToDictionaryAsync(x => x.Id, ct);
        return azioni.Select(x => (object)new
        {
            x.Id, x.Etichetta, Tipo = x.Tipo.ToString(), x.Ordine,
            destinazione = new
            {
                tipo = x.DestinazioneTipo, oggettoId = x.DestinazioneOggettoId,
                nome = x.DestinazioneTipo == "oggetto" && x.DestinazioneOggettoId is { } id ? oggetti.GetValueOrDefault(id)?.Nome : x.DestinazioneTipo switch
                {
                    "azienda" => "Azienda",
                    "contatto" => "Contatto",
                    _ => null,
                },
            },
        }).ToList();
    }

    public async Task<string?> ValidaAsync(AzioneRequest r, int? esclusa, CancellationToken ct)
    {
        if (r.Tipo != TipoAzione.CreateRecord) return "Tipo di Action non supportato";
        if (string.IsNullOrWhiteSpace(r.Etichetta) || r.Etichetta.Trim().Length > 120) return "La caption è obbligatoria (massimo 120 caratteri)";
        if (!await EsisteTipoAsync(r.SorgenteTipo, r.SorgenteOggettoId, attivo: true, ct)) return "Oggetto sorgente inesistente o inattivo";
        if (!await EsisteTipoAsync(r.DestinazioneTipo, r.DestinazioneOggettoId, attivo: true, ct)) return "Oggetto destinazione inesistente o inattivo";
        if (r.Tipo == TipoAzione.CreateRecord && r.DestinazioneTipo == "contatto" && r.AziendaContattoId is { } azienda
            && !await _db.Aziende.AnyAsync(x => x.Id == azienda, ct)) return "Azienda di destinazione inesistente";
        if (await _db.Azioni.AnyAsync(x => x.Id != (esclusa ?? 0) && x.SorgenteTipo == r.SorgenteTipo && x.SorgenteOggettoId == r.SorgenteOggettoId
                && x.Etichetta == r.Etichetta.Trim(), ct)) return "Esiste già un'Action con questa caption sulla sorgente";
        var config = new ConfigurazioneCreateRecord(1, r.Mappature ?? [], r.AziendaContattoId);
        return await ValidaMappingAsync(r.SorgenteTipo, r.SorgenteOggettoId, r.DestinazioneTipo, r.DestinazioneOggettoId, config.Mappature, ct);
    }

    public async Task<List<CampoAzione>> CatalogoCampiAsync(string tipo, int? oggettoId, bool destinazione, CancellationToken ct)
    {
        var cat = await CatalogoAsync(tipo, oggettoId, ct);
        var solaLettura = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (destinazione)
        {
            if (tipo is "azienda" or "contatto")
                foreach (var key in await _db.CampiCustom.Where(x => x.Entita == (tipo == "azienda" ? EntitaTipo.Azienda : EntitaTipo.Contatto) && x.Tipo == TipoCampo.AutoNumero).Select(x => x.Chiave).ToListAsync(ct)) solaLettura.Add($"custom.{key}");
            else if (tipo == "oggetto" && oggettoId is { } id)
                foreach (var key in await _db.CampiOggetto.Where(x => x.OggettoCustomId == id && x.Tipo == TipoCampo.AutoNumero).Select(x => x.Chiave).ToListAsync(ct)) solaLettura.Add($"custom.{key}");
        }
        var keys = tipo switch
        {
            "azienda" => EntityWriter.CampiAzienda.ToHashSet(StringComparer.OrdinalIgnoreCase),
            "contatto" => EntityWriter.CampiContatto.ToHashSet(StringComparer.OrdinalIgnoreCase),
            _ => new HashSet<string>(StringComparer.OrdinalIgnoreCase),
        };
        if (tipo == "oggetto")
        {
            keys.Add("id");
            keys.Add("name");
            keys.UnionWith(cat.Colonne.Where(x => x.Key.StartsWith("custom.", StringComparison.OrdinalIgnoreCase)
                && x.Gruppo == "Campi custom").Select(x => x.Key));
        }
        else keys.UnionWith(cat.Colonne.Where(x => x.Key.StartsWith("custom.", StringComparison.OrdinalIgnoreCase)).Select(x => x.Key));
        return cat.Colonne.Where(x => keys.Contains(x.Key) && (!destinazione || (x.Key != "id" && !x.Calcolata && !solaLettura.Contains(x.Key))))
            .Select(x => new CampoAzione(x.Key, x.Label, x.Tipo, false, x.Opzioni)).ToList();
    }

    public async Task<AzionePreparata?> PreparaAsync(int actionId, int sourceId, CancellationToken ct)
    {
        var action = await _db.Azioni.AsNoTracking().FirstOrDefaultAsync(x => x.Id == actionId && x.Attiva, ct);
        if (action is null) return null;
        var source = await ValoriAsync(action.SorgenteTipo, action.SorgenteOggettoId, sourceId, ct);
        if (source is null) return null;
        var targetFields = await CatalogoCampiAsync(action.DestinazioneTipo, action.DestinazioneOggettoId, true, ct);
        var config = LeggiConfig(action.Configurazione);
        var campi = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var map in config.Mappature)
        {
            var target = targetFields.FirstOrDefault(x => string.Equals(x.Key, map.Destinazione, StringComparison.OrdinalIgnoreCase));
            if (target is null || !source.TryGetValue(map.Sorgente, out var value) || value is null) continue;
            var testo = Testo(value);
            if (testo is not null && testo.Length > 0)
            {
                var key = action.DestinazioneTipo == "oggetto" && target.Key.StartsWith("custom.", StringComparison.OrdinalIgnoreCase)
                    ? target.Key[7..] : target.Key;
                campi[key] = testo;
            }
        }
        var relazioni = await RelazioniVersoSorgenteAsync(action, sourceId, ct);
        int? aziendaId = null;
        if (action.DestinazioneTipo == "contatto")
        {
            aziendaId = config.AziendaContattoId;
            if (aziendaId is null && action.SorgenteTipo == "azienda") aziendaId = sourceId;
            if (aziendaId is null && action.SorgenteTipo == "contatto") aziendaId = source.TryGetValue("aziendaId", out var aid) ? Convert.ToInt32(aid, CultureInfo.InvariantCulture) : null;
        }
        var oggetto = action.DestinazioneTipo == "oggetto" && action.DestinazioneOggettoId is { } objectId
            ? await _db.OggettiCustom.AsNoTracking().FirstOrDefaultAsync(x => x.Id == objectId, ct)
            : null;
        var nome = oggetto?.Nome ?? (action.DestinazioneTipo == "azienda" ? "Azienda" : "Contatto");
        var plurale = oggetto?.Plurale ?? nome;
        var contesto = CreaContesto(action, sourceId);
        return new AzionePreparata(action.Id, action.Etichetta, action.Tipo, action.DestinazioneTipo, action.DestinazioneOggettoId,
            nome, plurale, campi, relazioni, aziendaId, contesto);
    }

    public async Task ApplicaOrigineAsync(string? token, string targetTipo, int? targetOggettoId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token)) return;
        AzioneContesto contesto;
        try { contesto = JsonSerializer.Deserialize<AzioneContesto>(_protector.Unprotect(token)) ?? throw new FormatException(); }
        catch (Exception ex) when (ex is FormatException or CryptographicException or JsonException) { throw ContestoNonValido(); }
        if (contesto.Scade < DateTimeOffset.UtcNow || contesto.UtenteId != (_http.HttpContext?.User.Id() ?? "")
            || contesto.DestinazioneTipo != targetTipo || contesto.DestinazioneOggettoId != targetOggettoId)
            throw ContestoNonValido();
        if (!await _db.Azioni.AnyAsync(x => x.Id == contesto.AzioneId && x.Attiva, ct)) throw ContestoNonValido();
        
        static ValidazioneException ContestoNonValido() => new(new ErroriValidazione { ["__record"] = ["Contesto Action non valido o scaduto"] });
        _db.Audit.Imposta(contesto.UtenteId, Origine.Azione, contesto.AzioneId);
    }

    private async Task<string?> ValidaMappingAsync(string sourceTipo, int? sourceObjectId, string targetTipo, int? targetObjectId,
        IReadOnlyList<MappaturaAzione> mappings, CancellationToken ct)
    {
        var source = await CatalogoCampiAsync(sourceTipo, sourceObjectId, false, ct);
        var target = await CatalogoCampiAsync(targetTipo, targetObjectId, true, ct);
        var sourceByKey = source.ToDictionary(x => x.Key, StringComparer.OrdinalIgnoreCase);
        var targetByKey = target.ToDictionary(x => x.Key, StringComparer.OrdinalIgnoreCase);
        var destinazioni = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var map in mappings)
        {
            if (!sourceByKey.TryGetValue(map.Sorgente, out var s)) return $"Campo sorgente inesistente: {map.Sorgente}";
            if (!targetByKey.TryGetValue(map.Destinazione, out var d)) return $"Campo destinazione inesistente o non scrivibile: {map.Destinazione}";
            if (!destinazioni.Add(d.Key)) return $"Il campo destinazione è mappato più volte: {d.Key}";
            if (!Compatibili(s.Tipo, d.Tipo)) return $"Tipi incompatibili: {s.Key} ({s.Tipo}) → {d.Key} ({d.Tipo})";
        }
        return null;
    }

    private async Task<Dictionary<string, object?>?> ValoriAsync(string tipo, int? objectId, int recordId, CancellationToken ct)
    {
        var valori = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["id"] = recordId };
        if (tipo == "azienda")
        {
            var a = await _db.Aziende.Include(x => x.Qualifica).FirstOrDefaultAsync(x => x.Id == recordId, ct);
            if (a is null) return null;
            var rif = await Riferimenti.LoadAsync(_db, ct);
            foreach (var key in EntityWriter.CampiAzienda) valori[key] = EntityWriter.LeggiAzienda(a, key, rif);
            foreach (var (key, value) in EntityWriter.CustomComeDizionario(a.CustomFields)) valori[$"custom.{key}"] = value;
            return valori;
        }
        if (tipo == "contatto")
        {
            var c = await _db.Contatti.FirstOrDefaultAsync(x => x.Id == recordId, ct);
            if (c is null) return null;
            valori["aziendaId"] = c.AziendaId;
            foreach (var key in EntityWriter.CampiContatto) valori[key] = EntityWriter.LeggiContatto(c, key);
            foreach (var (key, value) in EntityWriter.CustomComeDizionario(c.CustomFields)) valori[$"custom.{key}"] = value;
            return valori;
        }
        if (objectId is not { } id) return null;
        var record = await _db.RecordOggetto.FirstOrDefaultAsync(x => x.Id == recordId && x.OggettoCustomId == id, ct);
        if (record is null) return null;
        valori["name"] = record.Titolo;
        var json = JsonSerializer.Deserialize<Dictionary<string, object?>>(record.CustomFields) ?? [];
        foreach (var (key, value) in json) valori[$"custom.{key}"] = value;
        valori["custom.nome"] = record.Titolo; // alias di lettura per le configurazioni precedenti a Name.
        return valori;
    }

    private async Task<Dictionary<int, int?>> RelazioniVersoSorgenteAsync(Azione action, int sourceId, CancellationToken ct)
    {
        var defs = await _db.DefinizioniRelazione.AsNoTracking().Where(x => x.Attiva
            && x.SorgenteTipo == action.DestinazioneTipo && x.SorgenteOggettoId == action.DestinazioneOggettoId
            && x.DestinazioneTipo == action.SorgenteTipo && x.DestinazioneOggettoId == action.SorgenteOggettoId).ToListAsync(ct);
        return defs.ToDictionary(x => x.Id, _ => (int?)sourceId);
    }

    private async Task<Catalogo> CatalogoAsync(string tipo, int? objectId, CancellationToken ct) => tipo switch
    {
        "azienda" => await CatalogoBuilder.BuildAsync(_db, EntitaTipo.Azienda, _vis, ct),
        "contatto" => await CatalogoBuilder.BuildAsync(_db, EntitaTipo.Contatto, _vis, ct),
        "oggetto" when objectId is { } id => await CatalogoBuilder.BuildCustomAsync(_db, id, _vis, ct: ct),
        _ => throw new InvalidOperationException("Tipo di record non valido"),
    };

    private static ConfigurazioneCreateRecord LeggiConfig(string json)
    {
        try { return JsonSerializer.Deserialize<ConfigurazioneCreateRecord>(json, JsonSerializerOptions.Web) ?? new(1, []); }
        catch (JsonException) { return new(1, []); }
    }

    private string CreaContesto(Azione action, int sourceId) => _protector.Protect(JsonSerializer.Serialize(new AzioneContesto(
        action.Id, _http.HttpContext?.User.Id() ?? "", action.DestinazioneTipo, action.DestinazioneOggettoId, sourceId,
        DateTimeOffset.UtcNow.AddMinutes(15))));

    private async Task<bool> EsisteTipoAsync(string tipo, int? objectId, bool attivo, CancellationToken ct) => tipo switch
    {
        "azienda" or "contatto" => objectId is null,
        "oggetto" when objectId is { } id => await _db.OggettiCustom.AnyAsync(x => x.Id == id && (!attivo || x.Attivo), ct),
        _ => false,
    };

    private static bool Compatibili(TipoColonna a, TipoColonna b) => a == b
        || (a == TipoColonna.Testo && b is TipoColonna.TestoLungo or TipoColonna.RichText)
        || (a == TipoColonna.Telefono && b == TipoColonna.Testo);

    private static string? Testo(object? value) => value switch
    {
        null => null,
        JsonElement e when e.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined => null,
        JsonElement e when e.ValueKind == JsonValueKind.String => e.GetString(),
        JsonElement e => e.ToString(),
        bool b => b ? "true" : "false",
        _ => Convert.ToString(value, CultureInfo.InvariantCulture),
    };

    private sealed record AzioneContesto(int AzioneId, string UtenteId, string DestinazioneTipo, int? DestinazioneOggettoId,
        int SorgenteId, DateTimeOffset Scade);
}
