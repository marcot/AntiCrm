using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.BlackList;

public sealed record BloccoContattabilita(string Fonte, string Descrizione, DateTime? Data);

public sealed record Contattabilita(bool Contattabile, IReadOnlyList<BloccoContattabilita> Blocchi)
{
    public static Contattabilita Da(IReadOnlyList<BloccoContattabilita> blocchi) => new(blocchi.Count == 0, blocchi);
}

/// <summary>
/// Calcola la contattabilità separando esclusioni business (senza scadenza) e proiezioni GDPR (a tre anni).
/// Il consenso resta un ulteriore blocco operativo; nessun consenso positivo rimuove il business.
/// </summary>
public sealed class ContattabilitaService(AppDbContext db, ChiaveBlackList hasher)
{
    public const string FonteBlackList = "BlackList";
    public const string FonteGdpr = "EsclusioneGdpr";
    public const string FonteConsenso = "Consenso";

    public async Task<Contattabilita?> ValutaContattoAsync(int contattoId, CancellationToken ct = default) =>
        (await ValutaContattiAsync([contattoId], ct)).GetValueOrDefault(contattoId);

    public async Task<IReadOnlyDictionary<int, Contattabilita>> ValutaContattiAsync(IReadOnlyCollection<int> ids, CancellationToken ct = default)
    {
        var idArray = ids.Distinct().ToArray();
        var contatti = await db.Contatti.AsNoTracking().Where(x => idArray.Contains(x.Id))
            .Select(x => new { x.Id, x.Email, x.AziendaId, Piva = x.Azienda!.PartitaIva }).ToListAsync(ct);
        var emails = contatti.Select(x => KeyNormalizer.Email(x.Email)).OfType<string>().Distinct().ToArray();
        var pivaNorm = contatti.Select(x => KeyNormalizer.PartitaIva(x.Piva)).OfType<string>().Distinct().ToArray();
        var aziendaIds = contatti.Select(x => x.AziendaId).Distinct().ToArray();
        var emailHashes = emails.Select(e => hasher.Hash(LivelloBlackList.Contatto, e)).ToArray();
        var pivaHashes = pivaNorm.Select(p => hasher.Hash(LivelloBlackList.Azienda, p)).ToArray();
        var emailGdprHashes = emails.Select(e => hasher.HashGdpr(LivelloBlackList.Contatto, e)).ToArray();
        var pivaGdprHashes = pivaNorm.Select(p => hasher.HashGdpr(LivelloBlackList.Azienda, p)).ToArray();
        var now = DateTime.UtcNow;

        var business = await db.BlackList.AsNoTracking()
            .Where(x => x.RimossaIl == null && x.TipoLista == TipoListaEsclusione.Business && (
                (x.Livello == LivelloBlackList.Contatto && (emailHashes.Contains(x.ValoreHash) || (x.ContattoId != null && idArray.Contains(x.ContattoId.Value))))
                || (x.Livello == LivelloBlackList.Azienda && (pivaHashes.Contains(x.ValoreHash) || (x.AziendaId != null && aziendaIds.Contains(x.AziendaId.Value))))))
            .OrderBy(x => x.CreatedAt).ToListAsync(ct);
        var legacy = await db.BlackList.AsNoTracking()
            .Where(x => x.RimossaIl == null && x.TipoLista == TipoListaEsclusione.Gdpr && (x.ScadeIl == null || x.ScadeIl > now) && (
                (x.Livello == LivelloBlackList.Contatto && (emailHashes.Contains(x.ValoreHash) || (x.ContattoId != null && idArray.Contains(x.ContattoId.Value))))
                || (x.Livello == LivelloBlackList.Azienda && (pivaHashes.Contains(x.ValoreHash) || (x.AziendaId != null && aziendaIds.Contains(x.AziendaId.Value))))))
            .OrderBy(x => x.CreatedAt).ToListAsync(ct);
        var gdpr = await db.EsclusioniGdpr.AsNoTracking()
            .Where(x => x.RimossaIl == null && x.ScadeIl > now && (
                (x.Livello == LivelloBlackList.Contatto && (emailGdprHashes.Contains(x.ValoreHash) || (x.ContattoId != null && idArray.Contains(x.ContattoId.Value))))
                || (x.Livello == LivelloBlackList.Azienda && (pivaGdprHashes.Contains(x.ValoreHash) || (x.AziendaId != null && aziendaIds.Contains(x.AziendaId.Value))))))
            .OrderBy(x => x.GenerataIl).ToListAsync(ct);
        var consensi = await CaricaConsensiAsync(emails, ct);

        var risultati = new Dictionary<int, Contattabilita>();
        foreach (var c in contatti)
        {
            var email = KeyNormalizer.Email(c.Email);
            var piva = KeyNormalizer.PartitaIva(c.Piva);
            var emailHash = email is null ? null : hasher.Hash(LivelloBlackList.Contatto, email);
            var pivaHash = piva is null ? null : hasher.Hash(LivelloBlackList.Azienda, piva);
            var emailGdprHash = email is null ? null : hasher.HashGdpr(LivelloBlackList.Contatto, email);
            var pivaGdprHash = piva is null ? null : hasher.HashGdpr(LivelloBlackList.Azienda, piva);
            var blocchi = business.Where(v => v.Livello == LivelloBlackList.Contatto
                    ? v.ValoreHash == emailHash || v.ContattoId == c.Id
                    : v.ValoreHash == pivaHash || v.AziendaId == c.AziendaId)
                .Select(DescriviVoce).ToList();
            blocchi.AddRange(legacy.Where(v => v.Livello == LivelloBlackList.Contatto
                    ? v.ValoreHash == emailHash || v.ContattoId == c.Id
                    : v.ValoreHash == pivaHash || v.AziendaId == c.AziendaId)
                .Select(DescriviVoce));
            blocchi.AddRange(gdpr.Where(v => v.Livello == LivelloBlackList.Contatto
                    ? v.ValoreHash == emailGdprHash || v.ContattoId == c.Id
                    : v.ValoreHash == pivaGdprHash || v.AziendaId == c.AziendaId)
                .Select(DescriviGdpr));
            if (email is not null) blocchi.AddRange(BlocchiConsenso(consensi, email));
            risultati[c.Id] = Contattabilita.Da(blocchi);
        }
        return risultati;
    }

