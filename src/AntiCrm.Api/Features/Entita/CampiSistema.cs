using AntiCrm.Api.Domain;

namespace AntiCrm.Api.Features.Entita;

/// <summary>
/// Campi custom creati dal seed e letti o scritti dagli arricchimenti: sono di sistema. Non si rinominano,
/// non cambiano tipo né dimensione e non si eliminano, altrimenti gli arricchimenti smettono di funzionare.
/// Etichetta, visibilità, default e i valori scritti dagli utenti o dall'import restano liberi.
/// </summary>
public static class CampiSistema
{
    /// <summary>Campi di Azienda usati da ArricchimentiLinkedIn (lettura e proposta di scrittura).</summary>
    public static readonly IReadOnlySet<string> AziendaArricchimento = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "stato_verifica_sito", "siti_candidati", "descrizione_servizi",
        "competenze_data_database", "partnership_tecnologiche", "appartenenza_gruppo",
    };

    /// <summary>Messaggio per chi prova a eliminare un campo di sistema.</summary>
    public const string MessaggioProtetto = "Campo di sistema usato dagli arricchimenti: non si elimina";

    /// <summary>Messaggio per chi prova a cambiare tipo, dimensione o opzioni di un campo di sistema.</summary>
    public const string MessaggioTipoProtetto = "Campo di sistema usato dagli arricchimenti: non si cambia tipo, dimensione né opzioni";

    public static bool Protetto(EntitaTipo entita, string chiave) =>
        entita == EntitaTipo.Azienda && AziendaArricchimento.Contains(chiave);
}
