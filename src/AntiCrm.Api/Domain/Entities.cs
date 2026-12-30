using Microsoft.AspNetCore.Identity;

namespace AntiCrm.Api.Domain;

/// <summary>Record con campi di audit. Valorizzati solo da AuditInterceptor.</summary>
public interface IAuditable
{
    int Id { get; }
    DateTime CreatedAt { get; set; }
    string? CreatedBy { get; set; }
    DateTime UpdatedAt { get; set; }
    string? UpdatedBy { get; set; }
}

public abstract class AuditableEntity : IAuditable
{
    public int Id { get; set; }
    public DateTime CreatedAt { get; set; }
    public string? CreatedBy { get; set; }
    public DateTime UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }
}

/// <summary>Record con concorrenza ottimistica: Version incrementata a ogni modifica.</summary>
public interface IVersioned
{
    int Version { get; set; }
}

/// <summary>Record con campi custom in JSON.</summary>
public interface IHasCustomFields
{
    string CustomFields { get; set; }
}

public class AppUser : IdentityUser
{
    public string NomeVisualizzato { get; set; } = "";
    public bool Attivo { get; set; } = true;

    /// <summary>Data di creazione dell'utente: definisce il primo Admin, proprietario predefinito dei record senza utente.</summary>
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>«Condividi sempre»: i record creati dall'utente nascono condivisi con CondivisionePredefinita.</summary>
    public bool CondividiSempre { get; set; }

    /// <summary>Elenco JSON di { utenteId | tutti, diritto } applicato ai nuovi record quando CondividiSempre è attivo.</summary>
    public string CondivisionePredefinita { get; set; } = "[]";

    /// <summary>Lingua scelta dall'utente (null = usa la lingua del browser).</summary>
    public string? Lingua { get; set; }

    /// <summary>Cookie LinkedIn (li_at) personale dell'utente, cifrato con Data Protection; null = non configurato.</summary>
    public string? LinkedinCookieProtetto { get; set; }

    /// <summary>Quando il cookie LinkedIn è stato salvato l'ultima volta: incollato dall'utente o rinnovato da LinkedIn.</summary>
    public DateTime? LiAtAggiornatoIl { get; set; }

    /// <summary>Scadenza (UTC) del cookie LinkedIn, se LinkedIn l'ha comunicata nel rinnovo; null = ignota.</summary>
    public DateTime? LiAtScadeIl { get; set; }

    /// <summary>Login Odoo personale, usato con la chiave API per interrogare Odoo; null = non configurato.</summary>
    public string? OdooLogin { get; set; }

    /// <summary>Chiave API Odoo personale, cifrata con Data Protection; null = non configurata.</summary>
    public string? OdooChiaveProtetta { get; set; }

    /// <summary>Login Office 365 personale, usato per identificare l'account collegato; null = non configurato.</summary>
    public string? Office365Login { get; set; }

    /// <summary>Token di rinnovo Office 365, cifrato con Data Protection; null = non configurato.</summary>
    public string? Office365TokenProtetto { get; set; }

    /// <summary>Firma personale HTML, visibile in chiaro; null = nessuna firma configurata.</summary>
    public string? Office365Firma { get; set; }

    /// <summary>Email dell'account Office 365 collegato (lettura da Graph); null = non collegato.</summary>
    public string? Office365AccountEmail { get; set; }

    /// <summary>Nome visualizzato dell'account Office 365 collegato; null = non collegato.</summary>
    public string? Office365AccountNome { get; set; }
}

public static class Ruoli
{
    public const string Admin = "Admin";
    public const string User = "User";
}

