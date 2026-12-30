using System.Globalization;
using System.Text;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Entita;
using AntiCrm.Api.Features.Query;
using AntiCrm.Api.Features.Recenti;
using AntiCrm.Api.Features.Viste;
using AntiCrm.Api.Infrastructure;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Export;

public sealed record ExportRequest(EntityQuery? Query, int? VistaId);

public static class ExportEndpoints
{
    public static readonly TimeZoneInfo Roma = TimeZoneInfo.FindSystemTimeZoneById("Europe/Rome");

    public static void MapExport(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api").RequireAuthorization();
        g.MapPost("/aziende/export", (string format, ExportRequest r, HttpContext ctx, AppDbContext db, QueryService qs,
            VisualizzazioniRecentiService recenti, CancellationToken ct) =>
            Esporta(EntitaTipo.Azienda, format, r, ctx, db, qs, recenti, ct));
        g.MapPost("/contatti/export", (string format, ExportRequest r, HttpContext ctx, AppDbContext db, QueryService qs,
            VisualizzazioniRecentiService recenti, CancellationToken ct) =>
            Esporta(EntitaTipo.Contatto, format, r, ctx, db, qs, recenti, ct));
        g.MapPost("/oggetti/{tipo:int}/export", (int tipo, string format, ExportRequest r, HttpContext ctx, AppDbContext db, QueryService qs,
            VisualizzazioniRecentiService recenti, CancellationToken ct) =>
            EsportaCustom(tipo, format, r, ctx, db, qs, recenti, ct));
    }

