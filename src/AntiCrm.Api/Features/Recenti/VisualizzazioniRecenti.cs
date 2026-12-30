using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Recenti;

/// <summary>Un record che l'utente ha aperto dalla scheda di dettaglio.</summary>
public sealed record RecordRecenteDto(
    string Tipo,
    int? OggettoId,
    string NomeOggetto,
    string EtichettaOggetto,
    int RecordId,
    string Titolo,
    string? ChiaveCrm,
    DateTime VistoIl);

public sealed record LimiteVisualizzazioniRecentiRequest(int Limite);

/// <summary>Registro personale dei record aperti di recente.</summary>
public sealed class VisualizzazioniRecentiService(AppDbContext db)
{
    public const string TipoAzienda = "Azienda";
    public const string TipoContatto = "Contatto";
    public const string TipoOggetto = "Oggetto";
    public const string ChiaveLimite = "visualizzazioni-recenti.limite";
    public const int LimitePredefinito = 200;
    public const int LimiteMinimo = 1;
    public const int LimiteMassimo = 200;

    public async Task<int> LimiteAsync(CancellationToken ct)
    {
        var valore = await db.Impostazioni.AsNoTracking().Where(x => x.Chiave == ChiaveLimite)
            .Select(x => x.Valore).FirstOrDefaultAsync(ct);
        return int.TryParse(valore, out var limite) && limite is >= LimiteMinimo and <= LimiteMassimo
            ? limite : LimitePredefinito;
    }

    /// <summary>Registra una scheda aperta e mantiene il limite personale configurato.</summary>
    public async Task RegistraAsync(string utenteId, string tipo, int? oggettoId, int recordId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(utenteId) || recordId <= 0) return;
        var (tipoCanonico, tipoOggetto) = NormalizzaTipo(tipo, oggettoId);
        var riga = await db.VisualizzazioniRecenti.FirstOrDefaultAsync(x => x.UtenteId == utenteId
            && x.Tipo == tipoCanonico && x.OggettoCustomId == tipoOggetto && x.RecordId == recordId, ct);
        if (riga is null)
        {
            db.VisualizzazioniRecenti.Add(new VisualizzazioneRecente
            {
                UtenteId = utenteId, Tipo = tipoCanonico, OggettoCustomId = tipoOggetto,
                RecordId = recordId, VistoIl = DateTime.UtcNow,
            });
        }
        else riga.VistoIl = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        await TroncaUtenteAsync(utenteId, await LimiteAsync(ct), ct);
    }

    /// <summary>Id recenti nello stesso ordine in cui sono stati aperti, per la vista di sistema.</summary>
    public async Task<List<int>> IdsAsync(string utenteId, string tipo, int? oggettoId, CancellationToken ct)
    {
        var (tipoCanonico, tipoOggetto) = NormalizzaTipo(tipo, oggettoId);
        return await db.VisualizzazioniRecenti.AsNoTracking()
            .Where(x => x.UtenteId == utenteId && x.Tipo == tipoCanonico && x.OggettoCustomId == tipoOggetto)
            .OrderByDescending(x => x.VistoIl).ThenByDescending(x => x.Id)
            .Take(await LimiteAsync(ct)).Select(x => x.RecordId).ToListAsync(ct);
    }

    /// <summary>Gli ultimi record aperti dall'utente, con i dati necessari per i link della dashboard.</summary>
    public async Task<List<RecordRecenteDto>> ElencoAsync(string utenteId, string? tipo, int? oggettoId, int? limite, CancellationToken ct)
    {
        var massimo = await LimiteAsync(ct);
        var take = Math.Clamp(limite ?? massimo, LimiteMinimo, Math.Min(massimo, LimiteMassimo));
        var query = db.VisualizzazioniRecenti.AsNoTracking().Where(x => x.UtenteId == utenteId);
        if (!string.IsNullOrWhiteSpace(tipo))
        {
            var (tipoCanonico, tipoOggetto) = NormalizzaTipo(tipo, oggettoId);
            query = query.Where(x => x.Tipo == tipoCanonico && x.OggettoCustomId == tipoOggetto);
        }
        var entries = await query.OrderByDescending(x => x.VistoIl).ThenByDescending(x => x.Id).Take(take).ToListAsync(ct);
        if (entries.Count == 0) return [];

        var aziendaIds = entries.Where(e => e.Tipo == TipoAzienda).Select(e => e.RecordId).Distinct().ToList();
        var contattoIds = entries.Where(e => e.Tipo == TipoContatto).Select(e => e.RecordId).Distinct().ToList();
        var oggettoIds = entries.Where(e => e.Tipo == TipoOggetto).Select(e => e.RecordId).Distinct().ToList();
        var oggettoTipi = entries.Where(e => e.Tipo == TipoOggetto).Select(e => e.OggettoCustomId).Distinct().ToList();
        var aziende = await db.Aziende.AsNoTracking()
            .Where(x => aziendaIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => (x.RagioneSociale, x.CrmKey), ct);
        var contatti = await db.Contatti.AsNoTracking()
            .Where(x => contattoIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => (Titolo: x.Nome + (x.Cognome == null ? "" : " " + x.Cognome), x.CrmKey), ct);
        var custom = await db.RecordOggetto.AsNoTracking()
            .Join(db.OggettiCustom.AsNoTracking(), r => r.OggettoCustomId, o => o.Id, (r, o) => new
            {
                r.Id, r.OggettoCustomId, r.Titolo, o.Codice, o.Nome, o.Plurale, o.Attivo,
            })
            .Where(x => x.Attivo && oggettoTipi.Contains(x.OggettoCustomId) && oggettoIds.Contains(x.Id))
            .ToListAsync(ct);
        var customByKey = custom.ToDictionary(x => (x.OggettoCustomId, x.Id));

        var risultato = new List<RecordRecenteDto>(entries.Count);
        foreach (var entry in entries)
        {
            if (entry.Tipo == TipoAzienda && aziende.TryGetValue(entry.RecordId, out var azienda))
            {
                risultato.Add(new(TipoAzienda, null, "azienda", "Azienda", entry.RecordId, azienda.RagioneSociale, azienda.CrmKey, entry.VistoIl));
            }
            else if (entry.Tipo == TipoContatto && contatti.TryGetValue(entry.RecordId, out var contatto))
            {
                risultato.Add(new(TipoContatto, null, "contatto", "Contatto", entry.RecordId, contatto.Titolo, contatto.CrmKey, entry.VistoIl));
            }
            else if (entry.Tipo == TipoOggetto && customByKey.TryGetValue((entry.OggettoCustomId, entry.RecordId), out var record))
            {
                risultato.Add(new(TipoOggetto, record.OggettoCustomId, record.Codice, record.Nome, entry.RecordId, record.Titolo, null, entry.VistoIl));
            }
        }
        return risultato;
    }

    /// <summary>Rimuove le tracce di un record cancellato, per tutti gli utenti.</summary>
    public async Task RimuoviAsync(string tipo, int? oggettoId, int recordId, CancellationToken ct)
    {
        var (tipoCanonico, tipoOggetto) = NormalizzaTipo(tipo, oggettoId);
        await db.VisualizzazioniRecenti.Where(x => x.Tipo == tipoCanonico && x.OggettoCustomId == tipoOggetto && x.RecordId == recordId)
            .ExecuteDeleteAsync(ct);
    }

    /// <summary>Salva il nuovo limite e riduce gli elenchi già esistenti, se necessario.</summary>
    public async Task ImpostaLimiteAsync(int limite, CancellationToken ct)
    {
        if (limite is < LimiteMinimo or > LimiteMassimo) throw new ArgumentOutOfRangeException(nameof(limite));
        var impostazione = await db.Impostazioni.FindAsync([ChiaveLimite], ct);
        if (impostazione is null) db.Impostazioni.Add(new Impostazione { Chiave = ChiaveLimite, Valore = limite.ToString() });
        else impostazione.Valore = limite.ToString();
        await db.SaveChangesAsync(ct);
        var utenti = await db.VisualizzazioniRecenti.AsNoTracking().Select(x => x.UtenteId).Distinct().ToListAsync(ct);
        foreach (var utente in utenti) await TroncaUtenteAsync(utente, limite, ct);
    }

    private async Task TroncaUtenteAsync(string utenteId, int limite, CancellationToken ct)
    {
        var eccedenti = await db.VisualizzazioniRecenti.Where(x => x.UtenteId == utenteId)
            .OrderByDescending(x => x.VistoIl).ThenByDescending(x => x.Id).Skip(limite).Select(x => x.Id).ToListAsync(ct);
        if (eccedenti.Count == 0) return;
        await db.VisualizzazioniRecenti.Where(x => eccedenti.Contains(x.Id)).ExecuteDeleteAsync(ct);
    }

    private static (string Tipo, int OggettoCustomId) NormalizzaTipo(string tipo, int? oggettoId) =>
        tipo.Trim().ToLowerInvariant() switch
        {
            "azienda" or "aziende" => (TipoAzienda, 0),
            "contatto" or "contatti" => (TipoContatto, 0),
            "oggetto" or "oggetti" => oggettoId is > 0
                ? (TipoOggetto, oggettoId.Value)
                : throw new ArgumentException("Oggetto custom mancante", nameof(oggettoId)),
            _ => throw new ArgumentException("Tipo di record non valido", nameof(tipo)),
        };
}

