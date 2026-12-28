using Darkraise.Css.Values;

namespace Darkraise.Tests.Css.Values;

// Expected values are headless Chrome 150's: getComputedStyle for the colours it keeps as 8-bit sRGB, and a canvas
// pixel for the opaque ones it keeps in another space (one level of rounding apart).
[Trait("Category", "Webview")]
public sealed class CssColorTests
{
    [Theory]
    [InlineData("#f80", 255, 136, 0, 255)]
    [InlineData("#f808", 255, 136, 0, 136)]
    [InlineData("#FF8800", 255, 136, 0, 255)]
    [InlineData("#ff880080", 255, 136, 0, 128)]
    [InlineData("rebeccapurple", 102, 51, 153, 255)]
    [InlineData("Transparent", 0, 0, 0, 0)]
    [InlineData("rgb(255 128 0)", 255, 128, 0, 255)]
    [InlineData("rgb(100%, 50%, 0%)", 255, 128, 0, 255)]
    [InlineData("rgba(10, 20, 30, 0.5)", 10, 20, 30, 128)]
    [InlineData("rgb(10 20 30 / 25%)", 10, 20, 30, 64)]
    [InlineData("rgb(300 -5 none)", 255, 0, 0, 255)]
    [InlineData("rgb(calc(255 * 0.5) 0 0)", 128, 0, 0, 255)]
    [InlineData("rgb(10.4 10.6 0)", 10, 11, 0, 255)]
    [InlineData("hsl(120, 100%, 25%)", 0, 128, 0, 255)]
    [InlineData("hsl(120deg 100% 25% / .5)", 0, 128, 0, 128)]
    [InlineData("hsl(0.5turn 50 50)", 64, 191, 191, 255)]
    [InlineData("hsl(-120 100% 50%)", 0, 0, 255, 255)]
    [InlineData("hsla(240, 100%, 50%, 0.3)", 0, 0, 255, 77)]
    [InlineData("hwb(194 0% 0%)", 0, 195, 255, 255)]
    [InlineData("hwb(194 30% 40%)", 77, 135, 153, 255)]
    [InlineData("hwb(0 60% 60%)", 128, 128, 128, 255)]
    public void Legacy_syntaxes_are_8_bit_as_Chrome_keeps_them(string css, int r, int g, int b, int a) =>
        Assert.Equal(((byte)r, (byte)g, (byte)b, (byte)a), Parse(css).ToBytes());

