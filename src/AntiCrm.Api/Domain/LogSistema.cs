namespace AntiCrm.Api.Domain;

/// <summary>
/// Evento tecnico o di sicurezza conservato per la consultazione degli amministratori.
/// Non contiene corpi delle richieste, password, token o altri segreti.
/// </summary>
public sealed class LogSistema
{
    public long Id { get; set; }
    public DateTime Data { get; set; }
    public string Livello { get; set; } = "Informazione";
    public string Evento { get; set; } = "sistema";
    public string Categoria { get; set; } = "";
    public string Messaggio { get; set; } = "";
    public string? Dettagli { get; set; }
    public string? UtenteId { get; set; }
    public string? UtenteEmail { get; set; }
    public string? IndirizzoIp { get; set; }
    public string? ProvenienzaIp { get; set; }
    public string? Metodo { get; set; }
    public string? Percorso { get; set; }
    public string? TraceId { get; set; }
}
