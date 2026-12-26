using Darkraise.Css;
using static Darkraise.Tests.Css.Syntax.CssDump;

namespace Darkraise.Tests.Css.Syntax;

[Trait("Category", "Webview")]
public sealed class CssLimitsTests
{
    [Fact]
    public void The_defaults_are_the_documented_caps()
    {
        CssLimits limits = new CssParseOptions().Limits;

        Assert.Equal(8 * 1024 * 1024, limits.MaxSheetLength);
        Assert.Equal(100_000, limits.MaxRules);
        Assert.Equal(64, limits.MaxNesting);
    }

    [Fact]
    public void A_cap_below_one_is_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new CssLimits { MaxSheetLength = 0 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new CssLimits { MaxRules = 0 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new CssLimits { MaxNesting = 0 });
    }

    [Fact]
    public void A_sheet_past_its_length_is_parsed_up_to_it()
    {
        StyleSheet sheet = Parse("a{}b{}", new CssLimits { MaxSheetLength = 3 });

        Assert.Equal("<ident a>{}", Rules(sheet.Rules));
        Assert.Equal(CssLimitHits.SheetLength, sheet.LimitHits);
    }

    [Theory]
    [InlineData("a{} b{} c{}", "<ident a>{} <ident b>{}")]
    [InlineData("a{b{} c{}} d{}", "<ident a>{<ident b>{}}")]
    [InlineData("a{&{} b:c}", "<ident a>{<delim &>{}}")]
    [InlineData("@a; @b; @c;", "@a; @b;")]
    public void The_parse_stops_at_the_rule_past_the_cap(string css, string expected)
    {
        StyleSheet sheet = Parse(css, new CssLimits { MaxRules = 2 });

        Assert.Equal(expected, Rules(sheet.Rules));
        Assert.Equal(CssLimitHits.Rules, sheet.LimitHits);
    }

    [Theory]
    [InlineData("a{b{c{d:e}} f:g}", "<ident a>{<ident b>{} nested{f:<ident g>;}}")]
    [InlineData("a{b:((c)) d}", "<ident a>{b:(())< ><ident d>;}")]
    [InlineData("a{b:f(g(h)) i}", "<ident a>{b:<fn f><fn g><)><)>< ><ident i>;}")]
    [InlineData("@m{@n{@o{} p{}} q{}}", "@m{@n{} <ident q>{}}")]
    public void Blocks_past_the_nesting_cap_are_left_out(string css, string expected)
    {
        StyleSheet sheet = Parse(css, new CssLimits { MaxNesting = 2 });

        Assert.Equal(expected, Rules(sheet.Rules));
        Assert.Equal(CssLimitHits.Nesting, sheet.LimitHits);
    }

    [Theory]
    [InlineData("a{b:", "(", "")]
    [InlineData("a{b:", "f(", "")]
    [InlineData("", "a{", "")]
    [InlineData("", "@a{", "")]
    [InlineData("a{b:", "[(", "")]
    public void Input_nested_far_past_the_cap_parses_in_bounded_stack(string prefix, string unit, string suffix)
    {
        string css = prefix + string.Concat(Enumerable.Repeat(unit, 200_000)) + suffix;

        StyleSheet sheet = StyleSheet.Parse(css);

        Assert.Equal(CssLimitHits.Nesting, sheet.LimitHits);
    }

    private static StyleSheet Parse(string css, CssLimits limits) =>
        StyleSheet.Parse(css, new CssParseOptions { Limits = limits });
}
