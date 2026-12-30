namespace AntiCrm.Enrichment.LinkedIn;

/// <summary>
/// Scoperta dei referenti a basso consumo per «Trova referenti Light». Cerca solo persone nei Ruoli cercati
/// e si ferma appena ne ha abbastanza:
/// <list type="number">
/// <item>ricerca web ("X-ray", nessuna richiesta a LinkedIn): prima i termini delle categorie più importanti, poi i ruoli
/// di vertice;</item>
/// <item>una ricerca LinkedIn fra i dipendenti attuali con CEO, "Chief Executive Officer" e i termini delle categorie
/// più importanti: i candidati web sono utili, ma l'indice può essere obsoleto;</item>
/// <item>se non esce nessuno nei Ruoli cercati, una sola pagina della ricerca generica.</item>
/// </list>
/// Al massimo <see cref="RicercheMassime"/> ricerche LinkedIn, nessuna lettura di profilo: la verifica dei candidati spetta
/// a chi chiama, che sa quali persone sono già in anagrafica e quante verifiche può permettersi.
/// </summary>
public sealed class ReferentiLeggeri(People people, CompanyResolver resolver)
{
    /// <summary>Ricerche LinkedIn al massimo per azienda: la mirata e, se serve, una pagina della generica.</summary>
    public const int RicercheMassime = 2;

    /// <summary>Termini in OR nella ricerca web: i motori reggono più termini di LinkedIn, ma la qualità cala.</summary>
    public const int TerminiWebMassimi = 8;

    /// <summary>
    /// Un candidato con la priorità della sua categoria nell'ordine dei Ruoli cercati (1 = la più importante).
    /// <paramref name="RuoloDaVerificare"/> è vero quando la query mirata suggerisce un ruolo rilevante, ma l'headline
    /// mostra solo il marchio: prima dell'importazione il profilo deve fornire il ruolo effettivo.
    /// </summary>
    public sealed record Candidato(PersonEntry Persona, int Priorita, bool RuoloDaVerificare = false);

    /// <param name="CompanyName">Il nome dell'azienda su LinkedIn (vuoto se LinkedIn non lo dà).</param>
    /// <param name="Candidati">Le persone nuove nei Ruoli cercati, dalla più importante; a parità prima chi viene dalla ricerca LinkedIn. Nel limite resta sempre almeno un vertice, se trovato.</param>
    /// <param name="RicercheLinkedIn">Ricerche LinkedIn fatte (al massimo <see cref="RicercheMassime"/>).</param>
    /// <param name="QueryWeb">Ricerche web fatte.</param>
    /// <param name="Avvisi">Errori tollerati, da registrare.</param>
    /// <param name="SoloWeb">Vero se l'ID LinkedIn dell'azienda non si è potuto leggere: niente ricerche LinkedIn, solo il web.</param>
    /// <param name="MotivoSoloWeb">Perché l'ID non si è letto (vuoto se <paramref name="SoloWeb"/> è falso): finisce nell'anomalia del job.</param>
    public sealed record Esito(string CompanyName, List<Candidato> Candidati, int RicercheLinkedIn, int QueryWeb, List<string> Avvisi,
        bool SoloWeb = false, string MotivoSoloWeb = "");