    [Theory]
    [InlineData("lab(50% 40 59.5)", 191, 87, 0)]
    [InlineData("lab(29.69 56.12 -36.29)", 128, 0, 128)]
    [InlineData("lab(100 0 0)", 255, 255, 255)]
    [InlineData("lab(80 -100 100)", 0, 238, 0)]
    [InlineData("lch(52.2345% 72.2 56.2)", 198, 93, 6)]
    [InlineData("lch(70 45 300)", 184, 159, 242)]
    [InlineData("oklab(59.69% 0.1007 0.1191)", 198, 93, 7)]
    [InlineData("oklch(60% 0.15 50)", 196, 96, 22)]
    [InlineData("oklch(0.7 0.4 140)", 0, 205, 0)]
    [InlineData("oklch(40% 30% 270deg)", 47, 64, 135)]
    [InlineData("color-mix(in srgb, red, blue)", 128, 0, 128)]
    [InlineData("color-mix(in srgb, red 30%, blue)", 77, 0, 179)]
    [InlineData("color-mix(in oklab, red, blue)", 140, 83, 162)]
    [InlineData("color-mix(red, blue)", 140, 83, 162)]
    [InlineData("color-mix(in oklab, #fff 20%, black)", 22, 22, 22)]
    [InlineData("color-mix(in srgb-linear, red, lime)", 188, 188, 0)]
    [InlineData("color-mix(in lab, red, blue)", 193, 0, 136)]
    [InlineData("color-mix(in xyz, red, blue)", 188, 0, 188)]
    [InlineData("color-mix(in hsl, red, blue)", 255, 0, 255)]
    [InlineData("color-mix(in hsl longer hue, red, blue)", 0, 255, 0)]
    [InlineData("color-mix(in hsl increasing hue, red, blue)", 0, 255, 0)]
    [InlineData("color-mix(in hsl decreasing hue, red, blue)", 255, 0, 255)]
    [InlineData("color-mix(in hsl longer hue, red, red)", 0, 255, 255)]
    [InlineData("color-mix(in hsl, red 30%, lime)", 153, 255, 0)]
    [InlineData("color-mix(in hsl, white, blue)", 159, 159, 223)]
    [InlineData("color-mix(in hsl, blue, gray)", 64, 64, 191)]
    [InlineData("color-mix(in hsl, black, gray)", 64, 64, 64)]
    [InlineData("color-mix(in hsl, white 20%, black)", 51, 51, 51)]
    [InlineData("color-mix(in hwb longer hue, red 25%, lime)", 0, 255, 255)]
    [InlineData("color-mix(in hwb, white, blue)", 128, 128, 255)]
    [InlineData("color-mix(in hwb, rgb(10 200 30), rgb(200 100 50))", 163, 200, 30)]
    [InlineData("color-mix(in lch, red, blue)", 245, 0, 134)]
    [InlineData("color-mix(in lch longer hue, red, blue)", 0, 130, 64)]
    [InlineData("color-mix(in lch, white, blue)", 175, 137, 255)]
    [InlineData("color-mix(in lch, black, white)", 119, 119, 119)]
    [InlineData("color-mix(in lch, yellow 80%, purple)", 255, 189, 7)]
    [InlineData("color-mix(in oklch, red, blue)", 186, 0, 194)]
    [InlineData("color-mix(in oklch LONGER HUE, red, blue)", 0, 147, 0)]
    [InlineData("color-mix(in oklch decreasing hue, blue, red)", 0, 147, 0)]
    [InlineData("color-mix(in oklch, white 40%, green)", 122, 179, 117)]
    [InlineData("color-mix(in oklch, #888, #777)", 127, 127, 127)]
    [InlineData("color-mix(in hsl, lab(50 60 20), oklch(0.7 0.1 200))", 120, 60, 199)]
    [InlineData("color-mix(in oklch, aliceblue, red)", 255, 155, 139)]
    [InlineData("color-mix(in oklch, rgb(145 128 128), blue 20%)", 161, 103, 125)]
    [InlineData("color-mix(in oklch longer hue, white, red)", 57, 217, 239)]
    [InlineData("color-mix(in hsl longer hue, white, blue 20%)", 235, 224, 233)]
    [InlineData("color-mix(in hwb longer hue, white, blue 20%)", 255, 204, 245)]
    public void Other_spaces_convert_to_srgb_within_a_level_and_clip(string css, int r, int g, int b)
    {
        (byte R, byte G, byte B, byte A) bytes = Parse(css).ToBytes();
        Assert.True(
            Math.Abs(bytes.R - r) <= 1 && Math.Abs(bytes.G - g) <= 1 && Math.Abs(bytes.B - b) <= 1 && bytes.A == 255,
            $"{css}: {bytes} against Chrome's ({r}, {g}, {b})"
        );
    }

    [Theory]
    // color(srgb 0.5 0 0.5 / 0.4): the percentages sum to 40%, which scales the alpha.
    [InlineData("color-mix(in srgb, red 20%, blue 20%)", 0.5, 0, 0.5, 0.4)]
    // color(srgb 0.334204 0 0.665796 / 0.75098): the half-transparent red is premultiplied, its alpha 128/255.
    [InlineData("color-mix(in srgb, rgb(255 0 0 / .5), blue)", 0.334204, 0, 0.665796, 0.75098)]
    // oklab(0.627966 0.22488 0.125859 / 0.6): transparent adds no colour.
    [InlineData("color-mix(in oklab, red 60%, transparent)", 1, 0, 0, 0.6)]
    // color(srgb 1 0 1 / 0.75098): the hue is not premultiplied.
    [InlineData("color-mix(in hsl, rgb(255 0 0 / .5), blue)", 1, 0, 1, 0.75098)]
    [InlineData("color-mix(in hsl, teal 20%, gold 30%)", 0.235525, 0.800784, 0, 0.5)]
    [InlineData("color-mix(in hwb, teal, transparent)", 0, 0.501961, 0.501961, 0.5)]
    public void Mixes_premultiply_and_scale_alpha_as_Chrome_does(string css, double r, double g, double b, double a)
    {
        CssColor color = Parse(css);
        Assert.Equal(r, color.R, 0.0001);
        Assert.Equal(g, color.G, 0.0001);
        Assert.Equal(b, color.B, 0.0001);
        Assert.Equal(a, color.A, 0.0001);
    }

