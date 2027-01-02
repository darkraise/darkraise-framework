using Darkraise.Css.Values;

namespace Darkraise.Tests.Css.Values;

[Trait("Category", "Webview")]
public sealed class CssMathTests
{
    private static readonly CssLengthContext Context = new(
        FontSize: 16,
        RootFontSize: 20,
        ExHeight: 8,
        ChWidth: 9,
        ViewportWidth: 1280,
        ViewportHeight: 800
    );

    [Theory]
    [InlineData("calc(10px + 5px)", "15px")]
    [InlineData("calc(1in + 2pt)", "98.66666666666667px")]
    [InlineData("calc(1in - 96px)", "0px")]
    [InlineData("calc(2 * 3px)", "6px")]
    [InlineData("calc(3px / 2)", "1.5px")]
    [InlineData("calc((1px + 2px) * 3)", "9px")]
    [InlineData("calc(10% + 20%)", "30%")]
    [InlineData("min(10px, 2px, 5px)", "2px")]
    [InlineData("clamp(10px, 50px, 20px)", "20px")]
    [InlineData("calc(1turn + 90deg)", "450deg")]
    [InlineData("calc(1s + 500ms)", "1.5s")]
    [InlineData("calc(100% - 2em)", "(100% + -2em)")]
    [InlineData("min(100%, 600px)", "min(100%, 600px)")]
    [InlineData("calc(2em + 1em + 4px)", "(3em + 4px)")]
    public void Absolute_units_fold_and_relative_ones_stay(string css, string expected) =>
        Assert.Equal(expected, Numeric(css)!.ToString());

    [Theory]
    [InlineData("calc(100% - 2em)", 200, 168)]
    [InlineData("min(100%, 600px)", 1000, 600)]
    [InlineData("min(100%, 600px)", 500, 500)]
    [InlineData("max(10vw, 20rem)", 0, 400)]
    [InlineData("clamp(200px, 50%, 800px)", 300, 200)]
    [InlineData("clamp(200px, 50%, 800px)", 1000, 500)]
    [InlineData("clamp(200px, 50%, 100px)", 1000, 200)]
    [InlineData("calc(2ex + 1ch + 1vmin + 1vmax)", 0, 45.8)]
    [InlineData("calc(100% / 3 - 2 * 1em)", 600, 168)]
    [InlineData("calc(1px * infinity)", 0, 33_554_428)]
    [InlineData("calc(-1px * infinity)", 0, -33_554_428)]
    [InlineData("calc(1px * NaN)", 0, 0)]
    [InlineData("calc(e * 1px - pi * 1px)", 0, -0.423310825130748)]
    [InlineData("calc(1px * tan(90deg))", 0, 33_554_428)]
    [InlineData("calc(1px * cos(90deg))", 0, 0)]
    [InlineData("calc(1px * sin(pi / 6))", 0, 0.5)]
    [InlineData("atan2(-1px, -1px)", 0, -135)]
    [InlineData("acos(0)", 0, 90)]
    [InlineData("round(up, 1px, 1px * infinity)", 0, 33_554_428)]
    [InlineData("round(down, 1px, 1px * infinity)", 0, 0)]
    [InlineData("mod(5px, 0px)", 0, 0)]
    [InlineData("rem(5px, 1px * infinity)", 0, 5)]
    [InlineData("hypot(1px * infinity, 3px)", 0, 33_554_428)]
    public void Resolving_uses_the_font_the_viewport_and_the_basis(string css, double basis, double expected) =>
        Assert.Equal(expected, Numeric(css)!.Resolve(Context, basis), 1e-9);

