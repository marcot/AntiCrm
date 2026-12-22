using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using AntiCrm.Enrichment.Text;

namespace AntiCrm.Enrichment.LinkedIn;

public sealed record CandidatoPersona(PersonEntry Persona, int Punteggio, List<string> Motivi);

public sealed record Esperienza(string Azienda, string? AziendaLinkedInUrl, string? Ruolo, string? Inizio, string? Fine, bool Attuale, string? Localita);

public sealed record ProfiloLinkedIn(string Url, string? ProfileId, string Nome, string? Headline, string? Localita, List<Esperienza> Esperienze)
{
    /// <summary>
    /// La prima esperienza in corso. Una persona (specie un dirigente) può avere più incarichi in corso: per sapere se
    /// lavora in una certa azienda usare <see cref="PersonFinder.CheckEmployment"/>, che li valuta tutti.
    /// </summary>
    public Esperienza? Attuale => Esperienze.FirstOrDefault(e => e.Attuale);
    public IEnumerable<Esperienza> Attuali => Esperienze.Where(e => e.Attuale);
}

/// <param name="Esperienza">L'incarico in corso su cui si basa l'esito (quello nell'azienda, se confermato).</param>
public sealed record VerificaImpiego(string Stato, string? AziendaDichiarata, string Motivo, int Confidenza, Esperienza? Esperienza = null);

/// <summary>
/// Capacità nuove rispetto a enrich.py: ricerca di una persona per nome e azienda,
/// lettura del profilo (JSON-LD della pagina pubblica, og:title, meta description) e verifica dell'impiego.
/// </summary>
public sealed partial class PersonFinder(LinkedInSession session, CompanyResolver resolver)
{
    public static string NormalizzaPersona(string? nome) =>
        Regex.Replace(TextUtil.SenzaCombinanti((nome ?? "").Normalize(System.Text.NormalizationForm.FormKD)).ToLowerInvariant(), "[^a-z0-9]+", " ").Trim();

    /// <summary>Punteggio 0–100 di un candidato: somiglianza del nome (60%) + prova dell'azienda (40%).</summary>
    public static CandidatoPersona Valuta(PersonEntry p, string nome, string ragioneSociale, bool filtratoPerAzienda)
    {
        var motivi = new List<string>();
        var sim = TextUtil.NameSimilarity(NormalizzaPersona(nome), NormalizzaPersona(p.Name));
        motivi.Add($"nome {sim.ToString("0.00", CultureInfo.InvariantCulture)}");
        double azienda = 0;
        var core = TextUtil.NormalizeCompanyName(ragioneSociale);
        if (filtratoPerAzienda)
        {
            azienda = 1;
            motivi.Add("dipendente attuale secondo LinkedIn");
        }
        else if (core.Length >= 3 && TextUtil.NormalizeCompanyName(p.Role).Contains(core))
        {
            azienda = 0.7;
            motivi.Add("l'azienda compare nell'headline");
        }
        var punteggio = (int)Math.Round(100 * (0.6 * sim + 0.4 * azienda));
        return new CandidatoPersona(p, Math.Clamp(punteggio, 0, 100), motivi);
    }

    /// <summary>Punteggio da cui un candidato basta e non serve un'altra ricerca.</summary>
    public const int PunteggioSufficiente = 85;

