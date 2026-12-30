using System.Globalization;
using System.Text;

namespace AntiCrm.Api.Features.Report;

/// <summary>PDF tabellare A4 orizzontale, senza dipendenze native o font del sistema.
/// Usa Helvetica/WinAnsi: €, virgolette tipografiche e trattini sono resi, gli altri caratteri diventano '?'.</summary>
internal static class ReportPdf
{
    public static byte[] Genera(string titolo, RisultatoReport report)
    {
        const int perPage = 27;
        var pages = Math.Max(1, (report.Righe.Count + perPage - 1) / perPage);
        var objects = new List<string> { "", "", "", "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>" };
        var pageIds = new List<int>();
        for (var pg = 0; pg < pages; pg++)
        {
            var content = new StringBuilder();
            var width = 770.0 / report.Colonne.Count;
            Text(content, 36, 555, 15, Trunc(titolo, 90));
            Text(content, 36, 537, 9, $"{report.Total} righe · {DateTime.UtcNow:dd/MM/yyyy HH:mm} UTC");
            content.Append("0.88 G 0.6 w 36 520 m 806 520 l S 0 G\n");
            for (var j = 0; j < report.Colonne.Count; j++)
                Text(content, 38 + j * width, 505, 8, Trunc(report.Colonne[j].Etichetta, (int)(width / 4.4)));
            content.Append("0.8 G 36 496 m 806 496 l S 0 G\n");
            for (var i = pg * perPage; i < Math.Min((pg + 1) * perPage, report.Righe.Count); i++)
            {
                var y = 478 - (i % perPage) * 16;
                for (var j = 0; j < report.Colonne.Count; j++)
                    Text(content, 38 + j * width, y, 8,
                        Trunc(Convert.ToString(report.Righe[i][j], CultureInfo.InvariantCulture) ?? "", (int)(width / 4.4)));
                content.Append($"0.94 G 36 {y - 5} m 806 {y - 5} l S 0 G\n");
            }
            Text(content, 755, 24, 8, $"{pg + 1} / {pages}");
            var bytes = Encoding.Latin1.GetByteCount(content.ToString());
            var pageId = objects.Count;
            var contentId = pageId + 1;
            pageIds.Add(pageId);
            objects.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 842 595] /Resources << /Font << /F1 3 0 R >> >> /Contents {contentId} 0 R >>");
            objects.Add($"<< /Length {bytes} >>\nstream\n{content}endstream");
        }
        objects[1] = "<< /Type /Catalog /Pages 2 0 R >>";
        objects[2] = $"<< /Type /Pages /Kids [{string.Join(' ', pageIds.Select(id => $"{id} 0 R"))}] /Count {pages} >>";
        using var ms = new MemoryStream();
        void Write(string text) { var b = Encoding.Latin1.GetBytes(text); ms.Write(b, 0, b.Length); }
        Write("%PDF-1.4\n%\xE2\xE3\xCF\xD3\n");
        var offsets = new List<long> { 0 };
        for (var i = 1; i < objects.Count; i++)
        {
            offsets.Add(ms.Position);
            Write($"{i} 0 obj\n{objects[i]}\nendobj\n");
        }
        var start = ms.Position;
        Write($"xref\n0 {objects.Count}\n0000000000 65535 f \n");
        foreach (var offset in offsets.Skip(1)) Write($"{offset:0000000000} 00000 n \n");
        Write($"trailer\n<< /Size {objects.Count} /Root 1 0 R >>\nstartxref\n{start}\n%%EOF\n");
        return ms.ToArray();
    }

    /// <summary>I caratteri che WinAnsi mette in 0x80–0x9F, dove Latin-1 ha solo controlli.</summary>
    private static readonly Dictionary<char, char> WinAnsi = new()
    {
        ['€'] = '\x80', ['‚'] = '\x82', ['ƒ'] = '\x83', ['„'] = '\x84', ['…'] = '\x85', ['†'] = '\x86', ['‡'] = '\x87',
        ['ˆ'] = '\x88', ['‰'] = '\x89', ['Š'] = '\x8A', ['‹'] = '\x8B', ['Œ'] = '\x8C', ['Ž'] = '\x8E', ['‘'] = '\x91',
        ['’'] = '\x92', ['“'] = '\x93', ['”'] = '\x94', ['•'] = '\x95', ['–'] = '\x96', ['—'] = '\x97', ['˜'] = '\x98',
        ['™'] = '\x99', ['š'] = '\x9A', ['›'] = '\x9B', ['œ'] = '\x9C', ['ž'] = '\x9E', ['Ÿ'] = '\x9F',
    };

    /// <summary>Un carattere nel byte WinAnsi corrispondente (scritto poi in Latin-1, che lo copia tale e quale).</summary>
    private static char InWinAnsi(char c) =>
        c is >= ' ' and <= '~' or >= '\xA0' and <= '\xFF' ? c : WinAnsi.TryGetValue(c, out var w) ? w : '?';

    private static string Trunc(string text, int max)
    {
        var clean = new string(text.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ').Where(c => !char.IsLowSurrogate(c)).Select(InWinAnsi).ToArray());
        return clean.Length > max && max > 4 ? clean[..(max - 3)] + "..." : clean;
    }
    private static void Text(StringBuilder sb, double x, double y, int size, string text) =>
        sb.AppendFormat(CultureInfo.InvariantCulture, "BT /F1 {0} Tf {1:0.0} {2:0.0} Td ({3}) Tj ET\n",
            size, x, y, text.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)"));
}
