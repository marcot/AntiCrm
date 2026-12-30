using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Portabilita;
using AntiCrm.Api.Features.Query;
using AntiCrm.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Dashboard;

public sealed record MisuraSpec(string? Colonna, string Funzione);

/// <summary>Ordinamento dei gruppi per uno dei campi di raggruppamento del componente: <c>asc</c> o <c>desc</c>.</summary>
public sealed record OrdinamentoSpec(string Campo, string Direzione = "asc");

/// <summary>
/// Un componente di Dashboard: su quale entità (Azienda, Contatto o un oggetto custom), con quale filtro, raggruppato
/// per fino a 3 campi (GROUP BY) e con 1–3 misure. Senza raggruppamenti il componente mostra KPI aggregati complessivi.
/// </summary>
public sealed record ComponenteSpec
{
    /// <summary>Identificativo stabile del componente (assegnato al salvataggio): serve a sceglierlo da solo per la home.</summary>
    public string? Id { get; init; }
    public string? Titolo { get; init; }
    /// <summary>Azienda, Contatto oppure Oggetto (allora vale <see cref="OggettoId"/>).</summary>
    public string Entita { get; init; } = "Azienda";
    public int? OggettoId { get; init; }
    public EntityQuery Filtro { get; init; } = new();
    /// <summary>Campi di raggruppamento (GROUP BY), da 0 a 3. Senza raggruppamenti il componente mostra i valori complessivi.</summary>
    public List<string> Dimensioni { get; init; } = [];
    /// <summary>Raggruppamento singolo delle prime versioni: accettato in ingresso, sempre normalizzato in <see cref="Dimensioni"/>.</summary>
    public string? Dimensione { get; init; }
    public List<MisuraSpec> Misure { get; init; } = [];
    /// <summary>
    /// Facoltativo: ordina i gruppi per uno dei campi di <see cref="Dimensioni"/>. Senza, i gruppi vanno per prima misura
    /// decrescente (i più rilevanti in testa).
    /// </summary>
    public OrdinamentoSpec? Ordinamento { get; init; }
    /// <summary>
    /// Componente predefinito (kpi, qualifiche, attivita, import, recenti): mostra dati che non sono aggregazioni (proposte, attività,
    /// import…) e non ha entità, raggruppamenti né misure. Sono quelli della Home di sistema.
    /// </summary>
    public string? Widget { get; init; }
    /// <summary>Solo per il componente «testo»: contenuto in Markdown (titoli, grassetto, corsivo, elenchi, link), mai HTML.</summary>
    public string? Testo { get; init; }
    /// <summary>Solo per il componente «testo»: mostrato direttamente sulla pagina, senza il riquadro (es. il titolo della Dashboard).</summary>
    public bool SenzaRiquadro { get; init; }
    /// <summary>Resa: griglia, barre, linee o torta (i grafici richiedono misure numeriche, sempre vere per le aggregazioni).</summary>
    public string Viz { get; init; } = "griglia";
}

/// <summary>Righe di componenti: al massimo <see cref="DashboardService.MaxPerRiga"/> per riga.</summary>
public sealed record DefinizioneDashboard
{
    public List<List<ComponenteSpec>> Righe { get; init; } = [];
}

public sealed record DatoComponente(ComponenteSpec Componente, AggregazioneResult? Risultato, string? Errore);

public sealed record SalvaDashboardRequest(string Nome, bool Condivisa, DefinizioneDashboard Definizione);

/// <summary>Una dashboard come la vede l'utente: salvata dall'utente oppure la Home di sistema (Id 0, sola lettura).</summary>
public sealed record VistaDashboard(int Id, string Nome, bool Condivisa, string? OwnerId, DateTime? UpdatedAt, bool Sistema, DefinizioneDashboard Definizione);

public sealed record HomeRequest(int? DashboardId, string? ComponenteId);

