using System.Diagnostics;
using Darkraise.Text.Html;
using Darkraise.Text.Html.Core;
using Darkraise.Text.Html.Parsing;

namespace Darkraise.Tests.Text.Html;

/// <summary>What the HTML standard adds to a tree of elements: namespaces, quirks and repairs.</summary>
public sealed class HtmlTreeTests
{
    [Fact]
    public void Drawings_and_formulas_have_their_namespaces()
    {
        HtmlDocument document = HtmlParser.Parse(
            "<body><svg><path/><foreignObject><p>a</p></foreignObject></svg><math><mi>x</mi></math><p>b</p>"
        );

        Assert.Equal("http://www.w3.org/2000/svg", document.GetElementsByTagName("path")[0].NamespaceUri);
        Assert.Equal("http://www.w3.org/1998/Math/MathML", document.GetElementsByTagName("mi")[0].NamespaceUri);
        Assert.All(document.GetElementsByTagName("p"), p => Assert.Equal("http://www.w3.org/1999/xhtml", p.NamespaceUri));
    }

    [Theory]
    [InlineData("<!DOCTYPE html><p>a", false)]
    [InlineData("<!DOCTYPE html SYSTEM \"about:legacy-compat\"><p>a", false)]
    [InlineData("<p>a", true)]
    [InlineData("<!DOCTYPE html PUBLIC \"-//W3C//DTD HTML 3.2 Final//EN\"><p>a", true)]
    public void Pages_without_a_modern_type_are_read_as_old_ones(string html, bool isQuirks)
    {
        HtmlDocument document = HtmlParser.Parse(html);
        Assert.Equal(isQuirks, document.IsQuirksMode);
        Assert.Equal(isQuirks, ((HtmlDocument)document.Clone(deep: true)).IsQuirksMode);
    }

    [Theory]
    [InlineData("<b><p>x</b>y</p>", "<b></b><p><b>x</b>y</p>")]
    [InlineData("<a>1<a>2", "<a>1</a><a>2</a>")]
    [InlineData("<table>x<tr><td>y</table>", "x<table><tbody><tr><td>y</td></tr></tbody></table>")]
    [InlineData("<svg><p>x</svg>", "<svg></svg><p>x</p>")]
    [InlineData("<svg><![CDATA[<b>]]></svg>", "<svg>&lt;b&gt;</svg>")]
    [InlineData("<p>a<textarea><b></textarea>", "<p>a<textarea>&lt;b&gt;</textarea></p>")]
    [InlineData("<script><!--<script></script>x</script>", "<script><!--<script></script>x</script>")]
    [InlineData("a\r\nb\rc", "a\nb\nc")]
    [InlineData("<image src=x>", "<img src=\"x\">")]
    public void Mistakes_are_repaired_as_browsers_do(string html, string expected) =>
        Assert.Equal(expected, HtmlParser.Parse("<!DOCTYPE html><body>" + html).Body!.InnerHtml.Replace(" />", ">"));

    [Theory]
    [InlineData("<pre>\n\na</pre>")]
    [InlineData("<textarea>\n\na</textarea>")]
    [InlineData("<script>if (a</script>")]
    [InlineData("<script><!-- <script> </script> --></script>")]
    public void What_is_written_is_read_as_the_same(string html) =>
        Assert.Equal(
            html,
            HtmlParser
                .Parse(html)
                .Descendants()
                .OfType<HtmlElement>()
                .First(one => html.StartsWith("<" + one.LocalName, StringComparison.Ordinal))
                .OuterHtml
        );

    [Fact]
    public void A_script_that_ends_itself_is_not_written()
    {
        var script = new HtmlDocument().CreateElement("script");
        script.AppendChild(new HtmlTextNode("a</script>b"));
        Assert.Throws<HtmlDomException>(() => script.OuterHtml);
    }

    [Theory]
    [InlineData("//p[lang('en')]", 2)]
    [InlineData("//p[lang('EN-gb')]", 1)]
    [InlineData("//p[lang('fr')]", 0)]
    [InlineData("//*[namespace-uri()='http://www.w3.org/2000/svg']", 2)]
    [InlineData("//p[namespace-uri(//rect)='http://www.w3.org/2000/svg']", 3)]
    public void XPath_knows_languages_and_namespaces(string path, int count)
    {
        HtmlDocument document = HtmlParser.Parse("<div lang=en><p>a<p lang=en-GB>b<p lang=eng>c</div><svg><rect/></svg>");
        Assert.Equal(count, document.SelectNodes(path).Count);
    }

    // Each of these once took a time that grew with the square of its length.
    [Theory]
    [InlineData("<form>")]
    [InlineData("<a>")]
    [InlineData("<b a=1>")]
    [InlineData("<table><b>")]
    [InlineData("<svg><p>")]
    [InlineData("<a><div>")]
    [InlineData("<!--")]
    [InlineData("<x a")]
    [InlineData("<svg><![CDATA[")]
    [InlineData("<nobr><div>")]
    public void Repeated_marks_take_time_by_their_length(string mark)
    {
        var watch = Stopwatch.StartNew();
        HtmlParser.Parse(string.Concat(Enumerable.Repeat(mark, 100_000)));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), $"{mark} took {watch.Elapsed}");
    }
}
