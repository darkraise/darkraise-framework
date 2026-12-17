using Darkraise.Css;
using Darkraise.Css.Selectors;
using Darkraise.Css.Values;
using Darkraise.Text.Html.Core;

namespace Darkraise.AotTests.Modules;

internal static class CssChecks
{
    private const string Sheet = """
        @import url(base.css) screen;
        .card { color: red; --Accent: {x}; &:hover { color: blue !important; } padding: 4px }
        @media (min-width: 600px) { a { b: rgb(1 2 3 / 50%) } }
        @keyframes spin { from { opacity: 0 } to { opacity: 1 } }
        a { color red; b: c }
        """;

    internal static void Register(List<Check> checks)
    {
        checks.Add(new("Css/Syntax", "StyleSheet parses rules, nesting, at-rules and malformed declarations", Parse));
        checks.Add(new("Css/Values", "Declarations parse by their grammars: shorthands, calc(), colours, gradients", Values));
        checks.Add(new("Css/Selectors", "Selectors parse, match, nest and rank: combinators, :has(), nth, states", Selectors));
    }

    private static void Parse(CheckContext context)
    {
        StyleSheet sheet = StyleSheet.Parse(Sheet);
        context.Require(sheet.Rules.Count == 5, $"{sheet.Rules.Count} top-level rules, not 5");
        context.Require(sheet.LimitHits == CssLimitHits.None, $"limits hit: {sheet.LimitHits}");

        var import = (CssAtRule)sheet.Rules[0];
        context.Require(import.Name == "import" && !import.HasBlock, "the @import rule was not read");

        var card = (CssStyleRule)sheet.Rules[1];
        context.Require(
            card.Declarations.Select(d => d.Name).SequenceEqual(["color", "--Accent"]),
            $"card declarations [{string.Join(", ", card.Declarations.Select(d => d.Name))}]"
        );
        context.Require(card.Rules.Count == 2, $"{card.Rules.Count} nested rules, not 2");
        var hover = (CssStyleRule)card.Rules[0];
        context.Require(hover.Declarations[0].Important, "!important was not read");
        context.Require(
            card.Rules[1] is CssNestedDeclarations { Declarations.Count: 1 },
            "the trailing declaration is not nested"
        );

        var media = (CssAtRule)sheet.Rules[2];
        var a = (CssStyleRule)media.Rules[0];
        context.Require(a.Declarations[0].Value[0] is CssFunction { Name: "rgb" }, "the rgb() function was not read");

        var recovered = (CssStyleRule)sheet.Rules[4];
        context.Require(
            recovered.Declarations.Count == 1 && recovered.Declarations[0].Name == "b",
            "the malformed declaration was not dropped"
        );

        StyleSheet capped = StyleSheet.Parse("a{} b{} c{}", new CssParseOptions { Limits = new CssLimits { MaxRules = 2 } });
        context.Require(capped.Rules.Count == 2 && capped.LimitHits == CssLimitHits.Rules, "the rule cap did not stop the parse");
    }

    private static void Values(CheckContext context)
    {
        StyleSheet sheet = StyleSheet.Parse(
            ".a { margin: 4px auto; width: calc(100% - 2em); color: oklch(60% 0.15 50); "
                + "background: linear-gradient(to right, red, blue) no-repeat center / cover; "
                + "grid-template-columns: repeat(auto-fill, minmax(200px, 1fr)); font: bold 12px/1.5 serif; --x: 1 }"
        );
        var rule = (CssStyleRule)sheet.Rules[0];
        CssParsedDeclaration[] parsed = [.. rule.Declarations.Select(CssDeclarationParser.Parse)];
        context.Require(
            parsed.Take(6).All(p => p.Status == CssDeclarationStatus.Valid),
            $"statuses [{string.Join(", ", parsed.Select(p => p.Status))}]"
        );
        context.Require(parsed[6].Status == CssDeclarationStatus.Custom, "the custom property was not set apart");
        context.Require(parsed[0].Values.Count == 4 && parsed[0].Values[1].Value == CssKeyword.Auto, "margin did not expand");

        var width = (CssNumeric)parsed[1].Values[0].Value;
        double pixels = width.Resolve(new CssLengthContext(16, 16, 8, 8, 1280, 800), percentBasis: 600);
        context.Require(pixels == 568, $"calc(100% - 2em) resolved to {pixels}");

        (byte r, byte g, byte b, byte _) = ((CssAbsoluteColor)parsed[2].Values[0].Value).Color.ToBytes();
        context.Require(Math.Abs(r - 196) <= 1 && Math.Abs(g - 96) <= 1 && Math.Abs(b - 22) <= 1, $"oklch gave {r} {g} {b}");

        var images = (CssValueList)parsed[3].Values.First(v => v.Property.Name == "background-image").Value;
        context.Require(images.Items[0] is CssGradient { SideX: 1 }, "the gradient was not read");
        context.Require(parsed[5].Values.Count == 10, $"font set {parsed[5].Values.Count} longhands, not 10");
    }

    private static void Selectors(CheckContext context)
    {
        HtmlDocument document = HtmlDocument.Parse(
            "<main><ul class=list><li>a</li><li class=done>b</li><li>c</li></ul><p id=note lang=en-GB>n</p></main>"
        );
        string Texts(string selector) => string.Join(" ", document.QuerySelectorAll(selector).Select(e => e.InnerText));

        context.Require(Texts("ul > li:nth-child(2n+1)") == "a c", $"nth-child gave '{Texts("ul > li:nth-child(2n+1)")}'");
        context.Require(Texts("li.done ~ li, :is(#note)[lang|=en]") == "c n", "the sibling or attribute selector failed");
        context.Require(Texts("ul:has(> .done) li:not(.done):last-child") == "c", ":has() or :not() failed");
        context.Require(document.GetElementById("note")!.Closest("main:has(ul)") is not null, "closest() failed");
        context.Require(!CssSelector.TryParse("li:nth-child(2n 1), p", out _), "an invalid An+B was accepted");

        var hover = new SelectorContext { Hovered = document.QuerySelector("li.done") };
        context.Require(
            CssSelector.Parse("ul:hover").Matches(document.QuerySelector("ul")!, hover),
            ":hover missed the ancestor"
        );

        StyleSheet sheet = StyleSheet.Parse(".list, #note { > li { } }");
        var outer = (CssStyleRule)sheet.Rules[0];
        CssSelector parent = CssSelector.ParseRule(outer.Prelude, parent: null)!;
        CssSelector nested = CssSelector.ParseRule(((CssStyleRule)outer.Rules[0]).Prelude, parent)!;
        CssSpecificity specificity = nested.Selectors[0].Specificity;
        context.Require(nested.ToString() == "& > li", $"the nested rule read as '{nested}'");
        context.Require(specificity == new CssSpecificity(1, 0, 1), $"specificity {specificity}");
    }
}
