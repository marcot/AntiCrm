namespace AntiCrm.Api.Domain;

/// <summary>Base giuridica dichiarata per una finalità di trattamento.</summary>
public enum BaseGiuridica
{
    Consenso,
    Contratto,
    ObbligoLegale,
    InteresseLegittimo,
    InteresseVitale,
    CompitoPubblico
}

/// <summary>Finalità indipendente per la quale si può chiedere o registrare un consenso.</summary>
public class FinalitaTrattamento : AuditableEntity
{
    public string Codice { get; set; } = "";
    public string Nome { get; set; } = "";
    public string Descrizione { get; set; } = "";
    public BaseGiuridica BaseGiuridica { get; set; } = BaseGiuridica.Consenso;
    public bool Obbligatoria { get; set; }
    public int ConservazioneGiorni { get; set; }
    public bool RichiedeDoubleOptIn { get; set; }
    public bool Attiva { get; set; } = true;
}

/// <summary>
/// Regole sul double opt-in valide per tutti gli ingressi pubblici (moduli web e consensi). Un consenso facoltativo
/// raccolto da un form pubblico non può essere attivato da chi scrive l'indirizzo: serve la conferma dall'email
/// dell'interessato. Il flag dell'Admin può solo aggiungere la conferma, non toglierla.
/// </summary>
public static class RegoleConsenso
{
    /// <summary>Finalità basata sul consenso e facoltativa: la conferma via email è sempre richiesta.</summary>
    public static bool ConfermaObbligatoria(FinalitaTrattamento finalita) =>
        finalita.BaseGiuridica == BaseGiuridica.Consenso && !finalita.Obbligatoria;

    /// <summary>Il consenso concesso da un ingresso pubblico passa dalla conferma via email.</summary>
    public static bool RichiedeConferma(FinalitaTrattamento finalita) =>
        finalita.RichiedeDoubleOptIn || ConfermaObbligatoria(finalita);
}

/// <summary>Versione immutabile dell'informativa mostrata all'interessato.</summary>
public class VersioneInformativa : AuditableEntity
{
    public string Codice { get; set; } = "";
    public string Lingua { get; set; } = "it";
    public string Numero { get; set; } = "";
    public string Testo { get; set; } = "";
    public string Hash { get; set; } = "";
    public DateTime PubblicataIl { get; set; }
    public bool Attiva { get; set; } = true;
}

/// <summary>Prova versionata della scelta dell'interessato.</summary>
public class Consenso : AuditableEntity
{
    public string Soggetto { get; set; } = "";
    public string? EmailNormalizzata { get; set; }
    public int FinalitaTrattamentoId { get; set; }
    public FinalitaTrattamento? FinalitaTrattamento { get; set; }
    public int VersioneInformativaId { get; set; }
    public VersioneInformativa? VersioneInformativa { get; set; }
    public bool Concesso { get; set; }
    public DateTime RegistratoIl { get; set; }
    public DateTime? RevocatoIl { get; set; }
    public string Fonte { get; set; } = "";
    public string? Modulo { get; set; }
    public string? SubmissionId { get; set; }
    public string? IndirizzoIp { get; set; }
    public string? UserAgent { get; set; }
    public string? Prova { get; set; }
    public string? TokenRevocaHash { get; set; }
    public DateTime? TokenRevocaScadenza { get; set; }
    public bool RichiestoDoubleOptIn { get; set; }
    public DateTime? VerificatoIl { get; set; }
    public string? TokenOptInHash { get; set; }
    public DateTime? TokenOptInScadenza { get; set; }
    public DateTime? AnonimizzatoIl { get; set; }
}

public enum TipoRichiestaInteressato
{
    Accesso,
    Rettifica,
    Cancellazione,
    Limitazione,
    Opposizione,
    Portabilita
}

public enum StatoRichiestaInteressato
{
    Aperta,
    InVerifica,
    InLavorazione,
    Evasa,
    Respinta
}

/// <summary>Richiesta dell'interessato registrata e lavorata con audit.</summary>
public class RichiestaInteressato : AuditableEntity
{
    public TipoRichiestaInteressato Tipo { get; set; }
    public StatoRichiestaInteressato Stato { get; set; } = StatoRichiestaInteressato.Aperta;
    public string Soggetto { get; set; } = "";
    public string? Email { get; set; }
    public string? Descrizione { get; set; }
    public string? Esito { get; set; }
    public DateTime? Scadenza { get; set; }
    public DateTime? EvasaIl { get; set; }
    public string? EvasaDa { get; set; }
}
