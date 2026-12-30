using AntiCrm.Api.Domain;

namespace AntiCrm.Api.Features.Query;

/// <summary>
/// Espressioni SQL del report marketing. Un consenso è valido solo se l'ultima scelta
/// non anonimizzata per l'email e la finalità marketing è concessa, non revocata e,
/// quando richiesto, verificata.
/// </summary>
internal static class MarketingReportSql
{
    private static readonly int Contatto = (int)LivelloBlackList.Contatto;
    private static readonly int Azienda = (int)LivelloBlackList.Azienda;
    private static readonly int Business = (int)TipoListaEsclusione.Business;
    private static readonly int GdprLegacy = (int)TipoListaEsclusione.Gdpr;

    /// <summary>Contatto senza consenso marketing positivo e verificato nell'ultima scelta.</summary>
    public static string SenzaConsensoMarketing(string alias) => $@"
(
    {alias}.Email IS NULL
    OR NOT EXISTS (
        SELECT 1
        FROM Consensi consenso
        INNER JOIN FinalitaTrattamento finalita ON finalita.Id = consenso.FinalitaTrattamentoId
        WHERE consenso.EmailNormalizzata = {alias}.Email
          AND finalita.Codice = 'marketing'
          AND consenso.Concesso = 1
          AND consenso.RevocatoIl IS NULL
          AND consenso.AnonimizzatoIl IS NULL
          AND (consenso.RichiestoDoubleOptIn = 0 OR consenso.VerificatoIl IS NOT NULL)
          AND NOT EXISTS (
              SELECT 1
              FROM Consensi scelta_piu_recente
              WHERE scelta_piu_recente.EmailNormalizzata = consenso.EmailNormalizzata
                AND scelta_piu_recente.FinalitaTrattamentoId = consenso.FinalitaTrattamentoId
                AND scelta_piu_recente.AnonimizzatoIl IS NULL
                AND (scelta_piu_recente.RegistratoIl > consenso.RegistratoIl
                     OR (scelta_piu_recente.RegistratoIl = consenso.RegistratoIl
                         AND scelta_piu_recente.Id > consenso.Id))
          )
    )
)";

    /// <summary>
    /// Contatto con un'esclusione business o GDPR ancora attiva e collegata al record (diretta o via Azienda).
    /// Ogni ramo è un IN con sottoquery non correlata: SQLite la calcola una volta per query invece di scandire
    /// VoceBlackList e EsclusioniGdpr per ogni contatto (con migliaia di record il report andava in timeout).
    /// </summary>
    public static string EsclusoContatto(string alias) => $@"
(
    {alias}.Id IN (SELECT ContattoId FROM VoceBlackList WHERE Livello = {Contatto} AND TipoLista = {Business}
                   AND RimossaIl IS NULL AND ContattoId IS NOT NULL)
    OR ({alias}.Email IS NOT NULL AND lower({alias}.Email) IN (SELECT lower(Valore) FROM VoceBlackList
                   WHERE Livello = {Contatto} AND TipoLista = {Business} AND RimossaIl IS NULL AND Valore IS NOT NULL))
    OR {alias}.Id IN (SELECT ContattoId FROM EsclusioniGdpr WHERE Livello = {Contatto} AND RimossaIl IS NULL
                   AND ScadeIl > datetime('now') AND ContattoId IS NOT NULL)
    OR {alias}.Id IN (SELECT ContattoId FROM VoceBlackList WHERE Livello = {Contatto} AND TipoLista = {GdprLegacy}
                   AND RimossaIl IS NULL AND (ScadeIl IS NULL OR ScadeIl > datetime('now')) AND ContattoId IS NOT NULL)
    OR {alias}.AziendaId IN (SELECT AziendaId FROM VoceBlackList WHERE Livello = {Azienda} AND TipoLista = {GdprLegacy}
                   AND RimossaIl IS NULL AND (ScadeIl IS NULL OR ScadeIl > datetime('now')) AND AziendaId IS NOT NULL)
    OR {alias}.AziendaId IN (SELECT AziendaId FROM VoceBlackList WHERE Livello = {Azienda} AND TipoLista = {Business}
                   AND RimossaIl IS NULL AND AziendaId IS NOT NULL)
    OR {alias}.AziendaId IN (SELECT a.Id FROM Aziende a INNER JOIN VoceBlackList b ON b.Valore = a.PartitaIva
                   WHERE b.Livello = {Azienda} AND b.TipoLista = {Business} AND b.RimossaIl IS NULL)
    OR {alias}.AziendaId IN (SELECT AziendaId FROM EsclusioniGdpr WHERE Livello = {Azienda} AND RimossaIl IS NULL
                   AND ScadeIl > datetime('now') AND AziendaId IS NOT NULL)
)";

