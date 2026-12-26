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
    public void Resolving_uses_the_font_the_viewport_and_the_basis(string css, double basis, double expected) =>
        Assert.Equal(expected, Numeric(css)!.Resolve(Context, basis), 1e-9);

    [Theory]
    [InlineData("calc(1px + 2)")]
    [InlineData("calc(1px+2px)")]
    [InlineData("calc(1px +2px)")]
    [InlineData("calc(1px * 2px)")]
    [InlineData("calc(2 / 1px)")]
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
