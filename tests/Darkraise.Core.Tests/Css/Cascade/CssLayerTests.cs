using Darkraise.Css;
using Darkraise.Css.Cascade;
using Darkraise.Css.Selectors;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Css.Cascade;

// The z-index of #x, an i element of class k, as Chrome 150 computes it.
[Trait("Category", "Webview")]
public sealed class CssLayerTests
{
    private static readonly Dictionary<string, string> Files = new()
    {
        ["x1.css"] = "#x{z-index:1}",
        ["x2.css"] = "#x{z-index:2}",
        ["i2.css"] = "i{z-index:2}",
        ["q.css"] = "@layer q{#x{z-index:1}}",
    };

    private static string ZIndex(string css, string inline = "", ISelectorMeter? meter = null)
    {
        HtmlDocument document = HtmlDocument.Parse($"<style>{css}</style><i id=x class=k style='{inline}'></i>");
        using var engine = new StyleEngine(
            document,
            CssMedia.Default,
            (href, _) => Files.TryGetValue(href, out string? text) ? new CssLoadedSheet(text, href) : null,
            observe: true
        )
        {
            Meter = meter,
        };
        return engine.GetComputedStyle(document.GetElementById("x")!).GetPropertyValue("z-index");
    }

    [Theory]
    [InlineData("@layer a, b; @layer b { #x { z-index: 1 } } @layer a { #x { z-index: 2 } }", "1")]
    [InlineData("@layer a { #x { z-index: 1 } } i { z-index: 2 }", "2")]
    [InlineData("@layer a { #x { z-index: 1 !important } } #x { z-index: 2 !important }", "1")]
    [InlineData("@layer a, b; @layer a { i { z-index: 1 !important } } @layer b { #x { z-index: 2 !important } }", "1")]
    [InlineData("@layer a { @layer b { #x { z-index: 1 } } i { z-index: 2 } }", "2")]
    [InlineData("@layer a.b { #x { z-index: 1 } } @layer a { @layer b { i { z-index: 2 } } }", "1")]
    [InlineData("@layer a { i { z-index: 1 } } @layer a.b { #x { z-index: 2 } } @layer c { i { z-index: 3 } }", "3")]
    [InlineData("@layer a.b, c; @layer c { i { z-index: 1 } } @layer a.d { #x { z-index: 2 } }", "1")]
    [InlineData("@layer { #x { z-index: 1 } } @layer { i { z-index: 2 } }", "2")]
    [InlineData("@layer a { @layer { #x { z-index: 1 } } @layer { i { z-index: 2 } } }", "2")]
    [InlineData("@layer A { #x { z-index: 1 } } @layer b { i { z-index: 2 } } @layer a { i { z-index: 3 } }", "3")]
    [InlineData("@layer a b { #x { z-index: 1 } }", "auto")]
    [InlineData("@layer a, b { #x { z-index: 1 } }", "auto")]
    [InlineData("@layer a . b { #x { z-index: 1 } }", "auto")]
    [InlineData("@layer initial { #x { z-index: 1 } }", "1")]
    [InlineData("@layer a, inherit, b; @layer b { #x { z-index: 1 } } @layer a { i { z-index: 2 } }", "1")]
    [InlineData("@layer; @layer b { #x { z-index: 1 } }", "1")]
    [InlineData("#x { @layer a { z-index: 1; &.k { z-index: 2 } } }", "2")]
    [InlineData("@media print { @layer b, a; } @layer a, b; @layer b { i { z-index: 1 } } @layer a { #x { z-index: 2 } }", "1")]
    [InlineData(
        "@supports (display: grid) { @layer b, a; } @layer a, b; @layer b { i { z-index: 1 } } @layer a { #x { z-index: 2 } }",
        "2"
    )]
    [InlineData("@layer a { #x { z-index: 1 } } @layer b { #x { z-index: revert-layer } }", "1")]
    [InlineData("@layer a { #x { z-index: 1 } } #x { z-index: 2 } i#x { z-index: revert-layer }", "1")]
    [InlineData("@layer a { #x { z-index: 1 } } @layer b { i { z-index: 2 } } @layer b { #x { z-index: revert-layer } }", "1")]
    [InlineData("#x { z-index: revert-layer }", "auto")]
    [InlineData("@layer a { #x { z-index: 1 } } @layer b { #x { z-index: revert } }", "auto")]
    [InlineData("@layer a { #x { z-index: 1 } } @layer b { #x { all: revert-layer } }", "1")]
    [InlineData("@layer a { #x { z-index: 1 } } @layer b { #x { z-index: revert-layer } } #x { z-index: revert-layer }", "1")]
    [InlineData(
        "@layer a { #x { z-index: 1 } } @layer b { #x { z-index: 2 } } @layer b { #x { z-index: revert-layer !important } }",
        "1"
    )]
    [InlineData("@layer a { #x { z-index: revert-layer !important } } @layer b { #x { z-index: 2 !important } }", "auto")]
    [InlineData("@layer a { #x { z-index: 1 !important } } @layer b { #x { z-index: 2 } } #x { z-index: 3 }", "1")]
    [InlineData("@layer a { #x { z-index: 1 !important } } @layer b { #x { z-index: revert-layer } }", "1")]
    [InlineData("@layer a { #x { --z: 1 } } @layer b { #x { --z: revert-layer; z-index: var(--z) } }", "1")]
    [InlineData("#x { --z: revert-layer; z-index: var(--z, 4) }", "4")]
    [InlineData(
        "@layer a { #x { --z: 1 } } @layer b { #x { --z: revert-layer } } @layer c { #x { --z: revert-layer; z-index: var(--z) } }",
        "1"
    )]
    [InlineData("@layer a { #x { --z: 1 } } @layer b { #x { --z: 2 } } #x { --z: revert-layer; z-index: var(--z) }", "2")]
    [InlineData("@layer a { #x { z-index: 1 } } @layer b { #x { z-index: var(--none, revert-layer) } }", "1")]
    [InlineData(
        "@layer a { @keyframes k { to { z-index: 1 } } } @layer b { @keyframes k { to { z-index: 2 } } } @layer a { @keyframes k { to { z-index: 3 } } } #x { animation: k .001s forwards }",
        "2"
    )]
    [InlineData(
        "@keyframes k { to { z-index: 1 } } @layer a { @keyframes k { to { z-index: 2 } } } #x { animation: k .001s forwards }",
        "1"
    )]
    [InlineData("@keyframes k { to { z-index: revert-layer } } #x { z-index: 5; animation: k .001s forwards }", "5")]
    public void Layers_order_the_rules_of_a_page(string css, string expected) => Assert.Equal(expected, ZIndex(css));

