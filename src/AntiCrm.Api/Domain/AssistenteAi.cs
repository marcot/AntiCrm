namespace AntiCrm.Api.Domain;

/// <summary>Conversazione AI privata del singolo utente. Non è un'entità auditata: il testo non finisce nello storico CRM.</summary>
public sealed class ConversazioneAssistente
{
    public int Id { get; set; }
    public string UtenteId { get; set; } = "";
    public string Titolo { get; set; } = "";
    public DateTime CreatoIl { get; set; } = DateTime.UtcNow;
    public DateTime AggiornatoIl { get; set; } = DateTime.UtcNow;
    public List<MessaggioAssistente> Messaggi { get; set; } = [];
    public List<AzioneAssistente> Azioni { get; set; } = [];
}

/// <summary>Messaggio della conversazione. Metadati contiene il contesto UI; Dati i risultati visibili al solo proprietario.</summary>
public sealed class MessaggioAssistente
{
    public long Id { get; set; }
    public int ConversazioneAssistenteId { get; set; }
    public ConversazioneAssistente? Conversazione { get; set; }
    public string Ruolo { get; set; } = "";
    public string Contenuto { get; set; } = "";
    public string? Metadati { get; set; }
    public string? Dati { get; set; }
    public DateTime CreatoIl { get; set; } = DateTime.UtcNow;
}

/// <summary>Comando proposto dall'AI. Il payload resta lato server e può essere eseguito una sola volta.</summary>
public sealed class AzioneAssistente
{
    public int Id { get; set; }
    public int ConversazioneAssistenteId { get; set; }
    public ConversazioneAssistente? Conversazione { get; set; }
    public string UtenteId { get; set; } = "";
    public string Tipo { get; set; } = "";
    public string Payload { get; set; } = "{}";
    public string Riepilogo { get; set; } = "";
    public string? Anteprima { get; set; }
    public string Stato { get; set; } = "in_attesa";
    public DateTime CreatoIl { get; set; } = DateTime.UtcNow;
    public DateTime ScadeIl { get; set; }
    public DateTime? EseguitoIl { get; set; }
    public string? Risultato { get; set; }
}
