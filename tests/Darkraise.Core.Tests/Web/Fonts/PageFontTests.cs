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
