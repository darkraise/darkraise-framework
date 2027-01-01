using Darkraise.Tests.Web.Bindings;

namespace Darkraise.Tests.Web.Fonts;

/// <summary>Text in the fonts of a page. The widths and heights are Chrome's, of the same fonts in the same rules.</summary>
[Trait("Category", "Webview")]
public sealed class PageFontTests
{
    private static readonly string Narrow = Url(TestFont.Of("abc ", 300));
    private static readonly string Middle = Url(TestFont.Of("abc ", 600));
    private static readonly string Wide = Url(TestFont.Of("abc ", 900));
    private static readonly string Variable = Url(new TestFont { Axis = "wght" }.With("abc ", 400));
    private static readonly string Sized = Url(new TestFont { Axis = "opsz" }.With("abc ", 400));
    private static readonly string Ligated = Url(new TestFont { Ligature = "fi" }.With("abfi ", 500));
    private static readonly string Kerned = Url(new TestFont { Kerned = "ab" }.With("ab \u2010", 600));
    private static readonly string WithoutA = Url(TestFont.Of("bc", 600));
    private static readonly string Tall = Url(
        new TestFont
        {
            Ascent = 1500,
            Descent = 500,
            LineGap = 300,
        }.With("abc ", 600)
    );

    private static readonly string Faces = $$"""
        @font-face{font-family:M;src:{{Narrow}};font-weight:300}
        @font-face{font-family:M;src:{{Middle}};font-weight:500}
        @font-face{font-family:M;src:{{Wide}};font-weight:900}
        @font-face{font-family:S;src:{{Narrow}};font-stretch:75%}
        @font-face{font-family:S;src:{{Middle}};font-stretch:125%}
        @font-face{font-family:I;src:{{Narrow}};font-style:normal}
        @font-face{font-family:I;src:{{Middle}};font-style:italic}
        @font-face{font-family:I;src:{{Wide}};font-style:oblique 20deg}
        @font-face{font-family:U;src:{{Narrow}};unicode-range:U+61}
        @font-face{font-family:U;src:{{Middle}};unicode-range:U+61-62}
        @font-face{font-family:U;src:{{Wide}};unicode-range:U+63}
        @font-face{font-family:V;src:{{Variable}};font-weight:100 900}
        @font-face{font-family:VA;src:{{Variable}}}
        @font-face{font-family:V4;src:{{Variable}};font-weight:400}
        @font-face{font-family:VS;src:{{Variable}};font-weight:100 900;font-variation-settings:'wght' 900}
        @font-face{font-family:OP;src:{{Sized}}}
        @font-face{font-family:T;src:{{Tall}}}
        @font-face{font-family:O;src:{{Tall}};ascent-override:100%;descent-override:50%;line-gap-override:0%}
        @font-face{font-family:OZ;src:{{Tall}};ascent-override:100%;descent-override:50%;line-gap-override:0%;size-adjust:50%}
        @font-face{font-family:N;src:{{WithoutA}}}
        @font-face{font-family:W6;src:{{Middle}}}
        @font-face{font-family:'w6';src:{{Narrow}};unicode-range:U+7A}
        @font-face{font-family:L;src:{{Ligated}}}
        @font-face{font-family:K;src:{{Kerned}}}
        @font-face{font-family:LO;src:{{Ligated}};font-feature-settings:'liga' 0}
        @font-face{font-family:B;src:url(x.eot) format('embedded-opentype'),url(nope.ttf),{{Middle}} tech(graphite),local('No Such Font'),{{Wide}} format(truetype)}
        @font-face{font-family:C;src:{{Middle}} format('collection')}
        @font-face{font-family:G;src:{{Middle}} tech(color-svg)}
        """;

    private static string Url(TestFont font) => $"url({font.DataUri()})";

    [Theory]
    [InlineData("font-family:M;font-weight:100", "a", 30)]
    [InlineData("font-family:M;font-weight:350", "a", 30)]
    [InlineData("font-family:M;font-weight:400", "a", 60)]
    [InlineData("font-family:M;font-weight:450", "a", 60)]
    [InlineData("font-family:M;font-weight:550", "a", 90)]
    [InlineData("font-family:M;font-weight:900", "a", 90)]
    [InlineData("font-family:S;font-stretch:ultra-condensed", "a", 30)]
    [InlineData("font-family:S", "a", 30)]
    [InlineData("font-family:S;font-stretch:90%", "a", 30)]
    [InlineData("font-family:S;font-stretch:110%", "a", 60)]
    [InlineData("font-family:S;font-stretch:expanded", "a", 60)]
    [InlineData("font-family:I", "a", 30)]
    [InlineData("font-family:I;font-style:italic", "a", 60)]
    [InlineData("font-family:I;font-style:oblique", "a", 60)]
    [InlineData("font-family:I;font-style:oblique 5deg", "a", 30)]
    [InlineData("font-family:I;font-style:oblique 12deg", "a", 30)]
    [InlineData("font-family:I;font-style:oblique 18deg", "a", 90)]
    [InlineData("font-family:I;font-style:oblique 40deg", "a", 90)]
    [InlineData("font-family:I;font-style:oblique -10deg", "a", 30)]
    public void A_style_gets_the_nearest_face(string style, string text, double width) =>
        Assert.Equal(width, Measure(style, text).Width);