    /// <summary>
    /// Contattabilità di un destinatario di email: l'indirizzo conta da solo, ma se appartiene a Contatti di AntiCRM
    /// contano anche le esclusioni della loro Azienda (per P.IVA o per record) e quelle sul record del Contatto.
    /// Chi scrive a un indirizzo non deve poter aggirare la lista di esclusione perché l'email non è elencata da sola.
    /// `contattoId` aggiunge un Contatto noto al chiamante (per esempio quello scelto per la bozza).
    /// </summary>
    public async Task<Contattabilita> ValutaDestinatarioAsync(string? email, int? contattoId = null, CancellationToken ct = default)
    {
        var chiavi = await ValutaChiaviAsync(email, null, ct);
        var e = KeyNormalizer.Email(email);
        var ids = e is null
            ? []
            : await db.Contatti.AsNoTracking().Where(x => x.Email != null && x.Email.ToLower() == e).Select(x => x.Id).ToListAsync(ct);
        if (contattoId is { } noto && !ids.Contains(noto)) ids.Add(noto);
        if (ids.Count == 0) return chiavi;
        var perContatto = await ValutaContattiAsync(ids, ct);
        return Contattabilita.Da(chiavi.Blocchi.Concat(perContatto.Values.SelectMany(v => v.Blocchi))
            .DistinctBy(b => (b.Fonte, b.Descrizione)).ToList());
    }

