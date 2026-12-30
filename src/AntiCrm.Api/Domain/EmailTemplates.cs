namespace AntiCrm.Api.Domain;

/// <summary>Valori stabili usati per associare i template email alle Aziende.</summary>
public enum TipoAzienda
{
    SystemIntegrator,
    SoftwareHouse,
    Consulenza,
    Agenzia,
    Rivenditore,
    Cliente,
    Altro,
}

/// <summary>Parser case-insensitive per i valori dell'API, senza nomi arbitrari.</summary>
public static class TipoAziendaParser
{
    public static bool TryParse(string? value, out TipoAzienda tipo) =>
        TryParseCore(value, out tipo);

    private static bool TryParseCore(string? value, out TipoAzienda tipo)
    {
        tipo = default;
        return
        !string.IsNullOrWhiteSpace(value) && Enum.TryParse(value.Trim(), true, out tipo) && Enum.IsDefined(tipo);
    }
}

/// <summary>Modello email personale, con concorrenza ottimistica.</summary>
public class ModelloEmailPersonale : AuditableEntity, IVersioned
{
    public string UtenteId { get; set; } = "";
    public string Nome { get; set; } = "";
    public string Oggetto { get; set; } = "";
    public string CorpoHtml { get; set; } = "";
    public TipoAzienda? TipoAzienda { get; set; }
    public bool Predefinito { get; set; }
    public bool Attivo { get; set; } = true;
    public int Version { get; set; }
}
