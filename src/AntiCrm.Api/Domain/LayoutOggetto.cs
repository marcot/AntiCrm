namespace AntiCrm.Api.Domain;

/// <summary>
/// Layout di pagina di un oggetto (Object Manager, fase 7, punto 4): sezioni con titolo, ordine e una o due colonne,
/// in <see cref="Sezioni"/> come JSON. <see cref="Oggetto"/> è «azienda», «contatto» o «oggetto:{id}». Senza riga la
/// scheda usa il layout di default, quello di sempre.
/// </summary>
public class LayoutOggetto
{
    public int Id { get; set; }
    public string Oggetto { get; set; } = "";
    public string Sezioni { get; set; } = "[]";
}
