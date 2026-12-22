using System.Globalization;
using System.Text;
using ClosedXML.Excel;
using CsvHelper;
using CsvHelper.Configuration;

namespace AntiCrm.Api.Features.Import;

public sealed record Foglio(string Nome, int Righe);

/// <summary>Tabella letta da un file: intestazioni e righe come testo. Le formule restituiscono il valore in cache.</summary>
public sealed class Tabella
{
    public required List<string> Intestazioni { get; init; }
    public required List<string?[]> Righe { get; init; }
    /// <summary>Per colonna: true se tutte le celle valorizzate sono formule.</summary>
    public required bool[] SoloFormule { get; init; }
    /// <summary>Per colonna: la formula della prima cella con formula, in notazione A1 (da mostrare) e R1C1 (da tradurre).</summary>
    public required string?[] FormulaA1 { get; init; }
    public required string?[] FormulaR1C1 { get; init; }
}

public static class FileReader
{
    public static bool IsExcel(string path) => Path.GetExtension(path).ToLowerInvariant() is ".xlsx" or ".xlsm";

    public static List<Foglio> Fogli(string path)
    {
        if (!IsExcel(path)) return [new Foglio("CSV", LeggiCsv(path).Righe.Count)];
        using var wb = new XLWorkbook(path);
        return wb.Worksheets.Select(ws => new Foglio(ws.Name, Math.Max(0, (ws.LastRowUsed()?.RowNumber() ?? 1) - 1))).ToList();
    }

    public static Tabella Leggi(string path, string? foglio)
    {
        if (!IsExcel(path)) return LeggiCsv(path);
        using var wb = new XLWorkbook(path);
        var ws = foglio is null ? wb.Worksheet(1) : wb.Worksheets.FirstOrDefault(w => w.Name == foglio)
            ?? throw new InvalidOperationException($"Foglio \"{foglio}\" non trovato");
        var lastCol = ws.LastColumnUsed()?.ColumnNumber() ?? 0;
        var lastRow = ws.LastRowUsed()?.RowNumber() ?? 0;
        var intestazioni = new List<string>();
        for (var c = 1; c <= lastCol; c++)
            intestazioni.Add(Testo(ws.Cell(1, c)) ?? $"Colonna {c}");
        // Colonne finali senza intestazione e senza dati non servono
        while (intestazioni.Count > 0 && string.IsNullOrWhiteSpace(Testo(ws.Cell(1, intestazioni.Count)))
               && ws.Column(intestazioni.Count).CellsUsed().Count() <= 1)
            intestazioni.RemoveAt(intestazioni.Count - 1);

        var n = intestazioni.Count;
        var formule = new int[n];
        var valorizzateNonFormula = new int[n];
        var formulaA1 = new string?[n];
        var formulaR1C1 = new string?[n];
        var righe = new List<string?[]>();
        for (var r = 2; r <= lastRow; r++)
        {
            var row = new string?[n];
            var vuota = true;
            for (var c = 0; c < n; c++)
            {
                var cell = ws.Cell(r, c + 1);
                var v = Testo(cell);
                row[c] = v;
                if (cell.HasFormula)
                {
                    // R1C1 rende i riferimenti relativi alla riga: la stessa formula vale per tutte le righe.
                    formulaA1[c] ??= cell.FormulaA1;
                    formulaR1C1[c] ??= cell.FormulaR1C1;
                    formule[c]++;
                }
                else if (v is not null)
                {
                    valorizzateNonFormula[c]++;
                }
                if (v is null) continue;
                vuota = false;
            }
            if (!vuota) righe.Add(row);
        }
        return new Tabella
        {
            Intestazioni = intestazioni,
            Righe = righe,
            // Colonna di sole formule: ne ha almeno una e nessun valore scritto a mano. Il valore in cache può
            // mancare (file generati da altre librerie): in quel caso la colonna resta riconoscibile come formula.
            SoloFormule = Enumerable.Range(0, n).Select(c => formule[c] > 0 && valorizzateNonFormula[c] == 0).ToArray(),
            FormulaA1 = formulaA1,
            FormulaR1C1 = formulaR1C1,
        };
    }

    private static string? Testo(IXLCell cell)
    {
        XLCellValue v;
        try { v = cell.HasFormula ? cell.CachedValue : cell.Value; }
        catch (Exception) { return null; }
        string? s = v.Type switch
        {
            XLDataType.Blank => null,
            XLDataType.Text => v.GetText(),
            XLDataType.Number => v.GetNumber().ToString("0.##########", CultureInfo.InvariantCulture),
            XLDataType.Boolean => v.GetBoolean() ? "true" : "false",
            XLDataType.DateTime => v.GetDateTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            XLDataType.TimeSpan => v.GetTimeSpan().ToString(),
            XLDataType.Error => null,
            _ => v.ToString(CultureInfo.InvariantCulture),
        };
        return string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    }

    private static Tabella LeggiCsv(string path)
    {
        var bytes = File.ReadAllBytes(path);
        string text;
        try { text = new UTF8Encoding(false, true).GetString(bytes); }
        catch (DecoderFallbackException) { text = Encoding.Latin1.GetString(bytes); }
        if (text.Length > 0 && text[0] == '﻿') text = text[1..];

        var cfg = new CsvConfiguration(CultureInfo.InvariantCulture)
        {
            DetectDelimiter = true,
            DetectDelimiterValues = [",", ";", "\t", "|"],
            BadDataFound = null,
            MissingFieldFound = null,
            HasHeaderRecord = false,
        };
        using var csv = new CsvReader(new StringReader(text), cfg);
        var all = new List<string?[]>();
        while (csv.Read())
        {
            var rec = csv.Parser.Record ?? [];
            all.Add(rec.Select(x => string.IsNullOrWhiteSpace(x) ? null : x.Trim()).ToArray());
        }
        if (all.Count == 0) return new Tabella { Intestazioni = [], Righe = [], SoloFormule = [], FormulaA1 = [], FormulaR1C1 = [] };
        var header = all[0].Select((h, i) => h ?? $"Colonna {i + 1}").ToList();
        var righe = all.Skip(1)
            .Where(r => r.Any(x => x is not null))
            .Select(r => Enumerable.Range(0, header.Count).Select(i => i < r.Length ? r[i] : null).ToArray())
            .ToList();
        return new Tabella
        {
            Intestazioni = header,
            Righe = righe,
            SoloFormule = new bool[header.Count],
            FormulaA1 = new string?[header.Count],
            FormulaR1C1 = new string?[header.Count],
        };
    }
}