/// <summary>Esegue le aggregazioni dei componenti riusando catalogo, filtri e SQL parametrizzato del motore di query.</summary>
public sealed class DashboardService(QueryService qs, AppDbContext db)
{
    public const int MaxPerRiga = 3;
    public const int MaxRighe = 12;
    public const int IdCruscotto = 0;
    public const string WidgetTesto = "testo";
    public const int TestoMassimo = 4000;
    public static readonly string[] WidgetAmmessi = ["kpi", "qualifiche", "attivita", "import", "recenti", WidgetTesto];
    public static readonly string[] VizAmmesse = ["griglia", "barre", "barre-stacked", "linee", "torta"];

    /// <summary>
    /// La Home originale come dashboard di sistema: non sta nel database, non si modifica né si elimina; si clona.
    /// Ogni sezione è un componente predefinito, così la copia si può riordinare e arricchire con aggregazioni.
    /// </summary>
    public static VistaDashboard Cruscotto() => new(IdCruscotto, "Home", true, null, null, true, new DefinizioneDashboard
    {
        Righe =
        [
            [Widget("kpi", "Numeri chiave")],
            [Widget("qualifiche", "Aziende per qualifica"), Widget("attivita", "Attività"), Widget("import", "Ultimi import")],
        ],
    });

    private static ComponenteSpec Widget(string widget, string titolo) => new() { Id = $"cruscotto-{widget}", Titolo = titolo, Widget = widget };

    /// <summary>I campi di raggruppamento del componente, compreso l'eventuale campo singolo delle prime versioni.</summary>
    public static List<string> DimensioniDi(ComponenteSpec spec)
    {
        var elenco = spec.Dimensioni.Where(d => !string.IsNullOrWhiteSpace(d)).ToList();
        if (elenco.Count == 0 && !string.IsNullOrWhiteSpace(spec.Dimensione)) elenco.Add(spec.Dimensione);
        return elenco;
    }

    /// <summary>Forma canonica: solo <see cref="ComponenteSpec.Dimensioni"/>, mai il campo singolo.</summary>
    public static ComponenteSpec Normalizza(ComponenteSpec spec) => spec with
    {
        Dimensioni = DimensioniDi(spec),
        Dimensione = null,
        Ordinamento = spec.Ordinamento is { } o && !string.IsNullOrWhiteSpace(o.Campo)
            ? o with { Direzione = (o.Direzione ?? "asc").ToLowerInvariant() }
            : null,
    };

    /// <summary>L'ordinamento del componente come indice del raggruppamento e verso; null = predefinito (prima misura).</summary>
    public static (int Indice, bool Decrescente)? OrdineDi(ComponenteSpec spec, IReadOnlyList<string> dimensioni)
    {
        if (spec.Ordinamento is not { } o || string.IsNullOrWhiteSpace(o.Campo)) return null;
        var indice = dimensioni.ToList().FindIndex(d => string.Equals(d, o.Campo, StringComparison.OrdinalIgnoreCase));
        if (indice < 0) throw new QueryException("L'ordinamento deve usare uno dei campi di raggruppamento");
        var decrescente = (o.Direzione ?? "asc").ToLowerInvariant() switch
        {
            "asc" => false,
            "desc" => true,
            _ => throw new QueryException($"Direzione di ordinamento non valida: {o.Direzione}"),
        };
        return (indice, decrescente);
    }

