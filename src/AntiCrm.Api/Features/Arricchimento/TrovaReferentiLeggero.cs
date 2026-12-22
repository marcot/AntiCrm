using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Entita;
using AntiCrm.Enrichment.LinkedIn;
using AntiCrm.Enrichment.Web;

namespace AntiCrm.Api.Features.Arricchimento;

/// <summary>
/// azienda.trova-referenti-leggero: come «Trova referenti», ma cerca solo fino a <see cref="ReferentiMassimi"/>
/// persone nei Ruoli cercati e spende pochissime richieste del cookie. Prima la ricerca web, poi al massimo due ricerche
/// LinkedIn (<see cref="ReferentiLeggeri"/>); legge il profilo solo dei candidati che importerebbe e non lo dice già
/// l'headline, fino a <see cref="LettureProfiloMassime"/>. Non controlla i cambi di posizione dei referenti già presenti:
/// lo fanno «Traccia cambi di impiego» e «Verifica impiego». Dichiara il costo massimo (<see cref="ICostoLinkedIn"/>), così il
/// worker lo avvia solo se entra nel tetto orario dell'account.
/// </summary>
public sealed class TrovaReferentiLeggero(LinkedInServizio li, WebSearch search) : IArricchimento, ICostoLinkedIn
{
    public const string TipoJob = "azienda.trova-referenti-leggero";

    /// <summary>Persone importate al massimo per azienda.</summary>
    public const int ReferentiMassimi = 3;

    /// <summary>Profili letti al massimo per azienda per verificare l'impiego.</summary>
    public const int LettureProfiloMassime = 3;

    public string Tipo => TipoJob;
    public EntitaTipo Entita => EntitaTipo.Azienda;
    public string Nome => "Trova referenti Light";
    public string Descrizione => "Cerca fino a 3 persone nei Ruoli cercati con poche richieste a LinkedIn: prima la ricerca web, poi una ricerca LinkedIn mirata. Le importa come contatti; il primo diventa principale se l'azienda non ne ha uno. Rispetta il tetto orario dell'account e riprende da solo.";
    public string Risorsa => Risorse.LinkedIn;
    public double SecondiStimati => 25;
    public int RicercheMassime => ReferentiLeggeri.RicercheMassime;

    /// <summary>Ogni lettura può costare due richieste di profilo: l'API Voyager e, se non risponde, la pagina HTML.</summary>
    public int ProfiliMassimi => LettureProfiloMassime * 2;

    public Task<string?> NonDisponibileAsync(IServiceProvider sp, CancellationToken ct) => LinkedInServizio.CookieMancanteAsync(sp, ct);

    public async Task<EsitoArricchimento> EseguiAsync(ContestoItem ctx, CancellationToken ct)
    {
        var a = await AiutiAzienda.AziendaAsync(ctx, ctx.EntitaId, ct);
        var slug = CompanyResolver.ExtractUniversalName(a.LinkedInAzienda);
        if (slug.Length == 0) return EsitoArricchimento.Saltato("Pagina LinkedIn aziendale non nota: usa prima \"Trova pagina LinkedIn\"", EsitiItem.PrerequisitoMancante);

        var s = await li.StrumentiAsync(ctx, ct);
        var esistenti = await ReferentiEsistenti.LeggiAsync(ctx.Db, a.Id, ct);
        var ordine = await ImpostazioniArricchimento.OrdineRuoliAsync(ctx.Db, ct);
        var r = await LinkedInServizio.EseguiAsync(() => new ReferentiLeggeri(s.People, s.Resolver)
            .CercaAsync(slug, a.RagioneSociale, ReferentiMassimi, ordine, esistenti.Presente, RicercaWebProfili.Da(search), ct));

        var erroriInterni = new List<string>(r.Avvisi);
        var entita = ctx.Services.GetRequiredService<EntitaService>();
        var righe = new List<object>();
        var creati = new List<Contatto>();
        var esclusi = new List<string>();
        var scartati = new List<string>();
        var letture = 0;
        var nonVerificate = 0;
        foreach (var candidato in r.Candidati)
        {
            var (p, priorita, ruoloDaVerificare) = candidato;
            if (creati.Count >= ReferentiMassimi) break;
            // Dalla ricerca LinkedIn con l'azienda nell'headline: impiego confermato senza leggere il profilo.
            // Un ruolo suggerito dalla query deve invece essere letto: l'headline da sola non dice quale sia la carica.
            var confermata = !ruoloDaVerificare && (TrovaReferenti.ImpiegoDallHeadline(p, a.RagioneSociale)
                || r.CompanyName.Length > 0 && TrovaReferenti.ImpiegoDallHeadline(p, r.CompanyName));
            string? esclusa = null;
            if (!confermata)
            {
                if (letture >= LettureProfiloMassime)
                {
                    // Tetto di letture raggiunto: la persona resta fuori, senza spendere altre richieste.
                    nonVerificate++;
                    righe.Add(Riga(p, priorita, false, "non verificata: tetto di letture del profilo raggiunto"));
                    continue;
                }
                letture++;
                esclusa = await VerificaAsync(s, p, a, ruoloDaVerificare, erroriInterni, ct);
            }
            if (esclusa is not null)
            {
                esclusi.Add($"{p.Name} ({esclusa})");
                righe.Add(Riga(p, priorita, false, esclusa));
                continue;
            }
            var (c, scartato) = await esistenti.CreaAsync(ctx, entita, a.Id, p, ct);
            righe.Add(Riga(p, priorita, c is not null, scartato));
            if (c is null) scartati.Add(scartato!);
            else creati.Add(c);
        }
        await ctx.Db.SaveChangesAsync(ct);

        // Principale: regola condivisa con «Trova referenti» e il job Reportaziende (vedi PrincipaleAzienda).
        var principale = await PrincipaleAzienda.RegolaAsync(ctx, a.Id, ct);
        var consumi = $"{r.RicercheLinkedIn} ricerche LinkedIn, {letture} profili letti, {r.QueryWeb} ricerche web";
        var esito = new EsitoArricchimento
        {
            // Senza l'ID LinkedIn la ricerca è stata solo sul web: «non trovato» e «già aggiornato» non sarebbero veri, perché
            // la fonte più affidabile non è stata interrogata. L'esito lo dice e l'azienda si può riprovare.
            Codice = creati.Count == 0 && principale.Promosso is null && principale.Sostituzione is null && r.SoloWeb
                ? EsitiItem.RicercaNonDisponibile
                : r.Candidati.Count == 0 ? EsitiItem.NonTrovato
                : creati.Count > 0 || principale.Promosso is not null || principale.Sostituzione is not null ? EsitiItem.Elaborato
                : EsitiItem.GiaAggiornato,
            Riepilogo = $"{r.Candidati.Count} candidati nei Ruoli cercati: {creati.Count} nuovi contatti"
                + (esclusi.Count > 0 ? $", {esclusi.Count} esclusi" : "")
                + (nonVerificate > 0 ? $", {nonVerificate} non verificati" : "")
                + (principale.Promosso is not null ? $"; principale: {principale.Promosso}"
                    : principale.Sostituzione is not null ? $"; proposto come principale: {principale.Proposto}" : "")
                + $" ({consumi})",
            Grezzo = new { Consumi = new { r.RicercheLinkedIn, ProfiliLetti = letture, r.QueryWeb }, Persone = righe },
        };
        if (principale.Sostituzione is not null) esito.Proposte.Add(principale.Sostituzione);
        esito.ErroriInterni.AddRange(erroriInterni);
        if (r.Candidati.Count == 0)
            esito.Anomalia = r.SoloWeb
                ? $"Nessuna persona nei Ruoli cercati trovata sul web; la ricerca LinkedIn non è stata fatta. {r.MotivoSoloWeb}"
                : "Nessuna persona nei Ruoli cercati trovata sul web o su LinkedIn";
        else if (scartati.Count > 0) esito.Anomalia = $"{scartati.Count} persone non importate: {string.Join(", ", scartati.Take(5))}";
        else if (creati.Count == 0 && esclusi.Count > 0) esito.Anomalia = $"Nessun candidato confermato: {string.Join(", ", esclusi.Take(5))}";
        // La causa della ricerca solo web non deve sparire quando i candidati ci sono: è ciò che spiega esclusi e non verificati.
        if (r.SoloWeb && r.Candidati.Count > 0 && r.MotivoSoloWeb.Length > 0)
            esito.Anomalia = $"{esito.Anomalia ?? "Ricerca solo sul web."} La ricerca LinkedIn non è stata fatta: {r.MotivoSoloWeb}";
        return esito;
    }