    private static async Task<IResult> Esporta(EntitaTipo entita, string format, ExportRequest r, HttpContext ctx, AppDbContext db,
        QueryService qs, VisualizzazioniRecentiService recenti, CancellationToken ct)
    {
        if (format is not ("csv" or "xlsx")) return Errore.Bad("Formato non supportato: usa csv o xlsx");
        var nome = entita == EntitaTipo.Azienda ? "aziende" : "contatti";
        var query = r.Query;
        if (r.VistaId is { } vid)
        {
            var me = ctx.User.Id();
            var v = await db.Viste.FirstOrDefaultAsync(x => x.Id == vid && (x.OwnerId == me || x.Condivisa), ct);
            if (v is null) return Errore.NotFound("Vista non trovata");
            query ??= VisteEndpoints.Definizione(v);
            nome = Slug(v.Nome);
        }
        query ??= new EntityQuery();
        IReadOnlyList<int>? ordineRecenti = null;
        if (query.Recenti)
        {
            ordineRecenti = await recenti.IdsAsync(ctx.User.Id(), entita == EntitaTipo.Azienda
                ? VisualizzazioniRecentiService.TipoAzienda : VisualizzazioniRecentiService.TipoContatto, null, ct);
            query = query with
            {
                Ids = query.Ids is { } selezionati
                    ? selezionati.Intersect(ordineRecenti).ToList()
                    : ordineRecenti.ToList(),
            };
        }
        var sql = new SqlQuery(await qs.CatalogoAsync(entita, ct), entita, query, qs.Visibilita, ordineRecenti);
        var cols = sql.ColonneSelezionate();
        var utenti = await db.Users.ToDictionaryAsync(u => u.Id, u => u.NomeVisualizzato == "" ? u.Email! : u.NomeVisualizzato, ct);
        var file = $"{nome}-{TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Roma):yyyyMMdd-HHmm}.{format}";

        var righe = qs.LeggiAsync(sql, cols, paged: false, ct);
        if (format == "csv")
        {
            var bytes = await CsvAsync(cols, righe, utenti, ct);
            return Results.File(bytes, "text/csv; charset=utf-8", file);
        }
        var xlsx = await XlsxAsync(cols, righe, utenti, ct);
        return Results.File(xlsx, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", file);
    }

    private static async Task<IResult> EsportaCustom(int tipo, string format, ExportRequest r, HttpContext ctx, AppDbContext db,
        QueryService qs, VisualizzazioniRecentiService recenti, CancellationToken ct)
    {
        if (format is not ("csv" or "xlsx")) return Errore.Bad("Formato non supportato: usa csv o xlsx");
        var oggetto = await db.OggettiCustom.FirstOrDefaultAsync(o => o.Id == tipo && o.Attivo, ct);
        if (oggetto is null) return Errore.NotFound();
        var query = r.Query;
        var nome = oggetto.Codice;
        if (r.VistaId is { } vid)
        {
            var me = ctx.User.Id();
            var vista = await db.VisteOggetto.FirstOrDefaultAsync(v => v.Id == vid && v.OggettoCustomId == tipo && (v.OwnerId == me || v.Condivisa), ct);
            if (vista is null) return Errore.NotFound("Vista non trovata");
            query ??= VisteOggettoEndpoints.Definizione(vista);
            nome = Slug(vista.Nome);
        }
        var cat = await CatalogoBuilder.BuildCustomAsync(db, tipo, qs.Visibilita, ct: ct);
        query ??= new EntityQuery();
        IReadOnlyList<int>? ordineRecenti = null;
        if (query.Recenti)
        {
            ordineRecenti = await recenti.IdsAsync(ctx.User.Id(), VisualizzazioniRecentiService.TipoOggetto, tipo, ct);
            query = query with
            {
                Ids = query.Ids is { } selezionati
                    ? selezionati.Intersect(ordineRecenti).ToList()
                    : ordineRecenti.ToList(),
            };
        }
        var sql = new SqlQuery(cat, tipo, query, qs.Visibilita, ordineRecenti);
        var cols = sql.ColonneSelezionate();
        if (cols.Count == 0) return Errore.Bad("Scegli almeno una colonna da esportare");
        var utenti = await db.Users.ToDictionaryAsync(u => u.Id, u => u.NomeVisualizzato == "" ? u.Email! : u.NomeVisualizzato, ct);
        var file = $"{nome}-{TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Roma):yyyyMMdd-HHmm}.{format}";
        var righe = qs.LeggiAsync(sql, cols, paged: false, ct);
        return format == "csv"
            ? Results.File(await CsvAsync(cols, righe, utenti, ct), "text/csv; charset=utf-8", file)
            : Results.File(await XlsxAsync(cols, righe, utenti, ct), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", file);
    }

    private static string Slug(string s)
    {
        var sb = new StringBuilder();
        foreach (var c in KeyNormalizer.SenzaAccenti(s.ToLowerInvariant()))
            sb.Append(char.IsAsciiLetterOrDigit(c) ? c : '-');
        var r = sb.ToString().Trim('-');
        while (r.Contains("--")) r = r.Replace("--", "-");
        return r.Length == 0 ? "export" : r;
    }

    /// <summary>
    /// CSV: virgola, CRLF, UTF-8 con BOM; testo sempre tra virgolette (virgolette interne raddoppiate);
    /// numeri e date senza virgolette; protezione dalla formula injection sui testi.
    /// </summary>
    public static async Task<byte[]> CsvAsync(IReadOnlyList<Colonna> cols, IAsyncEnumerable<Dictionary<string, object?>> righe,
        IReadOnlyDictionary<string, string> utenti, CancellationToken ct)
    {
        var sb = new StringBuilder();
        sb.Append(string.Join(",", cols.Select(c => Quote(c.Label)))).Append("\r\n");
        await foreach (var r in righe.WithCancellation(ct))
        {
            for (var i = 0; i < cols.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(CsvCell(cols[i], r.GetValueOrDefault(cols[i].Key), utenti));
            }
            sb.Append("\r\n");
        }
        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(sb.ToString())];
    }

    private static string CsvCell(Colonna c, object? v, IReadOnlyDictionary<string, string> utenti)
    {
        if (v is null) return c.Tipo is TipoColonna.Numero or TipoColonna.Data ? "" : "\"\"";
        return c.Tipo switch
        {
            TipoColonna.Numero => Convert.ToDouble(v, CultureInfo.InvariantCulture).ToString("0.##########", CultureInfo.InvariantCulture),
            TipoColonna.Data => FormatData(v),
            TipoColonna.Booleano => Quote(v is true ? "Sì" : "No"),
            TipoColonna.Utente => Quote(utenti.GetValueOrDefault(v.ToString()!, v.ToString()!)),
            _ => Quote(AntiFormula(Convert.ToString(v, CultureInfo.InvariantCulture) ?? "")),
        };
    }

    public static string Quote(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";

    /// <summary>Un testo che inizia con = + - @ verrebbe interpretato come formula da Excel.</summary>
    public static string AntiFormula(string s) =>
        s.Length > 0 && s[0] is '=' or '+' or '-' or '@' or '\t' or '\r' ? "'" + s : s;

    private static string FormatData(object v) => v is DateTime d
        ? TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(d, DateTimeKind.Utc), Roma).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
        : v.ToString() ?? "";

    public static async Task<byte[]> XlsxAsync(IReadOnlyList<Colonna> cols, IAsyncEnumerable<Dictionary<string, object?>> righe,
        IReadOnlyDictionary<string, string> utenti, CancellationToken ct)
    {
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("Dati");
        for (var i = 0; i < cols.Count; i++) ws.Cell(1, i + 1).Value = cols[i].Label;
        var header = ws.Range(1, 1, 1, Math.Max(cols.Count, 1));
        header.Style.Font.Bold = true;
        var row = 1;
        await foreach (var r in righe.WithCancellation(ct))
        {
            row++;
            for (var i = 0; i < cols.Count; i++)
            {
                var cell = ws.Cell(row, i + 1);
                var v = r.GetValueOrDefault(cols[i].Key);
                if (v is null) continue;
                switch (cols[i].Tipo)
                {
                    case TipoColonna.Numero:
                        cell.Value = Convert.ToDouble(v, CultureInfo.InvariantCulture);
                        cell.Style.NumberFormat.Format = "#,##0.##";
                        break;
                    case TipoColonna.Data when v is string giorno && DateTime.TryParseExact(giorno, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var g):
                        cell.Value = g;
                        cell.Style.NumberFormat.Format = "dd/mm/yyyy";
                        break;
                    case TipoColonna.Data when v is DateTime d:
                        cell.Value = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(d, DateTimeKind.Utc), Roma);
                        cell.Style.NumberFormat.Format = "dd/mm/yyyy hh:mm";
                        break;
                    case TipoColonna.Booleano:
                        cell.Value = v is true ? "Sì" : "No";
                        break;
                    case TipoColonna.Utente:
                        cell.Value = utenti.GetValueOrDefault(v.ToString()!, v.ToString()!);
                        break;
                    default:
                        // Sempre testo: P.IVA e chiavi mantengono gli zeri iniziali.
                        cell.SetValue(Convert.ToString(v, CultureInfo.InvariantCulture) ?? "");
                        cell.Style.NumberFormat.Format = "@";
                        break;
                }
            }
        }
        if (cols.Count > 0)
        {
            ws.Range(1, 1, Math.Max(row, 1), cols.Count).SetAutoFilter();
            ws.SheetView.FreezeRows(1);
            ws.Columns(1, cols.Count).AdjustToContents(1, Math.Min(row, 200), 8, 60);
        }
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }
}