    public async Task<AggregazioneResult> EseguiAsync(ComponenteSpec spec, CancellationToken ct)
    {
        var dimensioni = DimensioniDi(spec);
        var ordine = OrdineDi(spec, dimensioni);
        if (string.Equals(spec.Viz, "barre-stacked", StringComparison.OrdinalIgnoreCase))
        {
            if (dimensioni.Count != 2)
                throw new QueryException("Un grafico a barre stacked richiede due campi di raggruppamento");
            if (spec.Misure.Count == 0 || spec.Misure.Any(m =>
                    !string.Equals(m.Funzione, "count", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(m.Funzione, "sum", StringComparison.OrdinalIgnoreCase)))
                throw new QueryException("Le barre stacked supportano solo Conteggio e Somma");
        }

        var misure = spec.Misure.Select(m => (m.Colonna, m.Funzione)).ToList();
        if (string.Equals(spec.Entita, "Oggetto", StringComparison.OrdinalIgnoreCase))
        {
            var id = spec.OggettoId ?? throw new QueryException("Oggetto custom mancante");
            if (!await db.OggettiCustom.AnyAsync(o => o.Id == id && o.Attivo, ct)) throw new QueryException("Oggetto custom inesistente");
            var catalogo = await CatalogoBuilder.BuildCustomAsync(db, id, qs.Visibilita, ct: ct);
            return await qs.AggregaAsync(catalogo, EntitaTipo.Azienda, id, spec.Filtro, dimensioni, misure, ct, ordine);
        }
        if (!Enum.TryParse<EntitaTipo>(spec.Entita, ignoreCase: true, out var entita) || !Enum.IsDefined(entita))
            throw new QueryException($"Entità non valida: {spec.Entita}");
        return await qs.AggregaAsync(await qs.CatalogoAsync(entita, ct), entita, null, spec.Filtro, dimensioni, misure, ct, ordine);
    }

    /// <summary>
    /// Valida la dashboard (righe, resa, e che ogni componente si possa davvero eseguire) e assegna l'Id ai componenti
    /// che non l'hanno. Lancia <see cref="QueryException"/> (HTTP 400) al primo problema.
    /// </summary>
    public async Task<DefinizioneDashboard> ValidaAsync(DefinizioneDashboard def, CancellationToken ct)
    {
        if (def.Righe.Count > MaxRighe) throw new QueryException($"Al massimo {MaxRighe} righe");
        var righe = new List<List<ComponenteSpec>>();
        var visti = new HashSet<string>();
        foreach (var riga in def.Righe)
        {
            if (riga.Count is < 1 or > MaxPerRiga) throw new QueryException($"Ogni riga ha da 1 a {MaxPerRiga} componenti");
            var nuova = new List<ComponenteSpec>();
            foreach (var c in riga)
            {
                if (c.Widget is not null)
                {
                    if (!WidgetAmmessi.Contains(c.Widget)) throw new QueryException($"Componente predefinito non valido: {c.Widget}");
                    var wid = string.IsNullOrWhiteSpace(c.Id) || !visti.Add(c.Id) ? Guid.NewGuid().ToString("N")[..12] : c.Id;
                    visti.Add(wid);
                    if (c.Widget == WidgetTesto)
                    {
                        var testo = c.Testo?.Replace("\r\n", "\n").Trim() ?? "";
                        if (testo.Length > TestoMassimo) throw new QueryException($"Il testo può avere al massimo {TestoMassimo} caratteri");
                        if (testo.Length == 0 && string.IsNullOrWhiteSpace(c.Titolo)) throw new QueryException("Il componente di testo è vuoto: scrivi un testo o un titolo");
                        nuova.Add(new ComponenteSpec { Id = wid, Titolo = c.Titolo?.Trim(), Widget = c.Widget, Testo = testo, SenzaRiquadro = c.SenzaRiquadro });
                        continue;
                    }
                    nuova.Add(new ComponenteSpec { Id = wid, Titolo = c.Titolo?.Trim(), Widget = c.Widget });
                    continue;
                }
                if (!VizAmmesse.Contains(c.Viz, StringComparer.OrdinalIgnoreCase)) throw new QueryException($"Resa non valida: {c.Viz}");
                if (!string.Equals(c.Viz, "griglia", StringComparison.OrdinalIgnoreCase) && DimensioniDi(c).Count == 0)
                    throw new QueryException("Un grafico richiede almeno un campo di raggruppamento");
                await EseguiAsync(c, ct); // un componente non eseguibile non si salva
                var id = string.IsNullOrWhiteSpace(c.Id) || !visti.Add(c.Id) ? Guid.NewGuid().ToString("N")[..12] : c.Id;
                visti.Add(id);
                nuova.Add(Normalizza(c) with { Id = id, Viz = c.Viz.ToLowerInvariant(), Titolo = c.Titolo?.Trim() });
            }
            righe.Add(nuova);
        }
        return new DefinizioneDashboard { Righe = righe };
    }

    /// <summary>Esegue tutti i componenti: un componente rotto (es. campo eliminato) mostra l'errore, non fa fallire la pagina.</summary>
    public async Task<List<List<DatoComponente>>> DatiAsync(DefinizioneDashboard def, CancellationToken ct)
    {
        var righe = new List<List<DatoComponente>>();
        foreach (var riga in def.Righe)
        {
            var dati = new List<DatoComponente>();
            foreach (var c in riga)
            {
                if (c.Widget is not null) { dati.Add(new DatoComponente(c, null, null)); continue; } // i dati li carica il componente stesso
                try { dati.Add(new DatoComponente(c, await EseguiAsync(c, ct), null)); }
                catch (QueryException ex) { dati.Add(new DatoComponente(c, null, ex.Message)); }
            }
            righe.Add(dati);
        }
        return righe;
    }
}

public static class DashboardEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static string ChiaveHome(string utenteId) => $"home.dashboard:{utenteId}";