public class Azienda : AuditableEntity, IVersioned, IHasCustomFields
{
    public string CrmKey { get; set; } = "";
    /// <summary>Utente proprietario; null = record senza proprietario, visibile a tutti (piano permessi per record).</summary>
    public string? ProprietarioId { get; set; }
    public string? PartitaIva { get; set; }
    public string RagioneSociale { get; set; } = "";
    public int QualificaId { get; set; }
    public Qualifica? Qualifica { get; set; }
    public decimal? Fatturato { get; set; }
    public string? Sito { get; set; }
    public string? Telefono { get; set; }
    public string? Citta { get; set; }
    public string? Provincia { get; set; }
    public string? Regione { get; set; }
    public string Nazione { get; set; } = "Italia";
    /// <summary>Codice Paese ISO 3166-1 alpha-2, normalizzato in ingresso.</summary>
    public string? Paese { get; set; }
    /// <summary>Settore normalizzato; null quando la fonte non lo dichiara.</summary>
    public string? Settore { get; set; }
    /// <summary>Classificazione commerciale controllata; null conserva le Aziende storiche non classificate.</summary>
    public TipoAzienda? TipoAzienda { get; set; }
    public string? LinkedInAzienda { get; set; }
    public string? Confidenza { get; set; }
    public string? FontePrincipale { get; set; }
    public string? Note { get; set; }
    public string CustomFields { get; set; } = "{}";
    public int Version { get; set; }
    public List<Contatto> Contatti { get; set; } = [];
    public List<ChiaveEsterna> ChiaviEsterne { get; set; } = [];
}

public static class StatiImpiego
{
    public const string NonVerificato = "Non verificato";
    public const string Confermato = "Confermato";
    public const string Cambiato = "Cambiato";
    public const string Incerto = "Incerto";
}

public class Contatto : AuditableEntity, IVersioned, IHasCustomFields
{
    public string CrmKey { get; set; } = "";
    public int AziendaId { get; set; }
    public Azienda? Azienda { get; set; }
    public string Nome { get; set; } = "";
    public string? Cognome { get; set; }
    public string? Ruolo { get; set; }
    /// <summary>Categoria generale del Ruolo (es. CEO, Vendite, IT), derivata dal Ruolo e aggiornata a ogni cambio.</summary>
    public string? CategoriaRuolo { get; set; }
    /// <summary>Categoria dei Ruoli cercati derivata dal Ruolo (nome): guida «Trova referenti» e la priorità.</summary>
    public string? RuoloCercato { get; set; }
    public string? Email { get; set; }
    public string? TipoEmail { get; set; }
    public string? Telefono { get; set; }
    public string? LinkedIn { get; set; }
    public bool Principale { get; set; }
    public bool Attivo { get; set; } = true;
    public string? Note { get; set; }
    public string CustomFields { get; set; } = "{}";

    // Verifica email
    public string? EsitoVerificaEmail { get; set; }
    public int? ConfidenzaEmail { get; set; }
    public DateTime? EmailVerificataIl { get; set; }

    /// <summary>Cancellazione su richiesta dell'interessato: email e telefono sono stati rimossi; il record resta come traccia.</summary>
    public DateTime? CancellazioneGdprIl { get; set; }

    // LinkedIn
    public string? LinkedInProfileId { get; set; }
    public DateTime? LinkedInAgganciatoIl { get; set; }
    public string? LinkedInHeadline { get; set; }
    public string? LinkedInLocalita { get; set; }
    public DateTime? ProfiloImportatoIl { get; set; }

    // Impiego
    public string StatoImpiego { get; set; } = StatiImpiego.NonVerificato;
    public string? AziendaAttualeDichiarata { get; set; }
    public DateTime? ImpiegoVerificatoIl { get; set; }

    public int Version { get; set; }
    public List<EsperienzaLinkedIn> Esperienze { get; set; } = [];

    public string NomeCompleto => string.IsNullOrWhiteSpace(Cognome) ? Nome : $"{Nome} {Cognome}";
}

public class EsperienzaLinkedIn : AuditableEntity
{
    public int ContattoId { get; set; }
    public string Azienda { get; set; } = "";
    public string? AziendaLinkedInUrl { get; set; }
    public string? Ruolo { get; set; }
    public string? Inizio { get; set; }
    public string? Fine { get; set; }
    public bool Attuale { get; set; }
}

