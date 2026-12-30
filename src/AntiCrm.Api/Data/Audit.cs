using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using AntiCrm.Api.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage;

namespace AntiCrm.Api.Data;

/// <summary>Chi sta modificando e perché. Scoped: una istanza per richiesta o per item di job.</summary>
public interface IAuditContext
{
    string UtenteId { get; }
    Origine Origine { get; }
    int? OrigineId { get; }
    void Imposta(string utenteId, Origine origine, int? origineId = null);
}

public sealed class AuditContext(IHttpContextAccessor http) : IAuditContext
{
    public const string Sistema = "system";
    private string? _utente;
    private Origine _origine = Origine.Utente;
    private int? _origineId;

    public string UtenteId =>
        _utente ?? http.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? Sistema;

    public Origine Origine => _utente is null && http.HttpContext?.User.Identity?.IsAuthenticated != true && _origine == Origine.Utente
        ? Origine.Sistema
        : _origine;

    public int? OrigineId => _origineId;

    public void Imposta(string utenteId, Origine origine, int? origineId = null)
    {
        _utente = utenteId;
        _origine = origine;
        _origineId = origineId;
    }
}

/// <summary>
/// Calcola campi di audit, versioni, chiavi CRM e righe di StoricoModifica per un SaveChanges.
/// </summary>
internal sealed class AuditCollector
{
    private static readonly HashSet<string> Esclusi =
    [
        nameof(IAuditable.Id), nameof(IAuditable.CreatedAt), nameof(IAuditable.CreatedBy),
        nameof(IAuditable.UpdatedAt), nameof(IAuditable.UpdatedBy), nameof(IVersioned.Version),
        nameof(IHasCustomFields.CustomFields),
        // Derivata dal Ruolo: lo Storico registra già il cambio del Ruolo.
        nameof(Contatto.CategoriaRuolo), nameof(Contatto.RuoloCercato),
    ];

    private readonly AppDbContext _db;
    private readonly IAuditContext _audit;
    private readonly DateTime _now = DateTime.UtcNow;
    private readonly List<Pending> _pending = [];
    private readonly Dictionary<object, Pending> _perEntita = new(ReferenceEqualityComparer.Instance);

    private sealed record Pending(EntityEntry Entry, Operazione Op, List<(string Campo, string? Vecchio, string? Nuovo)> Campi);

    private AuditCollector(AppDbContext db, IAuditContext audit)
    {
        _db = db;
        _audit = audit;
    }

    public bool HasWork => _pending.Count > 0;

    public static async Task<AuditCollector> PrepareAsync(AppDbContext db, IAuditContext audit, CancellationToken ct)
    {
        var c = new AuditCollector(db, audit);
        db.ChangeTracker.DetectChanges();
        var entries = db.ChangeTracker.Entries<IAuditable>()
            .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .ToList();
        foreach (var e in entries) await c.PrepareEntryAsync(e, ct);
        return c;
    }

