using Darkraise.Css;
using Darkraise.Css.Motion;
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
        checks.Add(new("Css/Cascade", "Styles cascade, inherit, substitute var(), follow media and restyle on change", Cascade));
        checks.Add(new("Css/Motion", "Animations and transitions move values on a clock and raise their events", Move));
    }

    private static void Move(CheckContext context)
    {
        HtmlDocument document = HtmlDocument.Parse(
            "<style>@keyframes k { from { transform: rotate(0deg); color: red } to { transform: translateX(10px); color: blue } }"
                + "#a { animation: k 1s linear } #b { opacity: 1; transition: opacity 1s steps(4) }</style><p id=a>x</p><p id=b>y</p>"
        );
        using var engine = new StyleEngine(document) { Motion = new StyleMotion { StartsTransitions = true } };
        HtmlElement a = document.GetElementById("a")!;
        HtmlElement b = document.GetElementById("b")!;
        engine.GetComputedStyle(a);
        engine.MoveTo(0);
        engine.MoveTo(500);
        string color = engine.GetComputedStyle(a).GetPropertyValue("color");
        context.Require(color == "rgb(128, 0, 128)", $"halfway the colour was {color}");
        b.SetAttribute("style", "opacity: 0");
        engine.GetComputedStyle(b);
        engine.MoveTo(1000);
        engine.MoveTo(1300);
        string opacity = engine.GetComputedStyle(b).GetPropertyValue("opacity");
        context.Require(opacity == "0.75", $"a quarter on the opacity was {opacity}");
        string events = string.Join(" ", engine.Motion!.TakeEvents().Select(e => e.Type));
        context.Require(events == "animationstart animationend transitionrun transitionstart", $"events [{events}]");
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
        CssParsedDeclaration[] parsed = [.. rule.Declarations.Select(d => CssDeclarationParser.Parse(d.Name, d.Value))];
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

    private const string Page = """
        <!DOCTYPE html><html><head><style>
        :root { --gap: 6px; --a: var(--b); --b: var(--a); }
        body { color: rgb(10, 20, 30); font-family: serif }
        .card { padding-top: var(--gap); margin-top: 1em; color: var(--a, rgb(1, 2, 3)) }
        .card p { font-size: 1.5em; font-weight: bolder }
        #x { color: red !important } #x { color: blue }
        @media (max-width: 600px) { .card { padding-top: 0 } }
        @keyframes in { to { opacity: 0.5 } }
        .fade { animation: in 1s forwards }
        pre { white-space: pre }
        </style></head><body>
        <div class="card fade" id="x"><p id="p">a</p></div><pre id="pre">b</pre>
        </body></html>
        """;

    private static void Cascade(CheckContext context)
    {
        HtmlDocument document = HtmlDocument.Parse(Page);
        using var engine = new StyleEngine(document, new CssMedia { ViewportWidth = 1000, ViewportHeight = 700 });
        ComputedStyle card = engine.GetComputedStyle(document.GetElementById("x")!);
        ComputedStyle p = engine.GetComputedStyle(document.GetElementById("p")!);
        ComputedStyle pre = engine.GetComputedStyle(document.GetElementById("pre")!);
        string Describe(ComputedStyle style, params string[] properties) =>
            string.Join("; ", properties.Select(name => $"{name}={style.GetPropertyValue(name)}"));

        context.Require(
            Describe(card, "color", "padding-top", "margin-top", "opacity", "--gap", "--a")
                == "color=rgb(255, 0, 0); padding-top=6px; margin-top=16px; opacity=0.5; --gap=6px; --a=",
            Describe(card, "color", "padding-top", "margin-top", "opacity", "--gap", "--a")
        );
        context.Require(
            Describe(p, "font-size", "font-weight", "color", "margin-top")
                == "font-size=24px; font-weight=700; color=rgb(255, 0, 0); margin-top=24px",
            Describe(p, "font-size", "font-weight", "color", "margin-top")
        );
        context.Require(
            Describe(pre, "font-size", "font-family", "white-space") == "font-size=13px; font-family=monospace; white-space=pre",
            Describe(pre, "font-size", "font-family", "white-space")
        );

        engine.Media = new CssMedia { ViewportWidth = 500, ViewportHeight = 700 };
        context.Require(
            engine.GetComputedStyle(document.GetElementById("x")!).GetPropertyValue("padding-top") == "0px",
            "the media change did not restyle"
        );
        document.GetElementById("x")!.SetAttribute("class", "fade");
        string after = engine.GetComputedStyle(document.GetElementById("x")!).GetPropertyValue("margin-top");
        context.Require(after == "0px", $"the class change left margin-top {after}");
    }
}