    [Theory]
    [InlineData("@import 'x1.css' layer(a); @import 'i2.css' layer(b);", "2")]
    [InlineData("@layer b, a; @import 'x1.css' layer(a); @import 'i2.css' layer(b);", "1")]
    [InlineData("@import 'x1.css' layer; i { z-index: 2 }", "2")]
    [InlineData("@import 'x1.css' LAYER screen; i { z-index: 2 }", "2")]
    [InlineData("@import 'x1.css' layer(a) print;", "auto")]
    [InlineData("@import 'x1.css' layer(a b);", "auto")]
    [InlineData("@import 'x1.css' layer();", "auto")]
    [InlineData("@import 'x1.css' layer(a) supports(display: grid) screen;", "1")]
    [InlineData("@import 'x1.css' supports(not (display: grid));", "auto")]
    [InlineData("@import 'x1.css' supports(display: nogrid);", "auto")]
    [InlineData("@import 'q.css' layer(a); @layer b { i { z-index: 2 } } @layer a.q { #x { z-index: 3 } }", "2")]
    [InlineData("@import 'x1.css' layer(a); @layer b; @import 'x2.css';", "1")]
    public void An_import_may_go_into_a_layer(string css, string expected) => Assert.Equal(expected, ZIndex(css));

    [Theory]
    [InlineData("@layer a { #x { z-index: 1 !important } }", "z-index: 2", "1")]
    [InlineData("@layer a { #x { z-index: 1 !important } }", "z-index: 2 !important", "2")]
    [InlineData("@layer a { #x { z-index: 1 } } i { z-index: 2 }", "z-index: revert-layer", "2")]
    [InlineData("i { z-index: 2 }", "z-index: revert", "auto")]
    [InlineData("@layer a { #x { z-index: 1 !important } } #x { z-index: 3 }", "z-index: revert-layer !important", "1")]
    public void The_style_attribute_is_above_every_layer(string css, string inline, string expected) =>
        Assert.Equal(expected, ZIndex(css, inline));

    [Fact]
    public void A_layer_nested_as_deep_as_a_sheet_is_long_is_ranked()
    {
        string name = string.Join('.', Enumerable.Repeat("a", 100_000));
        Assert.Equal("1", ZIndex($"@layer {name} {{ #x {{ z-index: 1 }} }}"));
    }

    private sealed class Limit : ISelectorMeter
    {
        private long _left = 20_000_000;

        public void Step(int count)
        {
            if ((_left -= count) < 0)
                throw new TimeoutException();
        }

        public void Allocate(long bytes) { }
    }

    // Each layer uncovers the one below it, whose cascade is made again.
    [Theory]
    [InlineData("z-index")]
    [InlineData("--z")]
    public void Layers_that_revert_one_another_are_counted(string property)
    {
        string css = string.Concat(
            Enumerable.Range(0, 20_000).Select(i => $"@layer l{i} {{ i {{ {property}: revert-layer }} }}")
        );
        Assert.Throws<TimeoutException>(() => ZIndex(css, meter: new Limit()));
    }
}
