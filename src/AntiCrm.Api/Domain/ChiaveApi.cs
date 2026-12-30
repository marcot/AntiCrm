namespace AntiCrm.Api.Domain;

/// <summary>
/// Chiave per un servizio esterno (piano: chiavi API). Agisce come l'utente collegato, con i suoi permessi per record.
/// Il segreto non si salva: si conserva solo il suo hash SHA-256. Prefisso e hash sono pubblici solo per la ricerca.
/// </summary>
public class ChiaveApi
{
    public int Id { get; set; }
    public string Nome { get; set; } = "";
    /// <summary>Utente a cui la chiave è collegata: la chiave ne eredita visibilità e ruolo.</summary>
    public string UtenteId { get; set; } = "";
    /// <summary>Se true la chiave accetta solo GET e HEAD.</summary>
    public bool SolaLettura { get; set; }
    public bool Attiva { get; set; } = true;
    /// <summary>Parte visibile del token, usata per trovare la chiave senza confrontare tutte le chiavi.</summary>
    public string Prefisso { get; set; } = "";
    public string HashSegreto { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public string? CreatedBy { get; set; }
    public DateTime? UltimoUso { get; set; }
    public DateTime? DisattivataIl { get; set; }
}
