using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Entita;
using AntiCrm.Api.Features.Export;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Import;

public sealed class ConfrontoException(string messaggio) : Exception(messaggio);

/// <summary>
/// Confronto fra il file di un lotto e le Aziende in AntiCrm, per Partita IVA. Produce un Excel con:
/// Riepilogo, righe solo in AntiCrm, righe solo nel foglio, e le corrispondenze con differenze (celle evidenziate).
/// Usa il mapping del lotto e le sue trasformazioni, senza scrivere nulla.
/// </summary>
public sealed class ConfrontoPartitaIva(AppDbContext db)
{
    private const string ColPiva = "azienda.partitaIva";

    /// <summary>Un campo confrontato: la colonna del foglio, la sua etichetta e la chiave dell'Azienda in AntiCrm.</summary>
    private sealed record Campo(string Chiave, string Etichetta, int Colonna, Trasformazione? Trasf);

    public async Task<byte[]> GeneraAsync(ImportConfig cfg, Tabella tab, CancellationToken ct)
    {
        var colPiva = cfg.Mapping.FirstOrDefault(m => m.Target == ColPiva)?.Colonna
            ?? throw new ConfrontoException("Il lotto non associa la colonna Partita IVA");
        var trasf = (cfg.Trasformazioni ?? []).ToDictionary(t => t.Colonna);
        var campi = cfg.Mapping
            .Where(m => m.Target.StartsWith("azienda.") && m.Target is not (ColPiva or "azienda.crmKey") && !m.Target.StartsWith("azienda.chiave."))
            .GroupBy(m => m.Target).Select(g => g.Last())
            .Select(m => new Campo(m.Target[8..],
                m.Colonna < tab.Intestazioni.Count ? tab.Intestazioni[m.Colonna] : m.Target,
                m.Colonna, trasf.GetValueOrDefault(m.Colonna)))
            .ToList();

        var rif = await Riferimenti.LoadAsync(db, ct);
        var aziende = await db.Aziende.AsNoTracking().Include(a => a.Qualifica).ToListAsync(ct);
        var dbPerPiva = new Dictionary<string, Azienda>();
        var pivaDuplicateDb = 0;
        foreach (var a in aziende)
        {
            if (KeyNormalizer.PartitaIva(a.PartitaIva) is not { } p) continue;
            if (!dbPerPiva.TryAdd(p, a)) pivaDuplicateDb++;
        }

        // Dal foglio: la prima riga per Partita IVA; le successive sono duplicate e vengono contate.
        var filePerPiva = new Dictionary<string, (int Riga, string?[] Valori)>();
        var senzaPiva = 0;
        var pivaDuplicateFile = 0;
        for (var i = 0; i < tab.Righe.Count; i++)
        {
            var riga = tab.Righe[i];
            var raw = colPiva < riga.Length ? riga[colPiva] : null;
            if (KeyNormalizer.PartitaIva(raw) is not { } p) { senzaPiva++; continue; }
            if (!filePerPiva.TryAdd(p, (i + 2, riga))) pivaDuplicateFile++;
        }

        var soloDb = dbPerPiva.Where(kv => !filePerPiva.ContainsKey(kv.Key)).OrderBy(kv => kv.Key).ToList();
        var soloFile = filePerPiva.Where(kv => !dbPerPiva.ContainsKey(kv.Key)).OrderBy(kv => kv.Value.Riga).ToList();
        var corrispondenze = filePerPiva.Where(kv => dbPerPiva.ContainsKey(kv.Key)).OrderBy(kv => kv.Value.Riga).ToList();

        // Tutti i campi di ogni corrispondenza: il foglio evidenzia solo quelli diversi.
        var differenze = new List<(int Riga, string Piva, Azienda Db, List<(Campo Campo, string? Db, string? File, bool Diverso)> Campi)>();
        var identiche = 0;
        foreach (var (piva, (riga, valori)) in corrispondenze)
        {
            var azienda = dbPerPiva[piva];
            var confronti = campi.Select(c =>
            {
                var dbVal = EntityWriter.LeggiAzienda(azienda, c.Chiave, rif);
                var fileVal = ValoreFile(valori, c);
                return (Campo: c, Db: dbVal, File: fileVal, Diverso: !Uguali(dbVal, fileVal));
            }).ToList();
            if (confronti.Any(x => x.Diverso)) differenze.Add((riga, piva, azienda, confronti));
            else identiche++;
        }

        using var wb = new XLWorkbook();
        ScriviRiepilogo(wb, cfg, tab, campi, senzaPiva, pivaDuplicateFile, pivaDuplicateDb, dbPerPiva.Count, soloDb.Count,
            soloFile.Count, differenze.Count, identiche);
        ScriviSoloDb(wb, soloDb, campi, rif);
        ScriviSoloFile(wb, soloFile, campi, tab, colPiva);
        ScriviDifferenze(wb, differenze);

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    /// <summary>Valore del foglio per un campo, con le trasformazioni del lotto (stessa regola dell'import).</summary>
    private static string? ValoreFile(string?[] valori, Campo c)
    {
        var raw = c.Colonna < valori.Length ? valori[c.Colonna] : null;
        if (c.Trasf is not { } t) return raw;
        var chiave = t.Mappa.Keys.FirstOrDefault(k => string.Equals(k.Trim(), raw?.Trim() ?? "", StringComparison.OrdinalIgnoreCase));
        return chiave is not null ? t.Mappa[chiave] : t.AltriVuoti ? null : raw;
    }

    private static string? Norm(string? v) =>
        string.IsNullOrWhiteSpace(v) ? null : string.Join(' ', v.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Confronto tollerante: spazi e maiuscole ignorati; i numeri in formato italiano o invariante sono confrontati come valori.</summary>
    private static bool Uguali(string? a, string? b)
    {
        a = Norm(a);
        b = Norm(b);
        if (a is null || b is null) return a is null && b is null;
        if (NumeriItaliani.Parse(a) is { } x && NumeriItaliani.Parse(b) is { } y) return x == y;
        return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }

    private static string Testo(string? v) => ExportEndpoints.AntiFormula(v ?? "");

    private static void Intestazioni(IXLWorksheet ws, IEnumerable<string> titoli)
    {
        var colonna = 1;
        foreach (var t in titoli)
        {
            ws.Cell(1, colonna++).Value = t;
        }
        ws.Row(1).Style.Font.Bold = true;
        ws.SheetView.FreezeRows(1);
    }

    private static void ScriviRiepilogo(XLWorkbook wb, ImportConfig cfg, Tabella tab, List<Campo> campi, int senzaPiva,
        int pivaDuplicateFile, int pivaDuplicateDb, int aziendeDb, int soloDb, int soloFile, int conDifferenze, int identiche)
    {
        var ws = wb.Worksheets.Add("Riepilogo");
        var righe = new (string Voce, object? Valore)[]
        {
            ("File", cfg.NomeFile),
            ("Foglio", cfg.Foglio ?? "primo foglio"),
            ("Righe nel foglio", tab.Righe.Count),
            ("Righe senza Partita IVA", senzaPiva),
            ("Partite IVA duplicate nel foglio (conteggiate una volta)", pivaDuplicateFile),
            ("Aziende in AntiCrm con Partita IVA", aziendeDb),
            ("Partite IVA duplicate in AntiCrm (escluse dal confronto)", pivaDuplicateDb),
            ("Solo in AntiCrm", soloDb),
            ("Solo nel foglio", soloFile),
            ("Corrispondenze con differenze", conDifferenze),
            ("Corrispondenze identiche", identiche),
            ("Campi confrontati", string.Join(", ", campi.Select(c => c.Etichetta))),
        };
        ws.Cell(1, 1).Value = "Voce";
        ws.Cell(1, 2).Value = "Valore";
        ws.Row(1).Style.Font.Bold = true;
        for (var i = 0; i < righe.Length; i++)
        {
            ws.Cell(i + 2, 1).Value = righe[i].Voce;
            var v = righe[i].Valore;
            if (v is string s) ws.Cell(i + 2, 2).Value = Testo(s);
            else if (v is int n) ws.Cell(i + 2, 2).Value = n;
        }
        ws.Columns().AdjustToContents();
    }

    private static void ScriviSoloDb(XLWorkbook wb, List<KeyValuePair<string, Azienda>> righe, List<Campo> campi, Riferimenti rif)
    {
        var ws = wb.Worksheets.Add("Solo in AntiCrm");
        Intestazioni(ws, ["P.IVA", "CRM key", "Ragione sociale", .. campi.Select(c => c.Etichetta)]);
        var r = 2;
        foreach (var (piva, a) in righe)
        {
            ws.Cell(r, 1).Value = Testo(piva);
            ws.Cell(r, 2).Value = Testo(a.CrmKey);
            ws.Cell(r, 3).Value = Testo(a.RagioneSociale);
            for (var i = 0; i < campi.Count; i++) ws.Cell(r, 4 + i).Value = Testo(EntityWriter.LeggiAzienda(a, campi[i].Chiave, rif));
            r++;
        }
        ws.Columns().AdjustToContents();
    }

    private static void ScriviSoloFile(XLWorkbook wb, List<KeyValuePair<string, (int Riga, string?[] Valori)>> righe,
        List<Campo> campi, Tabella tab, int colPiva)
    {
        var ws = wb.Worksheets.Add("Solo nel foglio");
        Intestazioni(ws, ["Riga foglio", "P.IVA", .. campi.Select(c => c.Etichetta)]);
        var r = 2;
        foreach (var (piva, (riga, valori)) in righe)
        {
            ws.Cell(r, 1).Value = riga;
            ws.Cell(r, 2).Value = Testo(piva);
            for (var i = 0; i < campi.Count; i++) ws.Cell(r, 3 + i).Value = Testo(ValoreFile(valori, campi[i]));
            r++;
        }
        ws.Columns().AdjustToContents();
    }

    private static void ScriviDifferenze(XLWorkbook wb,
        List<(int Riga, string Piva, Azienda Db, List<(Campo Campo, string? Db, string? File, bool Diverso)> Campi)> righe)
    {
        var ws = wb.Worksheets.Add("Differenze");
        // Per ogni campo due colonne: il valore in AntiCrm e quello nel foglio. Le celle diverse sono evidenziate.
        var titoli = new List<string> { "Riga foglio", "P.IVA", "CRM key", "Ragione sociale" };
        var campi = righe.Count > 0 ? righe[0].Campi.Select(x => x.Campo).ToList() : [];
        foreach (var c in campi) { titoli.Add($"{c.Etichetta} — AntiCrm"); titoli.Add($"{c.Etichetta} — foglio"); }
        Intestazioni(ws, titoli);
        var r = 2;
        foreach (var (riga, piva, a, confronti) in righe)
        {
            ws.Cell(r, 1).Value = riga;
            ws.Cell(r, 2).Value = Testo(piva);
            ws.Cell(r, 3).Value = Testo(a.CrmKey);
            ws.Cell(r, 4).Value = Testo(a.RagioneSociale);
            for (var i = 0; i < confronti.Count; i++)
            {
                var c = confronti[i];
                var colDb = 5 + 2 * i;
                ws.Cell(r, colDb).Value = Testo(c.Db);
                ws.Cell(r, colDb + 1).Value = Testo(c.File);
                if (c.Diverso)
                {
                    ws.Cell(r, colDb).Style.Fill.BackgroundColor = XLColor.Yellow;
                    ws.Cell(r, colDb + 1).Style.Fill.BackgroundColor = XLColor.Yellow;
                }
            }
            r++;
        }
        ws.Columns().AdjustToContents();
    }
}
