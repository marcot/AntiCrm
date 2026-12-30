using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Query;
using AntiCrm.Api.Features.Sicurezza;
using AntiCrm.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Admin;

/// <summary>Un campo proteggibile per ruolo, con il livello corrente per Admin e per User.</summary>
public sealed record PermessoCampoDto(string Chiave, string Etichetta, string Origine, string Admin, string User);

/// <summary>Livello di un campo per un ruolo. «Modifica» torna al default, cioè nessuna riga.</summary>
public sealed record PermessoCampoRequest(string Chiave, string Ruolo, string Livello);

/// <summary>
/// Sicurezza a livello di campo (Object Manager, fase 7, punto 3): per ogni campo di un oggetto, il livello per ruolo.
/// Solo Admin. I campi di identificazione (Name, Ragione sociale, Nome e cognome) restano sempre visibili.
/// </summary>
public static class ObjectManagerSicurezza
{
    public static void Map(RouteGroupBuilder g)
    {
        g.MapGet("/oggetti/{name}/permessi-campo", async (string name, AppDbContext db, IVisibilitaContext vis, CancellationToken ct) =>
        {
            var risolto = await ObjectManagerEndpoints.RisolviAsync(name, db, ct);
            if (risolto is null) return Errore.NotFound("Oggetto non trovato");
            var (scope, campi) = await CampiAsync(db, vis, risolto.Value, ct);
            var righe = await db.PermessiCampo.AsNoTracking().Where(p => p.Oggetto == scope).ToListAsync(ct);
            return Results.Ok(campi.Select(c => new PermessoCampoDto(c.Chiave, c.Etichetta, c.Origine,
                LivelloDi(righe, c.Chiave, Ruoli.Admin), LivelloDi(righe, c.Chiave, Ruoli.User))));
        });

        g.MapPut("/oggetti/{name}/permessi-campo", async (string name, List<PermessoCampoRequest> richieste, AppDbContext db,
            IVisibilitaContext vis, CancellationToken ct) =>
        {
            var risolto = await ObjectManagerEndpoints.RisolviAsync(name, db, ct);
            if (risolto is null) return Errore.NotFound("Oggetto non trovato");
            var (scope, campi) = await CampiAsync(db, vis, risolto.Value, ct);
            var ammesse = campi.Select(c => c.Chiave).ToHashSet(StringComparer.Ordinal);
            foreach (var r in richieste)
            {
                if (r.Ruolo is not (Ruoli.Admin or Ruoli.User)) return Errore.Bad($"Ruolo sconosciuto: {r.Ruolo}");
                if (!LivelloCampo.Valido(r.Livello)) return Errore.Bad($"Livello non valido: {r.Livello}");
                if (!ammesse.Contains(r.Chiave)) return Errore.Bad($"Il campo «{r.Chiave}» non si può proteggere per questo oggetto");
            }

            // Una sola riga per campo e ruolo: l'ultima della richiesta vince.
            var aggiornamenti = richieste.GroupBy(r => (r.Chiave, r.Ruolo)).Select(x => x.Last()).ToList();
            var esistenti = await db.PermessiCampo.Where(p => p.Oggetto == scope).ToListAsync(ct);
            foreach (var r in aggiornamenti)
            {
                var riga = esistenti.FirstOrDefault(p => p.Chiave == r.Chiave && p.Ruolo == r.Ruolo);
                if (r.Livello == LivelloCampo.Modifica)
                {
                    if (riga is not null) db.PermessiCampo.Remove(riga);
                }
                else if (riga is null)
                    db.PermessiCampo.Add(new PermessoCampo { Oggetto = scope, Chiave = r.Chiave, Ruolo = r.Ruolo, Livello = r.Livello });
                else riga.Livello = r.Livello;
            }
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });
    }

    /// <summary>Campi che il ruolo può avere nascosti o in sola lettura: colonne proprie dell'entità, senza i campi di identificazione.</summary>
    private static async Task<(string Scope, List<CampoProteggibile> Campi)> CampiAsync(AppDbContext db, IVisibilitaContext vis,
        (EntitaTipo? Entita, OggettoCustom? Oggetto) risolto, CancellationToken ct)
    {
        // Configurazione: senza restrizioni, altrimenti l'Admin non vedrebbe i campi che ha già nascosto.
        if (risolto.Entita is { } entita)
        {
            var scope = entita == EntitaTipo.Azienda ? LivelliCampi.Azienda : LivelliCampi.Contatto;
            var cat = await CatalogoBuilder.BuildAsync(db, entita, ct);
            return (scope, Proteggibili(cat));
        }
        var oggetto = risolto.Oggetto!;
        var custom = await CatalogoBuilder.BuildCustomSenzaRestrizioniAsync(db, oggetto.Id, vis, ct: ct);
        return (LivelliCampi.ScopeOggetto(oggetto.Id), Proteggibili(custom));
    }

    private static List<CampoProteggibile> Proteggibili(Catalogo cat) =>
        cat.Colonne
            .Where(c => !c.Calcolata && !LivelliCampi.SempreVisibili.Contains(c.Key))
            // Con un punto sono colonne di relazione, o dell'Azienda vista dal Contatto: hanno il loro permesso altrove.
            .Where(c => !c.Key.Contains('.') || c.Key.StartsWith("custom.", StringComparison.Ordinal) || c.Key.StartsWith("chiave.", StringComparison.Ordinal))
            .Select(c => new CampoProteggibile(c.Key, c.Label, c.Gruppo))
            .ToList();

    private static string LivelloDi(List<PermessoCampo> righe, string chiave, string ruolo) =>
        righe.FirstOrDefault(p => p.Chiave == chiave && p.Ruolo == ruolo)?.Livello ?? LivelloCampo.Modifica;

    private sealed record CampoProteggibile(string Chiave, string Etichetta, string Origine);
}
