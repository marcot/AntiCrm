using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Entita;
using AntiCrm.Api.Features.Feed;
using AntiCrm.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.SharePoint;

/// <summary>
/// Registra nell'oggetto Attività la creazione di una bozza o l'invio di una mail, collegata a Contatto e Azienda, e ne
/// lascia traccia nel Feed quando l'esito è definitivo (bozza in Outlook o email inviata).
/// </summary>
public sealed class EmailAttivitaService(AppDbContext db, FeedService feed, ILogger<EmailAttivitaService> logger)
{
    public const string StatoInviata = "Inviata";
    public const string StatoBozza = "Bozza in Outlook";
    public const string StatoMancataConsegna = "Mancata consegna";

    public async Task<int?> IniziaAsync(string? userId, CreaBozzaRequest request, string html, string text, int? templateVersion, CancellationToken ct,
        string stato = "Creata")
    {
        var oggetto = await db.OggettiCustom.FirstOrDefaultAsync(x => x.Codice == "attivita" && x.Attivo, ct);
        if (oggetto is null) return null;
        var campi = new Dictionary<string, object?>
        {
            ["name"] = request.Oggetto.Trim(), ["tipo"] = "Email", ["stato"] = stato,
            ["destinatario"] = request.A.Trim(), ["oggettoEmail"] = request.Oggetto.Trim(),
            ["corpoHtml"] = html, ["corpoTesto"] = text,
            ["templateId"] = request.TemplateId, ["templateVersione"] = templateVersion,
        };
        if (stato == StatoInviata)
        {
            campi["consegnaControllata"] = false;
            campi["inviataIl"] = DateTime.UtcNow;
            campi["canaleInvio"] = "CRM";
        }
        var record = new RecordOggetto
        {
            OggettoCustomId = oggetto.Id,
            ProprietarioId = userId,
            CustomFields = JsonSerializer.Serialize(campi),
            Titolo = request.Oggetto.Trim(),
        };
        db.RecordOggetto.Add(record);
        await db.SaveChangesAsync(ct);
        await ImpostaRelazioneAsync(oggetto.Id, "azienda", record.Id, request.AziendaId, ct);
        await ImpostaRelazioneAsync(oggetto.Id, "contatto", record.Id, request.ContattoId, ct);
        if (stato is StatoInviata or StatoBozza)
            await RegistraFeedAsync(record.Id, stato, request.Oggetto.Trim(), request.A.Trim(), request.ContattoId, request.AziendaId, ct);
        await db.SaveChangesAsync(ct);
        return record.Id;
    }

    /// <summary>
    /// Un'email è partita davvero (non una bozza): si registra come Attività «Inviata», collegata al Contatto che ha
    /// quell'indirizzo e alla sua Azienda. Senza un Contatto corrispondente non c'è nulla a cui associarla e non si registra.
    /// Il proprietario è quello dell'Azienda, così l'attività è visibile a chi vede il record.
    /// </summary>
    public async Task<int?> RegistraInvioAsync(MailMessage m, CancellationToken ct)
    {
        var email = KeyNormalizer.Email(m.To);
        if (email is null) return null;
        var contatto = await db.Contatti.AsNoTracking().Where(x => x.Email != null && x.Email.ToLower() == email)
            .OrderBy(x => x.Id).Select(x => new { x.Id, x.AziendaId }).FirstOrDefaultAsync(ct);
        if (contatto is null) return null;
        var proprietario = await db.Aziende.AsNoTracking().Where(x => x.Id == contatto.AziendaId).Select(x => x.ProprietarioId).FirstOrDefaultAsync(ct);
        return await IniziaAsync(proprietario, new CreaBozzaRequest(m.To, m.Subject, m.Html, contatto.AziendaId, contatto.Id), m.Html, m.Text, null, ct, StatoInviata);
    }

