using Darkraise.Layout.Painting;

namespace Darkraise.Tests.Web.Bindings;

// filter, mix-blend-mode and mask as Chrome 150 writes them back, specified and computed, for an element whose colour is
// rgb(1, 2, 3) and whose font is 10 px high; nothing where it drops the declaration.
[Trait("Category", "Webview")]
public sealed class EffectStyleTests
{
    [Theory]
    [InlineData("none", "none", "none")]
    [InlineData("blur(2em)", "blur(2em)", "blur(20px)")]
    [InlineData("blur()", "blur()", "blur(0px)")]
    [InlineData("blur(-1px)", "", "none")]
    [InlineData("blur(5%)", "", "none")]
    [InlineData("brightness(50%)", "brightness(50%)", "brightness(0.5)")]
    [InlineData("brightness()", "brightness()", "brightness(1)")]
    [InlineData("contrast(-1)", "", "none")]
    [InlineData("grayscale(2)", "grayscale(1)", "grayscale(1)")]
    [InlineData("grayscale()", "grayscale()", "grayscale(1)")]
    [InlineData("saturate(3)", "saturate(3)", "saturate(3)")]
    [InlineData("hue-rotate(.5turn)", "hue-rotate(0.5turn)", "hue-rotate(180deg)")]
    [InlineData("hue-rotate(0)", "hue-rotate(0deg)", "hue-rotate(0deg)")]
    [InlineData("hue-rotate()", "hue-rotate()", "hue-rotate(0deg)")]
    [InlineData("invert(100%)", "invert(100%)", "invert(1)")]
    [InlineData("opacity(25%)", "opacity(25%)", "opacity(0.25)")]
    [InlineData("opacity(200%)", "opacity(100%)", "opacity(1)")]
    [InlineData("contrast(calc(-1))", "contrast(calc(-1))", "contrast(0)")]
    [InlineData("hue-rotate(calc(-90deg))", "hue-rotate(calc(-90deg))", "hue-rotate(-90deg)")]
    [InlineData("drop-shadow(1px 2px)", "drop-shadow(1px 2px)", "drop-shadow(rgb(1, 2, 3) 1px 2px 0px)")]
    [InlineData("drop-shadow(red 1px 2px 3px)", "drop-shadow(red 1px 2px 3px)", "drop-shadow(rgb(255, 0, 0) 1px 2px 3px)")]
    [InlineData("drop-shadow(1px 2px 3px 4px red)", "", "none")]
    [InlineData("blur(2px) brightness(2)", "blur(2px) brightness(2)", "blur(2px) brightness(2)")]
    [InlineData("blur(2px), brightness(2)", "", "none")]
    [InlineData("BLUR(1PX)", "blur(1px)", "blur(1px)")]
    public void A_filter_is_written_as_chrome_writes_it(string value, string specified, string computed) =>
        Assert.Equal($"{specified}|{computed}", Written("filter", value, "filter"));

    [Theory]
    [InlineData("-webkit-filter", "blur(4px)", "filter", "blur(4px)|blur(4px)")]
    [InlineData(
        "backdrop-filter",
        "blur(4px) saturate(180%)",
        "backdrop-filter",
        "blur(4px) saturate(180%)|blur(4px) saturate(1.8)"
    )]
    [InlineData("-webkit-backdrop-filter", "blur(4px)", "backdrop-filter", "|none")]
    [InlineData("mix-blend-mode", "plus-lighter", "mix-blend-mode", "plus-lighter|plus-lighter")]
    [InlineData("mix-blend-mode", "plus-darker", "mix-blend-mode", "|normal")]
    [InlineData("mix-blend-mode", "screen, multiply", "mix-blend-mode", "|normal")]
    [InlineData("isolation", "isolate", "isolation", "isolate|isolate")]
    [InlineData("-webkit-mask-composite", "source-in", "mask-composite", "source-in|source-in")]
    [InlineData("-webkit-mask-position", "10% 20%", "mask-position", "10% 20%|10% 20%")]
    [InlineData("mask-clip", "no-clip", "mask-clip", "no-clip|no-clip")]
    public void An_effect_is_written_as_chrome_writes_it(string name, string value, string read, string expected) =>
        Assert.Equal(expected, Written(name, value, read));

    // As in Chrome.
    [Theory]
    [InlineData(
        "<div id=a style='filter: blur(1px)'><div style='position: relative'><p id=f style='position: fixed'></div></div>",
        "a"
    )]
    [InlineData("<div style='position: relative'><p id=f style='position: fixed'></div>", "none")]
    [InlineData(
        "<div id=a style='transform: none'><span id=b style='filter: blur(1px)'>x<b id=f style='position: absolute'></b></span></div>",
        "b"
    )]
    public void A_filtered_element_is_the_offset_parent_of_a_fixed_one(string body, string expected)
    {
        using Scripted.Page page = Scripted.Open(body);
        Assert.Equal(expected, page.Eval("f.offsetParent ? f.offsetParent.id : 'none'"));
    }

    [Theory]
    [InlineData("linear-gradient(red, blue)", "linear-gradient(red, blue)")]
    [InlineData("none", "none")]
    [InlineData("add", "none")]
    [InlineData("alpha", "alpha")]
    [InlineData("url(a.png) no-clip", "url(\"a.png\") no-clip")]
    [InlineData("linear-gradient(red,blue) content-box", "linear-gradient(red, blue) content-box")]
    [InlineData(
        "linear-gradient(red,blue) 10px 20px/30px 40px repeat-x content-box padding-box intersect",
        "linear-gradient(red, blue) 10px 20px / 30px 40px repeat-x content-box padding-box intersect"
    )]
    [InlineData("linear-gradient(red,blue), url(b.png) no-repeat", "linear-gradient(red, blue), url(\"b.png\") no-repeat")]
    public void A_mask_shorthand_is_put_together_again(string value, string expected)
    {
        using Scripted.Page page = Scripted.Open("<div id=d></div>", "var s = d.style;");
        Assert.Equal(expected, page.Eval($"(s.mask = '{value}', s.mask)"));
    }

    [Theory]
    [InlineData("filter", "wave(1px)")]
    [InlineData("mask-mode", "luminance")]
    [InlineData("mask-clip", "text")]
    public void What_is_not_drawn_is_reported(string name, string value)
    {
        using Scripted.Page page = Scripted.Open($"<div id=d style='{name}: {value}'></div>", "");
        Assert.Contains(page.View.Report.Items, item => item.Message == $"Unsupported value {name}: {value}.");
    }

    [Fact]
    public void A_mask_element_on_an_html_box_is_reported_and_hides_nothing()
    {
        using Scripted.Page page = Scripted.Open("<svg><mask id=m></mask></svg><div id=d>x</div>", "");
        page.Eval("d.style.mask = 'url(#m)'");
        Assert.DoesNotContain(page.View.Update()!.Items, item => item is PushLayerItem);
        Assert.Contains(
            page.View.Report.Items,
            item => item.Message == "An SVG mask element is not applied to an HTML element: it is shown without its mask."
        );
    }

    private static string? Written(string name, string value, string read)
    {
        using Scripted.Page page = Scripted.Open(
            "<div id=d style='color: rgb(1, 2, 3); font-size: 10px'></div>",
            "var s = d.style;"
        );
        return page.Eval(
            $"(s.setProperty('{name}', '{value}'), s.getPropertyValue('{read}') + '|' + getComputedStyle(d).getPropertyValue('{read}'))"
        );
    }
}