public static class TipiEventoFeed
{
    public const string EntratoInAzienda = "entrato-in-azienda";
    public const string UscitoDaAzienda = "uscito-da-azienda";
    public const string CambioAzienda = "cambio-azienda";
    public const string CambioRuolo = "cambio-ruolo";
    public const string NuovoContatto = "nuovo-contatto";
    public const string AggiornamentoAzienda = "aggiornamento-azienda";
    /// <summary>Bozza creata nella casella Outlook dell'utente (dalla scheda contatto o dal job «Crea bozze Outlook»).</summary>
    public const string BozzaEmail = "bozza-email";
    /// <summary>Email partita davvero: invio diretto da Outlook o email commerciale inviata dall'app.</summary>
    public const string EmailInviata = "email-inviata";
}

public static class StatiEventoFeed
{
    public const string Informativo = "informativo";
    public const string DaConfermare = "da-confermare";
    public const string Confermato = "confermato";
}

/// <summary>Evento persistente del Feed: è una proiezione leggibile, non sostituisce lo Storico.</summary>
public class EventoFeed
{
    public long Id { get; set; }
    public string Tipo { get; set; } = "";
    public EntitaTipo Entita { get; set; }
    public int EntitaId { get; set; }
    /// <summary>Null solo per eventuali eventi legacy del feed non collegati a un'Azienda.</summary>
    public int? AziendaId { get; set; }
    public string Stato { get; set; } = StatiEventoFeed.Informativo;
    public int Confidenza { get; set; }
    public string? ValoreVecchio { get; set; }
    public string? ValoreNuovo { get; set; }
    public string? Evidenze { get; set; }
    public long? JobItemId { get; set; }
    public int? JobId { get; set; }
    /// <summary>
    /// Attività email dell'evento (bozza creata o email inviata): l'evento è visibile solo a chi vede quell'Attività,
    /// perché oggetto e destinatario non devono arrivare a chi vede l'Azienda ma non l'Attività.
    /// </summary>
    public int? AttivitaId { get; set; }
    public string? Paese { get; set; }
    public string? Settore { get; set; }
    public int? QualificaId { get; set; }
    public DateTime RilevatoIl { get; set; }
    public string ChiaveDedup { get; set; } = "";
}

/// <summary>Ultima osservazione LinkedIn usata per distinguere un cambiamento reale da un rerun.</summary>
public class SnapshotImpiegoLinkedIn
{
    public int ContattoId { get; set; }
    public string? Azienda { get; set; }
    public string? AziendaLinkedInUrl { get; set; }
    public string? Ruolo { get; set; }
    public string Hash { get; set; } = "";
    public string Stato { get; set; } = StatiImpiego.Incerto;
    public DateTime OsservatoIl { get; set; }
}

/// <summary>
/// Risposta LinkedIn salvata per non rifare la stessa richiesta con il cookie. Condivisa fra gli utenti; il
/// corpo è compresso. Scade a <see cref="ScadeIl"/>, che dipende dal tipo di URL (90 giorni l'identità di un'azienda,
/// 2 giorni un profilo).
/// </summary>
public class CacheLinkedIn
{
    /// <summary>SHA-256 esadecimale della chiave della sessione (tipo di lettura + URL).</summary>
    public string Chiave { get; set; } = "";
    public string Url { get; set; } = "";
    public byte[] Corpo { get; set; } = [];
    public DateTime LettoIl { get; set; }
    public DateTime ScadeIl { get; set; }
}

/// <summary>Richieste fatte a LinkedIn da un utente (con il suo cookie) in un'ora UTC, per tipo.</summary>
public class ConsumoLinkedIn
{
    public string UtenteId { get; set; } = "";
    public DateTime Giorno { get; set; }
    /// <summary>Ora UTC (0–23) del consumo: il giorno è la somma delle sue ore (tetto orario).</summary>
    public int Ora { get; set; }
    public int Ricerche { get; set; }
    public int Profili { get; set; }
    public int Altre { get; set; }
}

