using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Entita;
using AntiCrm.Api.Features.Query;
using AntiCrm.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Admin;

/// <summary>Un oggetto dell'Object Manager: Azienda e Contatto (standard), custom o di sistema (Lead, Opportunità).</summary>
public sealed record OggettoOmDto(int? Id, string Name, string Nome, string Plurale, string Tipo, bool Attivo, int NumeroCampi, long NumeroRecord, bool Modificabile, bool Sistema);

/// <summary>Un campo normalizzato: core, custom, calcolato, relazione o di sistema. Oggi la pagina è in sola lettura sui campi.</summary>
public sealed record CampoOmDto(string Name, string Etichetta, string Tipo, string Origine, string[]? Opzioni, bool Obbligatorio,
    bool VisibileInLista, string? Default, int Ordine, bool Attivo, CampoOmPermessi Modificabile, bool Eliminabile, string? MotivoNonEliminabile,
    bool ProtettoDalCodice, string? Colore = null);

public sealed record CampoOmPermessi(bool Etichetta, bool VisibilitaLista, bool Default, bool Tipo);

public sealed record RinominaOggettoRequest(string Nome, string Plurale);

/// <summary>Etichetta vuota e visibilità nulla = valore di base del codice (nessun override).</summary>
public sealed record CampoCoreRequest(string? Etichetta, bool? VisibileInLista, string? Colore = null);

/// <summary>
/// Object Manager: elenco unificato di oggetti standard e custom, campi normalizzati e rinomina
/// di Nome e Plurale degli oggetti custom. Solo Admin. Gli oggetti standard si identificano con «azienda» e «contatto».
/// </summary>
public static class ObjectManagerEndpoints
{
    private const string NomeAzienda = "azienda";
    private const string NomeContatto = "contatto";

    /// <summary>Campi core obbligatori in scrittura (EntityWriter): la lista li mostra come obbligatori.</summary>
    private static readonly IReadOnlyDictionary<EntitaTipo, string[]> CoreObbligatori = new Dictionary<EntitaTipo, string[]>
    {
        [EntitaTipo.Azienda] = ["ragioneSociale"],
        [EntitaTipo.Contatto] = ["nome"],
    };

