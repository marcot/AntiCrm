using System.Globalization;
using System.Text;
using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Export;
using AntiCrm.Api.Features.Portabilita;
using AntiCrm.Api.Features.Query;
using AntiCrm.Api.Infrastructure;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Report;

public sealed record AnteprimaRequest(DefinizioneReport Definizione, int Pagina = 1, int PerPagina = 50);
public sealed record SalvaReportRequest(string Nome, bool Condiviso, DefinizioneReport Definizione);

public static class ReportEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static void MapReport(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/report").RequireAuthorization();
        g.MapGet("/catalogo", async (AppDbContext db, CancellationToken ct) => Results.Ok(new
        {
            oggetti = await db.OggettiCustom.Where(x => x.Attivo).OrderBy(x => x.Plurale).ToListAsync(ct),
            relazioni = await db.DefinizioniRelazione.Where(x => x.Attiva).ToListAsync(ct),
        }));
        g.MapPost("/anteprima", async (AnteprimaRequest r, ReportService service, CancellationToken ct) =>
            Results.Ok(await service.EseguiAsync(r.Definizione, r.Pagina, null, ct, r.PerPagina)));
        g.MapGet("", async (AppDbContext db, HttpContext ctx, CancellationToken ct) =>
            Results.Ok(await db.ReportSalvati.Where(x => x.OwnerId == ctx.User.Id() || x.Condiviso).OrderByDescending(x => x.CreatedAt)
                .Select(x => new { x.Id, x.Nome, x.Condiviso, x.OwnerId, x.CreatedAt, x.UpdatedAt }).ToListAsync(ct)));
        g.MapGet("/{id:int}", async (int id, AppDbContext db, HttpContext ctx, CancellationToken ct) =>
        {
            var r = await db.ReportSalvati.FirstOrDefaultAsync(x => x.Id == id && (x.OwnerId == ctx.User.Id() || x.Condiviso), ct);
            return r is null ? Errore.NotFound() : Results.Ok(Dto(r));
        });
        g.MapPost("", async (SalvaReportRequest r, AppDbContext db, ReportService service, HttpContext ctx, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(r.Nome)) return Errore.Bad("Il nome del report è obbligatorio");
            await service.EseguiAsync(r.Definizione, 1, null, ct);
            var report = new ReportSalvato
            {
                Nome = r.Nome.Trim(),
                Condiviso = r.Condiviso,
                OwnerId = ctx.User.Id(),
                Definizione = JsonSerializer.Serialize(r.Definizione, Json),
            };
            db.ReportSalvati.Add(report);
            await db.SaveChangesAsync(ct);
            return Results.Ok(Dto(report));
        });
        g.MapPut("/{id:int}", async (int id, SalvaReportRequest r, AppDbContext db, ReportService service, HttpContext ctx, CancellationToken ct) =>
        {
            var report = await db.ReportSalvati.FindAsync([id], ct);
            if (report is null) return Errore.NotFound();
            if (report.OwnerId != ctx.User.Id()) return Errore.Forbidden("Puoi modificare solo i tuoi report");
            if (string.IsNullOrWhiteSpace(r.Nome)) return Errore.Bad("Il nome è obbligatorio");
            await service.EseguiAsync(r.Definizione, 1, null, ct);
            report.Nome = r.Nome.Trim(); report.Condiviso = r.Condiviso; report.Definizione = JsonSerializer.Serialize(r.Definizione, Json);
            await db.SaveChangesAsync(ct);
            return Results.Ok(Dto(report));
        });
        g.MapDelete("/{id:int}", async (int id, AppDbContext db, HttpContext ctx, CancellationToken ct) =>
        {
            var report = await db.ReportSalvati.FindAsync([id], ct);
            if (report is null) return Errore.NotFound();
            if (report.OwnerId != ctx.User.Id()) return Errore.Forbidden("Puoi eliminare solo i tuoi report");
            db.ReportSalvati.Remove(report);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });
        g.MapPost("/{id:int}/export", async (int id, string format, AppDbContext db, ReportService service, HttpContext ctx, CancellationToken ct) =>
        {
            if (format is not ("csv" or "xlsx" or "pdf")) return Errore.Bad("Formato non supportato");
            var report = await db.ReportSalvati.FirstOrDefaultAsync(x => x.Id == id && (x.OwnerId == ctx.User.Id() || x.Condiviso), ct);
            if (report is null) return Errore.NotFound();
            var spec = JsonSerializer.Deserialize<DefinizioneReport>(report.Definizione, Json) ?? throw new QueryException("Definizione non valida");
            if (format == "pdf" && spec.Colonne.Count + spec.Raggruppamento.Count + spec.Misure.Count > 8) return Errore.Bad("Per il PDF scegli al massimo 8 colonne");
            var result = await service.EseguiAsync(spec, 1, format == "pdf" ? 300 : 10_000, ct);
            var nome = new string(report.Nome.Normalize(NormalizationForm.FormD).Where(c => char.IsAsciiLetterOrDigit(c) || c == '-').Take(40).ToArray());
            var filename = $"{(nome.Length == 0 ? "report" : nome)}.{format}";
            byte[] bytes = format switch
            {
                "csv" => Csv(result),
                "xlsx" => Xlsx(result),
                _ => ReportPdf.Genera(report.Nome, result),
            };
            if (bytes.Length > 15_000_000) return Errore.Bad("File troppo grande: aggiungi un filtro");
            return Results.File(bytes, format switch
            {
                "csv" => "text/csv; charset=utf-8",
                "xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                _ => "application/pdf",
            }, filename);
        });

        // Portabilità tra ambienti: solo Admin. Il file usa nomi, non id del database locale.
        g.MapGet("/{id:int}/esporta", async (int id, AppDbContext db, HttpContext ctx, CancellationToken ct) =>
        {
            var r = await db.ReportSalvati.FirstOrDefaultAsync(x => x.Id == id && (x.OwnerId == ctx.User.Id() || x.Condiviso), ct);
            if (r is null) return Errore.NotFound();
            var spec = JsonSerializer.Deserialize<DefinizioneReport>(r.Definizione, Json) ?? throw new QueryException("Definizione non valida");
            try
            {
                var nodo = JsonSerializer.SerializeToNode(spec, Json)!;
                return ScambioPortabile.Risposta(ScambioPortabile.FormatoReport, r.Nome, r.Condiviso, await ScambioPortabile.EsportaAsync(db, nodo, ct));
            }
            catch (PortabilitaException e) { return ErroreImport(e); }
        }).RequireAuthorization(p => p.RequireRole(Ruoli.Admin));
        g.MapPost("/importa", async (JsonElement corpo, ReportService service, AppDbContext db, HttpContext ctx, CancellationToken ct) =>
        {
            try
            {
                var busta = ScambioPortabile.Leggi(corpo, ScambioPortabile.FormatoReport);
                var nodo = await ScambioPortabile.RisolviAsync(db, busta.Definizione, ct);
                var spec = nodo.Deserialize<DefinizioneReport>(Json) ?? throw new QueryException("Definizione non valida");
                await service.EseguiAsync(spec, 1, null, ct);
                var owner = ctx.User.Id();
                var nome = await ScambioPortabile.NomeLiberoAsync(n => db.ReportSalvati.AnyAsync(x => x.OwnerId == owner && x.Nome == n, ct), busta.Nome);
                var report = new ReportSalvato
                {
                    Nome = nome, Condiviso = busta.Condiviso, OwnerId = owner, Definizione = JsonSerializer.Serialize(spec, Json),
                };
                db.ReportSalvati.Add(report);
                await db.SaveChangesAsync(ct);
                return Results.Ok(Dto(report));
            }
            catch (PortabilitaException e) { return ErroreImport(e); }
        }).RequireAuthorization(p => p.RequireRole(Ruoli.Admin));
    }

    private static IResult ErroreImport(PortabilitaException e) =>
        e.Mancanti.Count == 0 ? Errore.Bad(e.Message)
            : Errore.Bad(e.Message, new Dictionary<string, string[]> { ["riferimenti"] = e.Mancanti.ToArray() });


    private static object Dto(ReportSalvato r) => new
    {
        r.Id,
        r.Nome,
        r.Condiviso,
        r.OwnerId,
        r.UpdatedAt,
        definizione = JsonSerializer.Deserialize<DefinizioneReport>(r.Definizione, Json)
    };

    private static byte[] Csv(RisultatoReport r)
    {
        var sb = new StringBuilder();
        sb.Append(string.Join(',', r.Colonne.Select(c => ExportEndpoints.Quote($"{c.Istanza} · {c.Etichetta}")))).Append("\r\n");
        foreach (var row in r.Righe)
        {
            for (var i = 0; i < r.Colonne.Count; i++)
            {
                if (i > 0) sb.Append(',');
                if (row[i] is null) continue;
                var text = Convert.ToString(row[i], CultureInfo.InvariantCulture) ?? "";
                sb.Append(r.Colonne[i].Tipo == "Numero" && double.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out _)
                    ? text : ExportEndpoints.Quote(ExportEndpoints.AntiFormula(text)));
            }
            sb.Append("\r\n");
            if (sb.Length > 15_000_000) throw new QueryException("CSV troppo grande: aggiungi un filtro");
        }
        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(sb.ToString())];
    }

    private static byte[] Xlsx(RisultatoReport r)
    {
        using var workbook = new XLWorkbook();
        var ws = workbook.AddWorksheet("Dati");
        for (var i = 0; i < r.Colonne.Count; i++) ws.Cell(1, i + 1).Value = $"{r.Colonne[i].Istanza} · {r.Colonne[i].Etichetta}";
        for (var ri = 0; ri < r.Righe.Count; ri++)
            for (var ci = 0; ci < r.Colonne.Count; ci++)
            {
                var value = r.Righe[ri][ci];
                if (value is null) continue;
                var cell = ws.Cell(ri + 2, ci + 1);
                if (r.Colonne[ci].Tipo == "Numero" && double.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Any, CultureInfo.InvariantCulture, out var number))
                    cell.Value = number;
                else { cell.SetValue(Convert.ToString(value, CultureInfo.InvariantCulture) ?? ""); cell.Style.NumberFormat.Format = "@"; }
            }
        ws.Range(1, 1, 1, r.Colonne.Count).Style.Font.Bold = true;
        ws.SheetView.FreezeRows(1);
        ws.Columns(1, r.Colonne.Count).AdjustToContents(1, Math.Min(r.Righe.Count + 1, 100), 8, 50);
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }
}
