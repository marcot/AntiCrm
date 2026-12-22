using System.Globalization;
using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Entita;
using AntiCrm.Api.Features.Sicurezza;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Lead;

/// <summary>Errore di un'opportunità: messaggio per l'utente e stato HTTP (409 per la versione).</summary>
public sealed class OpportunitaException(string messaggio, bool conflitto = false, bool vietato = false) : Exception(messaggio)
{
    public bool Conflitto { get; } = conflitto;
    /// <summary>L'utente non può modificare questa opportunità (proprietà e condivisione): 403.</summary>
    public bool Vietato { get; } = vietato;
}

/// <summary>
/// Opportunità come record dell'oggetto di sistema «opportunita» (tappa 1 dell'Object Manager). Il contenuto vive in
/// <see cref="RecordOggetto.CustomFields"/>, Azienda e Contatto in relazioni tra oggetti. Le risposte restano quelle di
/// sempre, così le schermate non cambiano.
/// </summary>
public sealed class OpportunitaRecordService(AppDbContext db, RecordOggettoWriter writer, IVisibilitaContext vis)
{
    public const string Oggetto = "opportunita";

    public async Task<int> OggettoIdAsync(CancellationToken ct) =>
        await db.OggettiCustom.Where(x => x.Codice == Oggetto).Select(x => x.Id).FirstAsync(ct);

