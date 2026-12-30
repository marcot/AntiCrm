using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Import;

public sealed record InviiAnteprimaRequest(string? Csv);
public sealed record InviiRequest(string? Csv, string? Colonna);

/// <summary>
/// Import degli invii: per ogni email l'azienda del contatto passa da «Da valutare» o «Creata la bozza email» a «Contattato via email».
/// Le altre qualifiche non si toccano.
/// </summary>
public static class InviiEndpoints
{
    public static void MapInvii(this RouteGroupBuilder g)
    {
        g.MapPost("/invii/anteprima", (InviiAnteprimaRequest r) =>
        {
            var (intestazioni, _) = LeggiInvii(r.Csv ?? "");
            // Con una sola colonna non c'è nulla da scegliere; altrimenti si chiede all'utente.
            return Results.Ok(new { intestazioni, colonnaSuggerita = intestazioni.Count == 1 ? intestazioni[0] : null });
        });
        g.MapPost("/invii", EseguiAsync);
    }

    private static async Task<IResult> EseguiAsync(InviiRequest r, AppDbContext db, CancellationToken ct)
    {
        var (intestazioni, righe) = LeggiInvii(r.Csv ?? "");
        if (intestazioni.Count == 0) return Errore.Bad("Il file è vuoto");
        var nomeColonna = intestazioni.Count == 1 ? intestazioni[0] : r.Colonna?.Trim();
        var indice = string.IsNullOrEmpty(nomeColonna) ? -1 : intestazioni.FindIndex(h => h.Trim().Equals(nomeColonna, StringComparison.OrdinalIgnoreCase));
        if (indice < 0) return Errore.Bad("Scegli la colonna con le email");

        var errori = new List<string>();
        var email = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < righe.Count; i++)
        {
            var normalizzata = KeyNormalizer.Email(indice < righe[i].Length ? righe[i][indice] : null);
            if (normalizzata is null || !ValoriCampo.EmailValida(normalizzata))
            {
                errori.Add($"Riga {i + 1}: email non valida");
                continue;
            }
            if (!email.Add(normalizzata)) errori.Add($"Riga {i + 1}: email duplicata");
        }

        var contatti = await db.Contatti.Where(c => c.Email != null).ToListAsync(ct);
        var perEmail = contatti.Select(c => (Contatto: c, Email: KeyNormalizer.Email(c.Email)))
            .Where(x => x.Email is not null).GroupBy(x => x.Email!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Select(x => x.Contatto).ToList(), StringComparer.OrdinalIgnoreCase);

        var nonTrovate = new List<string>();
        var aziendeIds = new HashSet<int>();
        var contattiTrovati = 0;
        foreach (var indirizzo in email)
        {
            if (!perEmail.TryGetValue(indirizzo, out var trovati)) { nonTrovate.Add(indirizzo); continue; }
            contattiTrovati += trovati.Count;
            foreach (var c in trovati) aziendeIds.Add(c.AziendaId);
        }

        var nuova = await db.Qualifiche.FirstOrDefaultAsync(q => q.Nome == Qualifica.ContattatoViaEmail, ct);
        if (nuova is null) return Errore.Bad($"Qualifica «{Qualifica.ContattatoViaEmail}» non trovata");
        var aggiornate = 0;
        var aziende = await db.Aziende.Include(a => a.Qualifica).Where(a => aziendeIds.Contains(a.Id)).ToListAsync(ct);
        foreach (var azienda in aziende)
        {
            if (azienda.Qualifica?.Nome is not (Qualifica.DaValutare or Qualifica.BozzaEmailCreata)) continue;
            azienda.QualificaId = nuova.Id;
            azienda.Qualifica = nuova;
            aggiornate++;
        }
        await db.SaveChangesAsync(ct);
        return Results.Ok(new
        {
            lette = email.Count,
            contattiTrovati,
            nonTrovate = nonTrovate.Count,
            emailNonTrovate = nonTrovate,
            aziendeAggiornate = aggiornate,
            aziendeInvariate = aziende.Count - aggiornate,
            errori,
        });
    }

    /// <summary>Come <see cref="ErroriInvioEndpoints.LeggiCsv"/>, ma con una sola colonna e senza intestazione la prima riga è già un'email.</summary>
    private static (List<string> Intestazioni, List<string?[]> Righe) LeggiInvii(string testo)
    {
        var (intestazioni, righe) = ErroriInvioEndpoints.LeggiCsv(testo);
        if (intestazioni.Count == 1 && KeyNormalizer.Email(intestazioni[0]) is { } e && ValoriCampo.EmailValida(e))
        {
            righe.Insert(0, [intestazioni[0]]);
            intestazioni = ["email"];
        }
        return (intestazioni, righe);
    }
}
