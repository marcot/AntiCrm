using System.Text.Json;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.SharePoint;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Features.Arricchimento;

/// <summary>Parametri del job: il template scelto per ogni Tipo azienda (chiave = nome del tipo, oppure «_nessuno» se non classificata).</summary>
public sealed record ParametriBozzeOutlook(Dictionary<string, int>? TemplatePerTipo)
{
    public const string ChiaveSenzaTipo = "_nessuno";
    private static readonly ParametriBozzeOutlook Vuoti = new((Dictionary<string, int>?)null);
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static string Chiave(TipoAzienda? tipo) => tipo?.ToString() ?? ChiaveSenzaTipo;

    public static ParametriBozzeOutlook Leggi(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return Vuoti;
        try { return JsonSerializer.Deserialize<ParametriBozzeOutlook>(json, Json) ?? Vuoti; }
        catch (JsonException) { return Vuoti; }
    }
}

/// <summary>
/// azienda.crea-bozza-outlook: crea una bozza Outlook per l'Azienda, indirizzata al contatto principale, con il template scelto
/// per il suo Tipo azienda. Riusa <see cref="BozzaOutlookService"/>: barriera lista di esclusione, attività, firma e passaggio della
/// Qualifica da «Da valutare» a «Creata la bozza email» (solo se ancora «Da valutare») restano là.
/// </summary>
public sealed class CreaBozzaOutlook() : EmailOutlookJob(invio: false)
{
    public const string TipoJob = "azienda.crea-bozza-outlook";

    public override string Tipo => TipoJob;
    public override string Nome => "Crea bozze Outlook";
    public override string Descrizione => "Crea una bozza in Outlook per il contatto principale dell'azienda, col template scelto per il suo tipo. Non invia nulla.";
}

/// <summary>
/// azienda.invia-email-outlook: come <see cref="CreaBozzaOutlook"/>, ma invia subito l'email dall'Outlook dell'utente.
/// Dopo l'invio confermato da Outlook, la Qualifica diventa sempre «Contattato via email».
/// </summary>
public sealed class InviaEmailOutlook() : EmailOutlookJob(invio: true)
{
    public const string TipoJob = "azienda.invia-email-outlook";

    public override string Tipo => TipoJob;
    public override string Nome => "Invia email da Outlook";
    public override string Descrizione => "Invia subito un'email dall'Outlook dell'utente al contatto principale dell'azienda, col template scelto per il suo tipo.";
}

/// <summary>Esecuzione comune ai job email Outlook: destinatario, template per tipo, esiti ed errori.</summary>
public abstract class EmailOutlookJob(bool invio) : IArricchimento
{
    public abstract string Tipo { get; }
    public EntitaTipo Entita => EntitaTipo.Azienda;
    public abstract string Nome { get; }
    public abstract string Descrizione { get; }
    public string Risorsa => Risorse.Graph;
    public double SecondiStimati => 3;
    public Task<string?> NonDisponibileAsync(IServiceProvider sp, CancellationToken ct) => Task.FromResult<string?>(null);

    /// <summary>Contatto a cui scrivere: il principale con email, altrimenti il primo altro contatto attivo con email.</summary>
    public static Task<Contatto?> ContattoDestinatarioAsync(Data.AppDbContext db, int aziendaId, CancellationToken ct) =>
        db.Contatti.AsNoTracking()
            .Where(c => c.AziendaId == aziendaId && c.Attivo && c.CancellazioneGdprIl == null && c.Email != null && c.Email != "")
            .OrderByDescending(c => c.Principale).ThenBy(c => c.Id)
            .FirstOrDefaultAsync(ct);