    [Theory]
    [InlineData("#12")]
    [InlineData("#12345")]
    [InlineData("rgb(1,2,3%)")]
    [InlineData("rgb(1 2, 3)")]
    [InlineData("rgb(none, 0, 0)")]
    [InlineData("hsl(1, 2, 3)")]
    [InlineData("hwb(0, 10%, 10%)")]
    [InlineData("lab(1, 2, 3)")]
    [InlineData("color-mix(in srgb, red 0%, blue 0%)")]
    [InlineData("color-mix(in srgb, red 120%, blue)")]
    [InlineData("color-mix(in hsl hue, red, blue)")]
    [InlineData("color-mix(in hsl longer, red, blue)")]
    [InlineData("color-mix(in srgb longer hue, red, blue)")]
    [InlineData("color-mix(longer hue, red, blue)")]
    [InlineData("rgb(1 2 3 / 4 / 5)")]
    [InlineData("notacolor")]
    [InlineData("rgb(calc(1px) 0 0)")]
    [InlineData("rgba()")]
    [InlineData("oklch(1 2)")]
    [InlineData("light-dark(red)")]
    [InlineData("light-dark(red blue)")]
    [InlineData("light-dark(red, blue, lime)")]
    public void Malformed_colours_do_not_parse(string css) => Assert.Null(CssColorParser.Parse(Reader(css)));

    [Fact]
    public void CurrentColor_and_system_colours_resolve_where_the_element_is_known()
    {
        var red = new CssColor(1, 0, 0, 1);
        Assert.Equal(red, CssColorParser.Parse(Reader("currentColor"))!.Resolve(red, dark: false));
        CssColorValue canvas = CssColorParser.Parse(Reader("Canvas"))!;
        Assert.Equal(((byte)255, (byte)255, (byte)255, (byte)255), canvas.Resolve(red, dark: false).ToBytes());
        Assert.Equal(((byte)18, (byte)18, (byte)18, (byte)255), canvas.Resolve(red, dark: true).ToBytes());

        CssColorValue mix = CssColorParser.Parse(Reader("color-mix(in srgb, currentcolor 25%, white)"))!;
        Assert.IsType<CssColorMix>(mix);
        Assert.Equal(((byte)255, (byte)191, (byte)191, (byte)255), mix.Resolve(red, dark: false).ToBytes());

        CssColorValue round = CssColorParser.Parse(Reader("color-mix(in hsl longer hue, currentcolor, blue)"))!;
        Assert.Equal(((byte)0, (byte)255, (byte)0, (byte)255), round.Resolve(red, dark: false).ToBytes());
    }

    [Fact]
    public void The_named_colours_are_the_148_of_CSS_Color_4()
    {
        Assert.Equal(148, CssNamedColors.Names.Count());
        Assert.True(CssNamedColors.TryGet("LightGoldenRodYellow", out CssColor color));
        Assert.Equal(((byte)250, (byte)250, (byte)210, (byte)255), color.ToBytes());
    }

    private static CssValueReader Reader(string css) => new(CssDeclarationParser.Components(css));

    private static CssColor Parse(string css)
    {
        CssValueReader reader = Reader(css);
        CssColorValue? value = CssColorParser.Parse(reader);
        Assert.True(value is CssAbsoluteColor && reader.AtEnd, $"{css} did not parse to an absolute colour");
        return ((CssAbsoluteColor)value!).Color;
    }
}
