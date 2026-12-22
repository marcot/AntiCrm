using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Entita;

namespace AntiCrm.Api.Features.Arricchimento;

/// <summary>Risorse esterne con limiti di concorrenza propri.</summary>
public static class Risorse
{
    public const string Smtp = "smtp";
    public const string LinkedIn = "linkedin";
    public const string Llm = "llm";
    public const string Web = "web";
    /// <summary>Scheda reportaziende.it: un solo accesso alla volta, via proxy (rischio di blocco dell'abbonamento).</summary>
    public const string Reportaziende = "reportaziende";
    /// <summary>Microsoft Graph (bozze e invii Outlook): un item alla volta, perché ogni chiamata ruota il refresh token dell'utente.</summary>
    public const string Graph = "graph";
    /// <summary>Elaborazione solo locale (nessuna rete): non serve proteggere nessuna risorsa esterna.</summary>
    public const string Locale = "locale";
}

/// <summary>Arricchimenti disponibili per i job manuali ma esclusi dalle pianificazioni.</summary>
public static class PoliticaPianificazioni
{
    public static readonly IReadOnlySet<string> NonPianificabili = new HashSet<string>(StringComparer.Ordinal)
    {
        "linkedin.cerca-contatto",
        "linkedin.importa-profilo",
        "linkedin.verifica-impiego",
        "azienda.trova-referenti",
        CreaBozzaOutlook.TipoJob,
        InviaEmailOutlook.TipoJob,
    };

    public static bool Pianificabile(string tipo) => !NonPianificabili.Contains(tipo);

    /// <summary>Tipi che richiedono parametri scelti dall'utente: si lanciano solo dal loro dialog, non dal menu «Arricchisci».</summary>
    public static readonly IReadOnlySet<string> SoloDialogDedicato = new HashSet<string>(StringComparer.Ordinal)
    {
        CreaBozzaOutlook.TipoJob,
        InviaEmailOutlook.TipoJob,
        MonitorConsegnaOutlook.TipoJob,
    };
}

/// <summary>Arricchimenti di ricerca iniziale che richiedono un'Azienda ancora «Da valutare».</summary>
public static class PoliticaQualificaArricchimenti
{
    public static readonly IReadOnlySet<string> RicercaInizialeAzienda = new HashSet<string>(StringComparer.Ordinal)
    {
        "azienda.verifica-sito",
        "azienda.trova-linkedin",
        "azienda.trova-sito-da-linkedin",
        "azienda.trova-referenti",
        TrovaReferentiLeggero.TipoJob,
        EmailPersonaleReferente.TipoJob,
        "azienda.profilo",
        "azienda.sito-e-contatto-reportaziende",
    };
}

/// <summary>
/// Una modifica proposta da un arricchimento (diventa una Proposta). <paramref name="SogliaDi"/> è il tipo di arricchimento
/// la cui soglia decide l'applicazione automatica, quando non è quella del job: il sito trovato dal profilo AI segue la
/// soglia di «Trova e verifica sito aziendale».
/// <paramref name="SoloSeVuoto"/>: applicata da sola solo se il campo è vuoto; se contiene già un valore resta da confermare.
/// </summary>
public sealed record PropostaNuova(
    string Campo,
    string? ValoreProposto,
    int Confidenza,
    string? Evidenze = null,
    EntitaTipo? Entita = null,
    int? EntitaId = null,
    string? ValoreAttuale = null,
    string? SogliaDi = null,
    bool SoloSeVuoto = false);

/// <summary>Esito dell'elaborazione di un item.</summary>
public sealed class EsitoArricchimento
{
    public static EsitoArricchimento Saltato(string motivo, string? codice = null) => new() { MotivoSalto = motivo, Codice = codice };

    /// <summary>Riepilogo leggibile (mostrato nella pagina del job).</summary>
    public string? Riepilogo { get; set; }
    /// <summary>Riprogramma l'item senza chiuderlo; usato dai controlli asincroni che devono attendere un evento esterno.</summary>
    public DateTime? RiprovaIl { get; set; }
    public string? MotivoSalto { get; set; }
    /// <summary>Esito esplicito della tassonomia <see cref="EsitiItem"/>; se null il worker ne usa uno generico.</summary>
    public string? Codice { get; set; }
    /// <summary>Esito anomalo ma non un errore (email rifiutata, non lavora più in azienda…): avviso a schermo e nello storico.</summary>
    public string? Anomalia { get; set; }
    /// <summary>Risultato grezzo (JSON) conservato sul JobItem per 90 giorni.</summary>
    public object? Grezzo { get; set; }
    public List<PropostaNuova> Proposte { get; } = [];
    /// <summary>
    /// Errori tollerati durante l'esecuzione (una lettura non riuscita, si è passati a un'alternativa): non cambiano l'esito
    /// dell'item ma il worker li scrive sempre nel log di sistema, così un guasto ripetuto non resta invisibile.
    /// </summary>
    public List<string> ErroriInterni { get; } = [];
    /// <summary>
    /// Esiti diretti del controllo (es. data ed esito della verifica): non sono Proposte, si scrivono sempre
    /// ("Le date di verifica si aggiornano anche quando il valore non cambia").
    /// </summary>
    public Action<AppDbContext, Riferimenti>? AggiornamentiDiretti { get; set; }
}

public enum TipoErrore { Transitorio, BloccoRisorsa, NonTrovato, NonValido }

/// <summary>Errore classificato: decide retry, pausa della risorsa o fallimento dell'item.</summary>
public sealed class ArricchimentoException(TipoErrore tipo, string message, Exception? inner = null) : Exception(message, inner)
{
    public TipoErrore Tipo { get; } = tipo;
}

/// <summary>Un tipo di arricchimento (CONTEXT.md: Tipo di arricchimento).</summary>
public interface IArricchimento
{
    string Tipo { get; }
    EntitaTipo Entita { get; }
    string Nome { get; }
    string Descrizione { get; }
    string Risorsa { get; }
    /// <summary>Secondi stimati per record, per la stima prima di un job massivo.</summary>
    double SecondiStimati { get; }
    /// <summary>Null se utilizzabile, altrimenti il motivo (es. cookie LinkedIn mancante).</summary>
    Task<string?> NonDisponibileAsync(IServiceProvider sp, CancellationToken ct);
    Task<EsitoArricchimento> EseguiAsync(ContestoItem ctx, CancellationToken ct);
}

/// <param name="ParametriItem">Parametri propri dell'item (<see cref="JobItem.Parametri"/>); null se valgono quelli del job.</param>
public sealed record ContestoItem(AppDbContext Db, Riferimenti Rif, int EntitaId, Job Job, IServiceProvider Services, string? ParametriItem = null);

/// <summary>Soglie di applicazione automatica predefinite; null = mai automatica.</summary>
public static class SoglieDefault
{
    public static readonly Dictionary<string, int?> Valori = new()
    {
        ["email.indovina"] = 90,
        ["azienda.email-personale"] = 90,
        ["linkedin.cerca-contatto"] = 85,
        ["linkedin.importa-profilo"] = 80,
        ["linkedin.verifica-impiego"] = null,
        ["linkedin.traccia-impiego"] = null,
        ["azienda.verifica-sito"] = 95,
        ["azienda.trova-linkedin"] = 85,
        ["azienda.trova-sito-da-linkedin"] = 90,
        ["azienda.profilo"] = 70,
    };
}