    private sealed record HomeScelta(int DashboardId, string? ComponenteId);

    public static void MapDashboard(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/dashboard").RequireAuthorization();

        // Anteprima live di un componente (setup): esegue la spec senza salvarla.
        g.MapPost("/anteprima", async (ComponenteSpec spec, DashboardService service, CancellationToken ct) =>
            Results.Ok(await service.EseguiAsync(spec, ct)));

        // La Home di sistema è sempre il primo dell'elenco.
        g.MapGet("", async (AppDbContext db, HttpContext ctx, CancellationToken ct) =>
        {
            var mie = await db.Dashboards.Where(x => x.OwnerId == ctx.User.Id() || x.Condivisa).OrderByDescending(x => x.CreatedAt)
                .Select(x => new { x.Id, x.Nome, x.Condivisa, x.OwnerId, CreatedAt = (DateTime?)x.CreatedAt, UpdatedAt = (DateTime?)x.UpdatedAt, Sistema = false }).ToListAsync(ct);
            var c = DashboardService.Cruscotto();
            return Results.Ok(mie.Prepend(new { c.Id, c.Nome, c.Condivisa, OwnerId = (string)"", CreatedAt = (DateTime?)null, UpdatedAt = (DateTime?)null, Sistema = true }));
        });

        g.MapGet("/{id:int}", async (int id, AppDbContext db, HttpContext ctx, CancellationToken ct) =>
        {
            var d = await VistaAsync(db, ctx, id, ct);
            return d is null ? Errore.NotFound() : Results.Ok(Dto(d));
        });

        // Dashboard con i dati di tutti i componenti, in una sola chiamata.
        g.MapGet("/{id:int}/dati", async (int id, AppDbContext db, DashboardService service, HttpContext ctx, CancellationToken ct) =>
        {
            var d = await VistaAsync(db, ctx, id, ct);
            return d is null ? Errore.NotFound() : Results.Ok(new { dashboard = Dto(d), dati = await service.DatiAsync(d.Definizione, ct) });
        });

        g.MapPost("", async (SalvaDashboardRequest r, AppDbContext db, DashboardService service, HttpContext ctx, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(r.Nome)) return Errore.Bad("Il nome della dashboard è obbligatorio");
            var def = await service.ValidaAsync(r.Definizione, ct);
            var d = new Domain.Dashboard
            {
                Nome = r.Nome.Trim(),
                Condivisa = r.Condivisa,
                OwnerId = ctx.User.Id(),
                Definizione = JsonSerializer.Serialize(def, Json),
            };
            db.Dashboards.Add(d);
            await db.SaveChangesAsync(ct);
            return Results.Ok(Dto(Vista(d)));
        });

        // Copia personale (privata) di una dashboard visibile, compresa la Home di sistema: è il modo di personalizzarla.
        g.MapPost("/{id:int}/clona", async (int id, AppDbContext db, DashboardService service, HttpContext ctx, CancellationToken ct) =>
        {
            var origine = await VistaAsync(db, ctx, id, ct);
            if (origine is null) return Errore.NotFound();
            var def = await service.ValidaAsync(origine.Definizione, ct);
            var d = new Domain.Dashboard
            {
                Nome = $"{origine.Nome} (copia)",
                Condivisa = false,
                OwnerId = ctx.User.Id(),
                Definizione = JsonSerializer.Serialize(def, Json),
            };
            db.Dashboards.Add(d);
            await db.SaveChangesAsync(ct);
            return Results.Ok(Dto(Vista(d)));
        });

