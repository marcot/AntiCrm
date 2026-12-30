namespace AntiCrm.Api.Domain;

public enum StatoJob { InCoda, InCorso, InPausa, Completato, Annullato, Fallito }

public enum StatoItem { InCoda, InCorso, Completato, Fallito, Saltato, Annullato }

/// <summary>Costanti dei job creati dal sistema (non da un utente).</summary>
public static class OrigineJob
{
    /// <summary>Tipo di arricchimento «Indovina email» (email.indovina).</summary>
    public const string TipoIndovinaEmail = "email.indovina";
    /// <summary>Controllo asincrono dei rapporti NDR ricevuti dopo l'invio diretto di un'email Outlook.</summary>
    public const string TipoMonitorConsegnaOutlook = "email.monitor-consegna-outlook";
    /// <summary>Parametro di un job «Indovina email» lanciato quando un Contatto diventa principale: non cerca se l'email c'è già.</summary>
    public const string PrincipaleAutomatico = "principale-automatico";
    /// <summary>Parametro di un job «Indovina email» accodato dopo l'esclusione manuale dell'email attuale.</summary>
    public const string EmailEsclusaAutomatico = "email-esclusa-automatico";
    /// <summary>Tipo di arricchimento «Classifica tipo azienda» (azienda.classifica-tipo).</summary>
    public const string TipoClassificaTipoAzienda = "azienda.classifica-tipo";
    /// <summary>Parametro di un job «Classifica tipo azienda» accodato dal salvataggio di un'Azienda senza Tipo.</summary>
    public const string ClassificaTipoAutomatico = "classifica-tipo-automatico";
}

public class Job
{
    public int Id { get; set; }
    public string Tipo { get; set; } = "";
    public EntitaTipo Entita { get; set; }
    public string? Parametri { get; set; }
    public string? Descrizione { get; set; }
    public StatoJob Stato { get; set; }
    public int Totale { get; set; }
    public int Completati { get; set; }
    public int Falliti { get; set; }
    public int Saltati { get; set; }
    public string UtenteId { get; set; } = "";
    public int? PianificazioneId { get; set; }
    /// <summary>Il job parte solo quando questo job è concluso (catena di "Tutti gli arricchimenti").</summary>
    public int? DopoJobId { get; set; }
    public DateTime CreatoIl { get; set; }
    public DateTime? AvviatoIl { get; set; }
    public DateTime? FinitoIl { get; set; }
    public string? MotivoPausa { get; set; }
    public List<JobItem> Items { get; set; } = [];
}

public class JobItem
{
    public long Id { get; set; }
    public int JobId { get; set; }
    public Job? Job { get; set; }
    public int EntitaId { get; set; }
    public StatoItem Stato { get; set; }
    public int Tentativi { get; set; }
    public DateTime? ProssimoTentativo { get; set; }
    public DateTime? AvviatoIl { get; set; }
    public DateTime? FinitoIl { get; set; }
    public string? Risultato { get; set; }
    public string? Errore { get; set; }
    /// <summary>Esito esplicito nella tassonomia di <see cref="Features.Arricchimento.EsitiItem"/> (null finché l'item non è concluso).</summary>
    public string? Esito { get; set; }
    /// <summary>Parametri JSON propri dell'item, quando differiscono fra gli item dello stesso job (es. destinatario di ogni invio Outlook).</summary>
    public string? Parametri { get; set; }
    /// <summary>Token di lock ottimistico del worker.</summary>
    public Guid? Lock { get; set; }
}

public enum StatoProposta { InAttesa, Applicata, Rifiutata, Superata }

public class Proposta
{
    public long Id { get; set; }
    public EntitaTipo Entita { get; set; }
    public int EntitaId { get; set; }
    public int? AziendaId { get; set; }
    public string Tipo { get; set; } = "";
    /// <summary>Campo core, "custom.&lt;chiave&gt;", oppure azione speciale ("nuovo-contatto", "esperienze").</summary>
    public string Campo { get; set; } = "";
    public string? ValoreAttuale { get; set; }
    public string? ValoreProposto { get; set; }
    public int Confidenza { get; set; }
    public string? Evidenze { get; set; }
    public long? JobItemId { get; set; }
    public int? JobId { get; set; }
    public StatoProposta Stato { get; set; }
    public DateTime CreataIl { get; set; }
    public DateTime? DecisaIl { get; set; }
    public string? DecisaDa { get; set; }
}

public class Pianificazione : AuditableEntity
{
    public string Nome { get; set; } = "";
    public string Tipo { get; set; } = "";
    public int VistaId { get; set; }
    /// <summary>Oggetto custom della vista; null indica una vista Azienda o Contatto.</summary>
    public int? OggettoCustomId { get; set; }
    public int FrequenzaGiorni { get; set; }
    public bool Attiva { get; set; } = true;
    public DateTime? UltimaEsecuzione { get; set; }
}
