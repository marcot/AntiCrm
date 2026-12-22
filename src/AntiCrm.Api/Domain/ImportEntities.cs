namespace AntiCrm.Api.Domain;

public enum ModalitaImport { SoloInserimento, SoloAggiornamento, Upsert }

public enum StatoLotto { Analizzato, Applicato, Annullato }

public class LottoImport
{
    public int Id { get; set; }
    public string NomeFile { get; set; } = "";
    public string? Foglio { get; set; }
    /// <summary>Configurazione completa (mapping, chiave, modalità) in JSON.</summary>
    public string Configurazione { get; set; } = "{}";
    public ModalitaImport Modalita { get; set; }
    public string ChiaveCorrispondenza { get; set; } = "";
    public StatoLotto Stato { get; set; }
    public int Righe { get; set; }
    public int Nuovi { get; set; }
    public int Aggiornati { get; set; }
    public int Invariati { get; set; }
    public int Saltati { get; set; }
    public int Errori { get; set; }
    /// <summary>Righe importate con un avviso (es. Contatto non importato).</summary>
    public int Avvisi { get; set; }
    public string UtenteId { get; set; } = "";
    public DateTime CreatoIl { get; set; }
    public DateTime? ApplicatoIl { get; set; }
    /// <summary>Percorso del file caricato, conservato finché il lotto non viene applicato.</summary>
    public string? PercorsoFile { get; set; }
    public List<RigaImport> RigheDettaglio { get; set; } = [];
}

public enum EsitoRiga { Nuovo, Aggiornato, Invariato, Saltato, Conflitto, Errore }

public class RigaImport
{
    public long Id { get; set; }
    public int LottoImportId { get; set; }
    public int NumeroRiga { get; set; }
    public string? Chiave { get; set; }
    public EsitoRiga Esito { get; set; }
    public string? Messaggio { get; set; }
    /// <summary>Diff campo per campo in JSON: [{campo, vecchio, nuovo}].</summary>
    public string? Differenze { get; set; }
    public int? AziendaId { get; set; }
    public int? ContattoId { get; set; }
    /// <summary>Record già a database citato da un conflitto di P.IVA, chiave esterna o email: «Azienda» o «Contatto».</summary>
    public string? ConflittoEntita { get; set; }
    public int? ConflittoId { get; set; }
    public string? ConflittoEtichetta { get; set; }
}

public class ModelloMapping
{
    public int Id { get; set; }
    public string Nome { get; set; } = "";
    public string Definizione { get; set; } = "{}";
    public string UtenteId { get; set; } = "";
    public DateTime CreatoIl { get; set; }
}
