using System.Security.Claims;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Data;

/// <summary>
/// Chi sta leggendo i dati e con quali permessi (piano permessi per record).
/// Filtra = richiesta HTTP di un utente non Admin: in quel caso i filtri globali nascondono i record altrui.
/// Fuori da una richiesta HTTP (job, arricchimento, seeder) non si filtra.
/// </summary>
public interface IVisibilitaContext
{
    bool Filtra { get; }
    bool Admin { get; }
    string? UtenteId { get; }

    /// <summary>Lavoro in background per conto di un utente (job, import): ne eredita la visibilità.</summary>
    void ImpostaUtente(string utenteId, bool admin);
}

public sealed class VisibilitaContext(IHttpContextAccessor http) : IVisibilitaContext
{
    private (string Id, bool Admin)? _delegato;

    private ClaimsPrincipal? Utente => http.HttpContext?.User;

    public bool Admin => _delegato?.Admin ?? (Utente?.IsAdmin() ?? false);

    public bool Filtra => _delegato is not null ? !Admin : http.HttpContext is not null && !Admin;

    public string? UtenteId => _delegato?.Id ?? (Utente is { Identity.IsAuthenticated: true } u ? u.Id() : null);

    public void ImpostaUtente(string utenteId, bool admin) => _delegato = (utenteId, admin);

    /// <summary>L'utente con questo Id ha il ruolo Admin?</summary>
    public static async Task<bool> EAdminAsync(AppDbContext db, string utenteId, CancellationToken ct) =>
        await db.UserRoles.AnyAsync(ur => ur.UserId == utenteId
            && db.Roles.Any(r => r.Id == ur.RoleId && r.NormalizedName == "ADMIN"), ct);
}

/// <summary>Regole di modifica sopra la visibilità già filtrata (chi vede un record può anche modificarlo?).</summary>
public static class PermessiModifica
{
    /// <summary>Aziende che l'utente può modificare: sottoinsieme delle visibili (proprietario, Modifica, Admin).</summary>
    public static IQueryable<Azienda> Aziende(AppDbContext db, IVisibilitaContext vis)
    {
        if (!vis.Filtra) return db.Aziende;
        var uid = vis.UtenteId;
        return db.Aziende.Where(a => a.ProprietarioId == uid
            || db.CondivisioniRecord.Any(c => c.Entita == EntitaCondivisibili.Azienda && c.RecordId == a.Id
                && (c.UtenteId == uid || c.UtenteId == DestinatariCondivisione.TuttiGliUtenti)
                && c.Diritto == DirittiCondivisione.Modifica));
    }

    /// <summary>Record di oggetti custom che l'utente può modificare: proprietario, condivisione in Modifica, o nessun filtro (Admin).</summary>
    public static IQueryable<RecordOggetto> Oggetti(AppDbContext db, IVisibilitaContext vis)
    {
        if (!vis.Filtra) return db.RecordOggetto;
        var uid = vis.UtenteId;
        return db.RecordOggetto.Where(r => r.ProprietarioId == uid
            || db.CondivisioniRecord.Any(c => c.Entita == EntitaCondivisibili.Oggetto && c.RecordId == r.Id
                && (c.UtenteId == uid || c.UtenteId == DestinatariCondivisione.TuttiGliUtenti)
                && c.Diritto == DirittiCondivisione.Modifica));
    }

    /// <summary>
    /// Predicato SQL: il record collegato (alias a = azienda, c = contatto, p = oggetto) è visibile all'utente.
    /// L'Id utente viene da un claim, ma si escapa comunque l'apice perché finisce in una stringa SQL.
    /// </summary>
    public static string SqlVisibilita(IVisibilitaContext vis, string tipo, string alias)
    {
        if (!vis.Filtra) return "1 = 1";
        var uid = (vis.UtenteId ?? "").Replace("'", "''");
        string Diretta(string entita) =>
            $"({alias}.ProprietarioId = '{uid}' OR EXISTS (SELECT 1 FROM CondivisioneRecord cr WHERE cr.Entita = '{entita}' AND cr.RecordId = {alias}.Id AND cr.UtenteId IN ('{uid}', '*')))";
        return tipo switch
        {
            EntitaCondivisibili.Azienda => Diretta(EntitaCondivisibili.Azienda),
            "contatto" => $"EXISTS (SELECT 1 FROM Aziende va WHERE va.Id = {alias}.AziendaId AND (va.ProprietarioId = '{uid}' OR EXISTS (SELECT 1 FROM CondivisioneRecord cr WHERE cr.Entita = 'azienda' AND cr.RecordId = va.Id AND cr.UtenteId IN ('{uid}', '*'))))",
            _ => Diretta(EntitaCondivisibili.Oggetto),
        };
    }

    /// <summary>
    /// Permesso di modifica sul record sorgente di una relazione. Un Contatto si modifica tramite la sua Azienda.
    /// </summary>
    public static async Task<bool> PuoModificareSorgenteAsync(AppDbContext db, IVisibilitaContext vis, string tipo, int id, CancellationToken ct) => tipo switch
    {
        "azienda" => await PuoModificareAsync(db, vis, EntitaCondivisibili.Azienda, id, ct),
        "contatto" => await db.Contatti.Where(c => c.Id == id).Select(c => c.AziendaId).FirstOrDefaultAsync(ct) is { } aziendaId
            && await PuoModificareAsync(db, vis, EntitaCondivisibili.Azienda, aziendaId, ct),
        _ => await PuoModificareAsync(db, vis, EntitaCondivisibili.Oggetto, id, ct),
    };

    /// <summary>Da chiamare solo dopo aver caricato il record con i filtri di visibilità: se il record non è visibile
    /// l'endpoint ha già risposto 404. Qui si decide tra permesso e 403.
    /// </summary>
    public static async Task<bool> PuoModificareAsync(AppDbContext db, IVisibilitaContext vis, string entita, int recordId, CancellationToken ct)
    {
        if (!vis.Filtra) return true;

        // Ogni record ha un proprietario: ciò che non ne aveva è stato assegnato all'Admin (migrazione e creazione).
        string? proprietario = entita switch
        {
            EntitaCondivisibili.Azienda => await db.Aziende.Where(a => a.Id == recordId).Select(a => a.ProprietarioId).FirstOrDefaultAsync(ct),
            _ => await db.RecordOggetto.Where(r => r.Id == recordId).Select(r => r.ProprietarioId).FirstOrDefaultAsync(ct),
        };
        if (proprietario == vis.UtenteId) return true;

        return await db.CondivisioniRecord.AnyAsync(c =>
            c.Entita == entita && c.RecordId == recordId
            && (c.UtenteId == vis.UtenteId || c.UtenteId == DestinatariCondivisione.TuttiGliUtenti)
            && c.Diritto == DirittiCondivisione.Modifica, ct);
    }
}