    private async Task PrepareEntryAsync(EntityEntry<IAuditable> e, CancellationToken ct)
    {
        var utente = _audit.UtenteId;
        switch (e.State)
        {
            case EntityState.Added:
            {
                e.Entity.CreatedAt = e.Entity.UpdatedAt = _now;
                e.Entity.CreatedBy = e.Entity.UpdatedBy = utente;
                var campi = new List<(string, string?, string?)>();
                foreach (var p in e.Properties.Where(p => !Esclusi.Contains(p.Metadata.Name)))
                {
                    var v = await FormatAsync(e.Entity, p.Metadata.Name, p.CurrentValue, ct);
                    if (!string.IsNullOrEmpty(v) && !IsDefaultFlag(p.Metadata.Name, p.CurrentValue)) campi.Add((NomeCampo(e.Entity, p.Metadata.Name), null, v));
                }
                if (e.Entity is IHasCustomFields cf)
                    foreach (var (k, v) in CustomDiff("{}", cf.CustomFields)) campi.Add(($"custom.{k}", null, v.Nuovo));
                Aggiungi(new Pending(e, Operazione.Insert, campi));
                break;
            }
            case EntityState.Modified:
            {
                var campi = new List<(string, string?, string?)>();
                foreach (var p in e.Properties.Where(p => !Esclusi.Contains(p.Metadata.Name) && p.IsModified))
                {
                    if (Equals(p.OriginalValue, p.CurrentValue)) { p.IsModified = false; continue; }
                    var vecchio = await FormatAsync(e.Entity, p.Metadata.Name, p.OriginalValue, ct);
                    var nuovo = await FormatAsync(e.Entity, p.Metadata.Name, p.CurrentValue, ct);
                    if (Norm(vecchio) == Norm(nuovo)) { p.IsModified = false; continue; }
                    campi.Add((NomeCampo(e.Entity, p.Metadata.Name), vecchio, nuovo));
                }
                if (e.Entity is IHasCustomFields)
                {
                    var p = e.Property(nameof(IHasCustomFields.CustomFields));
                    var diff = CustomDiff((string?)p.OriginalValue ?? "{}", (string?)p.CurrentValue ?? "{}");
                    if (diff.Count == 0) p.IsModified = false;
                    foreach (var (k, v) in diff) campi.Add(($"custom.{k}", v.Vecchio, v.Nuovo));
                }
                // Il client può aver impostato l'OriginalValue di Version per il controllo di concorrenza:
                // va sempre considerato, anche se nessun campo è cambiato.
                if (campi.Count == 0)
                {
                    e.State = EntityState.Unchanged;
                    break;
                }
                e.Entity.UpdatedAt = _now;
                e.Entity.UpdatedBy = utente;
                if (e.Entity is IVersioned v1) v1.Version++;
                Aggiungi(new Pending(e, Operazione.Update, campi));
                break;
            }
            case EntityState.Deleted:
            {
                var campi = new List<(string, string?, string?)>();
                foreach (var p in e.Properties.Where(p => !Esclusi.Contains(p.Metadata.Name)))
                {
                    var v = await FormatAsync(e.Entity, p.Metadata.Name, p.OriginalValue, ct);
                    if (!string.IsNullOrEmpty(v)) campi.Add((NomeCampo(e.Entity, p.Metadata.Name), v, null));
                }
                if (e.Entity is IHasCustomFields)
                    foreach (var (k, v) in CustomDiff((string?)e.Property(nameof(IHasCustomFields.CustomFields)).OriginalValue ?? "{}", "{}"))
                        campi.Add(($"custom.{k}", v.Vecchio, null));
                Aggiungi(new Pending(e, Operazione.Delete, campi));
                break;
            }
        }
    }

    private void Aggiungi(Pending p)
    {
        _pending.Add(p);
        _perEntita[p.Entry.Entity] = p;
    }

    private static bool IsDefaultFlag(string prop, object? value) =>
        (prop == nameof(Contatto.Attivo) && value is true) || (prop == nameof(Contatto.Principale) && value is false)
        || (prop == nameof(Contatto.StatoImpiego) && value is StatiImpiego.NonVerificato);

    private static string? Norm(string? v) => string.IsNullOrEmpty(v) ? null : v;

    private static string NomeCampo(IAuditable entity, string prop) => (entity, prop) switch
    {
        (Azienda, nameof(Azienda.QualificaId)) => "Qualifica",
        (ChiaveEsterna, nameof(ChiaveEsterna.TipoId)) => "Tipo",
        _ => prop,
    };

    private static readonly HashSet<string> CampiPersonaliConsenso =
    [
        nameof(Consenso.Soggetto), nameof(Consenso.EmailNormalizzata), nameof(Consenso.IndirizzoIp),
        nameof(Consenso.UserAgent), nameof(Consenso.Prova), nameof(Consenso.TokenRevocaHash),
        nameof(Consenso.TokenOptInHash),
    ];