    /// <summary>Ultima scelta registrata per marketing, utile a spiegare perché manca un consenso valido.</summary>
    public static string UltimaSceltaMarketing(string alias, bool data) => $@"
(
    SELECT {(data ? "consenso.RegistratoIl" : "CASE WHEN consenso.Concesso = 1 AND consenso.RevocatoIl IS NULL AND (consenso.RichiestoDoubleOptIn = 0 OR consenso.VerificatoIl IS NOT NULL) THEN 'concesso' WHEN consenso.RevocatoIl IS NOT NULL THEN 'revocato' WHEN consenso.RichiestoDoubleOptIn = 1 AND consenso.VerificatoIl IS NULL THEN 'in attesa verifica' ELSE 'negato' END")}
    FROM Consensi consenso
    INNER JOIN FinalitaTrattamento finalita ON finalita.Id = consenso.FinalitaTrattamentoId
    WHERE consenso.EmailNormalizzata = {alias}.Email
      AND finalita.Codice = 'marketing'
      AND consenso.AnonimizzatoIl IS NULL
    ORDER BY consenso.RegistratoIl DESC, consenso.Id DESC
    LIMIT 1
)";

    /// <summary>Campo di dettaglio dell'esclusione attiva più recente collegata al contatto.</summary>
    public static string DettaglioEsclusioneContatto(string alias, string campo) => $@"
(
    SELECT dettaglio.{campo}
    FROM
    (
        SELECT bl.CreatedAt, bl.Id, bl.ScadeIl,
            'business' AS Tipo,
            CASE bl.Motivo
                WHEN {(int)MotivoBlackList.OptOut} THEN 'Opt-out'
                WHEN {(int)MotivoBlackList.Cliente} THEN 'Cliente'
                WHEN {(int)MotivoBlackList.Partner} THEN 'Partner'
                WHEN {(int)MotivoBlackList.Concorrente} THEN 'Concorrente'
                ELSE 'Altro'
            END AS Motivo,
            CASE bl.Origine
                WHEN {(int)OrigineBlackList.Manuale} THEN 'Manuale'
                WHEN {(int)OrigineBlackList.RevocaConsenso} THEN 'Revoca consenso'
                WHEN {(int)OrigineBlackList.RichiestaInteressato} THEN 'Richiesta interessato'
                WHEN {(int)OrigineBlackList.Import} THEN 'Import'
                ELSE 'Cancellazione GDPR'
            END AS Origine,
            bl.Note AS Note
        FROM VoceBlackList bl
        WHERE bl.TipoLista = {Business}
          AND bl.RimossaIl IS NULL
          AND ((bl.Livello = {Contatto} AND (bl.ContattoId = {alias}.Id OR lower(bl.Valore) = lower({alias}.Email)))
               OR (bl.Livello = {Azienda} AND (bl.AziendaId = {alias}.AziendaId
                   OR EXISTS (SELECT 1 FROM Aziende azienda_per_esclusione WHERE azienda_per_esclusione.Id = {alias}.AziendaId
                             AND bl.Valore = azienda_per_esclusione.PartitaIva))))
        UNION ALL
        SELECT legacy.CreatedAt, legacy.Id, legacy.ScadeIl,
            'gdpr' AS Tipo,
            'GDPR' AS Motivo,
            CASE legacy.Origine
                WHEN {(int)OrigineBlackList.Manuale} THEN 'Manuale'
                WHEN {(int)OrigineBlackList.RevocaConsenso} THEN 'Revoca consenso'
                WHEN {(int)OrigineBlackList.RichiestaInteressato} THEN 'Richiesta interessato'
                WHEN {(int)OrigineBlackList.Import} THEN 'Import'
                ELSE 'Cancellazione GDPR'
            END AS Origine,
            NULL AS Note
        FROM VoceBlackList legacy
        WHERE legacy.RimossaIl IS NULL
          AND legacy.TipoLista = {GdprLegacy}
          AND (legacy.ScadeIl IS NULL OR legacy.ScadeIl > datetime('now'))
          AND ((legacy.Livello = {Contatto} AND legacy.ContattoId = {alias}.Id)
               OR (legacy.Livello = {Azienda} AND legacy.AziendaId = {alias}.AziendaId))
        UNION ALL
        SELECT gdpr.CreatedAt, gdpr.Id, gdpr.ScadeIl,
            'gdpr' AS Tipo,
            'GDPR' AS Motivo,
            CASE gdpr.Origine
                WHEN {(int)OrigineBlackList.Manuale} THEN 'Manuale'
                WHEN {(int)OrigineBlackList.RevocaConsenso} THEN 'Revoca consenso'
                WHEN {(int)OrigineBlackList.RichiestaInteressato} THEN 'Richiesta interessato'
                WHEN {(int)OrigineBlackList.Import} THEN 'Import'
                ELSE 'Cancellazione GDPR'
            END AS Origine,
            NULL AS Note
        FROM EsclusioniGdpr gdpr
        WHERE gdpr.RimossaIl IS NULL
          AND gdpr.ScadeIl > datetime('now')
          AND ((gdpr.Livello = {Contatto} AND gdpr.ContattoId = {alias}.Id)
               OR (gdpr.Livello = {Azienda} AND gdpr.AziendaId = {alias}.AziendaId))
    ) dettaglio
    ORDER BY dettaglio.CreatedAt DESC, dettaglio.Id DESC
    LIMIT 1
)";

