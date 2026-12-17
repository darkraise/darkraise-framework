using Darkraise.Css;
using static Darkraise.Tests.Css.Syntax.CssDump;

namespace Darkraise.Tests.Css.Syntax;

[Trait("Category", "Webview")]
public sealed class CssParserTests
{
    [Theory]
    [InlineData("a { color: red; }", "<ident a>< >{color:<ident red>;}")]
    [InlineData("a{COLOR:Red;--Accent: Blue}", "<ident a>{color:<ident Red>;--Accent:<ident Blue>;}")]
    [InlineData("a{b: rgb(1, 2) [x (y)]}", "<ident a>{b:<fn rgb><number 1i><,>< ><number 2i><)>< >[<ident x>< >(<ident y>)];}")]
    [InlineData("a{b: f(}) ; c: d}", "<ident a>{b:<fn f><}><)>;c:<ident d>;}")]
    public void Style_rules_and_declarations(string css, string expected) => Assert.Equal(expected, Parse(css));

    [Theory]
    [InlineData("a{b:c !important}", "<ident a>{b:<ident c>!;}")]
    [InlineData("a{d:e! IMPORTANT ;}", "<ident a>{d:<ident e>!;}")]
    [InlineData("a{f:!important}", "<ident a>{f:!;}")]
    [InlineData("a{g: h important}", "<ident a>{g:<ident h>< ><ident important>;}")]
    [InlineData("a{g: !important x}", "<ident a>{g:<delim !><ident important>< ><ident x>;}")]
    public void Important_flags(string css, string expected) => Assert.Equal(expected, Parse(css));

    [Theory]
    [InlineData("a{color red; b:c; :x; 5:y; d:e}", "<ident a>{b:<ident c>;d:<ident e>;}")]
    [InlineData("a{b: 'x\n; c: d}", "<ident a>{b:<bad-string>;c:<ident d>;}")]
    [InlineData("} a{b:c}", "<}>< ><ident a>{b:<ident c>;}")]
    [InlineData("a{b:c", "<ident a>{b:<ident c>;}")]
    [InlineData("a{b:c; d{e:f", "<ident a>{b:<ident c>; <ident d>{e:<ident f>;}}")]
    [InlineData("a{b:c} d", "<ident a>{b:<ident c>;}")]
    [InlineData("<!-- a{} -->", "<ident a>{}")]
    [InlineData("--x:{a:b} c{}", "<ident c>{}")]
    public void Malformed_input_is_recovered_as_browsers_do(string css, string expected) => Assert.Equal(expected, Parse(css));

    [Theory]
    [InlineData("a{--Main: {x} y ; --e:;}", "<ident a>{--Main:{<ident x>}< ><ident y>;--e:;}")]
    [InlineData(
        "a{b:{c}; d:{e} f; g:h{i}; j:k}",
        "<ident a>{b:{<ident c>}; <ident d><:>{} <ident g><:><ident h>{} nested{j:<ident k>;}}"
    )]
    [InlineData("a{b:{c} ! IMPORTANT ; d:{e}}", "<ident a>{b:{<ident c>}!;d:{<ident e>};}")]
    [InlineData("a{b:{c{d:e} f} g; h:i}", "<ident a>{<ident b><:>{<ident c>{d:<ident e>;}} nested{h:<ident i>;}}")]
    public void A_brace_block_is_a_whole_value_or_a_custom_property_value(string css, string expected) =>
        Assert.Equal(expected, Parse(css));

    [Theory]
    [InlineData(
        "a{color:red; &:hover{color:blue} b:hover{x:y} c:d}",
        "<ident a>{color:<ident red>; <delim &><:><ident hover>{color:<ident blue>;} <ident b><:><ident hover>{x:<ident y>;} nested{c:<ident d>;}}"
    )]
    [InlineData("a{&.x{} y:z}", "<ident a>{<delim &><delim .><ident x>{} nested{y:<ident z>;}}")]
    [InlineData("a{ @media (x) { color: red; b{} } }", "<ident a>{@media< >(<ident x>)< >{color:<ident red>; <ident b>{}}}")]
    [InlineData("a{b:c; @x y; d:e}", "<ident a>{b:<ident c>; @x< ><ident y>; nested{d:<ident e>;}}")]
    [InlineData("a{@x y}", "<ident a>{@x< ><ident y>;}")]
    public void Nested_rules_and_the_declarations_between_them(string css, string expected) => Assert.Equal(expected, Parse(css));

    [Theory]
    [InlineData("@import url(a.css) screen;", "@import< ><url a.css>< ><ident screen>;")]
    [InlineData(
        "@media (min-width: 600px) { a { b: c } }",
        "@media< >(<ident min-width><:>< ><dimension 600i px>)< >{<ident a>< >{b:<ident c>;}}"
    )]
    [InlineData("@font-face { font-family: X; src: url(x.ttf) }", "@font-face< >{font-family:<ident X>;src:<url x.ttf>;}")]
    [InlineData(
        "@keyframes spin { from { opacity: 0 } 50% { opacity: .5 } to { opacity: 1 } }",
        "@keyframes< ><ident spin>< >{<ident from>< >{opacity:<number 0i>;} <percentage 50i>< >{opacity:<number 0.5>;} <ident to>< >{opacity:<number 1i>;}}"
    )]
    [InlineData("@MEDIA x{}", "@media< ><ident x>{}")]
    [InlineData("@charset \"x\"", "@charset< ><string x>;")]
    [InlineData("@media x { } } a{}", "@media< ><ident x>< >{} <}>< ><ident a>{}")]
    public void At_rules(string css, string expected) => Assert.Equal(expected, Parse(css));

    [Fact]
    public void Rules_and_declarations_know_where_they_start()
    {
        StyleSheet sheet = StyleSheet.Parse("a{\n  b: c;\n}\n@media x {}");

        var rule = (CssStyleRule)sheet.Rules[0];
        Assert.Equal(new(1, 1), rule.Position);
        Assert.Equal(new(2, 3), rule.Declarations[0].Position);
        Assert.Equal(new(4, 1), sheet.Rules[1].Position);
    }

    [Fact]
    public void An_ordinary_sheet_reaches_no_cap()
    {
        StyleSheet sheet = StyleSheet.Parse("a{b:c; &:hover{d:e}} @media (x){f{g:h}}");

        Assert.Equal(CssLimitHits.None, sheet.LimitHits);
        Assert.Equal(2, sheet.Rules.Count);
    }

    private static string Parse(string css) => Rules(StyleSheet.Parse(css).Rules);
}