    public async Task<EsitoArricchimento> EseguiAsync(ContestoItem ctx, CancellationToken ct)
    {
        var log = ctx.Services.GetRequiredService<Office365Log>();
        var utenteId = ctx.Job.UtenteId;
        var cosa = invio ? "Email" : "Bozza";
        var evento = invio ? "office365.job.email" : "office365.job.bozza";
        var azienda = await ctx.Db.Aziende.AsNoTracking().Where(a => a.Id == ctx.EntitaId)
            .Select(a => new { a.Id, a.RagioneSociale, a.TipoAzienda }).FirstOrDefaultAsync(ct)
            ?? throw new ArricchimentoException(TipoErrore.NonTrovato, "Azienda inesistente");

        var contatto = await ContattoDestinatarioAsync(ctx.Db, azienda.Id, ct);
        if (contatto is null)
        {
            const string motivo = "L'azienda non ha un contatto attivo con email";
            await log.ScriviAsync(Office365Log.Avviso, $"{evento}-saltata", $"{cosa} saltata per «{azienda.RagioneSociale}»: {motivo}",
                $"aziendaId={azienda.Id}", utenteId: utenteId, ct: ct);
            return EsitoArricchimento.Saltato(motivo, EsitiItem.PrerequisitoMancante);
        }

        var parametri = ParametriBozzeOutlook.Leggi(ctx.Job.Parametri);
        int? templateId = parametri.TemplatePerTipo is { } mappa && mappa.TryGetValue(ParametriBozzeOutlook.Chiave(azienda.TipoAzienda), out var id) ? id : null;

        try
        {
            var servizio = ctx.Services.GetRequiredService<BozzaOutlookService>();
            var richiesta = new CreaBozzaRequest(contatto.Email!, "", "", azienda.Id, contatto.Id, templateId);
            var esito = invio ? await servizio.InviaAsync(utenteId, richiesta, ct, ctx.Job.Id) : await servizio.CreaAsync(utenteId, richiesta, ct);
            var qualifica = invio ? Qualifica.ContattatoViaEmail : Qualifica.BozzaEmailCreata;
            await log.ScriviAsync(Office365Log.Informazione, invio ? "office365.job.email-inviata" : "office365.job.bozza-creata",
                $"{(invio ? "Email inviata" : "Bozza Outlook creata")} per «{azienda.RagioneSociale}»",
                $"aziendaId={azienda.Id}; contattoId={contatto.Id}; templateId={templateId?.ToString() ?? "auto"}; messageId={(esito.MessageId is { Length: > 0 } m ? m : "-")}; qualificaAggiornata={esito.QualificaAggiornata}",
                utenteId: utenteId, ct: ct);
            return new EsitoArricchimento
            {
                Codice = EsitiItem.Elaborato,
                Riepilogo = $"{(invio ? "Email inviata" : "Bozza")} a {contatto.Email}" + (esito.QualificaAggiornata ? $" · qualifica → {qualifica}" : ""),
                Grezzo = new { esito.MessageId, esito.WebUrl, ContattoId = contatto.Id, TemplateId = templateId, esito.QualificaAggiornata, Inviata = invio },
            };
        }
        catch (BozzaOutlookException ex)
        {
            var dettagli = $"HTTP {ex.Stato}; {ex.Dettagli ?? "-"}; aziendaId={azienda.Id}; contattoId={contatto.Id}; templateId={templateId?.ToString() ?? "auto"}";
            // Destinatario o template non utilizzabili, contatto in lista di esclusione: l'azienda si salta, il job prosegue.
            if (ex.Stato is 400 or 403 or 404)
            {
                await log.ScriviAsync(Office365Log.Avviso, $"{evento}-saltata", $"{cosa} saltata per «{azienda.RagioneSociale}»: {ex.Message}", dettagli, utenteId: utenteId, ct: ct);
                return EsitoArricchimento.Saltato(ex.Message, EsitiItem.PrerequisitoMancante);
            }
            await log.ScriviAsync(Office365Log.Errore, $"{evento}-fallita", $"{cosa} fallita per «{azienda.RagioneSociale}»: {ex.Message}", dettagli, utenteId: utenteId, ct: ct);
            // Invio forse già partito: niente retry automatico (eviterebbe un doppio invio), l'item fallisce con il motivo.
            if (ex.InvioIncerto) throw new ArricchimentoException(TipoErrore.NonValido, ex.Message);
            // 5xx/429: errore temporaneo, il worker ritenta con backoff. 401/501: account scollegato o integrazione spenta:
            // l'item fallisce (non si mette in pausa la risorsa, che ferma anche i job degli altri utenti) e si riprova dopo il ricollegamento.
            throw new ArricchimentoException(ex.Stato >= 500 && ex.Stato != 501 ? TipoErrore.Transitorio : TipoErrore.NonValido, ex.Message);
        }
    }
}
