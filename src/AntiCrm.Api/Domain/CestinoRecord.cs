namespace AntiCrm.Api.Domain;

/// <summary>
/// Voce del cestino dei record: l'istantanea di un'Azienda (con i suoi Contatti), di un Contatto (con i record correlati)
/// o di un record di oggetto custom eliminati. Le righe vere sono già state cancellate; il ripristino le ricrea con gli
/// stessi Id. Il <see cref="Payload"/> non esce mai dall'API.
/// </summary>
public class CestinoRecord
{
    public int Id { get; set; }
    /// <summary><c>azienda</c>, <c>contatto</c> o <c>record-oggetto</c>.</summary>
    public string Tipo { get; set; } = "";
    public int? OggettoCustomId { get; set; }
    /// <summary>Id originale del record eliminato.</summary>
    public int RecordId { get; set; }
    /// <summary>Titolo del record: sempre visibile, anche con i permessi di campo (ragione sociale, nome e cognome, Name).</summary>
    public string Titolo { get; set; } = "";
    public string? ProprietarioId { get; set; }
    public DateTime EliminatoIl { get; set; }
    public string EliminatoDa { get; set; } = "";
    public int NContatti { get; set; }
    public int NCorrelati { get; set; }
    /// <summary>Elenco degli Id contenuti, nella forma <c>,a12,c5,c6,r9,</c> (a = azienda, c = contatto, r = record): serve per il GDPR.</summary>
    public string Riferimenti { get; set; } = "";
    /// <summary>Email contenute nell'istantanea (Contatti e campi dei record), normalizzate: <c>,a@x.it,b@y.it,</c>. Serve per il GDPR: si confronta per uguaglianza, non sul JSON.</summary>
    public string Emails { get; set; } = "";
    public string Payload { get; set; } = "{}";
}
