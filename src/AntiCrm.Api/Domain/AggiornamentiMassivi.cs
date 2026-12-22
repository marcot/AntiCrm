namespace AntiCrm.Api.Domain;

/// <summary>Come si calcola il valore assegnato a un campo: testo fisso, copia di un altro campo, o formula.</summary>
public enum ModoValore { Costante, CopiaCampo, Formula }

/// <summary>
/// <see cref="InApplicazione"/> è in fondo per non cambiare i valori già salvati: il lotto si applica a blocchi, ciascuno in
/// una propria transazione, e finché non ha finito resta in questo stato.
/// </summary>
public enum StatoAggiornamento { Anteprima, Applicato, Annullato, Ripristinato, InApplicazione }

public enum EsitoAggiornamento { Modificato, Invariato, Saltato, Conflitto, Errore, Ripristinato }

/// <summary>
/// Un aggiornamento massivo (UPDATE da filtro): anteprima persistita, poi applicazione o annullo.
/// Pattern di <see cref="LottoImport"/>. Entità: "azienda", "contatto" oppure "oggetto" (con <see cref="OggettoCustomId"/>).
/// </summary>
public class AggiornamentoMassivo
{
    public int Id { get; set; }
    public string Entita { get; set; } = "";
    /// <summary>Solo per Entita "oggetto": l'oggetto custom i cui record vengono aggiornati.</summary>
    public int? OggettoCustomId { get; set; }
    /// <summary>Selezione (ids e/o query) come ricevuta, in JSON.</summary>
    public string Selezione { get; set; } = "{}";
    /// <summary>Assegnazioni (campo, modo, valore) in JSON.</summary>
    public string Assegnazioni { get; set; } = "[]";
    public StatoAggiornamento Stato { get; set; }
    public int Trovate { get; set; }
    public int Modificate { get; set; }
    public int Invariate { get; set; }
    public int Saltate { get; set; }
    public int Conflitti { get; set; }
    public int Errori { get; set; }
    public string UtenteId { get; set; } = "";
    public DateTime CreatoIl { get; set; }
    public DateTime? ApplicatoIl { get; set; }
    public DateTime? RipristinatoIl { get; set; }
    public List<RigaAggiornamento> Righe { get; set; } = [];
}

public class RigaAggiornamento
{
    public long Id { get; set; }
    public int AggiornamentoMassivoId { get; set; }
    public int EntitaId { get; set; }
    /// <summary>Version del record al momento dell'anteprima: se cambia prima dell'applicazione la riga è in conflitto.</summary>
    public int VersionePrecedente { get; set; }
    public EsitoAggiornamento Esito { get; set; }
    public string? Messaggio { get; set; }
    /// <summary>Diff campo per campo in JSON: [{campo, vecchio, nuovo}].</summary>
    public string? Differenze { get; set; }
    /// <summary>Quando la riga è stata elaborata dall'applicazione. Una riga «Modificato» senza questo valore, in un lotto
    /// interrotto, non è stata scritta: chiude come Errore.</summary>
    public DateTime? ApplicataIl { get; set; }
}