    [Theory]
    [InlineData("font-family:U", "a", 60)]
    [InlineData("font-family:U", "b", 60)]
    [InlineData("font-family:U", "c", 90)]
    [InlineData("font-family:U", "abcab", 330)]
    [InlineData("font-family:N,W6", "a", 60)]
    [InlineData("font-family:N,M", "abc", 180)]
    [InlineData("font-family:w6", "a", 60)]
    [InlineData("font-family:W6", "a", 60)]
    [InlineData("font-family:B,W6", "a", 90)]
    [InlineData("font-family:C,M;font-weight:900", "a", 60)]
    [InlineData("font-family:G,M;font-weight:900", "a", 90)]
    public void Each_character_gets_the_first_font_that_has_it(string style, string text, double width) =>
        Assert.Equal(width, Measure(style, text).Width);

    [Theory]
    [InlineData("font-family:V;font-weight:100", 40)]
    [InlineData("font-family:V;font-weight:400", 40)]
    [InlineData("font-family:V;font-weight:650", 50)]
    [InlineData("font-family:V;font-weight:900", 60)]
    [InlineData("font-family:VA;font-weight:900", 60)]
    [InlineData("font-family:V4;font-weight:900", 40)]
    [InlineData("font-family:VS;font-weight:400", 60)]
    [InlineData("font-family:VS;font-weight:400;font-variation-settings:'wght' 650", 50)]
    [InlineData("font-family:V;font-weight:400;font-variation-settings:'wght' 2000", 60)]
    [InlineData("font-family:V;font-weight:400;font-variation-settings:'wdth' 50", 40)]
    [InlineData("font:650px OP", 325)]
    [InlineData("font:637.5px OP", 315.56)]
    [InlineData("font:650px OP;font-optical-sizing:none", 260)]
    [InlineData("font:400px OP;font-variation-settings:'opsz' 900", 240)]
    [InlineData("font:650px OP;font-optical-sizing:none;font-variation-settings:'opsz' 900", 390)]
    public void A_variable_font_is_set_to_the_style(string style, double width) =>
        Assert.Equal(width, Measure(style, "a").Width, tolerance: 0.02);

    [Theory]
    [InlineData("font-family:L", 70)]
    [InlineData("font-family:LO", 100)]
    [InlineData("font-family:LO;font-feature-settings:'liga'", 70)]
    [InlineData("font-family:L;font-feature-settings:'liga' off", 100)]
    [InlineData("font-family:L;font-variant-ligatures:none", 100)]
    [InlineData("font-family:L;font-variant-ligatures:no-common-ligatures", 100)]
    [InlineData("font-family:L;letter-spacing:1px", 102)]
    public void The_features_of_a_font_follow_the_style(string style, double width) =>
        Assert.Equal(width, Measure(style, "fi").Width);

    [Theory]
    [InlineData("font-family:T", 60, 200, 230)]
    [InlineData("font-family:O", 60, 150, 150)]
    [InlineData("font-family:OZ", 30, 75, 75)]
    [InlineData("font-family:M", 60, 100, 100)]
    public void A_line_is_as_high_as_the_font_says(string style, double width, double height, double line) =>
        Assert.Equal((width, height, line), Measure(style, "a"));

    private static (double Width, double Height, double Line) Measure(string style, string text)
    {
        using Scripted.Page page = Scripted.OpenHtml(
            $"<style>{Faces} body{{font-size:100px;line-height:normal;margin:0}}</style><div id=l><span id=s style=\"{style}\">{text}</span></div><script></script>"
        );
        page.Settle();
        string[] found = page.Eval(
                "[s.getBoundingClientRect().width, s.getBoundingClientRect().height, l.getBoundingClientRect().height].join(' ')"
            )
            .Split(' ');
        return (Number(found[0]), Number(found[1]), Number(found[2]));
    }

