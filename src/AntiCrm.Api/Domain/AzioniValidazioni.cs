namespace AntiCrm.Api.Domain;

/// <summary>Posizione del messaggio prodotto da una regola di validazione.</summary>
public enum PosizioneMessaggio { Pagina, Campo }

/// <summary>Regola che blocca il salvataggio quando l'espressione restituisce true.</summary>
public class RegolaValidazione : AuditableEntity, ICestinabile
{
    /// <summary>Quando l'elemento è stato messo nel cestino; null = attivo.</summary>
    public DateTime? EliminatoIl { get; set; }
    public string? EliminatoDa { get; set; }
    public EntitaTipo Entita { get; set; }
    /// <summary>Se valorizzato la regola appartiene all'oggetto custom, altrimenti all'entità core.</summary>
    public int? OggettoCustomId { get; set; }
    public string Nome { get; set; } = "";
    public string Messaggio { get; set; } = "";
    /// <summary>Espressione nel linguaggio di Espressione: true significa errore.</summary>
    public string Espressione { get; set; } = "";
    public PosizioneMessaggio PosizioneMessaggio { get; set; }
    /// <summary>Chiave del campo a cui agganciare l'errore quando la posizione è Campo.</summary>
    public string? CampoMessaggio { get; set; }
    public int Ordine { get; set; }
    public bool Attiva { get; set; } = true;
}

/// <summary>Tipi di Action disponibili. I nuovi tipi si aggiungono senza cambiare il modello dei record.</summary>
public enum TipoAzione { CreateRecord }

/// <summary>Azione configurata dall'Admin e mostrata nelle schede dei record sorgente.</summary>
public class Azione : AuditableEntity, ICestinabile
{
    /// <summary>Quando l'elemento è stato messo nel cestino; null = attivo.</summary>
    public DateTime? EliminatoIl { get; set; }
    public string? EliminatoDa { get; set; }
    public string Etichetta { get; set; } = "";
    public TipoAzione Tipo { get; set; }
    public string SorgenteTipo { get; set; } = ""; // azienda | contatto | oggetto
    public int? SorgenteOggettoId { get; set; }
    public string DestinazioneTipo { get; set; } = ""; // azienda | contatto | oggetto
    public int? DestinazioneOggettoId { get; set; }
    public int Ordine { get; set; }
    public bool Attiva { get; set; } = true;
    /// <summary>Configurazione versionata del tipo di Action, ad esempio mapping e contesto del Contatto.</summary>
    public string Configurazione { get; set; } = "{}";
}

/// <summary>Default configurabile dei campi core. I campi custom hanno il default sulla loro definizione.</summary>
public class DefaultCampo : AuditableEntity
{
    public EntitaTipo Entita { get; set; }
    public string Chiave { get; set; } = "";
    /// <summary>Valore canonico; null significa nessun default esplicito.</summary>
    public string? Valore { get; set; }
}

/// <summary>
/// Override di etichetta e visibilità in lista di un campo core. Assente = valore di base nel codice.
/// Il campo core resta definito nel codice: qui si cambia solo come appare.
/// </summary>
public class EtichettaCampoCore : AuditableEntity
{
    public EntitaTipo Entita { get; set; }
    public string Chiave { get; set; } = "";
    /// <summary>Null = etichetta di base.</summary>
    public string? Etichetta { get; set; }
    /// <summary>Null = visibilità di base.</summary>
    public bool? VisibileInLista { get; set; }
    /// <summary>Null = aspetto standard; altrimenti chiave di <see cref="ColoriEvidenza"/>.</summary>
    public string? Colore { get; set; }
}
