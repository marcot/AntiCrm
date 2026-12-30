using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Enrichment.LinkedIn;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Arricchimento;

/// <summary>
/// Ruoli cercati da «Trova referenti»: la categoria del Ruolo fra quelle cercate e la sua priorità. La categoria si
/// salva sul Contatto (<see cref="Contatto.RuoloCercato"/>), per nome, quando cambia il Ruolo; la priorità no: è la
/// posizione della categoria nell'ordine corrente dei Ruoli cercati, così riordinarli cambia subito la classifica
/// senza riscrivere i Contatti. È separata dalla Categoria di ruolo generale (CEO, Vendite, IT…).
/// </summary>
public static class RuoliCercati
{
    private const string KeyImpronta = "ruoli.classificazione.versione";

    /// <summary>Nome della categoria cercata del ruolo, o null se il ruolo non è fra quelli cercati.</summary>
    public static string? Di(string? ruolo) => People.CategoriaDi(ruolo) is { } i ? People.CategorieRuoliDescrizioni[i].Nome : null;

    /// <summary>Nomi delle categorie nell'ordine corrente dei Ruoli cercati: la posizione + 1 è la priorità.</summary>
    public static async Task<IReadOnlyList<string>> InOrdineAsync(AppDbContext db, CancellationToken ct)
    {
        var ordine = await ImpostazioniArricchimento.OrdineRuoliAsync(db, ct)
            ?? Enumerable.Range(0, People.CategorieRuoliDescrizioni.Length).ToArray();
        return ordine.Select(i => People.CategorieRuoliDescrizioni[i].Nome).ToList();
    }

    /// <summary>
    /// All'avvio: classifica i Contatti esistenti se i pattern nel codice sono cambiati dall'ultima volta (o non è
    /// mai stato fatto). È una derivazione del Ruolo: si scrive senza passare dallo Storico.
    /// </summary>
    public static async Task ClassificaContattiAsync(AppDbContext db, ILogger log, CancellationToken ct)
    {
        var salvata = await db.Impostazioni.AsNoTracking().Where(i => i.Chiave == KeyImpronta).Select(i => i.Valore).FirstOrDefaultAsync(ct);
        if (salvata == People.ImprontaCategorie) return;
        var ruoli = await db.Contatti.AsNoTracking().Select(c => new { c.Id, c.Ruolo, c.RuoloCercato }).ToListAsync(ct);
        var cambiati = 0;
        foreach (var gruppo in ruoli.Select(c => (c.Id, Nuova: Di(c.Ruolo), c.RuoloCercato))
                     .Where(c => c.Nuova != c.RuoloCercato).GroupBy(c => c.Nuova))
            foreach (var lotto in gruppo.Select(c => c.Id).Chunk(500))
                cambiati += await db.Contatti.Where(c => lotto.Contains(c.Id))
                    .ExecuteUpdateAsync(u => u.SetProperty(c => c.RuoloCercato, gruppo.Key), ct);
        var i = await db.Impostazioni.FindAsync([KeyImpronta], ct);
        if (i is null) db.Impostazioni.Add(new Impostazione { Chiave = KeyImpronta, Valore = People.ImprontaCategorie });
        else i.Valore = People.ImprontaCategorie;
        await db.SaveChangesAsync(ct);
        log.LogInformation("Ruoli cercati ricalcolati: {N} contatti aggiornati su {Totale}", cambiati, ruoli.Count);
    }
}
