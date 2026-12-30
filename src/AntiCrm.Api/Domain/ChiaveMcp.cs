namespace AntiCrm.Api.Domain;

/// <summary>Token dedicato al server MCP. Non è intercambiabile con una chiave REST.</summary>
public sealed class ChiaveMcp
{
    public int Id { get; set; }
    public string Nome { get; set; } = "";
    public string UtenteId { get; set; } = "";
    public bool SolaLettura { get; set; }
    public bool Attiva { get; set; } = true;
    public string Prefisso { get; set; } = "";
    public string HashSegreto { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public string? CreatedBy { get; set; }
    public DateTime? ScadeIl { get; set; }
    public DateTime? UltimoUso { get; set; }
    public DateTime? DisattivataIl { get; set; }
}
