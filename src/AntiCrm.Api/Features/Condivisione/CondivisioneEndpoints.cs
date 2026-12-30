using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Condivisione;

/// <summary>Un destinatario della condivisione: un utente, oppure tutti (Tutti = true).</summary>
public sealed record CondivisioneItem(string? UtenteId, bool Tutti, string Diritto);

public sealed record CondivisioniRequest(List<CondivisioneItem> Condivisioni);

public sealed record CondivisioneDto(string? UtenteId, bool Tutti, string Nome, string Diritto);

public sealed record CondivisioniDto(string? ProprietarioId, string ProprietarioNome, List<CondivisioneDto> Condivisioni, bool PuoGestire);

public sealed record UtenteSelezionabile(string Id, string Nome, string Email);

public sealed record CondividiSempreDto(bool Attiva, List<CondivisioneDto> Condivisioni);

public sealed record CondividiSempreRequest(bool Attiva, List<CondivisioneItem> Condivisioni);

public sealed record AssegnaProprietarioRequest(string Entita, List<int> Ids, string ProprietarioId);

/// <summary>Il record come lo vede l'utente: solo il proprietario serve per decidere chi lo gestisce.</summary>
internal sealed record RecordCondiviso(string? ProprietarioId);

/// <summary>
/// Condivisione dei record (piano permessi per record). Solo il proprietario o un Admin gestisce le condivisioni
/// di un record; un record non visibile risponde 404 come per il dettaglio.
/// </summary>
public static class CondivisioneEndpoints
{
    private const string NomeTutti = "Tutti gli utenti";

    public static void MapCondivisione(this WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();

        api.MapGet("/condivisione/utenti", async (AppDbContext db, CancellationToken ct) =>
        {
            var utenti = await db.Users.AsNoTracking().Where(u => u.Attivo).OrderBy(u => u.NomeVisualizzato).ThenBy(u => u.Email)
                .Select(u => new UtenteSelezionabile(u.Id, u.NomeVisualizzato == "" ? u.Email! : u.NomeVisualizzato, u.Email!))
                .ToListAsync(ct);
            return Results.Ok(utenti);
        });

        api.MapGet("/aziende/{id:int}/condivisioni", async (int id, AppDbContext db, IVisibilitaContext vis, CancellationToken ct) =>
            await Leggi(db, vis, EntitaCondivisibili.Azienda, id, null, ct));

        api.MapPut("/aziende/{id:int}/condivisioni", async (int id, CondivisioniRequest r, AppDbContext db, IVisibilitaContext vis, CancellationToken ct) =>
            await Salva(db, vis, EntitaCondivisibili.Azienda, id, null, r, ct));

        api.MapGet("/oggetti/{tipo:int}/records/{id:int}/condivisioni", async (int tipo, int id, AppDbContext db, IVisibilitaContext vis, CancellationToken ct) =>
            await Leggi(db, vis, EntitaCondivisibili.Oggetto, id, tipo, ct));

        api.MapPut("/oggetti/{tipo:int}/records/{id:int}/condivisioni", async (int tipo, int id, CondivisioniRequest r, AppDbContext db, IVisibilitaContext vis, CancellationToken ct) =>
            await Salva(db, vis, EntitaCondivisibili.Oggetto, id, tipo, r, ct));

        // «Condividi sempre»: impostazione personale, applicata ai record creati dopo l'attivazione.
        api.MapGet("/auth/me/condivisione-predefinita", async (AppDbContext db, IVisibilitaContext vis, CancellationToken ct) =>
        {
            var utente = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == vis.UtenteId, ct);
            if (utente is null) return Errore.Unauthorized("Utente inesistente");
            var elenco = Predefinite(utente.CondivisionePredefinita).Select(p => new CondivisioneDto(p.UtenteId, p.Tutti, NomeDi(p), p.Diritto)).ToList();
            return Results.Ok(new CondividiSempreDto(utente.CondividiSempre, elenco));
        });