    /// <summary>
    /// Legge il profilo e restituisce il motivo dell'esclusione, o null se la persona si importa. Esclusa se lavora altrove;
    /// dal web anche se l'impiego non è confermato. Per chi arriva dalla ricerca LinkedIn, già filtrata
    /// sull'azienda attuale, nel dubbio si importa, salvo i candidati il cui ruolo era solo suggerito dalla query: per loro
    /// il profilo deve confermare un Ruolo cercato. Un blocco o un cookie rifiutato fermano l'elemento: il job va in pausa e
    /// lo riprende, e le risposte già lette restano in cache.
    /// </summary>
    private static async Task<string?> VerificaAsync(LinkedInServizio.Strumenti s, PersonEntry p, Azienda a, bool ruoloDaVerificare,
        List<string> erroriInterni, CancellationToken ct)
    {
        try
        {
            var prof = await LinkedInServizio.EseguiAsync(() => s.Persone.FetchProfileAsync(p.LinkedInUrl, ct, erroriInterni));
            var categoriaPreferita = People.CategoriaDi(p.Role) ?? People.CategoriaDi(p.RoleHint);
            var v = PersonFinder.CheckEmployment(prof, a.RagioneSociale, a.LinkedInAzienda, categoriaPreferita);
            if (v.Stato == StatiImpiego.Cambiato) return $"risulta presso {v.AziendaDichiarata ?? v.Motivo}";
            if (v.Stato == StatiImpiego.Confermato && v.Esperienza?.Ruolo is { Length: > 0 } ruolo)
            {
                // La posizione nell'azienda prevale sull'headline della scheda di ricerca. È qui che un profilo con
                // headline «Quadrata» diventa correttamente «Interim Chief Executive Officer».
                p.Role = ruolo.Trim();
                p.RoleHint = null;
            }
            if (v.Stato != StatiImpiego.Confermato && p.DalWeb) return $"trovata con la ricerca web, impiego incerto: {v.Motivo}";
            if (People.CategoriaDi(p.Role) is null)
                return ruoloDaVerificare
                    ? "il profilo non conferma il ruolo suggerito dalla ricerca mirata"
                    : "il ruolo attuale del profilo non è fra i Ruoli cercati";
            return null;
        }
        catch (ArricchimentoException ex) when (ex.Tipo != TipoErrore.BloccoRisorsa)
        {
            if (p.DalWeb || ruoloDaVerificare) return $"profilo non leggibile: {ex.Message}";
            erroriInterni.Add($"Profilo {p.LinkedInUrl} non leggibile, importato senza verifica: {ex.Message}");
            return null;
        }
    }

    private static object Riga(PersonEntry p, int priorita, bool importata, string? nota) =>
        new { p.Name, p.Role, p.LinkedInUrl, Categoria = RuoliCercati.Di(p.Role), Priorita = priorita, Importata = importata, p.DalWeb, Nota = nota };
}
