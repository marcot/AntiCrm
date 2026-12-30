namespace AntiCrm.Enrichment.Web;

/// <summary>
/// Un motore di ricerca interrogabile dalla catena di <see cref="WebSearch"/>. Astrae un backend
/// (SearXNG, o uno scraper HTML) dietro un contratto unico, così da poterli ordinare,
/// aggiungere o togliere senza toccare la logica di catena.
/// </summary>
/// <remarks>
/// Il contratto ricalca il delegato già usato in <c>WebSearch.SearchAsync</c>
/// (<c>Func&lt;string,int,CancellationToken,Task&lt;(List&lt;RisultatoRicerca&gt;,string)&gt;&gt;</c>):
/// ritorna i risultati e una stringa d'errore vuota in caso di successo. Un backend <b>non</b> lancia
/// per un risultato vuoto o un errore HTTP: annota l'errore e lascia che la catena passi al successivo.
/// La sola eccezione che deve propagarsi è <see cref="OperationCanceledException"/> su cancellazione.
/// </remarks>
public interface ISearchBackend
{
    /// <summary>Nome del motore, riportato in <c>EsitoRicerca.Motore</c> e negli errori di diagnostica.</summary>
    string Nome { get; }

    /// <summary>
    /// Indica se il backend è utilizzabile adesso (es. SearXNG solo se l'URL è configurato).
    /// La catena salta i backend non disponibili senza contarli tra gli errori.
    /// </summary>
    ValueTask<bool> DisponibileAsync(CancellationToken ct);

    /// <summary>
    /// Esegue la ricerca. Ritorna i risultati (al più <paramref name="limit"/>) ed eventuale errore;
    /// errore vuoto = successo. Non deve lanciare se non per cancellazione.
    /// </summary>
    Task<(List<RisultatoRicerca> Risultati, string Errore)> CercaAsync(string query, int limit, CancellationToken ct);
}
