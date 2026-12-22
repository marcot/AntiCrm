using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Entita;

/// <summary>
/// Controlli di unicità condivisi tra la validazione prima del salvataggio e il recupero dopo una collisione
/// tardiva del vincolo DB (due richieste concorrenti possono superare entrambe il primo controllo).
/// </summary>
public static class ConflittiUnicita
{
    public static async Task VerificaAziendaAsync(AppDbContext db, Azienda azienda, ErroriValidazione errori,
        CancellationToken ct)
    {
        if (azienda.PartitaIva is not null)
        {
            var altra = await db.Aziende.AsNoTracking()
                .Where(x => x.PartitaIva == azienda.PartitaIva && x.Id != azienda.Id)
                .Select(x => new { x.Id, x.CrmKey }).FirstOrDefaultAsync(ct);
            if (altra is not null)
                errori.Conflitto("partitaIva", $"Partita IVA già usata da {altra.CrmKey}",
                    EntitaTipo.Azienda, altra.Id, altra.CrmKey);
        }

        foreach (var chiave in azienda.ChiaviEsterne)
            await VerificaChiaveAsync(db, chiave, azienda.Id, errori, ct);
    }

    public static async Task VerificaContattoAsync(AppDbContext db, Contatto contatto, ErroriValidazione errori,
        CancellationToken ct)
    {
        if (contatto.Email is null) return;
        var altro = await db.Contatti.AsNoTracking()
            .Where(x => x.Email == contatto.Email && x.Id != contatto.Id)
            .Select(x => new { x.Id, x.CrmKey }).FirstOrDefaultAsync(ct);
        if (altro is not null)
            errori.Conflitto("email", $"Email già usata da {altro.CrmKey}",
                EntitaTipo.Contatto, altro.Id, altro.CrmKey);
    }

    private static async Task VerificaChiaveAsync(AppDbContext db, ChiaveEsterna chiave, int aziendaDaEscludere,
        ErroriValidazione errori, CancellationToken ct)
    {
        var altraId = await db.ChiaviEsterne.AsNoTracking()
            .Where(x => x.TipoId == chiave.TipoId && x.Valore == chiave.Valore && x.AziendaId != aziendaDaEscludere)
            .Select(x => x.AziendaId).FirstOrDefaultAsync(ct);
        if (altraId == 0) return;

        var codice = chiave.Tipo?.Codice ?? await db.TipiChiaveEsterna.AsNoTracking()
            .Where(x => x.Id == chiave.TipoId).Select(x => x.Codice).FirstOrDefaultAsync(ct)
            ?? chiave.TipoId.ToString();
        var campo = $"chiave.{codice}";
        if (errori.ContainsKey(campo)) return;

        var altra = await db.Aziende.AsNoTracking().Where(x => x.Id == altraId)
            .Select(x => new { x.Id, x.CrmKey }).FirstOrDefaultAsync(ct);
        if (altra is null)
        {
            // La chiave appartiene a un record non visibile all'utente: segnala il conflitto senza rivelarne identità o link.
            errori.Add(campo, $"Chiave {chiave.Valore} già usata da un'altra Azienda");
            return;
        }
        errori.Conflitto(campo, $"Chiave {chiave.Valore} già usata da {altra.CrmKey}",
            EntitaTipo.Azienda, altra.Id, altra.CrmKey);
    }

    /// <summary>
    /// Rilegge i record dopo una violazione UNIQUE del database. Se il normale controllo applicativo riconosce
    /// P.IVA, email o chiave esterna, restituisce lo stesso errore strutturato con il link al record vincente.
    /// </summary>
    public static async Task<ErroriValidazione> TrovaDopoVincoloAsync(AppDbContext db, IEnumerable<object> entita,
        CancellationToken ct)
    {
        var errori = new ErroriValidazione();
        foreach (var valore in entita)
        {
            switch (valore)
            {
                case Azienda azienda:
                    await VerificaAziendaAsync(db, azienda, errori, ct);
                    break;
                case Contatto contatto:
                    await VerificaContattoAsync(db, contatto, errori, ct);
                    break;
                case ChiaveEsterna chiave:
                    await VerificaChiaveAsync(db, chiave, chiave.AziendaId, errori, ct);
                    break;
            }
        }
        return errori;
    }
}
