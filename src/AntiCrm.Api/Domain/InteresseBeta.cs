namespace AntiCrm.Api.Domain;

/// <summary>
/// Iscrizione alla beta dal sito pubblico. Nome ed email con il consenso esplicito dato nel modulo; nessun altro dato
/// (né indirizzo IP né user agent) viene conservato.
/// </summary>
public sealed class InteresseBeta
{
    public int Id { get; set; }
    public string Nome { get; set; } = "";
    public string Email { get; set; } = "";
    /// <summary>Email in minuscolo: una persona = una riga, anche se si iscrive due volte.</summary>
    public string EmailNormalizzata { get; set; } = "";
    public DateTime ConsensoIl { get; set; }
    /// <summary>Versione dell'informativa mostrata quando è stato dato il consenso.</summary>
    public string VersioneInformativa { get; set; } = "";
    public string Origine { get; set; } = "landing";
    public DateTime CreatedAt { get; set; }
}