    private static double Number(string text) => double.Parse(text, System.Globalization.CultureInfo.InvariantCulture);

    // Chrome shapes the text of two boxes as one unless something stands between them.
    [Theory]
    [InlineData("ab", 100)]
    [InlineData("a<i>b</i>", 100)]
    [InlineData("<i>a</i>b", 100)]
    [InlineData("<i>a</i><i>b</i>", 100)]
    [InlineData("a<i></i>b", 100)]
    [InlineData("a<i style='position:relative;color:red'>b</i>", 100)]
    [InlineData("a<i style='padding-top:10px;white-space:nowrap'>b</i>", 100)]
    [InlineData("a<i style='padding-left:10px'>b</i>", 130)]
    [InlineData("a<i style='padding-right:10px'>b</i>", 110)]
    [InlineData("<i style='padding-right:10px'>a</i>b", 130)]
    [InlineData("a<i style='margin-left:-10px;padding-left:10px'>b</i>", 120)]
    [InlineData("a<i style='vertical-align:super'>b</i>", 120)]
    [InlineData("a<i style='display:inline-block'>b</i>", 120)]
    [InlineData("a<i style='letter-spacing:10px'>b</i>", 130)]
    [InlineData("a<i dir=ltr>b</i>", 120)]
    [InlineData("a<i lang=fr>b</i>", 120)]
    [InlineData("a<i style='position:absolute'></i>b", 120)]
    [InlineData("a<wbr>b", 120)]
    public void Letters_of_two_boxes_are_kerned_with_each_other(string text, double width) =>
        Assert.Equal(width, Measure("font-family:K", $"<style>i{{font-style:normal}}</style>{text}").Width, tolerance: 0.02);

    // The names that @font-feature-values gives a family's alternate glyphs; the font has 'ss02', 'cv07' or 'salt' make one
    // glyph of two.
    [Theory]
    [InlineData("ss02", "@styleset{a:2}", "styleset(a)", 70)]
    [InlineData("ss02", "@styleset{a:2}", "styleset(A)", 100)]
    [InlineData("ss02", "@styleset{a:2}", "normal", 100)]
    [InlineData("ss02", "@styleset{a:2}", "stylistic(a)", 100)]
    [InlineData("ss02", "@styleset{a:3 2}", "styleset(a)", 70)]
    [InlineData("ss02", "@styleset{a:3;b:2}", "styleset(a, b)", 70)]
    [InlineData("ss02", "@styleset{a:100 2}", "styleset(a)", 70)]
    [InlineData("ss02", "@styleset{a:2;b:2 x}", "styleset(a)", 100)]
    [InlineData("ss02", "@styleset{a:2;b:-1}", "styleset(a)", 100)]
    [InlineData("ss02", "@styleset{a:2 !important}", "styleset(a)", 100)]
    [InlineData("ss02", "@styleset{a:2.0}", "styleset(a)", 100)]
    [InlineData("ss02", "@styleset{a:2}@styleset{a:3}", "styleset(a)", 100)]
    [InlineData("ss02", "@STYLESET{a:3}@bogus{x:1}@styleset{a:2}", "styleset(a)", 70)]
    [InlineData("ss02", "@styleset{a:2}", "styleset(a);font-feature-settings:'ss02' 0", 100)]
    [InlineData("ss02", "@styleset{a:2}", "styleset(a);font-variant:normal", 100)]
    [InlineData("ss02", "@styleset{a:2}", "normal;font-variant:tabular-nums styleset(a)", 70)]
    [InlineData("ss02", "@styleset{a:2}}@layer y{@font-feature-values N{@styleset{a:3}}", "styleset(a)", 70)]
    [InlineData("cv07", "@character-variant{a:7}", "character-variant(a)", 70)]
    [InlineData("cv07", "@character-variant{a:7 0}", "character-variant(a)", 100)]
    [InlineData("cv07", "@character-variant{a:7 1 1}", "character-variant(a)", 100)]
    [InlineData("salt", "@stylistic{a:1}", "stylistic(a)", 70)]
    [InlineData("salt", "@stylistic{a:0}", "stylistic(a)", 100)]
    [InlineData("salt", "@stylistic{a:1 1}", "stylistic(a)", 100)]
    [InlineData("hist", "", "historical-forms styleset(a)", 70)]
    [InlineData("swsh", "@swash{a:1}", "swash(a)", 70)]
    [InlineData("ornm", "@ornaments{a:1}", "ornaments(a)", 70)]
    [InlineData("nalt", "@annotation{a:1}", "annotation(a)", 70)]
    public void A_style_names_the_alternate_glyphs_of_a_font(string feature, string rules, string alternates, double width)
    {
        string font = Url(new TestFont { Ligature = "fi", LigatureFeature = feature }.With("fi ", 500));
        using Scripted.Page page = Scripted.OpenHtml(
            $"<style>@font-face{{font-family:N;src:{font}}}@font-feature-values n{{{rules}}}</style>"
                + $"<span id=s style=\"font:100px N;font-variant-alternates:{alternates}\">fi</span><script></script>"
        );
        page.Settle();

        Assert.Equal(width, Number(page.Eval("s.getBoundingClientRect().width")), tolerance: 0.02);
    }