    public async Task<Contattabilita> ValutaChiaviAsync(string? email, string? partitaIva, CancellationToken ct = default)
    {
        var e = KeyNormalizer.Email(email);
        var p = KeyNormalizer.PartitaIva(partitaIva);
        var emailHash = e is null ? null : hasher.Hash(LivelloBlackList.Contatto, e);
        var pivaHash = p is null ? null : hasher.Hash(LivelloBlackList.Azienda, p);
        var emailGdprHash = e is null ? null : hasher.HashGdpr(LivelloBlackList.Contatto, e);
        var pivaGdprHash = p is null ? null : hasher.HashGdpr(LivelloBlackList.Azienda, p);
        var now = DateTime.UtcNow;
        var business = await db.BlackList.AsNoTracking()
            .Where(x => x.RimossaIl == null && x.TipoLista == TipoListaEsclusione.Business && ((x.Livello == LivelloBlackList.Contatto && x.ValoreHash == emailHash)
                || (x.Livello == LivelloBlackList.Azienda && x.ValoreHash == pivaHash))).OrderBy(x => x.CreatedAt).ToListAsync(ct);
        var legacy = await db.BlackList.AsNoTracking()
            .Where(x => x.RimossaIl == null && x.TipoLista == TipoListaEsclusione.Gdpr && (x.ScadeIl == null || x.ScadeIl > now) && ((x.Livello == LivelloBlackList.Contatto && x.ValoreHash == emailHash)
                || (x.Livello == LivelloBlackList.Azienda && x.ValoreHash == pivaHash))).OrderBy(x => x.CreatedAt).ToListAsync(ct);
        var gdpr = await db.EsclusioniGdpr.AsNoTracking()
            .Where(x => x.RimossaIl == null && x.ScadeIl > now && ((x.Livello == LivelloBlackList.Contatto && x.ValoreHash == emailGdprHash)
                || (x.Livello == LivelloBlackList.Azienda && x.ValoreHash == pivaGdprHash))).OrderBy(x => x.GenerataIl).ToListAsync(ct);
        var blocchi = business.Select(DescriviVoce).Concat(legacy.Select(DescriviVoce)).Concat(gdpr.Select(DescriviGdpr)).ToList();
        if (e is not null) blocchi.AddRange(BlocchiConsenso(await CaricaConsensiAsync([e], ct), e));
        return Contattabilita.Da(blocchi);
    }

    public async Task<Contattabilita?> ValutaAziendaAsync(int aziendaId, CancellationToken ct = default)
    {
        var azienda = await db.Aziende.AsNoTracking().Where(x => x.Id == aziendaId).Select(x => new { x.Id, x.PartitaIva }).FirstOrDefaultAsync(ct);
        if (azienda is null) return null;
        var piva = KeyNormalizer.PartitaIva(azienda.PartitaIva);
        var hash = piva is null ? null : hasher.Hash(LivelloBlackList.Azienda, piva);
        var gdprHash = piva is null ? null : hasher.HashGdpr(LivelloBlackList.Azienda, piva);
        var now = DateTime.UtcNow;
        var business = await db.BlackList.AsNoTracking().Where(x => x.RimossaIl == null && x.TipoLista == TipoListaEsclusione.Business
            && x.Livello == LivelloBlackList.Azienda && (x.AziendaId == aziendaId || (hash != null && x.ValoreHash == hash))).OrderBy(x => x.CreatedAt).ToListAsync(ct);
        var legacy = await db.BlackList.AsNoTracking().Where(x => x.RimossaIl == null && x.TipoLista == TipoListaEsclusione.Gdpr
            && (x.ScadeIl == null || x.ScadeIl > now) && x.Livello == LivelloBlackList.Azienda && (x.AziendaId == aziendaId || (hash != null && x.ValoreHash == hash))).ToListAsync(ct);
        var gdpr = await db.EsclusioniGdpr.AsNoTracking().Where(x => x.RimossaIl == null && x.ScadeIl > now
            && x.Livello == LivelloBlackList.Azienda && (x.AziendaId == aziendaId || (gdprHash != null && x.ValoreHash == gdprHash))).ToListAsync(ct);
        return Contattabilita.Da(business.Select(DescriviVoce).Concat(legacy.Select(DescriviVoce)).Concat(gdpr.Select(DescriviGdpr)).ToList());
    }