    public static void MapObjectManager(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/admin/object-manager").RequireAuthorization(p => p.RequireRole(Ruoli.Admin));

        g.MapGet("/oggetti", async (AppDbContext db, CancellationToken ct) =>
        {
            var righe = new List<OggettoOmDto>
            {
                await OggettoStandardAsync(db, EntitaTipo.Azienda, NomeAzienda, "Azienda", "Aziende", ct),
                await OggettoStandardAsync(db, EntitaTipo.Contatto, NomeContatto, "Contatto", "Contatti", ct),
            };

            var oggetti = await db.OggettiCustom.OrderBy(x => x.Plurale).ToListAsync(ct);
            var campi = await db.CampiOggetto.GroupBy(x => x.OggettoCustomId).Select(x => new { Id = x.Key, N = x.Count() }).ToDictionaryAsync(x => x.Id, x => x.N, ct);
            var record = await db.RecordOggetto.GroupBy(x => x.OggettoCustomId).Select(x => new { Id = x.Key, N = x.Count() }).ToDictionaryAsync(x => x.Id, x => (long)x.N, ct);
            righe.AddRange(oggetti.Select(o => new OggettoOmDto(
                o.Id, o.Codice, o.Nome, o.Plurale, "custom", o.Attivo,
                campi.GetValueOrDefault(o.Id), record.GetValueOrDefault(o.Id), true, o.Sistema)));

            return Results.Ok(righe);
        });

        g.MapGet("/oggetti/{name}/campi", async (string name, AppDbContext db, CancellationToken ct) =>
        {
            var risolto = await RisolviAsync(name, db, ct);
            if (risolto is null) return Errore.NotFound("Oggetto non trovato");
            var (entita, oggetto) = risolto.Value;
            var campi = entita is { } e
                ? await CampiStandardAsync(db, e, ct)
                : await CampiCustomAsync(db, oggetto!, ct);
            return Results.Ok(campi);
        });

        g.MapPut("/oggetti/{name}", async (string name, RinominaOggettoRequest r, AppDbContext db, CancellationToken ct) =>
        {
            var risolto = await RisolviAsync(name, db, ct);
            if (risolto is null) return Errore.NotFound("Oggetto non trovato");
            if (risolto.Value.Oggetto is null) return Errore.Bad("Gli oggetti standard non si rinominano: si cambia il solo valore predefinito dei campi");
            if (risolto.Value.Oggetto.Sistema) return Errore.Conflict("Un oggetto di sistema non si rinomina");
            if (string.IsNullOrWhiteSpace(r.Nome) || string.IsNullOrWhiteSpace(r.Plurale))
                return Errore.Bad("Nome singolare e plurale sono obbligatori");
            var o = risolto.Value.Oggetto;
            o.Nome = r.Nome.Trim();
            o.Plurale = r.Plurale.Trim();
            await db.SaveChangesAsync(ct);
            return Results.Ok(new OggettoOmDto(o.Id, o.Codice, o.Nome, o.Plurale, "custom", o.Attivo, await db.CampiOggetto.CountAsync(x => x.OggettoCustomId == o.Id, ct),
                await db.RecordOggetto.LongCountAsync(x => x.OggettoCustomId == o.Id, ct), true, o.Sistema));
        });

        ObjectManagerEliminazione.Map(g);
        ObjectManagerCestino.Map(g);
        ObjectManagerSicurezza.Map(g);
        ObjectManagerLayout.Map(g);
        ObjectManagerLayout.MapUtente(app);

        g.MapPut("/oggetti/{name}/campi/{campo}/core", async (string name, string campo, CampoCoreRequest r, AppDbContext db, CancellationToken ct) =>
        {
            var risolto = await RisolviAsync(name, db, ct);
            if (risolto is null) return Errore.NotFound("Oggetto non trovato");
            if (risolto.Value.Entita is not { } entita) return Errore.Bad("Solo i campi di Azienda e Contatto hanno un'etichetta di base da cambiare");
            var calcolatoSistema = CatalogoBuilder.EChiaveCalcolataSistema(entita, campo);
            if (!CampiCore.Per(entita).ContainsKey(campo) && !calcolatoSistema) return Errore.Bad("Non è un campo core di questo oggetto");
            if (!ColoriEvidenza.Valido(r.Colore)) return Errore.Bad("Colore di evidenza non valido");

            var etichetta = string.IsNullOrWhiteSpace(r.Etichetta) ? null : r.Etichetta.Trim();
            if (etichetta is { Length: > 100 }) return Errore.Bad("L'etichetta non può superare 100 caratteri");
            var colore = ColoriEvidenza.Normalizza(r.Colore);

            var riga = await db.EtichetteCampiCore.FirstOrDefaultAsync(x => x.Entita == entita && x.Chiave == campo, ct);
            if (etichetta is null && r.VisibileInLista is null && colore is null)
            {
                // Torna tutto al valore di base: niente riga da conservare.
                if (riga is not null) db.EtichetteCampiCore.Remove(riga);
            }
            else
            {
                riga ??= db.EtichetteCampiCore.Add(new EtichettaCampoCore { Entita = entita, Chiave = campo }).Entity;
                riga.Etichetta = etichetta;
                riga.VisibileInLista = r.VisibileInLista;
                riga.Colore = colore;
            }
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });
    }

    /// <summary>Risolve il Developer Name in un oggetto standard o custom. Null se non esiste.</summary>
    internal static async Task<(EntitaTipo? Entita, OggettoCustom? Oggetto)?> RisolviAsync(string name, AppDbContext db, CancellationToken ct)
    {
        if (name == NomeAzienda) return (EntitaTipo.Azienda, null);
        if (name == NomeContatto) return (EntitaTipo.Contatto, null);
        var o = await db.OggettiCustom.FirstOrDefaultAsync(x => x.Codice == name, ct);
        return o is null ? null : (null, o);
    }