        g.MapPut("/{id:int}", async (int id, SalvaDashboardRequest r, AppDbContext db, DashboardService service, HttpContext ctx, CancellationToken ct) =>
        {
            if (id == DashboardService.IdCruscotto) return Errore.Forbidden("La Home è di sistema e in sola lettura: duplicala per personalizzarla");
            var d = await db.Dashboards.FindAsync([id], ct);
            if (d is null || (d.OwnerId != ctx.User.Id() && !d.Condivisa)) return Errore.NotFound();
            if (d.OwnerId != ctx.User.Id()) return Errore.Forbidden("Puoi modificare solo le tue dashboard");
            if (string.IsNullOrWhiteSpace(r.Nome)) return Errore.Bad("Il nome è obbligatorio");
            var def = await service.ValidaAsync(r.Definizione, ct);
            d.Nome = r.Nome.Trim(); d.Condivisa = r.Condivisa; d.Definizione = JsonSerializer.Serialize(def, Json);
            await db.SaveChangesAsync(ct);
            return Results.Ok(Dto(Vista(d)));
        });

        g.MapDelete("/{id:int}", async (int id, AppDbContext db, HttpContext ctx, CancellationToken ct) =>
        {
            if (id == DashboardService.IdCruscotto) return Errore.Forbidden("La Home è di sistema e non si elimina");
            var d = await db.Dashboards.FindAsync([id], ct);
            if (d is null || (d.OwnerId != ctx.User.Id() && !d.Condivisa)) return Errore.NotFound();
            if (d.OwnerId != ctx.User.Id()) return Errore.Forbidden("Puoi eliminare solo le tue dashboard");
            db.Dashboards.Remove(d);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        // ---- Home: la dashboard (o un solo componente) scelta dall'utente. Senza scelta — o se la dashboard
        // scelta non esiste più o non è più condivisa — è la Home di sistema (predefinita = true).
        g.MapGet("/home", async (AppDbContext db, DashboardService service, HttpContext ctx, CancellationToken ct) =>
        {
            var scelta = await LeggiHomeAsync(db, ctx.User.Id(), ct);
            var d = scelta is null ? null : await VistaAsync(db, ctx, scelta.DashboardId, ct);
            string? componenteId = null;
            var def = d?.Definizione;
            if (d is not null && scelta!.ComponenteId is { } cid)
            {
                var solo = def!.Righe.SelectMany(r => r).FirstOrDefault(c => c.Id == cid);
                if (solo is null) d = null; // componente rimosso: si torna alla Home
                else { def = new DefinizioneDashboard { Righe = [[solo]] }; componenteId = cid; }
            }
            var predefinita = d is null;
            d ??= DashboardService.Cruscotto();
            def = predefinita ? d.Definizione : def!;
            return Results.Ok(new
            {
                predefinita,
                dashboard = new { d.Id, d.Nome, d.Condivisa, d.OwnerId, d.Sistema, componenteId, definizione = def },
                dati = await service.DatiAsync(def, ct),
            });
        });

        g.MapPut("/home", async (HomeRequest r, AppDbContext db, HttpContext ctx, CancellationToken ct) =>
        {
            var chiave = ChiaveHome(ctx.User.Id());
            var attuale = await db.Impostazioni.FindAsync([chiave], ct);
            // Nessuna dashboard (o la Home stessa): si torna alla Home originale.
            if (r.DashboardId is not { } id || id == DashboardService.IdCruscotto && r.ComponenteId is null)
            {
                if (attuale is not null) db.Impostazioni.Remove(attuale);
                await db.SaveChangesAsync(ct);
                return Results.NoContent();
            }
            var d = await VistaAsync(db, ctx, id, ct);
            if (d is null) return Errore.NotFound("Dashboard inesistente");
            if (r.ComponenteId is { } cid && !d.Definizione.Righe.SelectMany(x => x).Any(c => c.Id == cid))
                return Errore.Bad("Componente inesistente");
            var valore = JsonSerializer.Serialize(new HomeScelta(id, r.ComponenteId), Json);
            if (attuale is null) db.Impostazioni.Add(new Impostazione { Chiave = chiave, Valore = valore });
            else attuale.Valore = valore;
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });
        // Portabilità tra ambienti: solo Admin. Il file usa nomi, non id del database locale.
        g.MapGet("/{id:int}/esporta", async (int id, AppDbContext db, HttpContext ctx, CancellationToken ct) =>
        {
            var d = await VistaAsync(db, ctx, id, ct);
            if (d is null) return Errore.NotFound();
            try
            {
                var nodo = JsonSerializer.SerializeToNode(d.Definizione, Json)!;
                return ScambioPortabile.Risposta(ScambioPortabile.FormatoDashboard, d.Nome, d.Condivisa, await ScambioPortabile.EsportaAsync(db, nodo, ct));
            }
            catch (PortabilitaException e) { return ErroreImport(e); }
        }).RequireAuthorization(p => p.RequireRole(Ruoli.Admin));

        g.MapPost("/importa", async (JsonElement corpo, AppDbContext db, DashboardService service, HttpContext ctx, CancellationToken ct) =>
        {
            try
            {
                var busta = ScambioPortabile.Leggi(corpo, ScambioPortabile.FormatoDashboard);
                var nodo = await ScambioPortabile.RisolviAsync(db, busta.Definizione, ct);
                var def = await service.ValidaAsync(nodo.Deserialize<DefinizioneDashboard>(Json) ?? new DefinizioneDashboard(), ct);
                var owner = ctx.User.Id();
                var nome = await ScambioPortabile.NomeLiberoAsync(n => db.Dashboards.AnyAsync(x => x.OwnerId == owner && x.Nome == n, ct), busta.Nome);
                var d = new Domain.Dashboard { Nome = nome, Condivisa = busta.Condiviso, OwnerId = owner, Definizione = JsonSerializer.Serialize(def, Json) };
                db.Dashboards.Add(d);
                await db.SaveChangesAsync(ct);
                return Results.Ok(Dto(Vista(d)));
            }
            catch (PortabilitaException e) { return ErroreImport(e); }
        }).RequireAuthorization(p => p.RequireRole(Ruoli.Admin));
    }

    private static IResult ErroreImport(PortabilitaException e) =>
        e.Mancanti.Count == 0 ? Errore.Bad(e.Message)
            : Errore.Bad(e.Message, new Dictionary<string, string[]> { ["riferimenti"] = e.Mancanti.ToArray() });

    private static async Task<VistaDashboard?> VistaAsync(AppDbContext db, HttpContext ctx, int id, CancellationToken ct)
    {
        if (id == DashboardService.IdCruscotto) return DashboardService.Cruscotto();
        var d = await db.Dashboards.FirstOrDefaultAsync(x => x.Id == id && (x.OwnerId == ctx.User.Id() || x.Condivisa), ct);
        return d is null ? null : Vista(d);
    }

    private static VistaDashboard Vista(Domain.Dashboard d)
    {
        var def = JsonSerializer.Deserialize<DefinizioneDashboard>(d.Definizione, Json) ?? new DefinizioneDashboard();
        // Le dashboard salvate con il raggruppamento singolo delle prime versioni escono già nella forma nuova.
        return new VistaDashboard(d.Id, d.Nome, d.Condivisa, d.OwnerId, d.UpdatedAt, false,
            new DefinizioneDashboard { Righe = def.Righe.Select(r => r.Select(DashboardService.Normalizza).ToList()).ToList() });
    }

    private static async Task<HomeScelta?> LeggiHomeAsync(AppDbContext db, string utenteId, CancellationToken ct)
    {
        var valore = await db.Impostazioni.AsNoTracking().Where(i => i.Chiave == ChiaveHome(utenteId)).Select(i => i.Valore).FirstOrDefaultAsync(ct);
        try { return valore is null ? null : JsonSerializer.Deserialize<HomeScelta>(valore, Json); }
        catch (JsonException) { return null; } // preferenza corrotta: si ignora, si torna al cruscotto
    }

    private static object Dto(VistaDashboard d) => new { d.Id, d.Nome, d.Condivisa, d.OwnerId, d.UpdatedAt, d.Sistema, definizione = d.Definizione };
}
