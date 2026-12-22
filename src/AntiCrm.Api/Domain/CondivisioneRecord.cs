namespace AntiCrm.Api.Domain;

/// <summary>Diritti concessi su un record condiviso: sola lettura oppure lettura e modifica.</summary>
public static class DirittiCondivisione
{
    public const string Lettura = "Lettura";
    public const string Modifica = "Modifica";
}

/// <summary>Destinatario speciale: "Tutti gli utenti". Ogni utente, presente o futuro, eredita la condivisione.</summary>
public static class DestinatariCondivisione
{
    public const string TuttiGliUtenti = "*";
}

/// <summary>Una riga dell'elenco «condividi sempre»: un utente oppure tutti, con il diritto scelto.</summary>
public sealed record CondivisioneDefault(string? UtenteId, bool Tutti, string Diritto);

/// <summary>Nomi delle entità condivisibili, usati nella colonna Entita.</summary>
public static class EntitaCondivisibili
{
    public const string Azienda = "azienda";
    public const string Oggetto = "oggetto";
}

/// <summary>
/// Un utente a cui è stato condiviso un record che non possiede.
/// Il proprietario è in Azienda.ProprietarioId o RecordOggetto.ProprietarioId; i Contatti ereditano dall'Azienda.
/// </summary>
public class CondivisioneRecord : IAuditable
{
    public int Id { get; set; }
    public string Entita { get; set; } = "";
    public int RecordId { get; set; }
    public string UtenteId { get; set; } = "";
    public string Diritto { get; set; } = DirittiCondivisione.Lettura;
    public DateTime CreatedAt { get; set; }
    public string? CreatedBy { get; set; }
    public DateTime UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }
}
