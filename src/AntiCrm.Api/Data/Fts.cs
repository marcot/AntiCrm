namespace AntiCrm.Api.Data;

/// <summary>
/// Indici di ricerca libera FTS5. azienda_fts include nomi, email e ruoli dei Contatti;
/// contatto_fts include la ragione sociale dell'Azienda. Tenuti allineati da trigger.
/// </summary>
public static class Fts
{
    private const string TestoAzienda = """
        coalesce(a.CrmKey,'') || ' ' || coalesce(a.PartitaIva,'') || ' ' || a.RagioneSociale || ' ' ||
        coalesce(a.Citta,'') || ' ' || coalesce(a.Provincia,'') || ' ' || coalesce(a.Sito,'') || ' ' ||
        coalesce(a.Telefono,'') || ' ' || coalesce(a.Note,'') || ' ' ||
        coalesce((SELECT group_concat(j.value, ' ') FROM json_each(a.CustomFields) j WHERE j.type = 'text'), '') || ' ' ||
        coalesce((SELECT group_concat(coalesce(c.Nome,'') || ' ' || coalesce(c.Cognome,'') || ' ' || coalesce(c.Email,'') || ' ' ||
            coalesce(c.Ruolo,''), ' ') FROM Contatti c WHERE c.AziendaId = a.Id), '')
        """;

    private const string TestoContatto = """
        coalesce(c.CrmKey,'') || ' ' || c.Nome || ' ' || coalesce(c.Cognome,'') || ' ' || coalesce(c.Email,'') || ' ' ||
        coalesce(c.Ruolo,'') || ' ' || coalesce(c.Telefono,'') || ' ' || coalesce(c.Note,'') || ' ' ||
        coalesce(c.LinkedInHeadline,'') || ' ' || coalesce(c.AziendaAttualeDichiarata,'') || ' ' ||
        coalesce((SELECT group_concat(j.value, ' ') FROM json_each(c.CustomFields) j WHERE j.type = 'text'), '') || ' ' ||
        coalesce((SELECT a.RagioneSociale || ' ' || coalesce(a.PartitaIva,'') || ' ' || a.CrmKey FROM Aziende a WHERE a.Id = c.AziendaId), '')
        """;

    private static string RicalcolaAzienda(string id) => $"""
        DELETE FROM azienda_fts WHERE rowid = {id};
        INSERT INTO azienda_fts(rowid, testo) SELECT a.Id, {TestoAzienda} FROM Aziende a WHERE a.Id = {id};
        """;

    private static string RicalcolaContatto(string id) => $"""
        DELETE FROM contatto_fts WHERE rowid = {id};
        INSERT INTO contatto_fts(rowid, testo) SELECT c.Id, {TestoContatto} FROM Contatti c WHERE c.Id = {id};
        """;

    // Colonne che entrano nel testo indicizzato. Un UPDATE che non ne tocca nessuna (esiti di verifica email, Version,
    // UpdatedAt, flag…) non deve riscrivere gli indici: sul database reale costava circa 26 volte l'UPDATE stesso,
    // perché aggiornare un'Azienda riscriveva la voce FTS di ogni suo Contatto. «UPDATE OF» scatta se la colonna compare
    // nel SET, e EF scrive solo le colonne modificate.
    private const string ColonneAziendaProprie = "CrmKey, PartitaIva, RagioneSociale, Citta, Provincia, Sito, Telefono, Note, CustomFields";
    // Il testo dei Contatti include solo questi dati dell'Azienda.
    private const string ColonneAziendaPerContatti = "CrmKey, PartitaIva, RagioneSociale";
    private const string ColonneContattoProprie = "CrmKey, Nome, Cognome, Email, Ruolo, Telefono, Note, LinkedInHeadline, AziendaAttualeDichiarata, CustomFields, AziendaId";
    // Il testo dell'Azienda include solo questi dati dei Contatti.
    private const string ColonneContattoPerAzienda = "Nome, Cognome, Email, Ruolo, AziendaId";

    /// <summary>Trigger di aggiornamento: ricalcolano solo gli indici il cui testo dipende dalle colonne cambiate.</summary>
    public static readonly string TriggerAggiornamento = $"""
        CREATE TRIGGER trg_aziende_fts_upd AFTER UPDATE OF {ColonneAziendaProprie} ON Aziende BEGIN
            {RicalcolaAzienda("NEW.Id")}
        END;
        CREATE TRIGGER trg_aziende_fts_upd_contatti AFTER UPDATE OF {ColonneAziendaPerContatti} ON Aziende BEGIN
            DELETE FROM contatto_fts WHERE rowid IN (SELECT Id FROM Contatti WHERE AziendaId = NEW.Id);
            INSERT INTO contatto_fts(rowid, testo) SELECT c.Id, {TestoContatto} FROM Contatti c WHERE c.AziendaId = NEW.Id;
        END;
        CREATE TRIGGER trg_contatti_fts_upd AFTER UPDATE OF {ColonneContattoProprie} ON Contatti BEGIN
            {RicalcolaContatto("NEW.Id")}
        END;
        CREATE TRIGGER trg_contatti_fts_upd_azienda AFTER UPDATE OF {ColonneContattoPerAzienda} ON Contatti BEGIN
            {RicalcolaAzienda("NEW.AziendaId")}
        END;
        CREATE TRIGGER trg_contatti_fts_upd_azienda_prec AFTER UPDATE OF AziendaId ON Contatti WHEN OLD.AziendaId IS NOT NEW.AziendaId BEGIN
            {RicalcolaAzienda("OLD.AziendaId")}
        END;
        """;

