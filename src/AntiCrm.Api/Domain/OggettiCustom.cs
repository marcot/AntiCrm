using System.Text.Json.Serialization;

namespace AntiCrm.Api.Domain;

/// <summary>Definizione amministrata; il codice è immutabile e non diventa un nome di tabella SQL.</summary>
public class OggettoCustom : AuditableEntity, ICestinabile
{
    /// <summary>Quando l'elemento è stato messo nel cestino; null = attivo.</summary>
    public DateTime? EliminatoIl { get; set; }
    public string? EliminatoDa { get; set; }
    /// <summary>Developer Name: nome interno dell'oggetto. In JSON è «name» (la proprietà C# resta Codice per non toccare il database).</summary>
    [JsonPropertyName("name")]
    public string Codice { get; set; } = "";
    public string Nome { get; set; } = "";
    public string Plurale { get; set; } = "";
    public string CampoTitolo { get; set; } = "";
    public bool Attivo { get; set; } = true;
    /// <summary>Oggetto di sistema (Lead, Opportunità): non si elimina, non si rinomina e non perde campi core.</summary>
    public bool Sistema { get; set; }
}

public class CampoOggetto : AuditableEntity, ICestinabile
{
    /// <summary>Valori del campo sui record, messi da parte quando il campo va nel cestino (per il ripristino). Null = nessuno.</summary>
    public string? ValoriCestino { get; set; }
    /// <summary>Quando l'elemento è stato messo nel cestino; null = attivo.</summary>
    public DateTime? EliminatoIl { get; set; }
    public string? EliminatoDa { get; set; }
    public int OggettoCustomId { get; set; }
    public string Chiave { get; set; } = "";
    public string Etichetta { get; set; } = "";
    public TipoCampo Tipo { get; set; }
    public string? Opzioni { get; set; }
    /// <summary>Campo definito dal sistema (Name): resta presente e non è modificabile come un campo custom.</summary>
    public bool Sistema { get; set; }
    public bool Obbligatorio { get; set; }
    public bool Attivo { get; set; } = true;
    public int Ordine { get; set; }
    /// <summary>Colonna mostrata di default nella lista del tipo.</summary>
    public bool VisibileInLista { get; set; } = true;
    /// <summary>Valore precompilato nel form di creazione, nel formato con cui si scrive il campo.</summary>
    public string? Default { get; set; }
    public string? CodiceValuta { get; set; }
    public int? Scala { get; set; }
    public string? FormatoAutoNumero { get; set; }
    public long? ProssimoAutoNumero { get; set; }
    /// <summary>Il valore non si ripete fra i record del tipo (testi senza distinzione di maiuscole).</summary>
    public bool Unico { get; set; }
    /// <summary>Colore di evidenza nelle liste (chiave di <see cref="ColoriEvidenza"/>); null = aspetto standard.</summary>
    public string? Colore { get; set; }
}

public class RecordOggetto : AuditableEntity, IVersioned, IHasCustomFields
{
    public int OggettoCustomId { get; set; }
    public string Titolo { get; set; } = "";
    public string CustomFields { get; set; } = "{}";
    public int Version { get; set; }
    /// <summary>Utente proprietario; null = record senza proprietario, visibile a tutti.</summary>
    public string? ProprietarioId { get; set; }
}

/// <summary>Un campo Relazione N:1, definibile su un core o su un oggetto custom.</summary>
public class DefinizioneRelazione : AuditableEntity, ICestinabile
{
    /// <summary>Quando l'elemento è stato messo nel cestino; null = attivo.</summary>
    public DateTime? EliminatoIl { get; set; }
    public string? EliminatoDa { get; set; }
    public string SorgenteTipo { get; set; } = ""; // azienda | contatto | oggetto
    public int? SorgenteOggettoId { get; set; }
    public string DestinazioneTipo { get; set; } = "";
    public int? DestinazioneOggettoId { get; set; }
    /// <summary>Developer Name del campo Relazione. In JSON è «name» (la proprietà C# resta Chiave per non toccare il database).</summary>
    [JsonPropertyName("name")]
    public string Chiave { get; set; } = "";
    public string Etichetta { get; set; } = "";
    public string EtichettaInversa { get; set; } = "";
    public bool Obbligatoria { get; set; }
    public bool Attiva { get; set; } = true;
}

public class RelazioneOggetto : AuditableEntity
{
    public int DefinizioneRelazioneId { get; set; }
    public int? SorgenteAziendaId { get; set; }
    public int? SorgenteContattoId { get; set; }
    public int? SorgenteRecordId { get; set; }
    public int? DestinazioneAziendaId { get; set; }
    public int? DestinazioneContattoId { get; set; }
    public int? DestinazioneRecordId { get; set; }
}

/// <summary>Query salvata per la lista di un solo tipo custom; separata dalle viste core usate dai Job.</summary>
public class VistaOggetto : AuditableEntity, ICestinabile
{
    /// <summary>Quando l'elemento è stato messo nel cestino; null = attivo.</summary>
    public DateTime? EliminatoIl { get; set; }
    public string? EliminatoDa { get; set; }
    public int OggettoCustomId { get; set; }
    public string Nome { get; set; } = "";
    public string OwnerId { get; set; } = "";
    public bool Condivisa { get; set; }
    public string Definizione { get; set; } = "{}";
}

public class ReportSalvato : AuditableEntity
{
    public string Nome { get; set; } = "";
    public string OwnerId { get; set; } = "";
    public bool Condiviso { get; set; }
    public string Definizione { get; set; } = "{}";
}

/// <summary>
/// Dashboard: righe di componenti che aggregano campi. Stesso modello di persistenza e condivisione dei
/// Report: l'owner la modifica, gli altri la vedono in sola lettura se <see cref="Condivisa"/>. La definizione
/// (JSON) contiene le righe e i componenti; la scelta della dashboard in home è una preferenza per utente.
/// </summary>
public class Dashboard : AuditableEntity
{
    public string Nome { get; set; } = "";
    public string OwnerId { get; set; } = "";
    public bool Condivisa { get; set; }
    public string Definizione { get; set; } = "{}";
}

/// <summary>Elemento che può andare nel cestino dell'Object Manager.</summary>
public interface ICestinabile
{
    DateTime? EliminatoIl { get; set; }
    string? EliminatoDa { get; set; }
}