    public async Task EsitoAsync(int? id, string stato, BozzaOutlookResult? bozza, string? errore, CancellationToken ct,
        string? canaleInvio = null)
    {
        if (id is null) return;
        var record = await db.RecordOggetto.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (record is null) return;
        var campi = JsonSerializer.Deserialize<Dictionary<string, object?>>(record.CustomFields) ?? [];
        campi["stato"] = stato;
        if (stato == StatoInviata)
        {
            campi["consegnaControllata"] = false;
            if (!campi.ContainsKey("inviataIl")) campi["inviataIl"] = DateTime.UtcNow;
            if (canaleInvio is not null) campi["canaleInvio"] = canaleInvio;
        }
        if (bozza is not null)
        {
            campi["outlookWebUrl"] = bozza.WebUrl;
            campi["outlookMessageId"] = bozza.MessageId;
        }
        if (!string.IsNullOrWhiteSpace(errore)) campi["errore"] = errore;
        record.CustomFields = JsonSerializer.Serialize(campi);
        if (stato is StatoInviata or StatoBozza)
        {
            var collegamenti = await db.RelazioniOggetto.AsNoTracking().Where(x => x.SorgenteRecordId == record.Id)
                .Select(x => new { x.DestinazioneContattoId, x.DestinazioneAziendaId }).ToListAsync(ct);
            await RegistraFeedAsync(record.Id, stato, Testo(campi, "oggettoEmail") ?? record.Titolo, Testo(campi, "destinatario"),
                collegamenti.Select(x => x.DestinazioneContattoId).FirstOrDefault(x => x is not null),
                collegamenti.Select(x => x.DestinazioneAziendaId).FirstOrDefault(x => x is not null), ct);
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Evento del Feed per una bozza creata o un'email inviata: sul Contatto se c'è (con la sua Azienda), altrimenti sull'Azienda.
    /// Senza Azienda non si registra (il Feed è filtrato sulle Aziende visibili). Un errore qui non deve far fallire la bozza
    /// né, soprattutto, far ritentare un invio già partito: si registra nel log e si prosegue.
    /// </summary>
    private async Task RegistraFeedAsync(int attivitaId, string stato, string? oggetto, string? destinatario, int? contattoId, int? aziendaId,
        CancellationToken ct)
    {
        try
        {
            if (contattoId is { } cid && aziendaId is null)
                aziendaId = await db.Contatti.AsNoTracking().Where(x => x.Id == cid).Select(x => (int?)x.AziendaId).FirstOrDefaultAsync(ct);
            if (aziendaId is not { } aid) return;
            var inviata = stato == StatoInviata;
            await feed.RegistraAsync(db, new NuovoEventoFeed(
                inviata ? TipiEventoFeed.EmailInviata : TipiEventoFeed.BozzaEmail,
                contattoId is null ? EntitaTipo.Azienda : EntitaTipo.Contatto, contattoId ?? aid, aid,
                StatiEventoFeed.Informativo, 100, null, string.IsNullOrWhiteSpace(oggetto) ? "(senza oggetto)" : oggetto.Trim(),
                string.IsNullOrWhiteSpace(destinatario) ? null : $"A: {destinatario.Trim()}",
                null, null, DateTime.UtcNow, $"attivita:{attivitaId}", attivitaId), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Evento del Feed non registrato per l'attività email {AttivitaId}", attivitaId);
        }
    }

    private static string? Testo(Dictionary<string, object?> campi, string chiave) =>
        campi.TryGetValue(chiave, out var v) ? v switch
        {
            JsonElement { ValueKind: JsonValueKind.String } j => j.GetString(),
            string s => s,
            _ => null,
        } : null;

    private async Task ImpostaRelazioneAsync(int oggettoId, string chiave, int recordId, int? destinazioneId, CancellationToken ct)
    {
        if (destinazioneId is null) return;
        var def = await db.DefinizioniRelazione.FirstOrDefaultAsync(x => x.SorgenteTipo == "oggetto" &&
            x.SorgenteOggettoId == oggettoId && x.Chiave == chiave && x.Attiva, ct);
        if (def is null) return;
        await RelazioniEndpoints.ImpostaAsync(db, def, recordId, destinazioneId, ct);
    }
}
