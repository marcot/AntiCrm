using System.Text;
using System.Text.RegularExpressions;
using AntiCrm.Enrichment.Text;

namespace AntiCrm.Enrichment.Tests;

/// <summary>
/// Parità di <see cref="TextUtil.HtmlToText"/>, <see cref="TextUtil.StripTags"/> e <see cref="TextUtil.NormalizeCompanyName"/>
/// con la versione a regex originale (conservata qui come oracolo, con i suoi difetti prestazionali): sull'HTML normale
/// e su casi limite piccoli l'esito deve essere identico carattere per carattere.
/// </summary>
public class TextUtilHtmlParitaTests
{
    // ---- oracolo: le regex di prima del fix (backtracking) ----
    private static readonly Regex Tag = new("<[^>]+>");
    private static readonly Regex Spaces = new(@"\s+");
    private static readonly Regex Script = new(@"<(script|style|noscript|svg)[^>]*>.*?</\1>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
    private static readonly Regex BlockEnd = new(@"<br\s*/?>|</(p|div|li|h[1-6]|tr)>", RegexOptions.IgnoreCase);
    private static readonly Regex HSpace = new(@"[ \t\r\f\v]+");
    private static readonly Regex ManyNl = new(@"\n\s*\n\s*\n+");
    private static readonly Regex Paren = new(@"\([^)]*\)");

    private static string OldHtmlToText(string? html)
    {
        var text = Script.Replace(html ?? "", " ");
        text = BlockEnd.Replace(text, "\n");
        text = Tag.Replace(text, " ");
        text = System.Net.WebUtility.HtmlDecode(text);
        text = HSpace.Replace(text, " ");
        return ManyNl.Replace(text, "\n\n").Trim();
    }

    private static string OldStripTags(string? f) =>
        Spaces.Replace(System.Net.WebUtility.HtmlDecode(Tag.Replace(f ?? "", " ")), " ").Trim();

    private const string PaginaAzienda = """
        <!DOCTYPE html>
        <html lang="it"><head><meta charset="utf-8"><title>Acme S.r.l. - Home</title>
        <style type="text/css">body{font-family:Arial} .a>b{color:red}</style>
        <SCRIPT async src="https://www.googletagmanager.com/gtag/js?id=G-1"></SCRIPT>
        <script>window.dataLayer=window.dataLayer||[];function g(){dataLayer.push(arguments)} if (1 < 2 && 3 > 2) {}</script>
        <!-- commento <b>non</b> da togliere qui -->
        </head><body>
        <noscript><img src="x.gif" alt="">Abilita JavaScript</noscript>
        <header><nav><ul><li><a href="/">Home</a></li><li><a href="/chi-siamo">Chi siamo</a></li></ul></nav></header>
        <h1>Acme S.r.l.</h1><p>Via Roma 1, 10100 Torino (TO)<br>Tel. <b>011 1234567</b><br/>P.IVA 01234567890</p>
        <div>Capitale sociale &euro; 10.000 i.v. &amp; REA TO-123</div>
        <svg width="10" height="10"><path d="M0 0L10 10"/></svg>
        <table><tr><td>Sede</td><td>Torino</td></tr></table>
        <p>Cookie&nbsp;policy</p>


        <p>Fine</p>
        <script type="application/ld+json">{"@type":"Organization","name":"Acme"}</script>
        </body></html>
        """;

    public static IEnumerable<object[]> Casi()
    {
        yield return new object[] { PaginaAzienda };
        yield return new object[] { "" };
        yield return new object[] { "solo testo" };
        yield return new object[] { "<script>a</script>b<SCRIPT>c</SCRIPT>d" };
        yield return new object[] { "<script>a</ScRiPt>b" };
        yield return new object[] { "<script>mai chiuso <p>testo</p>" };
        yield return new object[] { "<script>uno <style>x</style> due" };
        yield return new object[] { "<script>uno <style>x</style> due</script> tre" };
        yield return new object[] { "<style>a</style>x<script>b" };
        yield return new object[] { "<scripty>a</script>b" };
        yield return new object[] { "<script src=a>a</script >b" };
        yield return new object[] { "<script\n>a\n</script>b" };
        yield return new object[] { "<svg><script>a</svg>b</script>c" };
        yield return new object[] { "<svg>a<svg>b</svg>c</svg>d" };
        yield return new object[] { "<noscript>a</noscript><noscript>b" };
        yield return new object[] { "<script" };
        yield return new object[] { "<script>" };
        yield return new object[] { "<script attr=\"a>b\">x</script>y" };
        yield return new object[] { "<<a>>b<>c<d" };
        yield return new object[] { "a < b > c <<>" };
        yield return new object[] { "<br><br />\n\n\n<BR  />x</P>y</H3>z</tr></tdd>" };
        yield return new object[] { "a\n \n \n\n\n b \t\r\f\v c" };
        yield return new object[] { "x<!-- <script> -->y</script>z" };
        yield return new object[] { "<p>unclosed < tag and 3 < 5" };
    }

    [Theory]
    [MemberData(nameof(Casi))]
    public void HtmlToText_ugualeAllaVersioneAdRegex(string html)
    {
        Assert.Equal(OldHtmlToText(html), TextUtil.HtmlToText(html));
        Assert.Equal(OldStripTags(html), TextUtil.StripTags(html));
    }

    [Fact]
    public void HtmlToText_nullEPagineReali()
    {
        Assert.Equal(OldHtmlToText(null), TextUtil.HtmlToText(null));
        var testo = TextUtil.HtmlToText(PaginaAzienda);
        Assert.Contains("Acme S.r.l.", testo);
        Assert.DoesNotContain("dataLayer", testo);
        Assert.DoesNotContain("font-family", testo);
        Assert.DoesNotContain("Organization", testo);
        Assert.DoesNotContain("Abilita JavaScript", testo);
    }

    [Fact]
    public void HtmlToText_casualiPiccoliUgualiAllOracolo()
    {
        string[] pezzi =
        [
            "<script>", "</script>", "<SCRIPT ", "</SCRIPT>", "<style>", "</style>", "<noscript>", "</noscript>",
            "<svg>", "</svg>", "<svg ", "<p>", "</p>", "<br>", "<br/>", "<div class=\"a\">", "</div>", "<", ">", " ", "\n",
            "testo", "&amp;", "&euro;", "<!--", "-->", "<a href=\"x\">", "</a>", "\t", "<li>", "</li>", "<h2>", "</h2>",
        ];
        var rnd = new Random(12345);
        for (var n = 0; n < 4000; n++)
        {
            var sb = new StringBuilder();
            var len = rnd.Next(0, 24);
            for (var i = 0; i < len; i++) sb.Append(pezzi[rnd.Next(pezzi.Length)]);
            var s = sb.ToString();
            Assert.True(OldHtmlToText(s) == TextUtil.HtmlToText(s), "HtmlToText diverge su: " + s.Replace("\n", "\\n"));
            Assert.True(OldStripTags(s) == TextUtil.StripTags(s), "StripTags diverge su: " + s.Replace("\n", "\\n"));
        }
    }

    [Theory]
    [InlineData("Acme S.r.l.")]
    [InlineData("Rossi (Torino) & Figli S.p.A. (in liquidazione)")]
    [InlineData("Bianchi ((annidata) x")]
    [InlineData("Società ) chiusa ( aperta")]
    [InlineData("A.B.C. Café () Göteborg GmbH")]
    [InlineData("")]
    public void NormalizeCompanyName_ugualeAllaVersioneAdRegex(string nome)
    {
        var dotted = new Regex(@"(?<=\b\w)\.");
        var nonAlnum = new Regex("[^a-z0-9]+");
        var text = TextUtil.SenzaCombinanti(nome.Normalize(NormalizationForm.FormKD)).ToLowerInvariant();
        text = dotted.Replace(text, "");
        text = Paren.Replace(text, " ");
        text = nonAlnum.Replace(text, " ");
        var atteso = string.IsNullOrEmpty(nome) ? "" : string.Join(' ', text.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => !new[] { "srl", "spa", "gmbh" }.Contains(w)));
        Assert.Equal(atteso, TextUtil.NormalizeCompanyName(nome));
    }
}
