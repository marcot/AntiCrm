namespace AntiCrm.Api.Domain;

/// <summary>Stato configurabile del ciclo di vita di un Lead.</summary>
public class StatoLead : AuditableEntity
{
    public string Codice { get; set; } = "";
    public string Nome { get; set; } = "";
    public int Ordine { get; set; }
    public bool Attivo { get; set; } = true;
    public bool Chiuso { get; set; }
    public bool Convertito { get; set; }
}


/// <summary>Fase configurabile della pipeline commerciale.</summary>
public class FaseOpportunita : AuditableEntity
{
    public string Codice { get; set; } = "";
    public string Nome { get; set; } = "";
    public int Ordine { get; set; }
    public int Probabilita { get; set; }
    public bool Attiva { get; set; } = true;
    public bool Chiusa { get; set; }
    public bool Vinta { get; set; }
}


/// <summary>Stato di una versione di un modulo web.</summary>
public enum ModuloWebStato
{
    /// <summary>Versione in lavorazione, non pubblica.</summary>
    Bozza = 1,
    /// <summary>Versione pubblicata e servita al pubblico.</summary>
    Attiva = 2,
    /// <summary>Versione superata da una più recente.</summary>
    Archiviata = 3,
}

/// <summary>Configurazione di un modulo web pubblico per acquisire Lead.
/// Ogni versione è una riga distinta: Slug è ripetuto, NumeroVersione è progressivo.
/// C'è sempre una sola riga Attiva per Slug.
/// </summary>
public class ModuloWeb : AuditableEntity
{
    public string Slug { get; set; } = "";
    public string Nome { get; set; } = "";
    /// <summary>Versione progressiva (1, 2, 3 …). Parte da 1 per ogni Slug.</summary>
    public int NumeroVersione { get; set; }
    /// <summary>Bozza, Attiva (pubblicata), Archiviata. Una sola Attiva per Slug.</summary>
    public ModuloWebStato Stato { get; set; }
    public string Configurazione { get; set; } = "{}";
    public string HtmlTemplate { get; set; } = "";
    public string CssTemplate { get; set; } = "";
    public int? VersioneInformativaId { get; set; }
    public VersioneInformativa? VersioneInformativa { get; set; }
    /// <summary>Avvisi di conformità calcolati alla lettura: non sono salvati, non bloccano né la pubblicazione né l'invio.</summary>
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public List<string> AvvisiConformita { get; set; } = [];
}

/// <summary>Regola dichiarativa di scoring per un Lead.</summary>
public class RegolaScoringLead : AuditableEntity
{
    public string Nome { get; set; } = "";
    public string Campo { get; set; } = "";
    public string Operatore { get; set; } = "equals";
    public string? Valore { get; set; }
    public int Punti { get; set; }
    public bool Attiva { get; set; } = true;
}