    private async Task<string?> FormatAsync(IAuditable entity, string prop, object? value, CancellationToken ct)
    {
        if (value is null) return null;
        // Il registro può conservare la prova della scelta, ma lo storico non deve diventare
        // una seconda copia di email, IP, user-agent o token.
        if (entity is Consenso && CampiPersonaliConsenso.Contains(prop)) return "[redatto]";
        if (entity is Azienda && prop == nameof(Azienda.QualificaId) && value is int qid)
            return await NomeQualificaAsync(qid, ct);
        if (entity is ChiaveEsterna && prop == nameof(ChiaveEsterna.TipoId) && value is int tid)
            return await CodiceTipoAsync(tid, ct);
        return Formatta(value);
    }

    public static string? Formatta(object? value) => value switch
    {
        null => null,
        string s => s,
        DateTime d => d.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
        decimal m => m.ToString(CultureInfo.InvariantCulture),
        double m => m.ToString(CultureInfo.InvariantCulture),
        bool b => b ? "true" : "false",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString(),
    };

    private readonly Dictionary<int, string> _qualifiche = [];
    private readonly Dictionary<int, string> _tipi = [];

    private async Task<string> NomeQualificaAsync(int id, CancellationToken ct)
    {
        if (_qualifiche.TryGetValue(id, out var n)) return n;
        n = _db.Qualifiche.Local.FirstOrDefault(q => q.Id == id)?.Nome
            ?? await _db.Qualifiche.AsNoTracking().Where(q => q.Id == id).Select(q => q.Nome).FirstOrDefaultAsync(ct)
            ?? id.ToString(CultureInfo.InvariantCulture);
        return _qualifiche[id] = n;
    }

    private async Task<string> CodiceTipoAsync(int id, CancellationToken ct)
    {
        if (_tipi.TryGetValue(id, out var n)) return n;
        n = _db.TipiChiaveEsterna.Local.FirstOrDefault(q => q.Id == id)?.Codice
            ?? await _db.TipiChiaveEsterna.AsNoTracking().Where(q => q.Id == id).Select(q => q.Codice).FirstOrDefaultAsync(ct)
            ?? id.ToString(CultureInfo.InvariantCulture);
        return _tipi[id] = n;
    }

    public static Dictionary<string, (string? Vecchio, string? Nuovo)> CustomDiff(string vecchio, string nuovo)
    {
        var a = Parse(vecchio);
        var b = Parse(nuovo);
        var result = new Dictionary<string, (string?, string?)>();
        foreach (var k in a.Keys.Union(b.Keys))
        {
            a.TryGetValue(k, out var va);
            b.TryGetValue(k, out var vb);
            if (Norm(va) != Norm(vb)) result[k] = (Norm(va), Norm(vb));
        }
        return result;
    }

    private static Dictionary<string, string?> Parse(string json)
    {
        var d = new Dictionary<string, string?>();
        if (string.IsNullOrWhiteSpace(json)) return d;
        try
        {
            if (JsonNode.Parse(json) is JsonObject o)
                foreach (var (k, v) in o)
                    d[k] = v switch
                    {
                        null => null,
                        JsonValue jv when jv.GetValueKind() == JsonValueKind.String => jv.GetValue<string>(),
                        _ => v.ToJsonString(),
                    };
        }
        catch (JsonException) { }
        return d;
    }

    /// <summary>Assegna CrmKey ai nuovi record core con un UPDATE ... RETURNING atomico.</summary>
    public async Task AssignCrmKeysAsync(CancellationToken ct)
    {
        var aziende = _pending.Where(p => p.Op == Operazione.Insert && p.Entry.Entity is Azienda { CrmKey: "" })
            .Select(p => (Azienda)p.Entry.Entity).ToList();
        var contatti = _pending.Where(p => p.Op == Operazione.Insert && p.Entry.Entity is Contatto { CrmKey: "" })
            .Select(p => (Contatto)p.Entry.Entity).ToList();
        if (aziende.Count > 0)
        {
            var start = await ReserveAsync("A", aziende.Count, ct);
            for (var i = 0; i < aziende.Count; i++)
            {
                aziende[i].CrmKey = $"A-{start + i:D6}";
                AddCampo(aziende[i], "CrmKey", aziende[i].CrmKey);
            }
        }
        if (contatti.Count > 0)
        {
            var start = await ReserveAsync("C", contatti.Count, ct);
            for (var i = 0; i < contatti.Count; i++)
            {
                contatti[i].CrmKey = $"C-{start + i:D6}";
                AddCampo(contatti[i], "CrmKey", contatti[i].CrmKey);
            }
        }
    }

