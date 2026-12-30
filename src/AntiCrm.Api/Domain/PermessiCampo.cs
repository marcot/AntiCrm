namespace AntiCrm.Api.Domain;

/// <summary>
/// Livelli di accesso a un campo per ruolo (Object Manager, fase 7, punto 3). Senza riga il campo è <see cref="Modifica"/>,
/// così il comportamento di partenza non cambia finché l'Admin non imposta qualcosa.
/// </summary>
public static class LivelloCampo
{
    /// <summary>Il campo non compare e non si scrive: non esce da liste, filtri, export, API e record.</summary>
    public const string Nascosto = "Nascosto";
    /// <summary>Il campo compare ma non si cambia: la scrittura con un valore diverso è rifiutata.</summary>
    public const string SolaLettura = "SolaLettura";
    public const string Modifica = "Modifica";

    public static bool Valido(string? livello) => livello is Nascosto or SolaLettura or Modifica;
}

/// <summary>
/// Permesso di un ruolo su un campo. <see cref="Oggetto"/> è «azienda», «contatto» oppure «oggetto:{id}» per gli
/// oggetti custom; <see cref="Chiave"/> è la chiave del catalogo (es. «fatturato», «custom.nota»).
/// </summary>
public class PermessoCampo
{
    public int Id { get; set; }
    public string Oggetto { get; set; } = "";
    public string Chiave { get; set; } = "";
    public string Ruolo { get; set; } = "";
    public string Livello { get; set; } = LivelloCampo.Modifica;
}