public class Qualifica : AuditableEntity
{
    public string Nome { get; set; } = "";
    public string Colore { get; set; } = "slate";
    public int Ordine { get; set; }
    public bool Attiva { get; set; } = true;
    public const string DaValutare = "Da valutare";
    public const string BozzaEmailCreata = "Creata la bozza email";
    public const string ContattatoViaEmail = "Contattato via email";
    public const string NonContattabile = "Non contattabile";
    /// <summary>Assegnata da «Rivaluta Contatto Principale» quando il principale cambia: l'Azienda va riconsiderata.</summary>
    public const string DaRivalutare = "Da rivalutare";
    /// <summary>Non è fra quelle create dal seed: può esistere se l'ha aggiunta un Admin.</summary>
    public const string ContattatoViaLinkedIn = "Contattato via LinkedIn";
}

public enum Normalizzazione { Testo, Url, Dominio }

public class TipoChiaveEsterna : AuditableEntity
{
    public string Codice { get; set; } = "";
    public string Nome { get; set; } = "";
    public Normalizzazione Normalizzazione { get; set; }
}

public class ChiaveEsterna : AuditableEntity
{
    public int AziendaId { get; set; }
    public int TipoId { get; set; }
    public TipoChiaveEsterna? Tipo { get; set; }
    public string Valore { get; set; } = "";
}

/// <summary>Entità gestite dal CRM. In coda si aggiungono solo nuovi valori: il database salva il numero. Lead e Opportunità
/// non sono ancora complete: vedi <see cref="EntitaTipoSupporto"/>.</summary>
public enum EntitaTipo { Azienda, Contatto, Lead, Opportunita }

/// <summary>Tipo di un campo memorizzato. I valori sono salvati come numeri: i nuovi tipi vanno solo in coda.</summary>
public enum TipoCampo { Testo, TestoLungo, Numero, Url, Lista, Data, Booleano, Email, AutoNumero, Formula, Valuta, DataOra, EmailAvanzata, Geolocalizzazione, Percentuale, Telefono, ListaMultipla, TestoArea, TestoRich, Ora }

/// <summary>Tipo del risultato di un campo calcolato: è il tipo di colonna esposto a liste, filtri ed export.</summary>
public enum TipoCampoCalcolato { Testo, TestoLungo, Numero, Data, Booleano, Url, Lista, Valuta, Percentuale, DataOra, Ora }

/// <summary>
/// Campo in sola lettura il cui valore è un'espressione (sottoinsieme di sintassi Excel) valutata al momento
/// della lettura: non ha un valore memorizzato, quindi non si scrive, non si importa, non entra nello storico
/// e non è indicizzato per la ricerca libera.
/// </summary>
public class CampoCalcolato : AuditableEntity, ICestinabile
{
    /// <summary>Quando l'elemento è stato messo nel cestino; null = attivo.</summary>
    public DateTime? EliminatoIl { get; set; }
    public string? EliminatoDa { get; set; }
    public EntitaTipo Entita { get; set; }
    /// <summary>Se presente, il campo appartiene a questo oggetto custom anziché all'entità core indicata da Entita.</summary>
    public int? OggettoCustomId { get; set; }
    public string Chiave { get; set; } = "";
    public string Etichetta { get; set; } = "";
    public TipoCampoCalcolato Tipo { get; set; }
    /// <summary>Espressione in sintassi Excel (sottoinsieme): riferimenti ai campi fra parentesi quadre.</summary>
    public string Espressione { get; set; } = "";
    /// <summary>Colore di evidenza nelle liste (chiave di <see cref="ColoriEvidenza"/>); null = aspetto standard.</summary>
    public string? Colore { get; set; }
    /// <summary>Se valorizzato, il <see cref="Colore"/> si applica solo ai valori uguali a questo testo (senza distinguere maiuscole); null = tutti i valori.</summary>
    public string? ColoreSeValore { get; set; }
    public int Ordine { get; set; }
    public bool VisibileInLista { get; set; }
    public bool Attivo { get; set; } = true;
}

