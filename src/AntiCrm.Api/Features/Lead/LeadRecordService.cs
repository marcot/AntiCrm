using System.Globalization;
using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Entita;
using AntiCrm.Api.Features.Sicurezza;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Lead;

/// <summary>Errore di un lead: messaggio per l'utente, stato HTTP (409 per versione o conflitto, 403 per permesso).</summary>
public sealed class LeadException(string messaggio, bool conflitto = false, bool vietato = false) : Exception(messaggio)
{
    public bool Conflitto { get; } = conflitto;
    public bool Vietato { get; } = vietato;
}

/// <summary>
/// Lead come record dell'oggetto di sistema «lead» (tappa lead). Il contenuto vive in <see cref="RecordOggetto.CustomFields"/>;
/// Azienda, Contatto e Opportunità sono relazioni tra oggetti. Questo servizio è il solo punto di accesso ai lead:
/// creazione, lettura, modifica, collegamenti e stato. Le rotte e i moduli lo usano, non la tabella.
/// </summary>
public sealed class LeadRecordService(AppDbContext db, RecordOggettoWriter writer, IVisibilitaContext vis)
{
    public const string Oggetto = "lead";
    public const string RelAzienda = "azienda";
    public const string RelContatto = "contatto";
    public const string RelOpportunita = "opportunita";

    public async Task<int> OggettoIdAsync(CancellationToken ct) =>
        await db.OggettiCustom.Where(x => x.Codice == Oggetto).Select(x => x.Id).FirstAsync(ct);

    /// <summary>Il record del lead, con la visibilità del database. Null se non esiste o non è visibile.</summary>
    public async Task<RecordOggetto?> CaricaAsync(int id, CancellationToken ct)
    {
        var oggettoId = await OggettoIdAsync(ct);
        return await db.RecordOggetto.FirstOrDefaultAsync(x => x.OggettoCustomId == oggettoId && x.Id == id, ct);
    }

    /// <summary>Crea un lead con i campi indicati. Il proprietario è chi crea; i moduli pubblici non ne hanno uno.</summary>
    public async Task<RecordOggetto> CreaAsync(Dictionary<string, object?> campi, string? proprietarioId, CancellationToken ct)
    {
        var oggettoId = await OggettoIdAsync(ct);
        var fields = await db.CampiOggetto.Where(x => x.OggettoCustomId == oggettoId && x.Attivo).ToListAsync(ct);
        var record = new RecordOggetto { OggettoCustomId = oggettoId, ProprietarioId = proprietarioId };
        try
        {
            await writer.ApplicaAsync(oggettoId, record, Json(campi), fields, ct, allowUnknownFields: true);
        }
        catch (OggettoException ex)
        {
            throw new LeadException(ex.Message);
        }
        db.RecordOggetto.Add(record);
        await db.SaveChangesAsync(ct);
        return record;
    }

    /// <summary>Aggiorna i campi indicati (gli altri restano). Controlla la versione e il permesso di modifica.</summary>
    public async Task AggiornaAsync(RecordOggetto record, Dictionary<string, object?> campi, int version, CancellationToken ct)
    {
        if (!await PermessiModifica.PuoModificareAsync(db, vis, EntitaCondivisibili.Oggetto, record.Id, ct))
            throw new LeadException("Non puoi modificare questo lead", vietato: true);
        db.Entry(record).Property(x => x.Version).OriginalValue = version;
        var fields = await db.CampiOggetto.Where(x => x.OggettoCustomId == record.OggettoCustomId && x.Attivo).ToListAsync(ct);
        try
        {
            await writer.ApplicaAsync(record.OggettoCustomId, record, Json(campi), fields, ct, allowUnknownFields: true);
        }
        catch (OggettoException ex)
        {
            throw new LeadException(ex.Message, ex.Conflitto);
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Collega il lead a un'Azienda, a un Contatto o a un'Opportunità (record dell'oggetto di sistema).</summary>
    public async Task CollegaAsync(int leadId, string relazione, int targetId, CancellationToken ct)
    {
        // Collegare un lead è una modifica del lead: vale il permesso di modifica sul record.
        if (!await PermessiModifica.PuoModificareAsync(db, vis, EntitaCondivisibili.Oggetto, leadId, ct))
            throw new LeadException("Non puoi modificare questo lead", vietato: true);
        var oggettoId = await OggettoIdAsync(ct);
        var def = await db.DefinizioniRelazione.FirstAsync(x => x.SorgenteTipo == "oggetto" && x.SorgenteOggettoId == oggettoId
            && x.Chiave == relazione && x.Attiva, ct);
        await RelazioniEndpoints.ImpostaAsync(db, def, leadId, targetId, ct);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>I campi del record come JSON (per letture e validazioni).</summary>
    public static Dictionary<string, JsonElement> CampiDi(RecordOggetto record) =>
        JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(record.CustomFields) ?? [];

    /// <summary>Stato del lead dal suo nome (il campo «stato» è una lista dei nomi degli stati).</summary>
    public async Task<StatoLead?> StatoDaNomeAsync(string? nome, CancellationToken ct) =>
        string.IsNullOrWhiteSpace(nome) ? null : await db.StatiLead.FirstOrDefaultAsync(x => x.Nome == nome, ct);

    /// <summary>Stato di default per un lead nuovo: il primo attivo non chiuso.</summary>
    public Task<StatoLead?> StatoDefaultAsync(CancellationToken ct) =>
        db.StatiLead.Where(x => x.Attivo && !x.Chiuso).OrderBy(x => x.Ordine).FirstOrDefaultAsync(ct);

    /// <summary>Stringa di un campo del record, o null.</summary>
    public static string? Testo(Dictionary<string, JsonElement> c, string chiave) =>
        c.TryGetValue(chiave, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    public static int? Intero(Dictionary<string, JsonElement> c, string chiave) =>
        c.TryGetValue(chiave, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : null;

    public static DateTime? Data(Dictionary<string, JsonElement> c, string chiave) =>
        Testo(c, chiave) is { } s && DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var d) ? d : null;

    /// <summary>Titolo del lead: nome e cognome, o l'email se mancano entrambi.</summary>
    public static string TitoloDi(string? nome, string? cognome, string? email) =>
        string.Join(' ', new[] { nome, cognome }.Where(x => !string.IsNullOrWhiteSpace(x))) is { Length: > 0 } n ? n
        : email ?? "Lead";

    private static Dictionary<string, JsonElement> Json(Dictionary<string, object?> campi) =>
        campi.ToDictionary(x => x.Key, x => JsonSerializer.SerializeToElement(x.Value));
}
