using System.Globalization;
using System.Text;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Arricchimento;
using AntiCrm.Api.Features.Entita;
using AntiCrm.Api.Infrastructure;
using CsvHelper;
using CsvHelper.Configuration;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Import;

public sealed record ErroriInvioAnteprimaRequest(string? Csv);
public sealed record ErroriInvioRequest(string? Csv, string? Colonna);

/// <summary>
/// Import degli errori di invio (rimbalzi): per ogni destinatario esclude l'email dai futuri arricchimenti,
/// riporta l'azienda a «Da valutare» e accoda «Indovina email» sul contatto.
/// </summary>
public static class ErroriInvioEndpoints
{
    public const string ColonnaPredefinita = "destinatario_originale";

    public static void MapErroriInvio(this RouteGroupBuilder g)
    {
        g.MapPost("/errori-invio/anteprima", (ErroriInvioAnteprimaRequest r) =>
        {
            var (intestazioni, _) = LeggiCsv(r.Csv ?? "");
            var suggerita = intestazioni.FirstOrDefault(h => h.Trim().Equals(ColonnaPredefinita, StringComparison.OrdinalIgnoreCase));
            return Results.Ok(new { intestazioni, colonnaSuggerita = suggerita });
        });
        g.MapPost("/errori-invio", EseguiAsync);
        g.MapInvii();
    }

    private static async Task<IResult> EseguiAsync(ErroriInvioRequest r, AppDbContext db, EntitaService entita,
        RegistroArricchimenti registro, JobWorker worker, System.Security.Claims.ClaimsPrincipal utente, CancellationToken ct)
    {
        var (intestazioni, righe) = LeggiCsv(r.Csv ?? "");
        if (intestazioni.Count == 0) return Errore.Bad("Il file è vuoto");
        var nomeColonna = string.IsNullOrWhiteSpace(r.Colonna) ? ColonnaPredefinita : r.Colonna.Trim();
        var indice = intestazioni.FindIndex(h => h.Trim().Equals(nomeColonna, StringComparison.OrdinalIgnoreCase));
        if (indice < 0) return Errore.Bad($"Colonna «{nomeColonna}» non trovata");

        var errori = new List<string>();
        var email = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < righe.Count; i++)
        {
            var valore = indice < righe[i].Length ? righe[i][indice] : null;
            var normalizzata = KeyNormalizer.Email(valore);
            if (normalizzata is null || !ValoriCampo.EmailValida(normalizzata))
            {
                errori.Add($"Riga {i + 2}: email non valida");
                continue;
            }
            if (!email.Add(normalizzata)) errori.Add($"Riga {i + 2}: email duplicata");
        }

        var contatti = await db.Contatti.Where(c => c.Email != null).ToListAsync(ct);
        var perEmail = contatti.Select(c => (Contatto: c, Email: KeyNormalizer.Email(c.Email)))
            .Where(x => x.Email is not null).GroupBy(x => x.Email!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Select(x => x.Contatto).ToList(), StringComparer.OrdinalIgnoreCase);

        var daValutare = await db.Qualifiche.FirstOrDefaultAsync(q => q.Nome == Qualifica.DaValutare, ct);
        var nonTrovate = new List<string>();
        var idContatti = new List<int>();
        var aziendeIds = new HashSet<int>();
        foreach (var indirizzo in email)
        {
            if (!perEmail.TryGetValue(indirizzo, out var trovati)) { nonTrovate.Add(indirizzo); continue; }
            foreach (var contatto in trovati)
            {
                await entita.EscludiEmailAsync(contatto, utente.Id(), ct);
                idContatti.Add(contatto.Id);
                aziendeIds.Add(contatto.AziendaId);
            }
        }

        var aziendeRiportate = 0;
        if (daValutare is not null && aziendeIds.Count > 0)
        {
            var aziende = await db.Aziende.Include(a => a.Qualifica).Where(a => aziendeIds.Contains(a.Id)).ToListAsync(ct);
            foreach (var azienda in aziende)
            {
                if (azienda.QualificaId == daValutare.Id || azienda.Qualifica?.Nome == Qualifica.NonContattabile) continue;
                azienda.QualificaId = daValutare.Id;
                azienda.Qualifica = daValutare;
                aziendeRiportate++;
            }
        }
        await db.SaveChangesAsync(ct);

        int? jobId = null;
        var arr = registro.Trova(OrigineJob.TipoIndovinaEmail);
        if (arr is not null && idContatti.Count > 0)
        {
            var job = await ArricchimentoEndpoints.CreaJobAsync(db, arr, idContatti, utente.Id(),
                $"{arr.Nome} su {idContatti.Count} contatti (errori di invio)", null, null, ct);
            worker.Sveglia();
            jobId = job.Id;
        }
        return Results.Ok(new
        {
            lette = email.Count,
            contattiTrovati = idContatti.Count,
            nonTrovate = nonTrovate.Count,
            emailNonTrovate = nonTrovate,
            aziendeRiportate,
            jobId,
            errori,
        });
    }

    internal static (List<string> Intestazioni, List<string?[]> Righe) LeggiCsv(string testo)
    {
        if (testo.Length > 0 && testo[0] == '﻿') testo = testo[1..];
        if (string.IsNullOrWhiteSpace(testo)) return ([], []);
        var cfg = new CsvConfiguration(CultureInfo.InvariantCulture)
        {
            DetectDelimiter = true,
            DetectDelimiterValues = [",", ";", "\t", "|"],
            BadDataFound = null,
            MissingFieldFound = null,
            HasHeaderRecord = false,
        };
        using var csv = new CsvReader(new StringReader(testo), cfg);
        var tutte = new List<string?[]>();
        while (csv.Read())
            tutte.Add((csv.Parser.Record ?? []).Select(x => string.IsNullOrWhiteSpace(x) ? null : x.Trim()).ToArray());
        if (tutte.Count == 0) return ([], []);
        var header = tutte[0].Select((h, i) => h ?? $"Colonna {i + 1}").ToList();
        return (header, tutte.Skip(1).Where(r => r.Any(x => x is not null)).ToList());
    }
}