    /// <summary>I trigger di aggiornamento come erano prima: scattavano a ogni UPDATE. Serve al Down della migrazione.</summary>
    public static readonly string TriggerAggiornamentoCompleto = $"""
        CREATE TRIGGER trg_aziende_fts_upd AFTER UPDATE ON Aziende BEGIN
            {RicalcolaAzienda("NEW.Id")}
            DELETE FROM contatto_fts WHERE rowid IN (SELECT Id FROM Contatti WHERE AziendaId = NEW.Id);
            INSERT INTO contatto_fts(rowid, testo) SELECT c.Id, {TestoContatto} FROM Contatti c WHERE c.AziendaId = NEW.Id;
        END;
        CREATE TRIGGER trg_contatti_fts_upd AFTER UPDATE ON Contatti BEGIN
            {RicalcolaContatto("NEW.Id")}
            {RicalcolaAzienda("NEW.AziendaId")}
            {RicalcolaAzienda("OLD.AziendaId")}
        END;
        """;

    private const string EliminaTriggerAggiornamento = """
        DROP TRIGGER IF EXISTS trg_aziende_fts_upd; DROP TRIGGER IF EXISTS trg_aziende_fts_upd_contatti;
        DROP TRIGGER IF EXISTS trg_contatti_fts_upd; DROP TRIGGER IF EXISTS trg_contatti_fts_upd_azienda;
        DROP TRIGGER IF EXISTS trg_contatti_fts_upd_azienda_prec;
        """;

    /// <summary>Sostituisce i trigger di aggiornamento di un database esistente con quelli mirati.</summary>
    public static readonly string MiglioraTriggerAggiornamento = EliminaTriggerAggiornamento + "\n" + TriggerAggiornamento;

    /// <summary>Ripristina i trigger di aggiornamento che scattavano a ogni UPDATE.</summary>
    public static readonly string RipristinaTriggerAggiornamento = EliminaTriggerAggiornamento + "\n" + TriggerAggiornamentoCompleto;

    public static readonly string Crea = $"""
        CREATE VIRTUAL TABLE azienda_fts USING fts5(testo, tokenize = 'unicode61 remove_diacritics 2');
        CREATE VIRTUAL TABLE contatto_fts USING fts5(testo, tokenize = 'unicode61 remove_diacritics 2');

        CREATE TRIGGER trg_aziende_fts_ins AFTER INSERT ON Aziende BEGIN {RicalcolaAzienda("NEW.Id")} END;
        {TriggerAggiornamento}
        CREATE TRIGGER trg_aziende_fts_del AFTER DELETE ON Aziende BEGIN DELETE FROM azienda_fts WHERE rowid = OLD.Id; END;

        CREATE TRIGGER trg_contatti_fts_ins AFTER INSERT ON Contatti BEGIN
            {RicalcolaContatto("NEW.Id")}
            {RicalcolaAzienda("NEW.AziendaId")}
        END;
        CREATE TRIGGER trg_contatti_fts_del AFTER DELETE ON Contatti BEGIN
            DELETE FROM contatto_fts WHERE rowid = OLD.Id;
            {RicalcolaAzienda("OLD.AziendaId")}
        END;

        INSERT INTO azienda_fts(rowid, testo) SELECT a.Id, {TestoAzienda} FROM Aziende a;
        INSERT INTO contatto_fts(rowid, testo) SELECT c.Id, {TestoContatto} FROM Contatti c;
        """;

    public const string Elimina = """
        DROP TRIGGER IF EXISTS trg_aziende_fts_ins; DROP TRIGGER IF EXISTS trg_aziende_fts_upd; DROP TRIGGER IF EXISTS trg_aziende_fts_upd_contatti; DROP TRIGGER IF EXISTS trg_aziende_fts_del;
        DROP TRIGGER IF EXISTS trg_contatti_fts_ins; DROP TRIGGER IF EXISTS trg_contatti_fts_upd; DROP TRIGGER IF EXISTS trg_contatti_fts_upd_azienda; DROP TRIGGER IF EXISTS trg_contatti_fts_upd_azienda_prec; DROP TRIGGER IF EXISTS trg_contatti_fts_del;
        DROP TABLE IF EXISTS azienda_fts; DROP TABLE IF EXISTS contatto_fts;
        """;
}