    /// <summary>Esclusione business o GDPR attiva applicata direttamente all'Azienda.</summary>
    public static string EsclusoAzienda(string aziendaAlias) => $@"
(
    {aziendaAlias}.Id IN (SELECT AziendaId FROM VoceBlackList WHERE Livello = {Azienda} AND TipoLista = {Business}
                   AND RimossaIl IS NULL AND AziendaId IS NOT NULL)
    OR ({aziendaAlias}.PartitaIva IS NOT NULL AND {aziendaAlias}.PartitaIva IN (SELECT Valore FROM VoceBlackList
                   WHERE Livello = {Azienda} AND TipoLista = {Business} AND RimossaIl IS NULL AND Valore IS NOT NULL))
    OR {aziendaAlias}.Id IN (SELECT AziendaId FROM EsclusioniGdpr WHERE Livello = {Azienda} AND RimossaIl IS NULL
                   AND ScadeIl > datetime('now') AND AziendaId IS NOT NULL)
    OR {aziendaAlias}.Id IN (SELECT AziendaId FROM VoceBlackList WHERE Livello = {Azienda} AND TipoLista = {GdprLegacy}
                   AND RimossaIl IS NULL AND (ScadeIl IS NULL OR ScadeIl > datetime('now')) AND AziendaId IS NOT NULL)
)";

    /// <summary>Spiegazione dei dati che determinano lo Stato marketing di un Contatto.</summary>
    public static string StatoMarketingCompletoContatto(string alias)
    {
        var escluso = EsclusoContatto(alias);
        var senzaConsenso = SenzaConsensoMarketing(alias);
        var tipoEsclusione = DettaglioEsclusioneContatto(alias, "Tipo");
        var motivoEsclusione = DettaglioEsclusioneContatto(alias, "Motivo");
        var origineEsclusione = DettaglioEsclusioneContatto(alias, "Origine");
        var notaEsclusione = DettaglioEsclusioneContatto(alias, "Note");
        var dettaglioEsclusione = $@"
CASE WHEN {tipoEsclusione} IS NULL THEN '' ELSE
    ' (' || {tipoEsclusione}
    || COALESCE(' · ' || {motivoEsclusione}, '')
    || COALESCE(' · ' || {origineEsclusione}, '')
    || COALESCE(' · ""' || {notaEsclusione} || '""', '') || ')'
END";
        var ultimaScelta = UltimaSceltaMarketing(alias, data: false);
        return $@"
CASE
    WHEN {escluso} AND {alias}.Email IS NULL THEN
        'escluso — Esclusione marketing attiva' || {dettaglioEsclusione} || '; email mancante (nessun consenso verificabile)'
    WHEN {escluso} THEN
        'escluso — Esclusione marketing attiva' || {dettaglioEsclusione}
    WHEN {alias}.Email IS NULL THEN
        'senza consenso — Email mancante (nessun consenso marketing verificabile)'
    WHEN {senzaConsenso} THEN
        'senza consenso — Consenso marketing non valido: ' || COALESCE({ultimaScelta}, 'nessuna scelta registrata')
    ELSE 'consenso valido — Consenso marketing valido'
END";
    }

    /// <summary>Spiegazione riga per riga dei dati che determinano lo Stato marketing di un'Azienda.</summary>
    /// <summary>Motivo o nota della voce di esclusione business a livello Azienda (la più recente), o NULL.</summary>
    public static string DettaglioEsclusioneAzienda(string aziendaAlias, string campo)
    {
        var espressione = campo == "Note" ? "bl.Note" : $@"CASE bl.Motivo
        WHEN {(int)MotivoBlackList.OptOut} THEN 'Opt-out'
        WHEN {(int)MotivoBlackList.Cliente} THEN 'Cliente'
        WHEN {(int)MotivoBlackList.Partner} THEN 'Partner'
        WHEN {(int)MotivoBlackList.Concorrente} THEN 'Concorrente'
        ELSE 'Altro' END";
        return $@"
(
    SELECT {espressione}
    FROM VoceBlackList bl
    WHERE bl.TipoLista = {Business} AND bl.RimossaIl IS NULL AND bl.Livello = {Azienda}
      AND (bl.AziendaId = {aziendaAlias}.Id
           OR ({aziendaAlias}.PartitaIva IS NOT NULL AND bl.Valore = {aziendaAlias}.PartitaIva))
    ORDER BY bl.CreatedAt DESC, bl.Id DESC
    LIMIT 1
)";
    }