public class CampoCustom : AuditableEntity, ICestinabile
{
    /// <summary>Valori del campo sui record, messi da parte quando il campo va nel cestino (per il ripristino). Null = nessuno.</summary>
    public string? ValoriCestino { get; set; }
    /// <summary>Quando l'elemento è stato messo nel cestino; null = attivo.</summary>
    public DateTime? EliminatoIl { get; set; }
    public string? EliminatoDa { get; set; }
    public EntitaTipo Entita { get; set; }
    public string Chiave { get; set; } = "";
    public string Etichetta { get; set; } = "";
    public TipoCampo Tipo { get; set; }
    /// <summary>JSON array di stringhe per i campi di tipo Lista.</summary>
    public string? Opzioni { get; set; }
    /// <summary>Valore canonico applicato ai nuovi record quando il campo non viene valorizzato.</summary>
    public string? Default { get; set; }
    public string? CodiceValuta { get; set; }
    public int? Scala { get; set; }
    public string? FormatoAutoNumero { get; set; }
    public long? ProssimoAutoNumero { get; set; }
    /// <summary>Colore di evidenza nelle liste (chiave di <see cref="ColoriEvidenza"/>); null = aspetto standard.</summary>
    public string? Colore { get; set; }
    public int Ordine { get; set; }
    public bool VisibileInLista { get; set; }
    public bool Attivo { get; set; } = true;
}

/// <summary>Colori che un campo custom può usare per evidenziarsi nelle liste. Le chiavi sono quelle della palette delle qualifiche.</summary>
public static class ColoriEvidenza
{
    public static readonly string[] Ammessi = ["slate", "amber", "sky", "blue", "green", "red", "violet", "orange", "teal", "pink"];

    /// <summary>Vuoto o assente = nessun colore (aspetto standard). Ritorna null se il valore non è ammesso.</summary>
    public static string? Normalizza(string? colore)
    {
        if (string.IsNullOrWhiteSpace(colore)) return null;
        var c = colore.Trim().ToLowerInvariant();
        return Ammessi.Contains(c) ? c : null;
    }

    public static bool Valido(string? colore) => string.IsNullOrWhiteSpace(colore) || Normalizza(colore) is not null;
}

public class Vista : AuditableEntity
{
    public EntitaTipo Entita { get; set; }
    public string Nome { get; set; } = "";
    public string OwnerId { get; set; } = "";
    public bool Condivisa { get; set; }
    public string Definizione { get; set; } = "{}";
}

public class Contatore
{
    public string Nome { get; set; } = "";
    public int Valore { get; set; }
}

public enum Operazione { Insert, Update, Delete, Evento }

/// <summary>Gravità di un evento nello storico (esito di un arricchimento).</summary>
public static class Livelli
{
    public const string Info = "info";
    public const string Avviso = "avviso";
    public const string Errore = "errore";
}

public enum Origine { Utente, Import, Arricchimento, Sistema, Api, Mcp, Azione, Massivo, Odoo }

public class StoricoModifica
{
    public long Id { get; set; }
    public string Entita { get; set; } = "";
    public int EntitaId { get; set; }
    public int? AziendaId { get; set; }
    public Operazione Operazione { get; set; }
    public string Campo { get; set; } = "";
    public string? ValoreVecchio { get; set; }
    public string? ValoreNuovo { get; set; }
    public string UtenteId { get; set; } = "";
    public DateTime Data { get; set; }
    public Origine Origine { get; set; }
    public int? OrigineId { get; set; }
    /// <summary>Solo per Operazione.Evento: info, avviso, errore.</summary>
    public string? Livello { get; set; }
}

public class Impostazione
{
    public string Chiave { get; set; } = "";
    public string Valore { get; set; } = "";
}

/// <summary>Record aperto di recente da un utente; OggettoCustomId è 0 per Azienda e Contatto.</summary>
public class VisualizzazioneRecente
{
    public long Id { get; set; }
    public string UtenteId { get; set; } = "";
    public string Tipo { get; set; } = "";
    public int OggettoCustomId { get; set; }
    public int RecordId { get; set; }
    public DateTime VistoIl { get; set; }
}

/// <summary>Sovrascrittura amministrativa di una chiave del catalogo UI.</summary>
public class Traduzione
{
    public int Id { get; set; }
    public string Chiave { get; set; } = "";
    public string Lingua { get; set; } = "";
    public string Valore { get; set; } = "";
    public string? Descrizione { get; set; }
    public DateTime AggiornataIl { get; set; }
}
