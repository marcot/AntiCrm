namespace AntiCrm.Api.Features.Arricchimento;

using AntiCrm.Api.Domain;

/// <summary>Un esito esplicito nella tassonomia dei job: codice stabile, etichetta per la UI, livello di gravità.</summary>
public sealed record DefinizioneEsito(string Codice, string Etichetta, string Livello);

/// <summary>
/// Tassonomia degli esiti di un JobItem. Serve a rendere esplicito e contabile ogni singolo esito
/// (scheda del job: tabella riassuntiva dei conteggi) e a far emergere le difficoltà ricorrenti,
/// invece di relegarle nel solo messaggio libero. Gli arricchimenti scelgono il codice più preciso;
/// il worker applica un codice generico quando non ne è stato indicato uno.
/// </summary>
public static class EsitiItem
{
    // Difficoltà tecniche
    public const string ErroreTemporaneo = "errore-temporaneo";
    public const string Errore = "errore";
    public const string NonValido = "non-valido";
    public const string FonteNonRaggiungibile = "fonte-non-raggiungibile";
    public const string RicercaNonDisponibile = "ricerca-non-disponibile";
    public const string RisorsaBloccata = "risorsa-bloccata";

    // Difficoltà dei dati
    public const string NonTrovato = "non-trovato";
    public const string DatoIncerto = "dato-incerto";
    public const string DatoDiverso = "dato-diverso";
    public const string PrerequisitoMancante = "prerequisito-mancante";

    // Esiti senza difficoltà
    public const string GiaAggiornato = "gia-aggiornato";
    public const string NessunaModifica = "nessuna-modifica";
    public const string Elaborato = "elaborato";
    public const string Annullato = "annullato";

    /// <summary>Ordine di dichiarazione = ordine nella tabella riassuntiva (prima le difficoltà).</summary>
    public static readonly DefinizioneEsito[] Tutti =
    [
        new(ErroreTemporaneo, "Errore di rete", Livelli.Errore),
        new(Errore, "Errore", Livelli.Errore),
        new(NonValido, "Configurazione non valida", Livelli.Errore),
        new(FonteNonRaggiungibile, "Fonte non raggiungibile", Livelli.Avviso),
        new(RicercaNonDisponibile, "Ricerca LinkedIn non disponibile", Livelli.Avviso),
        new(RisorsaBloccata, "Risorsa bloccata", Livelli.Avviso),
        new(NonTrovato, "Non trovato", Livelli.Avviso),
        new(DatoIncerto, "Da confermare", Livelli.Avviso),
        new(DatoDiverso, "Dato diverso", Livelli.Avviso),
        new(PrerequisitoMancante, "Prerequisito mancante", Livelli.Info),
        new(GiaAggiornato, "Già aggiornato", Livelli.Info),
        new(NessunaModifica, "Nessuna modifica", Livelli.Info),
        new(Elaborato, "Elaborato", Livelli.Info),
        new(Annullato, "Annullato", Livelli.Info),
    ];

    private static readonly Dictionary<string, DefinizioneEsito> PerCodice = Tutti.ToDictionary(e => e.Codice);

    public static DefinizioneEsito? Trova(string? codice) =>
        codice is null ? null : PerCodice.GetValueOrDefault(codice);

    public static string? Etichetta(string? codice) => Trova(codice)?.Etichetta;

    public static string? Livello(string? codice) => Trova(codice)?.Livello;

    /// <summary>Posizione nella tabella riassuntiva: le definizioni note nell'ordine dichiarato, le altre in coda.</summary>
    public static int Ordine(string? codice) => Trova(codice) is { } d ? Array.FindIndex(Tutti, x => x.Codice == d.Codice) : int.MaxValue;
}