    /// <param name="universalName">Lo slug della pagina LinkedIn aziendale.</param>
    /// <param name="ragioneSociale">La ragione sociale nel CRM: serve se LinkedIn non dà il nome dell'azienda.</param>
    /// <param name="massimo">Quanti candidati bastano per non fare altre ricerche.</param>
    /// <param name="ordine">Indici delle categorie nell'ordine dei Ruoli cercati (null = ordine di codice).</param>
    /// <param name="giaPresente">Vero per chi è già in anagrafica: non conta fra i candidati.</param>
    /// <param name="ricercaWeb">La ricerca web; null = solo LinkedIn.</param>
    public async Task<Esito> CercaAsync(string universalName, string ragioneSociale, int massimo, IReadOnlyList<int>? ordine,
        Func<PersonEntry, bool> giaPresente, RicercaWebProfili.Cerca? ricercaWeb, CancellationToken ct)
    {
        var avvisi = new List<string>();
        // L'ID serve solo alle ricerche LinkedIn: se la sua lettura fallisce (es. redirect non risolto) si cerca comunque sul
        // web, che non usa il cookie. Blocco, cookie rifiutato o revocato e pagina inesistente fermano invece l'azienda.
        string? companyId = null;
        var companyName = "";
        var motivoSoloWeb = "";
        try { (companyId, companyName) = await resolver.ResolveCompanyIdAsync(universalName, ct); }
        catch (LinkedInException ex) when (ex is not (LinkedInAuthException or LinkedInBlockedException or LinkedInNotFoundException))
        {
            avvisi.Add($"ID LinkedIn di {universalName} non letto, ricerca solo sul web: {ex.Message}");
            motivoSoloWeb = MotivoIdNonLetto(ex);
        }
        var nomeAzienda = companyName.Trim().Length > 0 ? companyName.Trim() : ragioneSociale;
        var posizione = People.OrdineCompleto(ordine).Select((categoria, i) => (categoria, i)).ToDictionary(x => x.categoria, x => x.i + 1);
        var trovate = new Dictionary<string, Candidato>(StringComparer.OrdinalIgnoreCase);
        var queryWeb = 0;
        var ricerche = 0;

        // Una persona entra se è nuova e ha un ruolo dei Ruoli cercati. Una query esplicita dei vertici può fornire una
        // categoria suggerita quando l'headline mostra solo il marchio; in quel caso il profilo dovrà confermare il ruolo.
        // Fra web e LinkedIn vince LinkedIn: è filtrata sull'azienda attuale.
        bool Aggiungi(PersonEntry p, int? categoriaSuggerita = null, string? ruoloSuggerito = null)
        {
            var categoria = People.CategoriaDi(p.Role);
            var ruoloDaVerificare = categoria is null;
            if (p.Name.Trim().Length == 0 || (categoria is null && categoriaSuggerita is null) || giaPresente(p)) return false;
            categoria ??= categoriaSuggerita;
            if (ruoloDaVerificare) p.RoleHint = ruoloSuggerito ?? People.CategorieRuoliDescrizioni[categoria!.Value].Esempi[0];
            var chiave = PersonFinder.ProfileIdDaUrl(p.LinkedInUrl) is { Length: > 0 } id ? id : p.LinkedInUrl;
            if (trovate.TryGetValue(chiave, out var gia) && !(gia.Persona.DalWeb && !p.DalWeb)) return false;
            trovate[chiave] = new Candidato(p, posizione[categoria!.Value], ruoloDaVerificare);
            return true;
        }

        bool HaCategoria(int categoria) => trovate.Values.Any(c =>
            People.CategoriaDi(c.Persona.Role) == categoria || People.CategoriaDi(c.Persona.RoleHint) == categoria);

        async Task<bool> CercaWebAsync(string query, int? categoriaSuggerita = null, string? ruoloSuggerito = null)
        {
            queryWeb++;
            IReadOnlyList<Web.RisultatoRicerca> risultati;
            try { risultati = await ricercaWeb!(query, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                // Un motore che non risponde non è un errore: si passa a LinkedIn.
                avvisi.Add($"Ricerca web dei referenti di {nomeAzienda} non riuscita, si usa LinkedIn: {ex.Message}");
                return false;
            }
            foreach (var p in RicercaWebProfili.Persone(risultati))
                if (RicercaWebProfili.CitaAziendaPerScoperta(p, nomeAzienda)
                    || RicercaWebProfili.CitaAziendaPerScoperta(p, ragioneSociale))
                {
                    if (categoriaSuggerita is not null) p.Persona.DaRicercaVertice = true;
                    Aggiungi(p.Persona, categoriaSuggerita, ruoloSuggerito);
                }
            return true;
        }

        if (ricercaWeb is not null && nomeAzienda.Trim().Length > 0)
        {
            var continua = await CercaWebAsync(RicercaWebProfili.QueryRuoli(nomeAzienda,
                People.TerminiInOrdine(ordine, TerminiWebMassimi)));
            // Anche con tre risultati commerciali si cerca il vertice se manca: le persone del web sono ancora da
            // verificare e non devono impedire di scoprire il CEO.
            if (continua && !HaCategoria(People.CategoriaVertice))
                await CercaWebAsync(RicercaWebProfili.QueryVertice(nomeAzienda), People.CategoriaVertice, "Chief Executive Officer");
        }

        // L'indice web può mostrare un ex dipendente: una ricerca LinkedIn mirata si esegue sempre, anche quando il web ha
        // già tre candidati espliciti. Resta una sola richiesta e la fonte corrente prevale sul risultato indicizzato.
        if (massimo > 0 && companyId is not null)
        {
            var keywords = string.Join(" OR ", People.TerminiConVerticeInOrdine(ordine, People.TerminiMassimiRicerca));
            var nuoveMirate = 0;
            try
            {
                ricerche++;
                foreach (var p in await people.CercaPaginaAsync(companyId, keywords, ct))
                {
                    var ruoloEsplicito = People.CategoriaDi(p.Role) is not null;
                    if (Aggiungi(p, People.CategoriaVertice, "Chief Executive Officer") && ruoloEsplicito) nuoveMirate++;
                }
            }
            // La mirata è un di più: un suo errore (non di blocco o autenticazione) lascia la pagina generica.
            catch (LinkedInException ex) when (ex is not (LinkedInAuthException or LinkedInBlockedException))
            {
                avvisi.Add($"Ricerca dei Ruoli cercati ({keywords}) non riuscita per {universalName}: {ex.Message}");
            }
            // La pagina generica solo se mancano proprio i Ruoli cercati: chi c'è già basta a scegliere il principale.
            if (nuoveMirate == 0 && !trovate.Values.Any(c => !c.RuoloDaVerificare))
            {
                ricerche++;
                foreach (var p in await people.CercaPaginaAsync(companyId, null, ct)) Aggiungi(p);
            }
        }

        var candidati = trovate.Values
            .OrderBy(c => c.Priorita)
            .ThenBy(c => c.RuoloDaVerificare ? 1 : 0)
            .ThenBy(c => c.Persona.DalWeb ? 1 : 0)
            .ThenBy(c => c.Persona.Name.ToLowerInvariant(), StringComparer.Ordinal)
            .ToList();
        var indiceVertice = candidati.FindIndex(c => People.CategoriaDi(c.Persona.Role) == People.CategoriaVertice
            || People.CategoriaDi(c.Persona.RoleHint) == People.CategoriaVertice);
        if (massimo > 0 && indiceVertice >= massimo)
        {
            // Il CEO può avere priorità configurata più bassa dei ruoli commerciali, ma la ricerca esplicita dei vertici
            // deve comunque conservarne uno entro il tetto dei contatti che verranno creati.
            var vertice = candidati[indiceVertice];
            candidati.RemoveAt(indiceVertice);
            candidati.Insert(Math.Min(massimo - 1, candidati.Count), vertice);
        }
        return new Esito(companyName, candidati, ricerche, queryWeb, avvisi, companyId is null, motivoSoloWeb);
    }

    /// <summary>
    /// Il motivo, in parole, per cui l'ID della pagina aziendale non si è letto. Un redirect che non si risolve sulla stessa
    /// richiesta non dipende dall'azienda: con la pagina LinkedIn giusta è quasi sempre il cookie li_at scaduto o a metà
    /// (la sessione legge le pagine ma non l'API) o un limite dell'account.
    /// </summary>
    internal static string MotivoIdNonLetto(LinkedInException ex) =>
        ex.Message.Contains("redirect non risolto", StringComparison.Ordinal)
            ? "LinkedIn ha rimandato in ciclo la richiesta dell'ID (HTTP 302): non dipende dall'azienda, ma dal cookie li_at scaduto o a metà o da un limite dell'account. Rinnova il cookie e prova con Impostazioni › Diagnostica"
            : $"LinkedIn non ha dato l'ID della pagina aziendale: {ex.Message}";
}
