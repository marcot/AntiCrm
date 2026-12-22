using System.ComponentModel;
using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Assistente;
using AntiCrm.Api.Features.Query;
using AntiCrm.Api.Features.Report;
using AntiCrm.Api.Infrastructure;
using ModelContextProtocol.Server;

namespace AntiCrm.Api.Features.Mcp;

/// <summary>Strumenti MCP AntiCRM. Le query passano dagli stessi cataloghi e filtri dell'applicazione web.</summary>
[McpServerToolType]
public sealed class McpTools(
    QueryService query,
    AssistenteStrumenti strumenti,
    ReportService report,
    AssistenteService assistente,
    AppDbContext db,
    IHttpContextAccessor http)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly HashSet<string> TipiAzione = new(StringComparer.OrdinalIgnoreCase)
        { "report", "vista", "dashboard", "email", "campo_calcolato", "aggiornamento_massivo" };

    [McpServerTool(Name = "search_records", ReadOnly = true)]
    [Description("Cerca aziende, contatti o record di un oggetto custom. Query, filtri, ordinamento e colonne usano il catalogo AntiCRM visibile al token.")]
    public async Task<QueryResult> SearchRecords(
        [Description("azienda, contatto oppure oggetto") ] string entita,
        EntityQuery queryDefinition,
        [Description("ID dell'oggetto custom quando entita è oggetto") ] int? oggettoCustomId,
        CancellationToken ct)
    {
        var q = Limita(queryDefinition);
        return entita.Trim().ToLowerInvariant() switch
        {
            "azienda" => await query.EseguiAsync(EntitaTipo.Azienda, q, ct),
            "contatto" => await query.EseguiAsync(EntitaTipo.Contatto, q, ct),
            "oggetto" when oggettoCustomId is { } id => await query.EseguiCustomAsync(id, q, ct),
            _ => throw new QueryException("Entità non supportata: usa azienda, contatto o oggetto con oggettoCustomId"),
        };
    }

    [McpServerTool(Name = "count_records", ReadOnly = true)]
    [Description("Conta aziende, contatti o record di un oggetto custom applicando filtri e visibilità.")]
    public async Task<object> CountRecords(string entita, EntityQuery queryDefinition, int? oggettoCustomId, CancellationToken ct)
    {
        var result = await SearchRecords(entita, queryDefinition with { Page = 1, PageSize = 1, Columns = ["id"] }, oggettoCustomId, ct);
        return new { entita, totale = result.Total };
    }

    [McpServerTool(Name = "get_catalog", ReadOnly = true)]
    [Description("Restituisce campi, tipi, operatori, valori delle liste e relazioni disponibili per l'utente del token.")]
    public async Task<object> GetCatalog(
        [Description("azienda, contatto, oggetto oppure oggetti") ] string entita,
        string? oggetto,
        string? campo,
        CancellationToken ct)
    {
        var result = await strumenti.MetadatiAsync(JsonSerializer.Serialize(new { entita, oggetto, campo }, Json), ct);
        return result.PerLUtente;
    }

    [McpServerTool(Name = "analyze_report", ReadOnly = true)]
    [Description("Esegue un report di sola lettura con gli stessi controlli di visibilità e permessi dell'applicazione.")]
    public async Task<object> AnalyzeReport(DefinizioneReport definizione, CancellationToken ct)
    {
        var result = await report.EseguiAsync(definizione, 1, null, ct, 50);
        return new { result.Total, columns = result.Colonne, rows = result.Righe, rowIds = result.IdRighe };
    }

    [McpServerTool(Name = "get_job_status", ReadOnly = true)]
    [Description("Legge lo stato e l'avanzamento sintetico di un job AntiCRM. Puoi vedere i tuoi job; l'Admin può vedere tutti i job. I job di tracking LinkedIn sono condivisi.")]
    public async Task<object> GetJobStatus(
        [Description("ID del job AntiCRM") ] int id,
        CancellationToken ct)
    {
        var utente = http.HttpContext!.User;
        var payload = JsonSerializer.Serialize(new { id }, Json);
        var result = await strumenti.StatoJobAsync(payload, utente.Id(), utente.IsAdmin(), ct);
        return result.PerLUtente;
    }

    [McpServerTool(Name = "list_jobs", ReadOnly = true)]
    [Description("Elenca i job AntiCRM visibili al token, dal più recente, con tipo, descrizione, stato, conteggi e date. Puoi vedere i tuoi job; l'Admin vede tutti i job. I job di tracking LinkedIn sono condivisi.")]
    public async Task<object> ListJobs(
        [Description("Filtro facoltativo: attivi (InCoda, InCorso, InPausa), conclusi (Completato, Fallito, Annullato) oppure uno stato preciso") ] string? stato = null,
        [Description("Codice del tipo di job, facoltativo (es. linkedin.trova-referenti)") ] string? tipo = null,
        [Description("Numero massimo di job, da 1 a 50 (predefinito 20)") ] int? limite = null,
        CancellationToken ct = default)
    {
        var utente = http.HttpContext!.User;
        var payload = JsonSerializer.Serialize(new { stato, tipo, limite }, Json);
        var result = await strumenti.ElencoJobAsync(payload, utente.Id(), utente.IsAdmin(), ct);
        return result.PerLUtente;
    }

    [McpServerTool(Name = "prepare_action", ReadOnly = false)]
    [Description("Prepara una proposta di report, vista, dashboard, bozza email, campo calcolato o aggiornamento massivo. Non modifica dati: serve confirm_action.")]
    public async Task<object> PrepareAction(
        string tipo,
        [Description("Payload JSON specifico del tipo di azione; viene validato e applicato solo alla conferma") ] string payload,
        string riepilogo,
        CancellationToken ct)
    {
        RichiediScrittura();
        tipo = tipo.Trim().ToLowerInvariant();
        if (!TipiAzione.Contains(tipo)) throw new AssistenteException("Tipo di proposta non supportato");
        if (string.IsNullOrWhiteSpace(payload) || payload.Length > 100_000) throw new AssistenteException("Payload non valido");
        try { using var _ = JsonDocument.Parse(payload); }
        catch (JsonException) { throw new AssistenteException("Il payload deve essere JSON valido"); }
        if (string.IsNullOrWhiteSpace(riepilogo) || riepilogo.Length > 500) throw new AssistenteException("Il riepilogo è obbligatorio (massimo 500 caratteri)");

        var userId = http.HttpContext!.User.Id();
        var conversation = new ConversazioneAssistente { UtenteId = userId, Titolo = "Server MCP" };
        db.ConversazioniAssistente.Add(conversation);
        await db.SaveChangesAsync(ct);
        var action = new AzioneAssistente
        {
            ConversazioneAssistenteId = conversation.Id,
            UtenteId = userId,
            Tipo = tipo,
            Payload = payload,
            Riepilogo = riepilogo.Trim(),
            Stato = "in_attesa",
            CreatoIl = DateTime.UtcNow,
            ScadeIl = DateTime.UtcNow.AddMinutes(15),
        };
        db.AzioniAssistente.Add(action);
        await db.SaveChangesAsync(ct);
        return new { id = action.Id, stato = action.Stato, scadeIl = action.ScadeIl, riepilogo = action.Riepilogo };
    }

    [McpServerTool(Name = "confirm_action", ReadOnly = false, Idempotent = true)]
    [Description("Conferma una proposta MCP pendente. L'esecuzione è atomica e idempotente; una proposta scaduta o già usata non viene ripetuta.")]
    public async Task<object> ConfirmAction(int id, CancellationToken ct)
    {
        RichiediScrittura();
        return await assistente.ConfermaAsync(id, http.HttpContext!.User.Id(), http.HttpContext.User.IsAdmin(), ct);
    }

    [McpServerTool(Name = "cancel_action", ReadOnly = false, Idempotent = true)]
    [Description("Annulla una proposta MCP pendente senza modificare dati.")]
    public async Task<object> CancelAction(int id, CancellationToken ct)
    {
        RichiediScrittura();
        await assistente.AnnullaAsync(id, http.HttpContext!.User.Id(), ct);
        return new { id, stato = "annullata" };
    }

    private void RichiediScrittura()
    {
        // Fail-closed: si scrive solo con un token che dichiara esplicitamente di non essere di sola lettura.
        if (http.HttpContext?.User.FindFirst("mcp_read_only")?.Value != "false")
            throw new UnauthorizedAccessException("Il token MCP è di sola lettura");
    }

    private static EntityQuery Limita(EntityQuery q) => q with
    {
        Page = Math.Clamp(q.Page, 1, 100_000),
        PageSize = Math.Clamp(q.PageSize, 1, 100),
        Columns = q.Columns.Take(300).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
        Filters = q.Filters.Take(20).ToList(),
        Sort = q.Sort.Take(4).ToList(),
    };
}
