using System.Diagnostics;
using System.Text;
using AntiCrm.Enrichment.Text;
using Xunit.Abstractions;

namespace AntiCrm.Enrichment.Tests;

/// <summary>
/// Regressione prestazionale: HtmlToText/StripTags devono restare lineari su HTML ostile (blocchi mai chiusi, tag
/// annidati, '&lt;' senza '&gt;', attributi enormi). Prima la regex con backreference era quadratica
/// (64 KB di &lt;script&gt; = 2 s, 200 KB = 35 s). L'HTML scaricato può arrivare a 8 MB.
/// </summary>
public class TextUtilHtmlOstileTests(ITestOutputHelper output)
{
    private static string Ripeti(string pezzo, int caratteri)
    {
        var sb = new StringBuilder(caratteri + pezzo.Length);
        while (sb.Length < caratteri) sb.Append(pezzo);
        return sb.ToString();
    }

    private static readonly string[] Nomi =
    [
        "script-aperti", "script-con-spazio", "script-con-attributo", "svg-aperti", "style-aperti", "noscript-aperti",
        "misti-annidati", "chiusure-senza-aperture", "minore-senza-maggiore", "minore-testo", "attributo-enorme",
        "attributo-enorme-chiuso", "spazi-e-a-capo", "br-con-spazi", "annidati-chiusi", "parentesi",
        "script-spazio-un-solo-gt", "svg-spazio-un-solo-gt", "style-spazio-un-solo-gt", "noscript-spazio-un-solo-gt",
        "minore-un-solo-gt", "script-aperti-un-solo-chiuso",
    ];

    private static string Genera(string nome, int n) => nome switch
    {
        "script-aperti" => Ripeti("<script>", n),
        "script-con-spazio" => Ripeti("<script ", n),
        "script-con-attributo" => Ripeti("<script src=a>x", n),
        "svg-aperti" => Ripeti("<svg>", n),
        "style-aperti" => Ripeti("<style>", n),
        "noscript-aperti" => Ripeti("<noscript>", n),
        "misti-annidati" => Ripeti("<script><style><svg><noscript>", n),
        "chiusure-senza-aperture" => Ripeti("</script></style>", n),
        "minore-senza-maggiore" => Ripeti("<", n),
        "minore-testo" => Ripeti("<a ", n),
        "attributo-enorme" => "<script " + new string('a', n),
        "attributo-enorme-chiuso" => "<div x=\"" + new string('a', n) + "\">y</div>",
        "spazi-e-a-capo" => "\n" + new string(' ', n),
        "br-con-spazi" => Ripeti("<br" + new string(' ', 64), n),
        "annidati-chiusi" => Ripeti("<script>", n / 2) + Ripeti("</script>", n / 2),
        "parentesi" => Ripeti("(", n),
        // Tanti inizi di tag e un solo '>' in fondo: ogni ricerca del '>' rischia di riscandire fino alla fine.
        "script-spazio-un-solo-gt" => Ripeti("<script ", n) + ">",
        "svg-spazio-un-solo-gt" => Ripeti("<svg ", n) + ">",
        "style-spazio-un-solo-gt" => Ripeti("<style ", n) + ">",
        "noscript-spazio-un-solo-gt" => Ripeti("<noscript ", n) + ">",
        "minore-un-solo-gt" => Ripeti("<", n) + ">",
        // Molte aperture e una sola chiusura in fondo (annidati: il primo blocco inghiotte tutto).
        "script-aperti-un-solo-chiuso" => Ripeti("<script>", n) + "</script>",
        _ => throw new ArgumentOutOfRangeException(nameof(nome)),
    };

    public static IEnumerable<object[]> Ostili() =>
        from nome in Nomi
        from size in new[] { 64 * 1024, 200 * 1024, 8 * 1024 * 1024 }
        select new object[] { nome, size };

    [Theory]
    [MemberData(nameof(Ostili))]
    public void HtmlToText_staNelTempoEdInMemoria(string nome, int caratteri)
    {
        var html = Genera(nome, caratteri);
        GC.Collect();
        var prima = GC.GetAllocatedBytesForCurrentThread();
        var sw = Stopwatch.StartNew();
        var testo = TextUtil.HtmlToText(html);
        var testo2 = TextUtil.StripTags(html);
        sw.Stop();
        var allocati = GC.GetAllocatedBytesForCurrentThread() - prima;
        output.WriteLine($"{nome} {caratteri / 1024} KB: {sw.ElapsedMilliseconds} ms, {allocati / 1024 / 1024} MB allocati");
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(6), $"{nome} {caratteri}: {sw.Elapsed.TotalSeconds:F1} s");
        // Allocazione lineare: poche volte la dimensione dell'input (UTF-16 = 2 byte/char), mai quadratica.
        Assert.True(allocati < 40L * html.Length * 2 + 8 * 1024 * 1024, $"{nome} {caratteri}: {allocati} byte allocati");
        Assert.NotNull(testo);
        Assert.NotNull(testo2);
    }

    [Fact]
    public void NormalizeCompanyName_parentesiAperteNonSonoQuadratiche()
    {
        var sw = Stopwatch.StartNew();
        TextUtil.NormalizeCompanyName(Ripeti("(", 200 * 1024));
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(6), $"{sw.Elapsed.TotalSeconds:F1} s");
    }
}