public static class VisualizzazioniRecentiEndpoints
{
    public static void MapVisualizzazioniRecenti(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();
        api.MapGet("/visualizzazioni-recenti", async (string? tipo, int? oggettoId, int? limite,
            VisualizzazioniRecentiService service, HttpContext ctx, CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await service.ElencoAsync(ctx.User.Id(), tipo, oggettoId, limite, ct));
            }
            catch (ArgumentException ex) { return Errore.Bad(ex.Message); }
        });

        var admin = app.MapGroup("/api/admin").RequireAuthorization(p => p.RequireRole(Ruoli.Admin));
        admin.MapGet("/visualizzazioni-recenti", async (VisualizzazioniRecentiService service, CancellationToken ct) =>
            Results.Ok(new { limite = await service.LimiteAsync(ct), massimo = VisualizzazioniRecentiService.LimiteMassimo }));
        admin.MapPut("/visualizzazioni-recenti", async (LimiteVisualizzazioniRecentiRequest request,
            VisualizzazioniRecentiService service, CancellationToken ct) =>
        {
            if (request.Limite is < VisualizzazioniRecentiService.LimiteMinimo or > VisualizzazioniRecentiService.LimiteMassimo)
                return Errore.Bad($"Il limite deve essere tra {VisualizzazioniRecentiService.LimiteMinimo} e {VisualizzazioniRecentiService.LimiteMassimo}");
            await service.ImpostaLimiteAsync(request.Limite, ct);
            return Results.NoContent();
        });
    }
}