    private static async Task<OggettoOmDto> OggettoStandardAsync(AppDbContext db, EntitaTipo entita, string name, string nome, string plurale, CancellationToken ct)
    {
        var numeroCampi = CampiCore.Per(entita).Count
            + await db.CampiCustom.CountAsync(x => x.Entita == entita, ct)
            + await db.CampiCalcolati.CountAsync(x => x.Entita == entita && x.OggettoCustomId == null, ct);
        var numeroRecord = entita == EntitaTipo.Azienda
            ? await db.Aziende.LongCountAsync(ct)
            : await db.Contatti.LongCountAsync(ct);
        return new OggettoOmDto(null, name, nome, plurale, "standard", true, numeroCampi, numeroRecord, false, false);
    }

    /// <summary>Campi di Azienda o Contatto: core (da CampiCore + Catalogo per le etichette), custom e calcolati.</summary>
    private static async Task<List<CampoOmDto>> CampiStandardAsync(AppDbContext db, EntitaTipo entita, CancellationToken ct)
    {
        var catalogo = await CatalogoBuilder.BuildAsync(db, entita, ct);
        var etichette = catalogo.Colonne.ToDictionary(c => c.Key, c => c.Label, StringComparer.OrdinalIgnoreCase);
        var visibili = catalogo.Colonne.Where(c => c.DefaultVisibile).Select(c => c.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var defaults = await db.DefaultCampi.Where(x => x.Entita == entita).ToDictionaryAsync(x => x.Chiave, x => x.Valore, StringComparer.OrdinalIgnoreCase, ct);
        var obbligatori = CoreObbligatori.GetValueOrDefault(entita, []);
        var coloriCore = await db.EtichetteCampiCore.AsNoTracking().Where(x => x.Entita == entita && x.Colore != null)
            .ToDictionaryAsync(x => x.Chiave, x => x.Colore, StringComparer.OrdinalIgnoreCase, ct);

        var campi = new List<CampoOmDto>();
        var ordine = 0;
        foreach (var (chiave, tipo) in CampiCore.Per(entita))
        {
            campi.Add(new CampoOmDto(chiave, etichette.GetValueOrDefault(chiave, chiave), tipo.ToString(),
                "core", CampiCore.Opzioni(chiave), obbligatori.Contains(chiave, StringComparer.OrdinalIgnoreCase),
                visibili.Contains(chiave), defaults.GetValueOrDefault(chiave), ordine++, true,
                new CampoOmPermessi(true, true, true, false), false, "Campo standard: non si elimina", true, coloriCore.GetValueOrDefault(chiave)));
        }

        var custom = await db.CampiCustom.Where(x => x.Entita == entita).OrderBy(x => x.Ordine).ToListAsync(ct);
        foreach (var c in custom)
        {
            // I campi usati dagli arricchimenti sono di sistema: tipo, dimensione e opzioni fissi, non si eliminano.
            if (CampiSistema.Protetto(entita, c.Chiave))
                campi.Add(new CampoOmDto(c.Chiave, c.Etichetta, c.Tipo.ToString(), "sistema", Opzioni(c.Opzioni), false,
                    c.VisibileInLista, c.Default, c.Ordine, c.Attivo, new CampoOmPermessi(true, true, true, false),
                    false, CampiSistema.MessaggioProtetto, true));
            else
                campi.Add(new CampoOmDto(c.Chiave, c.Etichetta, c.Tipo.ToString(), "custom", Opzioni(c.Opzioni), false,
                    c.VisibileInLista, c.Default, c.Ordine, c.Attivo, new CampoOmPermessi(true, true, true, false),
                    true, null, false));
        }

        var calcolati = await db.CampiCalcolati.Where(x => x.Entita == entita && x.OggettoCustomId == null).OrderBy(x => x.Ordine).ToListAsync(ct);
        foreach (var c in calcolati)
            campi.Add(new CampoOmDto(c.Chiave, c.Etichetta, c.Tipo.ToString(), "calcolato", null, false,
                c.VisibileInLista, null, c.Ordine, c.Attivo, new CampoOmPermessi(true, false, false, false),
                true, null, false));
        // Colonne calcolate dal catalogo (stato marketing dai consensi, categoria di ruolo dal Ruolo, email escluse): si vedono, non si modificano.
        foreach (var col in catalogo.Colonne.Where(x => x.Virtuale == false && (x.Gruppo == "Privacy" || CatalogoBuilder.EChiaveCalcolataSistema(entita, x.Key))))
            campi.Add(new CampoOmDto(col.Key, col.Label, col.Tipo.ToString(), "calcolato_sistema", col.Opzioni, false,
                col.DefaultVisibile, null, campi.Count, true, new CampoOmPermessi(false, false, false, false),
                false, col.Gruppo == "Privacy" ? "Calcolato dai consensi: si vede, non si modifica"
                    : CatalogoBuilder.ChiaviEmailEscluse.Contains(col.Key) ? "Calcolato dalle email escluse dalle proposte: si vede, non si modifica"
                    : col.Key == CatalogoBuilder.ChiaveQualificaAzienda ? "Dalla Qualifica dell'Azienda: si modifica sulla scheda dell'Azienda"
                    : col.Key == CatalogoBuilder.ChiaveOrdineQualifica ? "Dall'ordine della Qualifica: si modifica nell'amministrazione delle Qualifiche"
                    : "Calcolato dal Ruolo: si vede, non si modifica",
                false, coloriCore.GetValueOrDefault(col.Key)));
        return campi;
    }

    /// <summary>Campi di un Oggetto custom: di sistema, custom, calcolati e relazioni che lo hanno come sorgente.</summary>
    private static async Task<List<CampoOmDto>> CampiCustomAsync(AppDbContext db, OggettoCustom o, CancellationToken ct)
    {
        var campi = new List<CampoOmDto>();
        var definiti = await db.CampiOggetto.Where(x => x.OggettoCustomId == o.Id).OrderBy(x => x.Ordine).ToListAsync(ct);
        foreach (var c in definiti)
        {
            var origine = c.Sistema ? "sistema" : "custom";
            // I campi di sistema (Name) non si modificano né si eliminano. I custom si modificano tranne il tipo, fissato dopo la creazione.
            campi.Add(new CampoOmDto(c.Chiave, c.Etichetta, c.Tipo.ToString(), origine, Opzioni(c.Opzioni), c.Obbligatorio,
                c.VisibileInLista, c.Default, c.Ordine, c.Attivo, new CampoOmPermessi(!c.Sistema, !c.Sistema, !c.Sistema, false),
                !c.Sistema, c.Sistema ? "Campo di sistema" : null, c.Sistema));
        }

        var calcolati = await db.CampiCalcolati.Where(x => x.OggettoCustomId == o.Id).OrderBy(x => x.Ordine).ToListAsync(ct);
        foreach (var c in calcolati)
            campi.Add(new CampoOmDto(c.Chiave, c.Etichetta, c.Tipo.ToString(), "calcolato", null, false,
                c.VisibileInLista, null, c.Ordine, c.Attivo, new CampoOmPermessi(true, false, false, false),
                true, null, false));

        var relazioni = await db.DefinizioniRelazione.Where(x => x.SorgenteTipo == "oggetto" && x.SorgenteOggettoId == o.Id).ToListAsync(ct);
        foreach (var r in relazioni)
            campi.Add(new CampoOmDto(r.Chiave, r.Etichetta, "Relazione", "relazione", null, r.Obbligatoria,
                true, null, 0, r.Attiva, new CampoOmPermessi(false, false, false, false),
                false, "Relazione: gestita dalla pagina Oggetti custom", false));
        return campi;
    }

    private static string[]? Opzioni(string? json) =>
        string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<string[]>(json);
}
