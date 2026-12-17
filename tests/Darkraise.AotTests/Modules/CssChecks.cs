using Darkraise.Css;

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
}
