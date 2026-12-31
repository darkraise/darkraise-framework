using Darkraise.Css;
using Darkraise.Css.Selectors;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Css.Selectors;

[Trait("Category", "Webview")]
public sealed class CssSelectorParsingTests
{
    [Theory]
    [InlineData("div.a#b[x=y i]:hover > p::before", "div.a#b[x=\"y\" i]:hover > p::before")]
    [InlineData("UL   LI+li ~ *", "ul li + li ~ *")]
    [InlineData("*.card, * p", ".card, * p")]
    [InlineData("*|p, |*", "*|p, |*")]
    [InlineData(":is(h1, :bogus), :where()", ":is(h1), :where()")]
    [InlineData(":has(> img, + p, ~ i, b)", ":has(> img, + p, ~ i, b)")]
    [InlineData(":not(.a):NOT(.b)", ":not(.a):not(.b)")]
    [InlineData("p:BEFORE, ::-WEBKIT-scrollbar, a:first-line", "p::before, ::-webkit-scrollbar, a::first-line")]
    [InlineData(
        "INPUT::File-Selector-Button, ::-webkit-file-upload-button",
        "input::file-selector-button, ::-webkit-file-upload-button"
    )]
    [InlineData(":HOST(DIV.a), :host, :host-context( .x )", ":host(div.a), :host, :host-context(.x)")]
    [InlineData("::slotted( p )::BEFORE, slot::slotted(.a)", "::slotted(p)::before, slot::slotted(.a)")]
    [InlineData("::part( a  b ), x-y::part(a):hover::after", "::part(a b), x-y::part(a):hover::after")]
    [InlineData(":lang( EN ), :dir(LTR)", ":lang(EN), :dir(LTR)")]
    [InlineData("::-webkit-scrollbar-thumb:hover, a::before::marker", "::-webkit-scrollbar-thumb:hover, a::before::marker")]
    [InlineData("::highlight(a), :fullscreen", "::highlight(a), :fullscreen")]
    [InlineData("#\\31 a, .b\\26 c", "#\\31 a, .b\\&c")]
    [InlineData("[data-x=\"a\\\"b\"], [*|y~=z]", "[data-x=\"a\\\"b\"], [*|y~=\"z\"]")]
    [InlineData("&, &.a", "&, &.a")]
    public void Selectors_are_written_back_in_canonical_form(string text, string expected)
    {
        Assert.Equal(expected, CssSelector.Parse(text).ToString());
    }

    [Theory]
    [InlineData("odd", "2n+1")]
    [InlineData("EVEN", "2n")]
    [InlineData("5", "5")]
    [InlineData("-5", "-5")]
    [InlineData("+5", "5")]
    [InlineData("n", "n")]
    [InlineData("-n", "-n")]
    [InlineData("+n", "n")]
    [InlineData("0n+2", "2")]
    [InlineData("2n+1", "2n+1")]
    [InlineData(" 2n + 1 ", "2n+1")]
    [InlineData("2n- 1", "2n-1")]
    [InlineData("2n -1", "2n-1")]
    [InlineData("-n+3", "-n+3")]
    [InlineData("n-3", "n-3")]
    [InlineData("-n-3", "-n-3")]
    [InlineData("-N- 3", "-n-3")]
    [InlineData("3n-2", "3n-2")]
    [InlineData("99999999999", "2147483647")]
    [InlineData("2n of .a, #b", "2n of .a, #b")]
    public void An_plus_B_reads_every_form_of_CSS_Syntax(string argument, string expected)
    {
        Assert.Equal($":nth-child({expected})", CssSelector.Parse($":nth-child({argument})").ToString());
    }

    [Theory]
    [InlineData("2n 1")]
    [InlineData("+ n")]
    [InlineData("n+")]
    [InlineData("2n+-1")]
    [InlineData("--n")]
    [InlineData("1.5")]
    [InlineData("2n + +1")]
    [InlineData("n - -1")]
    public void An_plus_B_refuses_what_CSS_Syntax_refuses(string argument)
    {
        Assert.False(CssSelector.TryParse($":nth-child({argument})", out _));
    }

    [Fact]
    public void Number_tokens_record_an_explicit_sign()
    {
        var values = Darkraise.Css.Syntax.CssParser.ParseComponentValues("+1 -2 3 +4px 5px", CssLimits.Default, default);
        bool[] signs = [.. values.OfType<CssToken>().Where(t => t.Kind != CssTokenKind.Whitespace).Select(t => t.HasSign)];
        Assert.Equal([true, true, false, true, false], signs);
    }

    [Fact]
    public void Argument_lists_nest_32_deep_and_no_deeper()
    {
        Assert.True(CssSelector.TryParse(Nest("not", SelectorParser.MaxNesting), out _));
        Assert.False(CssSelector.TryParse(Nest("not", SelectorParser.MaxNesting + 1), out _));
        Assert.Equal(Nest("is", SelectorParser.MaxNesting), CssSelector.Parse(Nest("is", SelectorParser.MaxNesting)).ToString());

        // A forgiving list drops the item that goes too deep: the innermost :is() is left valid and empty.
        string empty =
            string.Concat(Enumerable.Repeat(":is(", SelectorParser.MaxNesting)) + new string(')', SelectorParser.MaxNesting);
        Assert.Equal(empty, CssSelector.Parse(Nest("is", SelectorParser.MaxNesting + 1)).ToString());
    }