    public static string StatoMarketingCompletoAzienda(string aziendaAlias, string qualificaAlias = "q")
    {
        var esclusa = EsclusoAzienda(aziendaAlias);
        // Il contatto principale (il primo per Id) è letto una sola volta: la riga alimenta nome, email e presenza.
        var rigaPrincipale = $@"(
    SELECT contatto_principale.Id, contatto_principale.Nome, contatto_principale.Cognome, contatto_principale.Email
    FROM Contatti contatto_principale
    WHERE contatto_principale.AziendaId = {aziendaAlias}.Id
      AND contatto_principale.Principale = 1
    ORDER BY contatto_principale.Id
    LIMIT 1
)";
        // Ogni flag è valutato una sola volta: il codice (0-3) alimenta il testo di riepilogo.
        var haEsclusioni = $@"(
    {esclusa}
    OR EXISTS (
        SELECT 1 FROM Contatti contatto_esclusione
        WHERE contatto_esclusione.AziendaId = {aziendaAlias}.Id
          AND {EsclusoContatto("contatto_esclusione")}
    )
)";
        // L'insieme delle email consenso è non correlato: SQLite lo calcola una volta sola per query,
        // invece di scandire Consensi per ogni contatto dell'Azienda.
        var haConsensi = $@"EXISTS (
    SELECT 1
    FROM Contatti contatto_consenso
    WHERE contatto_consenso.AziendaId = {aziendaAlias}.Id
      AND contatto_consenso.Email IS NOT NULL
      AND lower(contatto_consenso.Email) IN (
          SELECT lower(consenso.EmailNormalizzata)
          FROM Consensi consenso
          WHERE consenso.AnonimizzatoIl IS NULL
      )
)";
        var motivoAzienda = DettaglioEsclusioneAzienda(aziendaAlias, "Motivo");
        var notaAzienda = DettaglioEsclusioneAzienda(aziendaAlias, "Note");
        // Dettaglio dell'esclusione (motivo e nota), come nel riepilogo già presente su main.
        var esclusioniAttive = $@"'esclusioni attive' || COALESCE(' (' || {motivoAzienda} || COALESCE(' · ""' || {notaAzienda} || '""', '') || ')', '')";
        return $@"
(
SELECT
'- Qualifica commerciale: ' || {qualificaAlias}.Nome ||
    CASE WHEN lower({qualificaAlias}.Nome) = lower('Non contattabile')
         THEN ' — coincide con Non contattabile.'
         ELSE ' — non Non contattabile.' END ||
char(10) || '- Contatto principale: '
    || COALESCE(trim(riga_principale.Nome || ' ' || coalesce(riga_principale.Cognome, '')), 'nessuno') || '.' ||
char(10) || '- Email del contatto: ' ||
    CASE
        WHEN riga_principale.Id IS NULL THEN 'nessun contatto principale'
        WHEN riga_principale.Email IS NULL THEN 'vuota (NULL)'
        WHEN trim(riga_principale.Email) = '' THEN 'vuota (stringa vuota)'
        ELSE 'presente'
    END || '.' ||
char(10) || '- Blacklist, esclusioni GDPR e consensi: ' ||
    CASE (CASE WHEN {haEsclusioni} THEN 2 ELSE 0 END + CASE WHEN {haConsensi} THEN 1 ELSE 0 END)
        WHEN 0 THEN 'nessun record.'
        WHEN 1 THEN 'nessuna blacklist/esclusione GDPR; consensi registrati.'
        WHEN 2 THEN {esclusioniAttive} || '; nessun consenso registrato.'
        ELSE {esclusioniAttive} || '; consensi registrati.'
    END
FROM (SELECT 1) riga_base
LEFT JOIN {rigaPrincipale} riga_principale ON 1
)";
    }

    /// <summary>Azienda con un'esclusione propria o con almeno un contatto da non contattare.</summary>
    public static string DaNonContattareAzienda(string aziendaAlias, string contattoAlias = "contatto") => $@"
(
    {EsclusoAzienda(aziendaAlias)}
    OR EXISTS (
        SELECT 1
        FROM Contatti {contattoAlias}
        WHERE {contattoAlias}.AziendaId = {aziendaAlias}.Id
          AND ({SenzaConsensoMarketing(contattoAlias)} OR {EsclusoContatto(contattoAlias)})
    )
)";
}
