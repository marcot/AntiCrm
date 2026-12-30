using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Arricchimento;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Entita;

/// <summary>
/// Cancellazione a cascata dei dati collegati a un'Azienda o a un Contatto che non hanno una chiave esterna verso di essi
/// (riferimenti per id): snapshot LinkedIn, cache LinkedIn dei profili, eventi del Feed, elementi di job, Proposte, condivisioni del record, righe di
/// import e di aggiornamento massivo. Restano volutamente lo Storico modifiche (registro non modificabile, con la riga di
/// eliminazione) e la Black list / Esclusioni GDPR (altrimenti un'opposizione si perderebbe e la persona tornerebbe contattabile).
/// Contatti, chiavi esterne ed esperienze LinkedIn spariscono già per cascata a livello di database.
/// </summary>
public static class CascataCancellazione
{
    /// <summary>
    /// Toglie i dati collegati. <paramref name="contattiIds"/> sono i Contatti che spariscono (quelli dell'Azienda, se si
    /// cancella un'Azienda). Va chiamata prima di rimuovere i record, dentro la stessa transazione.
    /// </summary>
    public static async Task PulisciAsync(AppDbContext db, int? aziendaId, IReadOnlyCollection<int> contattiIds, CancellationToken ct)
    {
        var contatti = contattiIds.ToArray();

        // Le risposte LinkedIn in cache dei loro profili (dati personali): senza aspettare che scadano.
        var profili = await db.Contatti.Where(c => contatti.Contains(c.Id) && c.LinkedIn != null).Select(c => c.LinkedIn).ToListAsync(ct);
        await CacheLinkedInDb.DimenticaProfiliAsync(db, profili, ct);

        await db.SnapshotImpieghi.Where(x => contatti.Contains(x.ContattoId)).ExecuteDeleteAsync(ct);

        await db.EventiFeed.Where(e =>
                (e.Entita == EntitaTipo.Contatto && contatti.Contains(e.EntitaId))
                || (aziendaId != null && ((e.Entita == EntitaTipo.Azienda && e.EntitaId == aziendaId) || e.AziendaId == aziendaId)))
            .ExecuteDeleteAsync(ct);

        await db.JobItems.Where(i =>
                (i.Job!.Entita == EntitaTipo.Contatto && contatti.Contains(i.EntitaId))
                || (aziendaId != null && i.Job!.Entita == EntitaTipo.Azienda && i.EntitaId == aziendaId))
            .ExecuteDeleteAsync(ct);

        await db.Proposte.Where(p =>
                (p.Entita == EntitaTipo.Contatto && contatti.Contains(p.EntitaId))
                || (aziendaId != null && ((p.Entita == EntitaTipo.Azienda && p.EntitaId == aziendaId) || p.AziendaId == aziendaId)))
            .ExecuteDeleteAsync(ct);

        await db.RigheAggiornamento.Where(r =>
                db.AggiornamentiMassivi.Any(a => a.Id == r.AggiornamentoMassivoId
                    && ((a.Entita == "contatto" && contatti.Contains(r.EntitaId))
                        || (aziendaId != null && a.Entita == "azienda" && r.EntitaId == aziendaId))))
            .ExecuteDeleteAsync(ct);

        await db.RigheImport.Where(r =>
                (r.ContattoId != null && contatti.Contains(r.ContattoId.Value)) || (aziendaId != null && r.AziendaId == aziendaId))
            .ExecuteDeleteAsync(ct);

        // I Contatti ereditano la condivisione dall'Azienda: solo l'Azienda ha righe.
        if (aziendaId is { } az)
            await db.CondivisioniRecord.Where(c => c.Entita == EntitaCondivisibili.Azienda && c.RecordId == az).ExecuteDeleteAsync(ct);
    }

    /// <summary>
    /// Toglie i dati dei record di oggetti che spariscono: oggi le loro condivisioni. Gli id sono AUTOINCREMENT e non si
    /// riusano, ma una condivisione orfana non deve restare. Va chiamata nella stessa transazione della rimozione.
    /// </summary>
    public static async Task PulisciRecordAsync(AppDbContext db, IReadOnlyCollection<int> recordIds, CancellationToken ct)
    {
        if (recordIds.Count == 0) return;
        foreach (var chunk in recordIds.Chunk(500))
            await db.CondivisioniRecord.Where(c => c.Entita == EntitaCondivisibili.Oggetto && chunk.Contains(c.RecordId)).ExecuteDeleteAsync(ct);
    }
}