        api.MapPut("/auth/me/condivisione-predefinita", async (CondividiSempreRequest r, AppDbContext db, IVisibilitaContext vis, CancellationToken ct) =>
        {
            var utente = await db.Users.FirstOrDefaultAsync(u => u.Id == vis.UtenteId, ct);
            if (utente is null) return Errore.Unauthorized("Utente inesistente");
            if (await ValidaDestinatariAsync(db, r.Condivisioni, vis.UtenteId!, ct) is { } errore) return Errore.Bad(errore);
            utente.CondividiSempre = r.Attiva;
            utente.CondivisionePredefinita = JsonSerializer.Serialize(r.Condivisioni.Select(c => new CondivisioneDefault(c.UtenteId, c.Tutti, c.Diritto)));
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        var admin = api.MapGroup("/admin/proprietari").RequireAuthorization(p => p.RequireRole(Ruoli.Admin));
        admin.MapPost("/assegna", async (AssegnaProprietarioRequest r, AppDbContext db, CancellationToken ct) =>
        {
            if (r.Entita is not (EntitaCondivisibili.Azienda or EntitaCondivisibili.Oggetto)) return Errore.Bad("Entità non valida");
            if (r.Ids.Count == 0 || r.Ids.Count > 20000) return Errore.Bad("Seleziona da 1 a 20.000 record");
            if (!await db.Users.AnyAsync(u => u.Id == r.ProprietarioId && u.Attivo, ct)) return Errore.Bad("Proprietario inesistente o disattivato");
            var n = r.Entita == EntitaCondivisibili.Azienda
                ? await db.Aziende.Where(a => r.Ids.Contains(a.Id)).ExecuteUpdateAsync(u => u.SetProperty(a => a.ProprietarioId, r.ProprietarioId), ct)
                : await db.RecordOggetto.Where(x => r.Ids.Contains(x.Id)).ExecuteUpdateAsync(u => u.SetProperty(x => x.ProprietarioId, r.ProprietarioId), ct);
            return Results.Ok(new { assegnati = n });
        });
    }

    private static async Task<IResult> Leggi(AppDbContext db, IVisibilitaContext vis, string entita, int id, int? tipo, CancellationToken ct)
    {
        var rec = await Carica(db, entita, id, tipo, ct);
        if (rec is null) return Errore.NotFound();
        var condivisioni = await db.CondivisioniRecord.AsNoTracking()
            .Where(c => c.Entita == entita && c.RecordId == id)
            .OrderBy(c => c.UtenteId)
            .ToListAsync(ct);
        var idUtenti = condivisioni.Select(c => c.UtenteId).Append(rec.ProprietarioId ?? "").ToList();
        var nomi = await db.Users.AsNoTracking().Where(u => idUtenti.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.NomeVisualizzato == "" ? u.Email! : u.NomeVisualizzato, ct);
        var dto = condivisioni.Select(c => c.UtenteId == DestinatariCondivisione.TuttiGliUtenti
            ? new CondivisioneDto(null, true, NomeTutti, c.Diritto)
            : new CondivisioneDto(c.UtenteId, false, nomi.GetValueOrDefault(c.UtenteId, c.UtenteId), c.Diritto)).ToList();
        var proprietario = rec.ProprietarioId is null ? "" : nomi.GetValueOrDefault(rec.ProprietarioId, rec.ProprietarioId);
        return Results.Ok(new CondivisioniDto(rec.ProprietarioId, proprietario, dto, PuoGestire(vis, rec.ProprietarioId)));
    }

    private static async Task<IResult> Salva(AppDbContext db, IVisibilitaContext vis, string entita, int id, int? tipo, CondivisioniRequest r, CancellationToken ct)
    {
        var rec = await Carica(db, entita, id, tipo, ct);
        if (rec is null) return Errore.NotFound();
        if (!PuoGestire(vis, rec.ProprietarioId)) return Errore.Forbidden("Solo il proprietario o un amministratore gestisce le condivisioni");
        if (await ValidaDestinatariAsync(db, r.Condivisioni, rec.ProprietarioId, ct) is { } errore) return Errore.Bad(errore);
        var ora = DateTime.UtcNow;
        var utente = vis.UtenteId ?? AuditContext.Sistema;
        var vecchie = await db.CondivisioniRecord.Where(c => c.Entita == entita && c.RecordId == id).ToListAsync(ct);
        db.CondivisioniRecord.RemoveRange(vecchie);
        foreach (var c in r.Condivisioni.DistinctBy(c => c.Tutti ? DestinatariCondivisione.TuttiGliUtenti : c.UtenteId))
            db.CondivisioniRecord.Add(new CondivisioneRecord
            {
                Entita = entita, RecordId = id, UtenteId = c.Tutti ? DestinatariCondivisione.TuttiGliUtenti : c.UtenteId!,
                Diritto = c.Diritto, CreatedAt = ora, CreatedBy = utente, UpdatedAt = ora, UpdatedBy = utente,
            });
        await db.SaveChangesAsync(ct);
        return await Leggi(db, vis, entita, id, tipo, ct);
    }

    /// <summary>Record visibile all'utente (il filtro di visibilità agisce qui) con il suo proprietario.</summary>
    private static async Task<RecordCondiviso?> Carica(AppDbContext db, string entita, int id, int? tipo, CancellationToken ct)
    {
        if (entita == EntitaCondivisibili.Azienda)
        {
            var a = await db.Aziende.AsNoTracking().Where(x => x.Id == id).Select(x => new { x.ProprietarioId }).FirstOrDefaultAsync(ct);
            return a is null ? null : new RecordCondiviso(a.ProprietarioId);
        }
        var r = await db.RecordOggetto.AsNoTracking().Where(x => x.Id == id && x.OggettoCustomId == tipo).Select(x => new { x.ProprietarioId }).FirstOrDefaultAsync(ct);
        return r is null ? null : new RecordCondiviso(r.ProprietarioId);
    }

    private static bool PuoGestire(IVisibilitaContext vis, string? proprietarioId) =>
        vis.Admin || (vis.UtenteId is not null && vis.UtenteId == proprietarioId);

    /// <summary>Controlla destinatari e diritti: utenti esistenti e attivi, niente duplicati, niente proprietario.</summary>
    private static async Task<string?> ValidaDestinatariAsync(AppDbContext db, List<CondivisioneItem> elenco, string? proprietarioId, CancellationToken ct)
    {
        foreach (var c in elenco)
        {
            if (c.Diritto is not (DirittiCondivisione.Lettura or DirittiCondivisione.Modifica)) return "Diritto non valido: usa Lettura o Modifica";
            if (c.Tutti) continue;
            if (string.IsNullOrWhiteSpace(c.UtenteId)) return "Destinatario mancante";
            if (c.UtenteId == proprietarioId) return "Il proprietario ha già pieno accesso";
            if (!await db.Users.AnyAsync(u => u.Id == c.UtenteId && u.Attivo, ct)) return "Utente inesistente o disattivato";
        }
        return null;
    }

    private static List<CondivisioneDefault> Predefinite(string json) =>
        JsonSerializer.Deserialize<List<CondivisioneDefault>>(json) ?? [];

    private static string NomeDi(CondivisioneDefault p) => p.Tutti ? NomeTutti : p.UtenteId ?? "";
}