    /// <summary>Crea un'opportunità. La fase (o quella di default) fissa la probabilità se non è indicata.</summary>
    public async Task<RecordOggetto> CreaAsync(OpportunitaRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Nome)) throw new OpportunitaException("Il nome dell'opportunità è obbligatorio");
        if (!await db.Aziende.AnyAsync(x => x.Id == r.AziendaId, ct)) throw new OpportunitaException("Azienda inesistente");
        var fase = r.FaseId is { } id
            ? await db.FasiOpportunita.FirstOrDefaultAsync(x => x.Id == id && x.Attiva, ct)
            : await db.FasiOpportunita.Where(x => x.Attiva && !x.Chiusa).OrderBy(x => x.Ordine).FirstOrDefaultAsync(ct);
        if (fase is null) throw new OpportunitaException("Nessuna fase opportunità attiva configurata");

        var oggettoId = await OggettoIdAsync(ct);
        var campi = new Dictionary<string, object?>
        {
            ["name"] = Pulisci(r.Nome),
            ["valore"] = r.Valore,
            ["valuta"] = string.IsNullOrWhiteSpace(r.Valuta) ? "EUR" : r.Valuta.Trim().ToUpperInvariant(),
            ["fase"] = fase.Nome,
            ["probabilita"] = r.Probabilita ?? fase.Probabilita,
            ["chiusuraPrevista"] = r.ChiusuraPrevista?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["note"] = string.IsNullOrWhiteSpace(r.Note) ? null : r.Note.Trim(),
        };
        var fields = await db.CampiOggetto.Where(x => x.OggettoCustomId == oggettoId && x.Attivo).ToListAsync(ct);
        var input = Json(campi);
        // Il proprietario è chi crea: senza di lui il record sarebbe visibile a tutti.
        var record = new RecordOggetto { OggettoCustomId = oggettoId, ProprietarioId = vis.UtenteId };
        try
        {
            await writer.ApplicaAsync(oggettoId, record, input, fields, ct);
        }
        catch (OggettoException ex)
        {
            throw new OpportunitaException(ex.Message);
        }
        db.RecordOggetto.Add(record);
        await db.SaveChangesAsync(ct);
        await ImpostaCollegamentiAsync(record.Id, r.AziendaId, r.ContattoId, oggettoId, ct);
        return record;
    }

    /// <summary>Modifica con controllo di versione. Restituisce null se l'opportunità non esiste.</summary>
    public async Task<RecordOggetto?> AggiornaAsync(int id, OpportunitaUpdateRequest r, int version, CancellationToken ct)
    {
        var oggettoId = await OggettoIdAsync(ct);
        var record = await db.RecordOggetto.FirstOrDefaultAsync(x => x.OggettoCustomId == oggettoId && x.Id == id, ct);
        if (record is null) return null;
        if (!await PermessiModifica.PuoModificareAsync(db, vis, EntitaCondivisibili.Oggetto, id, ct))
            throw new OpportunitaException("Non puoi modificare questa opportunità", vietato: true);
        if (r.Probabilita is < 0 or > 100) throw new OpportunitaException("Probabilità non valida");
        if (r.Valore is < 0) throw new OpportunitaException("Valore non valido");
        if (!string.IsNullOrWhiteSpace(r.Nome) && r.Nome.Length > 200) throw new OpportunitaException("Nome non valido");

        var campi = new Dictionary<string, object?>();
        if (!string.IsNullOrWhiteSpace(r.Nome)) campi["name"] = Pulisci(r.Nome);
        if (r.FaseId is { } faseId)
        {
            var fase = await db.FasiOpportunita.FirstOrDefaultAsync(x => x.Id == faseId && x.Attiva, ct)
                ?? throw new OpportunitaException("Fase inesistente o non attiva");
            campi["fase"] = fase.Nome;
            campi["probabilita"] = r.Probabilita ?? fase.Probabilita;
        }
        else if (r.Probabilita is { } prob) campi["probabilita"] = prob;
        campi["valore"] = r.Valore;
        if (!string.IsNullOrWhiteSpace(r.Valuta)) campi["valuta"] = r.Valuta.Trim().ToUpperInvariant();
        campi["chiusuraPrevista"] = r.ChiusuraPrevista?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        campi["note"] = string.IsNullOrWhiteSpace(r.Note) ? null : r.Note.Trim();

        db.Entry(record).Property(x => x.Version).OriginalValue = version;
        var fields = await db.CampiOggetto.Where(x => x.OggettoCustomId == oggettoId && x.Attivo).ToListAsync(ct);
        try
        {
            await writer.ApplicaAsync(oggettoId, record, Json(campi), fields, ct);
        }
        catch (OggettoException ex)
        {
            throw new OpportunitaException(ex.Message, ex.Conflitto);
        }
        await db.SaveChangesAsync(ct);
        return record;
    }

    /// <summary>Opportunità collegata a un lead convertito: stessa creazione, senza richiesta HTTP.</summary>
    public Task<RecordOggetto> CreaDaConversioneAsync(string nome, int aziendaId, int? contattoId, int faseId, decimal? valore,
        string valuta, int probabilita, CancellationToken ct) =>
        CreaAsync(new OpportunitaRequest(nome, aziendaId, contattoId, faseId, valore, valuta, probabilita, null, null), ct);

    /// <summary>Un'opportunità nella forma che le schermate già leggono.</summary>
    public async Task<object?> DettaglioAsync(int id, CancellationToken ct)
    {
        var oggettoId = await OggettoIdAsync(ct);
        var record = await db.RecordOggetto.AsNoTracking().FirstOrDefaultAsync(x => x.OggettoCustomId == oggettoId && x.Id == id, ct);
        return record is null ? null : (await DtoAsync([record], oggettoId, ct))[0];
    }

    /// <summary>Le opportunità più recenti, nella forma dell'elenco.</summary>
    public async Task<List<object>> ElencoAsync(CancellationToken ct)
    {
        var oggettoId = await OggettoIdAsync(ct);
        var records = await db.RecordOggetto.AsNoTracking().Where(x => x.OggettoCustomId == oggettoId)
            .OrderByDescending(x => x.UpdatedAt).Take(500).ToListAsync(ct);
        return await DtoAsync(records, oggettoId, ct);
    }

    private async Task<List<object>> DtoAsync(IReadOnlyList<RecordOggetto> records, int oggettoId, CancellationToken ct)
    {
        var ids = records.Select(r => r.Id).ToList();
        var defs = await db.DefinizioniRelazione.AsNoTracking().Where(x => x.SorgenteTipo == "oggetto" && x.SorgenteOggettoId == oggettoId && x.Attiva).ToListAsync(ct);
        var defAzienda = defs.Single(x => x.DestinazioneTipo == "azienda").Id;
        var defContatto = defs.SingleOrDefault(x => x.DestinazioneTipo == "contatto")?.Id;
        var collegamenti = await db.RelazioniOggetto.AsNoTracking()
            .Where(x => x.SorgenteRecordId != null && ids.Contains(x.SorgenteRecordId.Value)).ToListAsync(ct);
        var aziendaDi = collegamenti.Where(x => x.DefinizioneRelazioneId == defAzienda && x.DestinazioneAziendaId != null)
            .ToDictionary(x => x.SorgenteRecordId!.Value, x => x.DestinazioneAziendaId!.Value);
        var contattoDi = collegamenti.Where(x => x.DefinizioneRelazioneId == defContatto && x.DestinazioneContattoId != null)
            .ToDictionary(x => x.SorgenteRecordId!.Value, x => x.DestinazioneContattoId!.Value);
        var nomiAzienda = await db.Aziende.AsNoTracking().Where(x => aziendaDi.Values.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.RagioneSociale, ct);
        var contatti = await db.Contatti.AsNoTracking().Where(x => contattoDi.Values.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => string.Join(' ', new[] { x.Nome, x.Cognome }.Where(s => !string.IsNullOrWhiteSpace(s))), ct);
        var fasi = await db.FasiOpportunita.AsNoTracking().ToDictionaryAsync(x => x.Nome, ct);
        // Fase 7: i campi che il ruolo non può leggere non escono (il nome del record resta sempre).
        var livelli = await LivelliCampi.PerUtenteAsync(db, vis, ct);
        var scope = LivelliCampi.ScopeOggetto(oggettoId);
        bool Leggibile(string chiave) => livelli.Leggibile(scope, LivelliCampi.ChiaveCampoOggetto(chiave));

        return records.Select(r =>
        {
            var c = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(r.CustomFields) ?? [];
            aziendaDi.TryGetValue(r.Id, out var aziendaId);
            contattoDi.TryGetValue(r.Id, out var contattoId);
            var fase = Leggibile("fase") && Testo(c, "fase") is { } nomeFase && fasi.TryGetValue(nomeFase, out var f) ? f : null;
            return (object)new
            {
                r.Id, crmKey = $"OPP-{r.Id:D6}", nome = Testo(c, "name") ?? r.Titolo,
                aziendaId = aziendaId == 0 ? (int?)null : aziendaId,
                azienda = aziendaId != 0 && nomiAzienda.TryGetValue(aziendaId, out var n) ? n : null,
                contattoId = contattoId == 0 ? (int?)null : contattoId,
                contatto = contattoId != 0 && contatti.TryGetValue(contattoId, out var cn) ? cn : null,
                valore = Leggibile("valore") ? Decimale(c, "valore") : null,
                valuta = Leggibile("valuta") ? Testo(c, "valuta") ?? "EUR" : null,
                probabilita = Leggibile("probabilita") ? Intero(c, "probabilita") ?? 0 : (int?)null,
                chiusuraPrevista = Leggibile("chiusuraPrevista") ? Data(c, "chiusuraPrevista") : null,
                note = Leggibile("note") ? Testo(c, "note") : null,
                fase = fase is null ? null : new { fase.Id, fase.Codice, fase.Nome, fase.Probabilita, fase.Chiusa, fase.Vinta },
                version = r.Version,
            };
        }).ToList();
    }

    private static string? Testo(Dictionary<string, JsonElement> c, string chiave) =>
        c.TryGetValue(chiave, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static decimal? Decimale(Dictionary<string, JsonElement> c, string chiave) =>
        c.TryGetValue(chiave, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDecimal() : null;

    private static int? Intero(Dictionary<string, JsonElement> c, string chiave) =>
        c.TryGetValue(chiave, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : null;

    private static DateTime? Data(Dictionary<string, JsonElement> c, string chiave) =>
        Testo(c, chiave) is { } s && DateTime.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    private async Task ImpostaCollegamentiAsync(int recordId, int aziendaId, int? contattoId, int oggettoId, CancellationToken ct)
    {
        var defs = await db.DefinizioniRelazione.Where(x => x.SorgenteTipo == "oggetto" && x.SorgenteOggettoId == oggettoId && x.Attiva).ToListAsync(ct);
        var azienda = defs.Single(x => x.DestinazioneTipo == "azienda");
        await RelazioniEndpoints.ImpostaAsync(db, azienda, recordId, aziendaId, ct);
        if (contattoId is { } c && defs.SingleOrDefault(x => x.DestinazioneTipo == "contatto") is { } contatto)
            await RelazioniEndpoints.ImpostaAsync(db, contatto, recordId, c, ct);
        await db.SaveChangesAsync(ct);
    }

    private static Dictionary<string, JsonElement> Json(Dictionary<string, object?> campi) =>
        campi.ToDictionary(x => x.Key, x => JsonSerializer.SerializeToElement(x.Value));

    private static string Pulisci(string value) => string.Join(' ', value.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