    /// <summary>
    /// Cerca una persona. Con <paramref name="ricercaWeb"/> prova prima i motori di ricerca, che non usano il
    /// cookie: se ne esce un candidato sufficiente, LinkedIn non viene interrogato. Poi cerca tra i dipendenti attuali
    /// della pagina aziendale (se nota), quindi con nome + azienda come parole chiave. Restituisce i candidati ordinati
    /// per punteggio.
    /// </summary>
    public async Task<List<CandidatoPersona>> SearchPersonAsync(string nome, string ragioneSociale, string? linkedInAzienda, CancellationToken ct,
        RicercaWebProfili.Cerca? ricercaWeb = null)
    {
        var risultati = new List<CandidatoPersona>();
        if (ricercaWeb is not null)
        {
            foreach (var query in RicercaWebProfili.QueryPersona(nome, ragioneSociale))
            {
                IReadOnlyList<Web.RisultatoRicerca> trovati;
                // Un motore che non risponde non è un errore della ricerca: si passa a LinkedIn.
                try { trovati = await ricercaWeb(query, ct); }
                catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested) { break; }
                foreach (var c in RicercaWebProfili.Candidati(trovati, nome, ragioneSociale))
                    if (!risultati.Any(r => r.Persona.LinkedInUrl == c.Persona.LinkedInUrl)) risultati.Add(c);
                if (risultati.Any(r => r.Punteggio >= PunteggioSufficiente)) return risultati.OrderByDescending(r => r.Punteggio).ToList();
            }
        }
        var slug = CompanyResolver.ExtractUniversalName(linkedInAzienda);
        if (slug.Length > 0)
        {
            try
            {
                var (id, _) = await resolver.ResolveCompanyIdAsync(slug, ct);
                using var data = await session.GetJsonAsync(People.PeopleSearchUrl(id, 0, nome), ct);
                // Un dipendente attuale secondo LinkedIn prevale sullo stesso profilo trovato sul web.
                foreach (var c in People.ParsePeopleSearch(data.RootElement).Select(p => Valuta(p, nome, ragioneSociale, true)))
                {
                    risultati.RemoveAll(r => r.Persona.LinkedInUrl == c.Persona.LinkedInUrl);
                    risultati.Add(c);
                }
            }
            catch (LinkedInException ex) when (ex is not (LinkedInAuthException or LinkedInBlockedException)) { }
        }
        if (!risultati.Any(r => r.Punteggio >= PunteggioSufficiente))
        {
            var core = TextUtil.NormalizeCompanyName(ragioneSociale);
            using var data = await session.GetJsonAsync(People.PeopleSearchUrl(null, 0, $"{nome} {core}".Trim()), ct);
            foreach (var p in People.ParsePeopleSearch(data.RootElement))
                if (!risultati.Any(r => r.Persona.LinkedInUrl == p.LinkedInUrl))
                    risultati.Add(Valuta(p, nome, ragioneSociale, false));
        }
        return risultati.OrderByDescending(r => r.Punteggio).ToList();
    }

    public static string? ProfileIdDaUrl(string? url)
    {
        var m = ProfileSlugRegex().Match(url ?? "");
        return m.Success ? Uri.UnescapeDataString(m.Groups[1].Value).ToLowerInvariant() : null;
    }

    public static string NormalizzaUrlProfilo(string url)
    {
        var id = ProfileIdDaUrl(url);
        return id is null ? url : $"{LinkedInSession.Base}/in/{Uri.EscapeDataString(id)}/";
    }

    private static bool Oscurato(string? s) => string.IsNullOrWhiteSpace(s) || s.Trim().All(c => c is '*' or ' ');

    /// <summary>Legge un profilo dall'HTML: JSON-LD Person (worksFor = esperienze, la prima è l'attuale), og:title, description.</summary>
    public static ProfiloLinkedIn ParseProfile(string html, string url)
    {
        var (nome, headline) = People.ParseProfileHeadline(html);
        string? localita = null;
        var esperienze = new List<Esperienza>();

        foreach (Match m in LdJsonRegex().Matches(html))
        {
            JsonDocument doc;
            try { doc = JsonDocument.Parse(m.Groups[1].Value); }
            catch (JsonException) { continue; }
            using (doc)
            {
                var root = doc.RootElement;
                var nodi = root.TryGetProperty("@graph", out var g) && g.ValueKind == JsonValueKind.Array ? g.EnumerateArray().ToList() : [root];
                foreach (var n in nodi)
                {
                    if (!n.TryGetProperty("@type", out var t) || t.GetString() != "Person") continue;
                    if (n.TryGetProperty("name", out var nn) && nn.ValueKind == JsonValueKind.String && nome.Length == 0) nome = nn.GetString() ?? "";
                    if (n.TryGetProperty("address", out var a) && a.ValueKind == JsonValueKind.Object && a.TryGetProperty("addressLocality", out var loc))
                        localita = loc.GetString();
                    if (n.TryGetProperty("worksFor", out var wf) && wf.ValueKind == JsonValueKind.Array)
                    {
                        var primo = true;
                        foreach (var o in wf.EnumerateArray())
                        {
                            var az = o.TryGetProperty("name", out var an) ? an.GetString() : null;
                            if (Oscurato(az)) { primo = false; continue; }
                            var member = o.TryGetProperty("member", out var mb) && mb.ValueKind == JsonValueKind.Object ? mb : default;
                            string? Data(string k) => member.ValueKind == JsonValueKind.Object && member.TryGetProperty(k, out var d)
                                ? d.ValueKind == JsonValueKind.Number ? d.GetRawText() : d.GetString() : null;
                            var fine = Data("endDate");
                            esperienze.Add(new Esperienza(az!.Trim(),
                                o.TryGetProperty("url", out var u) ? u.GetString() : null,
                                member.ValueKind == JsonValueKind.Object && member.TryGetProperty("roleName", out var rn) && !Oscurato(rn.GetString()) ? rn.GetString() : null,
                                Data("startDate"), fine, primo && fine is null,
                                o.TryGetProperty("location", out var l) && l.ValueKind == JsonValueKind.String ? l.GetString() : null));
                            primo = false;
                        }
                    }
                }
            }
        }

        // La description pubblica riassume esperienza attuale e località ("Esperienza: X · Località: Y").
        var desc = DescriptionRegex().Match(html);
        if (desc.Success)
        {
            var text = TextUtil.Unescape(desc.Groups[1].Value);
            var esp = Regex.Match(text, @"(?:Esperienza|Experience)\s*:\s*([^·]+)");
            if (esp.Success && esperienze.Count == 0)
                esperienze.Add(new Esperienza(esp.Groups[1].Value.Trim(), null, null, null, null, true, null));
            var loc = Regex.Match(text, @"(?:Località|Location)\s*:\s*([^·]+)");
            if (loc.Success && localita is null) localita = loc.Groups[1].Value.Trim();
        }
        return new ProfiloLinkedIn(NormalizzaUrlProfilo(url), ProfileIdDaUrl(url), nome, headline.Length > 0 ? headline : null, localita, esperienze);
    }

    public static string ProfiloVoyagerUrl(string profileId) =>
        $"{LinkedInSession.Base}/voyager/api/identity/dash/profiles?q=memberIdentity&memberIdentity={Uri.EscapeDataString(profileId)}"
        + "&decorationId=com.linkedin.voyager.dash.deco.identity.profile.FullProfileWithEntities-93";

    /// <summary>
    /// Legge il profilo. Con il cookie di sessione la pagina HTML del profilo è l'applicazione web, senza JSON-LD né
    /// og:title: le esperienze si leggono dall'API Voyager (posizioni con azienda e date). La pagina HTML resta il
    /// ripiego quando Voyager non risponde o non restituisce il profilo; l'errore di Voyager finisce in <paramref name="avvisi"/>.
    /// </summary>
    public async Task<ProfiloLinkedIn> FetchProfileAsync(string url, CancellationToken ct, List<string>? avvisi = null)
    {
        if (ProfileIdDaUrl(url) is { Length: > 0 } id)
        {
            try
            {
                using var doc = await session.GetJsonAsync(ProfiloVoyagerUrl(id), ct);
                if (ParseProfileVoyager(doc.RootElement, url) is { } profilo) return profilo;
                avvisi?.Add($"Profilo {id}: l'API Voyager non ha restituito il profilo, si legge la pagina HTML");
            }
            catch (LinkedInException ex) when (ex is not (LinkedInAuthException or LinkedInBlockedException))
            {
                avvisi?.Add($"Profilo {id}: lettura dall'API Voyager non riuscita, si legge la pagina HTML ({ex.Message})");
            }
        }
        var html = await session.GetHtmlAsync(NormalizzaUrlProfilo(url), ct: ct);
        return ParseProfile(html, url);
    }

    /// <summary>
    /// Profilo dalla risposta Voyager identity/dash/profiles (FullProfileWithEntities): nome e headline dall'entità Profile,
    /// esperienze dalle Position. Un incarico senza data di fine è in corso: possono esserlo più incarichi insieme.
    /// Le esperienze in corso vengono prima, poi le altre; a parità, dalla più recente. Null se il profilo manca.
    /// </summary>
    public static ProfiloLinkedIn? ParseProfileVoyager(JsonElement root, string url)
    {
        if (!root.TryGetProperty("included", out var inc) || inc.ValueKind != JsonValueKind.Array) return null;
        static string? S(JsonElement o, string k) => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        static string Tipo(JsonElement o) => S(o, "$type") ?? "";
        var id = ProfileIdDaUrl(url);
        var entita = inc.EnumerateArray().ToList();
        var profili = entita.Where(e => Tipo(e).EndsWith(".identity.profile.Profile", StringComparison.Ordinal)).ToList();
        var profilo = profili.FirstOrDefault(p => string.Equals(S(p, "publicIdentifier"), id, StringComparison.OrdinalIgnoreCase));
        if (profilo.ValueKind != JsonValueKind.Object) profilo = profili.FirstOrDefault();
        if (profilo.ValueKind != JsonValueKind.Object) return null;
        var aziende = entita.Where(e => Tipo(e).EndsWith(".organization.Company", StringComparison.Ordinal) && S(e, "entityUrn") is not null)
            .GroupBy(e => S(e, "entityUrn")!).ToDictionary(g => g.Key, g => g.First());
        var luoghi = entita.Where(e => Tipo(e).EndsWith(".common.Geo", StringComparison.Ordinal) && S(e, "entityUrn") is not null)
            .GroupBy(e => S(e, "entityUrn")!).ToDictionary(g => g.Key, g => S(g.First(), "defaultLocalizedName"));

        static string? Data(JsonElement range, string k)
        {
            if (range.ValueKind != JsonValueKind.Object || !range.TryGetProperty(k, out var d) || d.ValueKind != JsonValueKind.Object) return null;
            if (!d.TryGetProperty("year", out var y) || y.ValueKind != JsonValueKind.Number) return null;
            return d.TryGetProperty("month", out var m) && m.ValueKind == JsonValueKind.Number
                ? $"{y.GetInt32():0000}-{m.GetInt32():00}" : $"{y.GetInt32():0000}";
        }

        var esperienze = new List<Esperienza>();
        foreach (var p in entita.Where(e => Tipo(e).EndsWith(".identity.profile.Position", StringComparison.Ordinal)))
        {
            var urn = S(p, "companyUrn");
            var azienda = urn is not null && aziende.TryGetValue(urn, out var c) ? c : default;
            var nomeAzienda = S(p, "companyName") ?? S(azienda, "name");
            if (string.IsNullOrWhiteSpace(nomeAzienda)) continue;
            // Lo slug (universalName) è quello che si confronta con la pagina LinkedIn dell'Azienda nel CRM: senza, niente URL
            // (un URL con l'id numerico non sarebbe confrontabile e farebbe sembrare l'azienda diversa).
            var slug = S(azienda, "universalName");
            var urlAzienda = slug is { Length: > 0 } ? $"{LinkedInSession.Base}/company/{slug}/" : null;
            var range = p.TryGetProperty("dateRange", out var r) ? r : default;
            var fine = Data(range, "end");
            esperienze.Add(new Esperienza(nomeAzienda.Trim(), urlAzienda, S(p, "title")?.Trim(), Data(range, "start"), fine, fine is null,
                S(p, "locationName")));
        }
        esperienze = esperienze.OrderByDescending(e => e.Attuale).ThenByDescending(e => e.Inizio, StringComparer.Ordinal).ToList();

        var nome = $"{S(profilo, "firstName")} {S(profilo, "lastName")}".Trim();
        var geo = profilo.TryGetProperty("geoLocation", out var g) ? S(g, "*geo") : null;
        var localita = S(profilo, "locationName") is { Length: > 0 } l ? l : geo is not null ? luoghi.GetValueOrDefault(geo) : null;
        return new ProfiloLinkedIn(NormalizzaUrlProfilo(url), id, nome, S(profilo, "headline") is { Length: > 0 } h ? h : null, localita, esperienze);
    }

    /// <summary>
    /// Confronta gli incarichi in corso con l'Azienda del CRM. Una persona può averne più di uno (un CEO che siede anche nel
    /// board del gruppo): basta che uno sia nell'Azienda per confermare l'impiego. Per ogni incarico: stesso slug della pagina
    /// LinkedIn aziendale → Confermato; nome molto simile → Confermato; azienda diversa → Cambiato; altrimenti Incerto.
    /// Esito complessivo: Confermato se un incarico lo è; Incerto se uno è incerto; Cambiato solo se lo sono tutti.
    /// </summary>
    public static VerificaImpiego CheckEmployment(ProfiloLinkedIn profilo, string ragioneSociale, string? linkedInAzienda,
        int? categoriaPreferita = null)
    {
        var attuali = profilo.Attuali.ToList();
        if (attuali.Count == 0) return new VerificaImpiego("Incerto", null, "Il profilo non mostra un'esperienza attuale", 30);
        var esiti = attuali.Select(e => VerificaIncarico(e, ragioneSociale, linkedInAzienda)).ToList();
        // Se la ricerca ha indicato una categoria, il relativo incarico prevale sugli altri incarichi confermati nella
        // stessa azienda anche quando questi hanno una prova d'identità leggermente più forte. Caso reale: «Interim Chief
        // Executive Officer» presso il marchio breve e «System Integrator» collegato alla pagina aziendale ufficiale.
        if (esiti.Where(v => v.Stato == "Confermato")
                .OrderBy(v => categoriaPreferita is not null && People.CategoriaDi(v.Esperienza?.Ruolo) == categoriaPreferita ? 0 : 1)
                .ThenByDescending(v => v.Confidenza)
                .FirstOrDefault() is { } confermato)
            return confermato;
        if (esiti.FirstOrDefault(v => v.Stato == "Incerto") is { } incerto) return incerto;
        if (esiti.Count == 1) return esiti[0];
        var altre = string.Join(", ", esiti.Select(v => v.AziendaDichiarata).Distinct());
        return new VerificaImpiego("Cambiato", esiti[0].AziendaDichiarata, $"Tutti gli incarichi in corso sono presso altre aziende ({altre})",
            esiti.Min(v => v.Confidenza), esiti[0].Esperienza);
    }

    private static VerificaImpiego VerificaIncarico(Esperienza e, string ragioneSociale, string? linkedInAzienda)
    {
        var slugAzienda = CompanyResolver.ExtractUniversalName(linkedInAzienda);
        var slugProfilo = CompanyResolver.ExtractUniversalName(e.AziendaLinkedInUrl);
        if (slugAzienda.Length > 0 && slugProfilo.Length > 0)
            return slugAzienda.Equals(slugProfilo, StringComparison.OrdinalIgnoreCase)
                ? new VerificaImpiego("Confermato", e.Azienda, "Stessa pagina LinkedIn aziendale", 95, e)
                : new VerificaImpiego("Cambiato", e.Azienda, $"L'esperienza attuale è presso un'altra pagina aziendale ({slugProfilo})", 85, e);
        // Alcuni fondatori hanno una posizione senza pagina aziendale con il solo marchio (es. «Quadrata»), mentre una
        // seconda posizione è collegata a «Quadrata Service Group». Lo slug della pagina è un alias forte, ma vale solo
        // quando l'esperienza non dichiara già una pagina diversa.
        var aliasPagina = TextUtil.NormalizeCompanyName(slugAzienda.Replace('-', ' '));
        var nomeEsperienza = TextUtil.NormalizeCompanyName(e.Azienda);
        if (slugProfilo.Length == 0 && aliasPagina.Length >= 3 && nomeEsperienza == aliasPagina)
            return new VerificaImpiego("Confermato", e.Azienda, "Il nome dell'esperienza coincide con il marchio della pagina LinkedIn", 90, e);
        var sim = TextUtil.NameSimilarity(TextUtil.NormalizeCompanyName(ragioneSociale), nomeEsperienza);
        if (sim >= 0.8) return new VerificaImpiego("Confermato", e.Azienda, $"Nome dell'azienda corrispondente ({sim:0.00})", (int)(70 + 25 * sim), e);
        if (sim < 0.45) return new VerificaImpiego("Cambiato", e.Azienda, $"L'esperienza attuale è presso {e.Azienda}", (int)(85 - 40 * sim), e);
        return new VerificaImpiego("Incerto", e.Azienda, $"Nome dell'azienda solo in parte simile ({sim:0.00})", 50, e);
    }

    [GeneratedRegex(@"linkedin\.com/in/([^/?#""]+)", RegexOptions.IgnoreCase)] private static partial Regex ProfileSlugRegex();
    [GeneratedRegex(@"<script type=""application/ld\+json"">\s*(.*?)\s*</script>", RegexOptions.Singleline)] private static partial Regex LdJsonRegex();
    [GeneratedRegex(@"<meta (?:property=""og:description""|name=""description"") content=""([^""]*)""")] private static partial Regex DescriptionRegex();
}