    private void AddCampo(IAuditable entity, string campo, string valore)
    {
        _perEntita[entity].Campi.Insert(0, (campo, null, valore));
    }

    private async Task<int> ReserveAsync(string nome, int count, CancellationToken ct)
    {
        await _db.Database.ExecuteSqlRawAsync(
            "INSERT OR IGNORE INTO Contatori (Nome, Valore) VALUES ({0}, 0)", [nome], ct);
        var conn = _db.Database.GetDbConnection();
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = _db.Database.CurrentTransaction?.GetDbTransaction();
        cmd.CommandText = "UPDATE Contatori SET Valore = Valore + $n WHERE Nome = $k RETURNING Valore";
        var pn = cmd.CreateParameter(); pn.ParameterName = "$n"; pn.Value = count; cmd.Parameters.Add(pn);
        var pk = cmd.CreateParameter(); pk.ParameterName = "$k"; pk.Value = nome; cmd.Parameters.Add(pk);
        var last = Convert.ToInt32(await cmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
        return last - count + 1;
    }

    public async Task<List<StoricoModifica>> BuildRowsAsync(CancellationToken ct)
    {
        var rows = new List<StoricoModifica>();
        foreach (var p in _pending)
        {
            if (p.Campi.Count == 0) continue;
            var entity = (IAuditable)p.Entry.Entity;
            var aziendaId = entity switch
            {
                Azienda a => a.Id,
                Contatto c => c.AziendaId,
                ChiaveEsterna k => k.AziendaId,
                EsperienzaLinkedIn x => await AziendaDiContattoAsync(x.ContattoId, ct),
                _ => (int?)null,
            };
            // Un Contatto creato da un arricchimento (Trova referenti) produce una sola riga di creazione,
            // non l'elenco di tutti i campi impostati: in quel contesto è rumore (issue richiesta utente).
            if (p.Op == Operazione.Insert && _audit.Origine == Origine.Arricchimento && entity is Contatto nuovoContatto)
            {
                rows.Add(new StoricoModifica
                {
                    Entita = nameof(Contatto),
                    EntitaId = nuovoContatto.Id,
                    AziendaId = aziendaId,
                    Operazione = Operazione.Insert,
                    Campo = "Creazione",
                    ValoreNuovo = $"Contatto {nuovoContatto.NomeCompleto} creato.",
                    UtenteId = _audit.UtenteId,
                    Data = _now,
                    Origine = _audit.Origine,
                    OrigineId = _audit.OrigineId,
                });
                continue;
            }
            foreach (var (campo, vecchio, nuovo) in p.Campi)
                rows.Add(new StoricoModifica
                {
                    Entita = entity.GetType().Name,
                    EntitaId = entity.Id,
                    AziendaId = aziendaId,
                    Operazione = p.Op,
                    Campo = campo,
                    ValoreVecchio = vecchio,
                    ValoreNuovo = nuovo,
                    UtenteId = _audit.UtenteId,
                    Data = _now,
                    Origine = _audit.Origine,
                    OrigineId = _audit.OrigineId,
                });
        }
        return rows;
    }

    private async Task<int?> AziendaDiContattoAsync(int contattoId, CancellationToken ct) =>
        _db.Contatti.Local.FirstOrDefault(c => c.Id == contattoId)?.AziendaId
        ?? await _db.Contatti.AsNoTracking().Where(c => c.Id == contattoId).Select(c => (int?)c.AziendaId).FirstOrDefaultAsync(ct);
}