    // CSS.supports("selector(...)") and querySelector() of Chrome 150 refuse each.
    [Theory]
    [InlineData(":host()")]
    [InlineData(":host(div p)")]
    [InlineData(":host(div,p)")]
    [InlineData(":host-context(a,b)")]
    [InlineData("::slotted(p):hover")]
    [InlineData("::slotted(p) a")]
    [InlineData("::slotted()")]
    [InlineData("::slotted(a b)")]
    [InlineData("::slotted(a)::slotted(a)")]
    [InlineData("::part()")]
    [InlineData("::part(\"a\")")]
    [InlineData(":lang()")]
    [InlineData(":lang(\"en\")")]
    [InlineData(":lang(en,fr)")]
    [InlineData(":lang(en fr)")]
    [InlineData("::before:hover")]
    [InlineData("a, :unknown")]
    [InlineData(":not(:unknown)")]
    [InlineData(":has(:unknown)")]
    public void Chrome_refuses_these_too(string text) => Assert.False(CssSelector.TryParse(text, out _));

    [Fact]
    public void A_long_run_of_pseudo_elements_is_refused_without_deep_recursion()
    {
        Assert.False(CssSelector.TryParse(string.Concat(Enumerable.Repeat("::before", 100_000)), out _));
        Assert.False(CssSelector.TryParse(string.Concat(Enumerable.Repeat("::part(a)", 100_000)), out _));
    }

    [Fact]
    public void A_complex_selector_holds_at_most_512_simple_selectors()
    {
        string Items(int count) => string.Join(", ", Enumerable.Repeat("p", count));

        Assert.True(CssSelector.TryParse($":is({Items(SelectorParser.MaxSize - 1)})", out _));
        Assert.False(CssSelector.TryParse($":is({Items(SelectorParser.MaxSize)})", out _));
        Assert.True(CssSelector.TryParse(string.Join(", ", Enumerable.Repeat(".a .b", 5000)), out _));
    }

    [Theory]
    [InlineData("*", 0, 0, 0)]
    [InlineData("li", 0, 0, 1)]
    [InlineData("ul li", 0, 0, 2)]
    [InlineData("ul ol+li", 0, 0, 3)]
    [InlineData("h1 + *[rel=up]", 0, 1, 1)]
    [InlineData("ul ol li.red", 0, 1, 3)]
    [InlineData("li.red.level", 0, 2, 1)]
    [InlineData("#x34y", 1, 0, 0)]
    [InlineData("#s12:not(FOO)", 1, 0, 1)]
    [InlineData(".foo :is(.bar, #baz)", 1, 1, 0)]
    [InlineData(":where(#a) p", 0, 0, 1)]
    [InlineData("p::before", 0, 0, 2)]
    [InlineData("p:before", 0, 0, 2)]
    [InlineData(":nth-child(2n of .a, #b)", 1, 1, 0)]
    [InlineData(":nth-of-type(2)", 0, 1, 0)]
    [InlineData(":has(> #a, .b)", 1, 0, 0)]
    [InlineData(":not(div p, .x)", 0, 1, 0)]
    [InlineData(":host", 0, 1, 0)]
    [InlineData(":host(#a)", 1, 1, 0)]
    [InlineData(":host-context(p)", 0, 1, 1)]
    [InlineData("::slotted(.a)", 0, 1, 1)]
    [InlineData("::part(a):hover", 0, 1, 1)]
    [InlineData("&", 0, 0, 0)]
    [InlineData("[a]:hover", 0, 2, 0)]
    public void Specificity_is_Selectors_Level_4s(string text, int ids, int classes, int types)
    {
        CssSpecificity specificity = CssSelector.Parse(text).Selectors[0].Specificity;
        Assert.Equal((ids, classes, types), (specificity.Ids, specificity.Classes, specificity.Types));
    }

    [Fact]
    public void Specificities_order_by_ids_then_classes_then_types()
    {
        CssSpecificity Of(string text) => CssSelector.Parse(text).Selectors[0].Specificity;

        Assert.True(Of("#a") > Of(".a.b.c.d.e.f.g.h.i.j.k"));
        Assert.True(Of(".a") > Of("a b c d e f g h i j k"));
        Assert.True(Of("a.b") > Of(".b"));
        Assert.Equal(0, Of(".a").CompareTo(Of("[x]")));
    }

    [Fact]
    public void Invalid_selectors_throw_from_Parse_and_the_queries()
    {
        HtmlDocument document = HtmlDocument.Parse("<p id=a>x</p>");
        HtmlElement p = document.GetElementById("a")!;

        Assert.Throws<FormatException>(() => CssSelector.Parse("p:bogus"));
        Assert.Throws<FormatException>(() => document.QuerySelector(""));
        Assert.Throws<FormatException>(() => document.QuerySelectorAll("p,"));
        Assert.Throws<FormatException>(() => p.Matches("> p"));
        Assert.Throws<FormatException>(() => p.Closest(":has()"));
        Assert.Throws<ArgumentNullException>(() => CssSelector.Parse(null!));
        Assert.Throws<ArgumentNullException>(() => ((HtmlNode)null!).QuerySelector("p"));
        Assert.Throws<ArgumentNullException>(() => CssSelector.Parse("p").Matches(null!));
    }

    [Fact]
    public void A_selector_with_a_pseudo_element_matches_no_element()
    {
        HtmlDocument document = HtmlDocument.Parse("<p>x</p>");
        Assert.Empty(document.QuerySelectorAll("p::before, ::-webkit-scrollbar"));
        Assert.Single(document.QuerySelectorAll("p::before, p"));
    }

    private static string Nest(string function, int depth) =>
        string.Concat(Enumerable.Repeat($":{function}(", depth)) + "p" + new string(')', depth);
}