    public async Task<IReadOnlyDictionary<int, Contattabilita>> ValutaAziendeAsync(IReadOnlyCollection<int> ids, CancellationToken ct = default)
    {
        var idArray = ids.Distinct().ToArray();
        var aziende = await db.Aziende.AsNoTracking().Where(x => idArray.Contains(x.Id)).Select(x => new { x.Id, x.PartitaIva }).ToListAsync(ct);
        var hashPiva = aziende.ToDictionary(a => a.Id, a => KeyNormalizer.PartitaIva(a.PartitaIva) is { } p ? hasher.Hash(LivelloBlackList.Azienda, p) : null);
        var gdprHashPiva = aziende.ToDictionary(a => a.Id, a => KeyNormalizer.PartitaIva(a.PartitaIva) is { } p ? hasher.HashGdpr(LivelloBlackList.Azienda, p) : null);
        var hashes = hashPiva.Values.OfType<string>().Distinct().ToArray();
        var gdprHashes = gdprHashPiva.Values.OfType<string>().Distinct().ToArray();
        var now = DateTime.UtcNow;
        var business = await db.BlackList.AsNoTracking().Where(x => x.RimossaIl == null && x.TipoLista == TipoListaEsclusione.Business
            && x.Livello == LivelloBlackList.Azienda && (hashes.Contains(x.ValoreHash) || (x.AziendaId != null && idArray.Contains(x.AziendaId.Value)))).ToListAsync(ct);
        var legacy = await db.BlackList.AsNoTracking().Where(x => x.RimossaIl == null && x.TipoLista == TipoListaEsclusione.Gdpr
            && (x.ScadeIl == null || x.ScadeIl > now) && x.Livello == LivelloBlackList.Azienda && (hashes.Contains(x.ValoreHash) || (x.AziendaId != null && idArray.Contains(x.AziendaId.Value)))).ToListAsync(ct);
        var gdpr = await db.EsclusioniGdpr.AsNoTracking().Where(x => x.RimossaIl == null && x.ScadeIl > now
            && x.Livello == LivelloBlackList.Azienda && (gdprHashes.Contains(x.ValoreHash) || (x.AziendaId != null && idArray.Contains(x.AziendaId.Value)))).ToListAsync(ct);
        return aziende.ToDictionary(a => a.Id, a => Contattabilita.Da(
            business.Where(v => v.AziendaId == a.Id || (hashPiva[a.Id] != null && v.ValoreHash == hashPiva[a.Id])).Select(DescriviVoce)
            .Concat(legacy.Where(v => v.AziendaId == a.Id || (hashPiva[a.Id] != null && v.ValoreHash == hashPiva[a.Id])).Select(DescriviVoce))
            .Concat(gdpr.Where(v => v.AziendaId == a.Id || (gdprHashPiva[a.Id] != null && v.ValoreHash == gdprHashPiva[a.Id])).Select(DescriviGdpr)).ToList()));
    }

    public static string Riepilogo(Contattabilita esito) => esito.Contattabile ? "OK" : $"NO · {esito.Blocchi[0].Descrizione}";

    private async Task<List<Consenso>> CaricaConsensiAsync(string[] emails, CancellationToken ct) => emails.Length == 0 ? [] : await db.Consensi.AsNoTracking().Include(x => x.FinalitaTrattamento)
        .Where(x => x.AnonimizzatoIl == null && x.EmailNormalizzata != null && emails.Contains(x.EmailNormalizzata))
        .OrderByDescending(x => x.RegistratoIl).ThenByDescending(x => x.Id).ToListAsync(ct);

    private static IEnumerable<BloccoContattabilita> BlocchiConsenso(IEnumerable<Consenso> consensi, string email) => consensi.Where(x => x.EmailNormalizzata == email)
        .GroupBy(x => x.FinalitaTrattamento!.Codice).Select(g => g.First()).Where(ultimo => ultimo.RevocatoIl is not null || !ultimo.Concesso).Select(DescriviConsenso);

    private static BloccoContattabilita DescriviConsenso(Consenso c)
    {
        var nome = c.FinalitaTrattamento!.Nome;
        if (c.RevocatoIl is not null) return new(FonteConsenso, $"Consenso \"{nome}\" revocato", c.RevocatoIl);
        if (c.RichiestoDoubleOptIn && c.VerificatoIl is null) return new(FonteConsenso, $"Consenso \"{nome}\" in attesa di conferma (double opt-in)", c.RegistratoIl);
        return new(FonteConsenso, $"Consenso \"{nome}\" negato", c.RegistratoIl);
    }

    private static BloccoContattabilita DescriviVoce(VoceBlackList v)
    {
        var note = string.IsNullOrWhiteSpace(v.Note) ? "" : $" · \"{v.Note}\"";
        var testo = v.Livello == LivelloBlackList.Azienda ? $"Azienda nella lista di esclusione · {EtichettaMotivo(v.Motivo)}{note}"
            : $"Lista di esclusione · {EtichettaMotivo(v.Motivo)}{note}";
        return new(v.TipoLista == TipoListaEsclusione.Business ? FonteBlackList : FonteGdpr, testo, v.CreatedAt);
    }

    private static BloccoContattabilita DescriviGdpr(EsclusioneGdpr v) => new(FonteGdpr,
        $"Esclusione GDPR attiva fino al {v.ScadeIl:yyyy-MM-dd}", v.GenerataIl);

    public static string EtichettaMotivo(MotivoBlackList motivo) => motivo switch
    {
        MotivoBlackList.OptOut => "ha chiesto di non essere contattato",
        MotivoBlackList.Cliente => "cliente",
        MotivoBlackList.Partner => "partner",
        MotivoBlackList.Concorrente => "concorrente",
        _ => "altro",
    };
}