    // The width getComputedStyle() of Chrome 150 gives an absolutely positioned box in a block 800 px wide, of a font size of
    // 20 px and a line height of 30 px.
    [Theory]
    [InlineData("round(189.5px,10px)", "190px")]
    [InlineData("round(up,189.5px,8px)", "192px")]
    [InlineData("round(down,-13px,5px)", "0px")]
    [InlineData("round(to-zero,-13px,5px)", "0px")]
    [InlineData("round(-13px,5px)", "0px")]
    [InlineData("round(nearest,15px,10px)", "20px")]
    [InlineData("round(-15px,10px)", "0px")]
    [InlineData("calc(1px * round(2.5))", "3px")]
    [InlineData("calc(1px * round(-2.5))", "0px")]
    [InlineData("mod(18px,5px)", "3px")]
    [InlineData("mod(-18px,5px)", "2px")]
    [InlineData("rem(-18px,5px)", "0px")]
    [InlineData("calc(20px + rem(-18px,5px))", "17px")]
    [InlineData("mod(18px,-5px)", "0px")]
    [InlineData("calc(30px + mod(18px,-5px))", "28px")]
    [InlineData("abs(-10%)", "80px")]
    [InlineData("abs(1em - 50px)", "30px")]
    [InlineData("calc(10px * sign(-3px))", "0px")]
    [InlineData("calc(10px * sign(1em - 3px))", "10px")]
    [InlineData("calc(sign(1em - 30px) * -10px)", "10px")]
    [InlineData("calc(1px * sqrt(16))", "4px")]
    [InlineData("calc(1px*pow(2,3))", "8px")]
    [InlineData("hypot(3px,4px)", "5px")]
    [InlineData("hypot(3em,4em)", "100px")]
    [InlineData("hypot(30%,40%)", "400px")]
    [InlineData("calc(1px * hypot(3,4))", "5px")]
    [InlineData("calc(100px * sin(30deg))", "50px")]
    [InlineData("calc(100px * sin(0.5235987755982988))", "50px")]
    [InlineData("calc(100px * cos(60deg))", "50px")]
    [InlineData("calc(100px * tan(45deg))", "100px")]
    [InlineData("calc(1px * exp(2))", "7.375px")]
    [InlineData("calc(1px*log(100,10))", "2px")]
    [InlineData("calc(1px*log(e))", "1px")]
    [InlineData("calc(10px / 2px * 1px)", "5px")]
    [InlineData("calc(100px * calc(10px/20px))", "50px")]
    [InlineData("calc(100px / sqrt(4))", "50px")]
    [InlineData("calc(100px / sign(1em))", "100px")]
    [InlineData("round(10px,0px)", "0px")]
    [InlineData("round(33%,10px)", "260px")]
    [InlineData("round(33%,7%)", "280px")]
    [InlineData("clamp(none,5px,none)", "5px")]
    [InlineData("clamp(10px,5px,none)", "10px")]
    [InlineData("clamp(none,50px,20px)", "20px")]
    [InlineData("max(1px, abs(-20px))", "20px")]
    [InlineData("round(1em,7px)", "21px")]
    [InlineData("round(2lh,7px)", "63px")]
    [InlineData("1lh", "30px")]
    [InlineData("calc(1lh - 1em)", "10px")]
    [InlineData("calc(1px*sign(10%))", "1px")]
    [InlineData("calc(1px * mod(5,3) )", "2px")]
    [InlineData("calc(1px * log(0))", "0px")]
    public void The_functions_of_level_4_give_Chromes_widths(string css, string expected)
    {
        var context = new CssLengthContext(20, 16, 10, 10, 800, 600) { LineHeight = 30 };
        double width = Math.Max(0, Numeric(css)!.Resolve(context, 800));
        Assert.Equal(expected, FormattableString.Invariant($"{Math.Floor(width * 64 + 0.001) / 64}px"));
    }

    [Theory]
    [InlineData("round(18.5px)")]
    [InlineData("sqrt(16)")]
    [InlineData("round(10px,2)")]
    [InlineData("mod(10px,3)")]
    [InlineData("round(foo,1px,2px)")]
    [InlineData("round(1px,2px,3px)")]
    [InlineData("calc(1px * pow(2px,2))")]
    [InlineData("calc(1px*sqrt(4px))")]
    public void Chrome_refuses_these_as_a_width(string css) =>
        Assert.True(Numeric(css) is null or { Kind: CssNumericKind.Number });

    [Theory]
    [InlineData("calc(1px + 2)")]
    [InlineData("calc(1px+2px)")]
    [InlineData("calc(1px +2px)")]
    [InlineData("calc(1px * 2px)")]
    [InlineData("calc(2 / 1px)")]
    [InlineData("calc(2deg / 1px)")]
    [InlineData("atan2(1px, 1)")]
    [InlineData("calc(1fr)")]
    [InlineData("calc(1px, 2px)")]
    [InlineData("clamp(1px, 2px)")]
    [InlineData("min(1px, 1deg)")]
    [InlineData("calc()")]
    [InlineData("calc(1foo)")]
    public void Malformed_or_mixed_kinds_do_not_parse(string css) => Assert.Null(Numeric(css));

    [Fact]
    public void A_math_function_is_kept_where_a_negative_literal_is_refused()
    {
        Assert.Null(Length("-5px", nonNegative: true));
        Assert.Equal("-5px", Length("calc(-5px)", nonNegative: true)!.ToString());
        Assert.Equal("0px", Length("0", nonNegative: true)!.ToString());
        Assert.Null(Length("calc(0)", nonNegative: true));
    }

    [Theory]
    [InlineData("3", 3)]
    [InlineData("calc(1.5)", 2)]
    [InlineData("calc(-1.5)", -1)]
    [InlineData("calc(2.4)", 2)]
    public void Integers_round_half_up_as_CSS_Values_rounds_them(string css, int expected) =>
        Assert.Equal(expected, CssGrammar.Integer(new CssValueReader(CssDeclarationParser.Components(css))));

    [Fact]
    public void A_non_integer_literal_is_not_an_integer() =>
        Assert.Null(CssGrammar.Integer(new CssValueReader(CssDeclarationParser.Components("1.5"))));

    private static CssNumeric? Numeric(string css)
    {
        var reader = new CssValueReader(CssDeclarationParser.Components(css));
        CssNumeric? value = CssGrammar.Numeric(reader, _ => true);
        return value is not null && reader.AtEnd ? value : null;
    }

    private static CssNumeric? Length(string css, bool nonNegative)
    {
        var reader = new CssValueReader(CssDeclarationParser.Components(css));
        return CssGrammar.LengthPercentage(reader, nonNegative);
    }
}
