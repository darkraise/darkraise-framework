namespace Darkraise.Tests.Web.Bindings;

// border-image and image-set() as Chrome 150 reads and writes them: the specified value, empty where it is invalid, and the
// computed one.
[Trait("Category", "Webview")]
public sealed class BorderImageValueTests
{
    [Theory]
    [InlineData("border-image", "none", "none", "none")]
    [InlineData("border-image", "url(a) 30", "url(\"a\") 30 / 1 / 0 stretch", "url(\"a\") 30 / 1 / 0 stretch")]
    [InlineData(
        "border-image",
        "url(a) 30 fill / 10px / 5px round",
        "url(\"a\") 30 fill / 10px / 5px round",
        "url(\"a\") 30 fill / 10px / 5px round"
    )]
    [InlineData(
        "border-image",
        "url(a) 30 30 30 30 / 1 2 3 4 / 0 round stretch",
        "url(\"a\") 30 / 1 2 3 4 / 0 round stretch",
        "url(\"a\") 30 / 1 2 3 4 / 0 round stretch"
    )]
    [InlineData(
        "border-image",
        "linear-gradient(red, blue) 1",
        "linear-gradient(red, blue) 1 / 1 / 0 stretch",
        "linear-gradient(rgb(255, 0, 0), rgb(0, 0, 255)) 1 / 1 / 0 stretch"
    )]
    [InlineData(
        "border-image",
        "linear-gradient(red, blue) 1 / 0 0 2px 0",
        "linear-gradient(red, blue) 1 / 0 0 2px / 0 stretch",
        "linear-gradient(rgb(255, 0, 0), rgb(0, 0, 255)) 1 / 0 0 2px / 0 stretch"
    )]
    [InlineData(
        "border-image",
        "url(a) 27 / 36px 28px 18px 8px / 18px 14px 9px 4px round",
        "url(\"a\") 27 / 36px 28px 18px 8px / 18px 14px 9px 4px round",
        "url(\"a\") 27 / 36px 28px 18px 8px / 18px 14px 9px 4px round"
    )]
    [InlineData("border-image", "url(a) fill 30", "url(\"a\") 30 fill / 1 / 0 stretch", "url(\"a\") 30 fill / 1 / 0 stretch")]
    [InlineData("border-image", "30", "none 30 / 1 / 0 stretch", "none")]
    [InlineData("border-image", "round", "none 100% / 1 / 0 round", "none")]
    [InlineData("border-image", "url(a) / 3", "", "none")]
    [InlineData("border-image", "url(a) 30 // 5px", "url(\"a\") 30 / 1 / 5px stretch", "url(\"a\") 30 / 1 / 5px stretch")]
    [InlineData("border-image", "url(a) 30 / / 5px", "url(\"a\") 30 / 1 / 5px stretch", "url(\"a\") 30 / 1 / 5px stretch")]
    [InlineData(
        "border-image",
        "url(a) 10% 20% fill round space",
        "url(\"a\") 10% 20% fill / 1 / 0 round space",
        "url(\"a\") 10% 20% fill / 1 / 0 round space"
    )]
    [InlineData(
        "border-image",
        "1 linear-gradient(red,blue) stretch",
        "linear-gradient(red, blue) 1 / 1 / 0 stretch",
        "linear-gradient(rgb(255, 0, 0), rgb(0, 0, 255)) 1 / 1 / 0 stretch"
    )]
    [InlineData("border-image", "url(a) 30 30", "url(\"a\") 30 / 1 / 0 stretch", "url(\"a\") 30 / 1 / 0 stretch")]
    [InlineData("border-image", "url(a) -1", "", "none")]
    [InlineData("border-image-slice", "30 fill", "30 fill", "30 fill")]
    [InlineData("border-image-slice", "fill 10% 20 30 20", "10% 20 30 fill", "10% 20 30 fill")]
    [InlineData("border-image-slice", "30px", "", "100%")]
    [InlineData("border-image-slice", "fill", "", "100%")]
    [InlineData("border-image-slice", "1 2 3 4 5", "", "100%")]
    [InlineData("border-image-width", "auto 1 2px 3%", "auto 1 2px 3%", "auto 1 2px 3%")]
    [InlineData("border-image-width", "-1", "", "1")]
    [InlineData("border-image-outset", "1 2px", "1 2px", "1 2px")]
    [InlineData("border-image-outset", "3%", "", "0")]
    [InlineData("border-image-repeat", "round", "round", "round")]
    [InlineData("border-image-repeat", "round round", "round", "round")]
    [InlineData("border-image-repeat", "space repeat", "space repeat", "space repeat")]
    [InlineData(
        "border-image-source",
        "image-set(url(a) 1x, url(b) 2x)",
        "image-set(url(\"a\") 1x, url(\"b\") 2x)",
        "image-set(url(\"a\") 1dppx, url(\"b\") 2dppx)"
    )]
    [InlineData("border-image-width", "calc(1px + 2%)", "calc(2% + 1px)", "calc(2% + 1px)")]
    [InlineData("border-image-slice", "calc(1 + 2)", "calc(3)", "3")]
    [InlineData(
        "background-image",
        "image-set(url(a) 1x, url(b) 2x)",
        "image-set(url(\"a\") 1x, url(\"b\") 2x)",
        "image-set(url(\"a\") 1dppx, url(\"b\") 2dppx)"
    )]
    [InlineData(
        "background-image",
        "-webkit-image-set(url(a) 1x, url(b) 2x)",
        "image-set(url(\"a\") 1x, url(\"b\") 2x)",
        "image-set(url(\"a\") 1dppx, url(\"b\") 2dppx)"
    )]
    [InlineData(
        "background-image",
        "image-set('a' 1x, 'b' 192dpi)",
        "image-set(url(\"a\") 1x, url(\"b\") 192dpi)",
        "image-set(url(\"a\") 1dppx, url(\"b\") 2dppx)"
    )]
    [InlineData(
        "background-image",
        "image-set(url(a) type('image/png'), url(b) 2x type('image/avif'))",
        "image-set(url(\"a\") 1x type(\"image/png\"), url(\"b\") 2x type(\"image/avif\"))",
        "image-set(url(\"a\") 1dppx type(\"image/png\"), url(\"b\") 2dppx type(\"image/avif\"))"
    )]
    [InlineData(
        "background-image",
        "image-set(linear-gradient(red,blue) 1x)",
        "image-set(linear-gradient(red, blue) 1x)",
        "image-set(linear-gradient(rgb(255, 0, 0), rgb(0, 0, 255)) 1dppx)"
    )]
    [InlineData("background-image", "image-set(url(a))", "image-set(url(\"a\") 1x)", "image-set(url(\"a\") 1dppx)")]
    [InlineData("background-image", "image-set(none 1x)", "", "none")]
    [InlineData("background-image", "image-set()", "", "none")]
    [InlineData("background-image", "image-set(url(a) 1x 2x)", "", "none")]
    [InlineData("background-image", "image-set(url(a) -1x)", "", "none")]
    [InlineData("background-image", "image-set(image-set(url(a) 1x) 1x)", "", "none")]
    [InlineData("background-image", "-webkit-image-set('a' 1x)", "image-set(url(\"a\") 1x)", "image-set(url(\"a\") 1dppx)")]
    [InlineData(
        "background-image",
        "-webkit-image-set(linear-gradient(red,blue) 1x)",
        "image-set(linear-gradient(red, blue) 1x)",
        "image-set(linear-gradient(rgb(255, 0, 0), rgb(0, 0, 255)) 1dppx)"
    )]
    [InlineData("content", "image-set(url(a) 1x)", "image-set(url(\"a\") 1x)", "image-set(url(\"a\") 1dppx)")]
    [InlineData(
        "list-style-image",
        "image-set(url(a) 1x, url(b) 2x)",
        "image-set(url(\"a\") 1x, url(\"b\") 2x)",
        "image-set(url(\"a\") 1dppx, url(\"b\") 2dppx)"
    )]
    [InlineData("mask-image", "image-set(url(a) 1x)", "image-set(url(\"a\") 1x)", "image-set(url(\"a\") 1dppx)")]
    [InlineData("cursor", "image-set(url(a) 1x), auto", "image-set(url(\"a\") 1x), auto", "image-set(url(\"a\") 1dppx), auto")]
    [InlineData("cursor", "url(a) 2 2, auto", "url(\"a\") 2 2, auto", "url(\"a\") 2 2, auto")]
    [InlineData(
        "background-image",
        "image-set(url(a) 3dppx, url(b) 1dppx)",
        "image-set(url(\"a\") 3dppx, url(\"b\") 1dppx)",
        "image-set(url(\"a\") 3dppx, url(\"b\") 1dppx)"
    )]
    [InlineData(
        "background-image",
        "image-set(url(a) type('image/png') 2x)",
        "image-set(url(\"a\") 2x type(\"image/png\"))",
        "image-set(url(\"a\") 2dppx type(\"image/png\"))"
    )]
    [InlineData(
        "background-image",
        "image-set(url(a) 96dpi, url(b) 1dpcm)",
        "image-set(url(\"a\") 96dpi, url(\"b\") 1dpcm)",
        "image-set(url(\"a\") 1dppx, url(\"b\") 0.0264583dppx)"
    )]
    public void A_value_is_written_as_Chrome_writes_it(string property, string value, string specified, string computed)
    {
        using Scripted.Page page = Scripted.Open(
            "<div id=d></div>",
            "const addresses = t => t.replace(/url\\(\"[^\"]*\\//g, 'url(\"');"
        );
        page.Eval($"d.style.setProperty('{property}', `{value}`)");
        Assert.Equal(specified, page.Eval($"d.style.getPropertyValue('{property}')"));
        Assert.Equal(computed, page.Eval($"addresses(getComputedStyle(d).getPropertyValue('{property}'))"));
    }

    [Theory]
    [InlineData("s.border = '1px solid red'", "border: 1px solid red;")]
    [InlineData("s.borderImage = 'url(z) 3'; s.border = '1px solid red'", "border: 1px solid red;")]
    [InlineData(
        "s.border = '1px solid red'; s.borderImageSlice = '2'",
        "border-width: 1px; border-style: solid; border-color: red; border-image: none 2 / 1 / 0 stretch;"
    )]
    public void A_border_takes_its_image_away(string change, string expected)
    {
        using Scripted.Page page = Scripted.Open("<div id=d></div>", "var s = d.style;");
        Assert.Equal(expected, page.Eval($"((() => {{ {change}; return s.cssText; }})())"));
    }
}