    // Fonts of connected scripts take more than a thousand steps for a letter; a long paragraph is set in them too.
    [Fact]
    public void A_long_text_is_set_in_a_font_with_many_rules()
    {
        string font = Url(new TestFont { Ligature = "fi", Lookups = 1000 }.With("fi ", 500));
        string letters = new('f', 999);
        using Scripted.Page page = Scripted.OpenHtml(
            $"<style>@font-face{{font-family:N;src:{font}}}</style>"
                + $"<span id=s style='font:10px N;white-space:nowrap'>{letters}fi</span><script></script>"
        );
        page.Settle();

        Assert.Equal(999 * 5 + 7, Number(page.Eval("s.getBoundingClientRect().width")), tolerance: 0.1);
    }

    // ex and ch are parts of the element's own font: "0" is 70 wide in A, 30 in A's bold and in B, and missing in N.
    [Theory]
    [InlineData("<p id=s style='font:100px A;width:2ch'></p>", 139.98)]
    [InlineData("<p id=s style='font:700 100px A;width:2ch'></p>", 59.98)]
    [InlineData("<p id=s style='font:100px A;width:2ex'></p>", 100)]
    [InlineData("<p id=s style='font:100px N;width:2ch'></p>", 100)]
    [InlineData("<div style='font:100px A'><p id=s style='font:1ch B;width:1em'></p></div>", 69.98)]
    [InlineData("<div style='font:100px A;width:2ch'><p id=s style='font-family:B;width:inherit'></p></div>", 139.98)]
    [InlineData("<div style='font:100px A'><p id=s style='font-family:B;width:2ch'></p></div>", 59.98)]
    [InlineData("<div style='font:100px A;width:500px'><p id=s style='width:calc(100% - 2ch)'></p></div>", 360)]
    public void Lengths_are_parts_of_the_elements_own_font(string body, double width)
    {
        string wide = Url(TestFont.Of("0a ", 700));
        string narrow = Url(TestFont.Of("0a ", 300));
        using Scripted.Page page = Scripted.OpenHtml(
            $"<!doctype html><style>@font-face{{font-family:A;src:{wide}}}@font-face{{font-family:A;font-weight:700;src:{narrow}}}"
                + $"@font-face{{font-family:B;src:{narrow}}}@font-face{{font-family:N;src:{Url(TestFont.Of("a ", 700))}}}</style>"
                + $"{body}<script></script>"
        );
        page.Settle();

        Assert.Equal(width, Number(page.Eval("s.getBoundingClientRect().width")), tolerance: 0.03);
    }

    // A font without these has them from its space and its hyphen.
    [Theory]
    [InlineData("&nbsp;", 60)]
    [InlineData("&#x2009;", 20)]
    [InlineData("&#x2003;", 100)]
    [InlineData("&#x2011;", 60)]
    public void Spaces_and_hyphens_a_font_lacks_are_made_from_those_it_has(string text, double width) =>
        Assert.Equal(width, Measure("font-family:K", "a" + text).Width - 60, tolerance: 0.02);

    // An inline box around one whose font has other heights has the box of its own font.
    [Theory]
    [InlineData("a <span id=x><code>ab</code></span> b", 10, 20)]
    [InlineData("a <span id=x>a<code>ab</code></span>", 10, 20)]
    [InlineData("<span id=x><code><code>ab</code></code></span>", 10, 20)]
    [InlineData("<span id=x><b>ab</b><code>a</code></span>", 10, 20)]
    public void An_inline_box_is_as_high_as_its_own_font(string text, int top, int height)
    {
        using Scripted.Page page = Scripted.OpenHtml(
            $"<!doctype html><style>{Faces} body{{margin:0;font:20px/1.6 W6}} code{{font-family:T}}</style><p id=p>{text}</p><script></script>"
        );
        page.Settle();
        Assert.Equal(
            $"{top} {height}",
            page.Eval("`${x.getBoundingClientRect().y - p.getBoundingClientRect().y} ${x.getBoundingClientRect().height}`")
        );
    }
}
