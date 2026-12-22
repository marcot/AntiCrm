using System.Text.Json;
using System.Text.RegularExpressions;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Azioni;
using AntiCrm.Api.Features.Dashboard;
using AntiCrm.Api.Features.Report;
using AntiCrm.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Admin;

/// <summary>Un punto in cui è usato un campo: il tipo (formula, vista, report, dashboard, regola, azione, relazione), il nome e la descrizione mostrata.</summary>
public sealed record UsoCampo(string Tipo, string Nome, string Descrizione);

/// <summary>
/// Chi usa un campo (custom, di oggetto, calcolato, standard) o un campo Relazione: formule, viste, report, dashboard,
/// regole di validazione e azioni. Serve ad avvisare l'Admin prima di una disattivazione o di un'eliminazione, e alla
/// scheda «Uso» dell'Object Manager.
/// </summary>
public static class Dipendenze
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Proprietario del campo: "azienda", "contatto" o "oggetto" (con l'ID del tipo).</summary>
    public sealed record Proprietario(string Tipo, int? OggettoId)
    {
        public static Proprietario Di(EntitaTipo e, int? oggettoId) =>
            oggettoId is { } id ? new("oggetto", id) : new(e == EntitaTipo.Azienda ? "azienda" : "contatto", null);
    }

    /// <summary>Usi di un campo con chiave di catalogo <c>custom.&lt;chiave&gt;</c>.</summary>
    public static Task<List<string>> DiCampoAsync(AppDbContext db, Proprietario p, string chiave, int? escludiCalcolato, CancellationToken ct) =>
        DescrizioniAsync(db, p, $"custom.{chiave}", prefisso: false, relazioneId: null, escludiCalcolato, ct);

    /// <summary>Usi di un campo Relazione: colonne <c>&lt;chiave&gt;.*</c> del sorgente e archi dei report.</summary>
    public static Task<List<string>> DiRelazioneAsync(AppDbContext db, DefinizioneRelazione d, CancellationToken ct) =>
        DescrizioniAsync(db, new(d.SorgenteTipo, d.SorgenteOggettoId), $"{d.Chiave}.", prefisso: true, d.Id, null, ct);

    /// <summary>Usi di un campo con la chiave di catalogo indicata (es. <c>ragioneSociale</c> o <c>custom.x</c>), con tipo e nome.</summary>
    public static Task<List<UsoCampo>> UsiCampoAsync(AppDbContext db, Proprietario p, string chiaveCatalogo, int? escludiCalcolato, CancellationToken ct) =>
        ElencaAsync(db, p, chiaveCatalogo, prefisso: false, relazioneId: null, escludiCalcolato, ct);

    /// <summary>409 con l'elenco, se la disattivazione non è confermata e qualcosa usa il campo.</summary>
    public static IResult? Blocco(List<string> usi, bool conferma) =>
        usi.Count == 0 || conferma ? null : Results.Json(new
        {
            message = $"Il campo è usato in {usi.Count} {(usi.Count == 1 ? "punto" : "punti")}: disattivandolo smetteranno di funzionare",
            dipendenze = usi,
        }, statusCode: StatusCodes.Status409Conflict);

    private static async Task<List<string>> DescrizioniAsync(AppDbContext db, Proprietario p, string chiave, bool prefisso, int? relazioneId,
        int? escludiCalcolato, CancellationToken ct) =>
        (await ElencaAsync(db, p, chiave, prefisso, relazioneId, escludiCalcolato, ct)).Select(u => u.Descrizione).ToList();

    private static async Task<List<UsoCampo>> ElencaAsync(AppDbContext db, Proprietario p, string chiave, bool prefisso, int? relazioneId,
        int? escludiCalcolato, CancellationToken ct)
    {
        bool Usa(string campo) => prefisso ? campo.StartsWith(chiave, StringComparison.Ordinal) : campo == chiave;
        var usi = new List<UsoCampo>();
        var relazioni = await db.DefinizioniRelazione.AsNoTracking().ToListAsync(ct);
        var oggetti = await db.OggettiCustom.AsNoTracking().ToDictionaryAsync(o => o.Id, o => o.Nome, ct);
        string Nome(Proprietario x) => x.Tipo switch { "azienda" => "Azienda", "contatto" => "Contatto", _ => oggetti.GetValueOrDefault(x.OggettoId ?? 0, "Oggetto") };

        // Formule: sullo stesso proprietario, oppure attraverso un percorso N:1 che arriva al proprietario.
        var percorsi = new List<(Proprietario Da, string Prefisso)> { (p, "") };
        if (p.Tipo == "azienda") percorsi.Add((new("contatto", null), "azienda."));
        percorsi.AddRange(relazioni.Where(r => r.DestinazioneTipo == p.Tipo && r.DestinazioneOggettoId == p.OggettoId)
            .Select(r => (new Proprietario(r.SorgenteTipo, r.SorgenteOggettoId), r.Chiave + ".")));
        foreach (var f in await db.CampiCalcolati.AsNoTracking().Where(x => x.Attivo && x.Id != (escludiCalcolato ?? 0)).ToListAsync(ct))
        {
            var da = Proprietario.Di(f.Entita, f.OggettoCustomId);
            if (percorsi.Any(x => x.Da == da && f.Espressione.Contains("[" + x.Prefisso + chiave + (prefisso ? "" : "]"), StringComparison.Ordinal)))
                usi.Add(new("Formula", f.Etichetta, $"Formula «{f.Etichetta}» ({Nome(da)})"));
        }

        // Viste: la definizione è una EntityQuery; basta cercare la chiave fra virgolette (colonne, filtri, ordinamento).
        var cerca = "\"" + chiave + (prefisso ? "" : "\"");
        if (p.Tipo is "azienda" or "contatto")
        {
            foreach (var v in await db.Viste.AsNoTracking().ToListAsync(ct))
            {
                var lista = v.Entita == EntitaTipo.Azienda ? "azienda" : "contatto";
                var trovato = lista == p.Tipo ? v.Definizione.Contains(cerca, StringComparison.Ordinal)
                    : p.Tipo == "azienda" && v.Definizione.Contains("\"azienda." + chiave + (prefisso ? "" : "\""), StringComparison.Ordinal);
                if (trovato) usi.Add(new("Vista", v.Nome, $"Vista «{v.Nome}» ({(lista == "azienda" ? "Aziende" : "Contatti")})"));
            }
        }
        else
        {
            foreach (var v in await db.VisteOggetto.AsNoTracking().Where(x => x.OggettoCustomId == p.OggettoId).ToListAsync(ct))
                if (v.Definizione.Contains(cerca, StringComparison.Ordinal)) usi.Add(new("Vista", v.Nome, $"Vista «{v.Nome}» ({Nome(p)})"));
        }

        // Report: si ricostruisce il tipo di ogni istanza del percorso, poi si guardano colonne, filtri e ordinamento.
        foreach (var r in await db.ReportSalvati.AsNoTracking().ToListAsync(ct))
        {
            DefinizioneReport? spec;
            try { spec = JsonSerializer.Deserialize<DefinizioneReport>(r.Definizione, Json); }
            catch (JsonException) { continue; }
            if (spec is null) continue;
            var istanze = new Dictionary<string, Proprietario>(StringComparer.OrdinalIgnoreCase) { ["radice"] = new(spec.Radice.Tipo, spec.Radice.OggettoId) };
            var usaArco = false;
            foreach (var j in spec.Join)
            {
                if (j.RelazioneId is { } rid)
                {
                    if (rid == relazioneId) usaArco = true;
                    if (relazioni.FirstOrDefault(x => x.Id == rid) is { } d)
                        istanze[j.Id] = j.Inversa ? new(d.SorgenteTipo, d.SorgenteOggettoId) : new(d.DestinazioneTipo, d.DestinazioneOggettoId);
                }
                else if (j.Core is "azienda") istanze[j.Id] = new("azienda", null);
                else if (j.Core is "contatti") istanze[j.Id] = new("contatto", null);
            }
            var campi = spec.Colonne.Select(x => (x.Istanza, x.Campo))
                .Concat(spec.Filtri.Select(x => (x.Istanza, x.Campo)))
                .Concat(spec.Ordinamento.Where(x => x.Misura is null && x.Istanza is not null && x.Campo is not null).Select(x => (Istanza: x.Istanza!, Campo: x.Campo!)));
            if (usaArco || campi.Any(x => istanze.GetValueOrDefault(x.Istanza) == p && Usa(x.Campo)))
                usi.Add(new("Report", r.Nome, $"Report «{r.Nome}»"));
        }

        // Dashboard: componenti sull'entità o sull'oggetto del campo, che usano il campo come dimensione o misura.
        foreach (var d in await db.Dashboards.AsNoTracking().ToListAsync(ct))
        {
            DefinizioneDashboard? def;
            try { def = JsonSerializer.Deserialize<DefinizioneDashboard>(d.Definizione, Json); }
            catch (JsonException) { continue; }
            if (def is null) continue;
            foreach (var c in def.Righe.SelectMany(riga => riga))
            {
                var fonte = string.Equals(c.Entita, "Oggetto", StringComparison.OrdinalIgnoreCase) ? new Proprietario("oggetto", c.OggettoId)
                    : new Proprietario(string.Equals(c.Entita, "Contatto", StringComparison.OrdinalIgnoreCase) ? "contatto" : "azienda", null);
                if (fonte != p) continue;
                var colonne = c.Dimensioni.Concat(c.Misure.Where(m => m.Colonna is not null).Select(m => m.Colonna!));
                if (colonne.Any(Usa))
                {
                    usi.Add(new("Dashboard", d.Nome, $"Dashboard «{d.Nome}»"));
                    break;
                }
            }
        }

        // Regole di validazione: l'espressione cita il campo fra parentesi quadre, sullo stesso ambito.
        foreach (var r in await db.RegoleValidazione.AsNoTracking().ToListAsync(ct))
            if (Proprietario.Di(r.Entita, r.OggettoCustomId) == p && Riferimenti(r.Espressione).Any(Usa))
                usi.Add(new("Regola", r.Nome, $"Regola «{r.Nome}» ({Nome(p)})"));

        // Azioni: il mapping copia campi dalla sorgente alla destinazione, quindi conta da entrambi i lati.
        foreach (var a in await db.Azioni.AsNoTracking().ToListAsync(ct))
        {
            var sorgente = new Proprietario(a.SorgenteTipo, a.SorgenteOggettoId);
            var destinazione = new Proprietario(a.DestinazioneTipo, a.DestinazioneOggettoId);
            var mappature = Mappature(a.Configurazione);
            if (mappature.Any(m => (sorgente == p && Usa(m.Sorgente)) || (destinazione == p && Usa(m.Destinazione))))
                usi.Add(new("Azione", a.Etichetta, $"Azione «{a.Etichetta}» ({Nome(sorgente)} → {Nome(destinazione)})"));
        }

        return usi.DistinctBy(u => u.Descrizione).ToList();
    }

    private static IEnumerable<string> Riferimenti(string espressione) =>
        Regex.Matches(espressione, @"\[([^\]]+)\]").Select(m => m.Groups[1].Value);

    private static List<MappaturaAzione> Mappature(string configurazione)
    {
        try { return JsonSerializer.Deserialize<ConfigurazioneCreateRecord>(configurazione, Json)?.Mappature ?? []; }
        catch (JsonException) { return []; }
    }
}
