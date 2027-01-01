using Darkraise.Css;
using Darkraise.Css.Cascade;
using Darkraise.Css.Motion;
using Darkraise.Css.Selectors;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Css.Cascade;

// Sheets that come, go and change: the elements of the rules that only one of the two states has are styled again.
public sealed partial class StyleChangeTests
{
    private static string Rule(Random random, bool animates)
    {
        string selector = Complex(random, 0) + (random.Next(6) == 0 ? Pick(random, ["::before", "::after"]) : "");
        string declaration =
            animates && random.Next(4) == 0
                ? Pick(
                    random,
                    [
                        "animation: k 1s both",
                        "animation: j 1s forwards, k 2s forwards",
                        "content: 'x'; animation-name: k; animation-fill-mode: both",
                        "animation: var(--n) 1s both",
                        "--n: k",
                        "animation-name: inherit; animation-fill-mode: both",
                    ]
                )
                : Pick(random, random.Next(4) == 0 ? Cascading : Declarations);
        return $"{selector} {{ {declaration} }}";
    }

    private static readonly string[] Cascading =
    [
        "left: revert-layer",
        "color: revert-layer",
        "color: green !important",
        "left: 4px !important",
        "color: revert",
        "content: 'y'",
        "-webkit-none: 1; left: 5px; colour: red",
        "color: red; @media (min-width: 1px) { left: 6px; & > p { left: 8px } } top: 1px",
        "@container box (min-width: 0px) { left: 11px; .a { left: 12px } }",
    ];

    // Rules in what holds rules, and what stands beside them.
    private static string SheetPart(Random random, bool animates)
    {
        string rule = Rule(random, animates);
        return random.Next(16) switch
        {
            0 => $"@layer x {{ {rule} }}",
            1 => $"@layer y {{ {rule} {Rule(random, animates)} }}",
            2 => $"@layer x.y {{ {rule} }}",
            3 => $"@layer {{ {rule} }}",
            4 => "@layer y, x;",
            5 => $"@media (min-width: 1px) {{ {rule} }}",
            6 => $"@media print {{ {rule} }}",
            7 => $"@supports (left: 0) {{ {rule} }}",
            8 or 9 when animates =>
                $"@keyframes {Pick(random, ["k", "j"])} {{ to {{ {Pick(random, Declarations)}; top: 2px }} }}",
            10 when random.Next(4) == 0 => "@property --v { syntax: '*'; inherits: false }",
            11 => "@none { } p { colour: red }",
            _ => rule,
        };
    }

    private static string SheetText(Random random, bool animates) =>
        string.Join('\n', Enumerable.Range(0, random.Next(1, 5)).Select(_ => SheetPart(random, animates)));

    private static HtmlElement StyleOf(HtmlDocument document, string text)
    {
        HtmlElement style = document.CreateElement("style");
        style.AppendChild(document.CreateTextNode(text));
        return style;
    }

    private static void ChangeSheets(HtmlDocument document, StyleEngine engine, Random random, bool animates)
    {
        List<HtmlElement> styles = [.. document.QuerySelectorAll("style")];
        if (styles.Count == 0)
        {
            document.QuerySelector("head")!.AppendChild(StyleOf(document, SheetText(random, animates)));
            return;
        }
        HtmlElement style = styles[random.Next(styles.Count)];
        switch (random.Next(10))
        {
            case 0 or 1:
                HtmlElement body = document.QuerySelector("body")!;
                List<HtmlElement> places = [.. styles, .. body.ChildNodes.OfType<HtmlElement>()];
                HtmlElement at = places[random.Next(places.Count)];
                at.ParentNode!.InsertBefore(
                    StyleOf(document, SheetText(random, animates)),
                    random.Next(2) == 0 ? at : at.NextSibling
                );
                break;
            case 2 when styles.Count > 1:
                style.ParentNode!.RemoveChild(style);
                break;
            case 3:
                while (style.FirstChild is { } old)
                    style.RemoveChild(old);
                style.AppendChild(document.CreateTextNode(SheetText(random, animates)));
                break;
            case 4:
                style.AppendChild(document.CreateTextNode("\n" + SheetText(random, animates)));
                break;
            case 5:
                engine.SetDisabled(style, !engine.IsDisabled(style));
                break;
            case 6:
                style.SetAttribute("media", Pick(random, ["print", "all", "(min-width: 1px)"]));
                break;
            case 7 when styles.Count > 1:
                // It gets another sheet where it stands now.
                style.ParentNode!.RemoveChild(style);
                document.QuerySelector("head")!.AppendChild(style);
                break;
            default:
                if (engine.ScriptedSheetOf(style) is not { } sheet)
                    break;
                int index = random.Next(sheet.Rules.Count + 1);
                if (random.Next(3) == 0 && index < sheet.Rules.Count)
                    sheet.RemoveAt(index);
                else if (random.Next(3) == 0 && index < sheet.Rules.Count)
                {
                    CssRule moved = sheet.Rules[index];
                    sheet.RemoveAt(index);
                    sheet.Insert(random.Next(sheet.Rules.Count + 1), moved);
                }
                else
                    foreach (CssRule rule in ScriptedRules.Kept(StyleSheet.Parse(SheetPart(random, animates)).Rules, null))
                    {
                        sheet.Insert(index, rule);
                        if (index == sheet.Rules.Count - 1 && random.Next(2) == 0)
                        {
                            engine.RuleAppended(sheet, rule);
                            return;
                        }
                    }
                engine.SheetChanged(sheet);
                break;
        }
    }

    // Gives another engine what scripts did to the sheets of this one.
    private static void Hand(HtmlDocument document, StyleEngine engine, StyleEngine other)
    {
        other.Adopt(document, engine.Adopted);
        foreach (ScriptedSheet known in engine.ScriptedSheets)
            if (known.Owner is { } owner && engine.KnownSheetOf(owner) == known && other.ScriptedSheetOf(owner) is { } its)
            {
                its.Rules.Clear();
                its.Rules.AddRange(known.Rules);
                other.SheetChanged(its);
            }
        foreach (HtmlElement style in FlatTree.ComposedDescendants(document).OfType<HtmlElement>())
            if (engine.IsDisabled(style))
                other.SetDisabled(style, true);
    }

    // Ends a pass after so many steps.
    private sealed class Cut(int steps) : ISelectorMeter
    {
        private int _left = steps;

        public void Step(int count)
        {
            if ((_left -= count) < 0)
                throw new PassEndedException();
        }

        public void Allocate(long bytes) { }
    }

    // A pass that takes too long, after which the page goes on.
    private static void Interrupt(StyleEngine engine, Random random)
    {
        engine.Meter = new Cut(random.Next(1, random.Next(2) == 0 ? 400 : 6000));
        try
        {
            engine.Update();
        }
        catch (PassEndedException)
        {
            engine.Interrupted();
        }
        engine.Meter = null;
    }

    private static string? CompareSheets(int seed)
    {
        var random = new Random(seed);
        bool animates = seed % 3 != 0;
        HtmlDocument document = HtmlDocument.Parse(
            $"{(seed % 4 == 0 ? "" : "<!DOCTYPE html>")}<head><style>{Sheet(random)}</style><style>{SheetText(random, animates)}</style></head><body></body>"
        );
        HtmlElement body = document.QuerySelector("body")!;
        for (int i = 0; i < 4; i++)
            body.AppendChild(Tree(document, random, random.Next(1, 8)));
        using var engine = new StyleEngine(document) { Motion = animates ? null : new StyleMotion() };
        engine.Update();
        for (int step = 0; step < 6; step++)
        {
            string before = document.ToHtml();
            for (int i = random.Next(1, 4); i > 0; i--)
                if (random.Next(3) == 0)
                    Mutate(document, engine, random);
                else
                    ChangeSheets(document, engine, random, animates);
            if (seed % 5 == 0)
                Interrupt(engine, random);
            List<string> updated = Snapshot(document, engine);
            using var fresh = new StyleEngine(document, CssMedia.Default, loadSheet: null, observe: false);
            fresh.SetHovered(engine.Context.Hovered);
            fresh.SetFocused(engine.Context.Focused, visible: true);
            Hand(document, engine, fresh);
            List<string> whole = Snapshot(document, fresh);
            for (int i = 0; i < whole.Count; i++)
                if (whole[i] != updated[i])
                    return $"seed {seed} step {step}: {updated[i]} and not {whole[i]}\n{before}\nis now\n{document.ToHtml()}";
            HashSet<(CssIssueKind, string)> told = [.. engine.Issues.Select(issue => (issue.Kind, issue.Subject))];
            if (fresh.Issues.FirstOrDefault(issue => !told.Contains((issue.Kind, issue.Subject))) is { } untold)
                return $"seed {seed} step {step}: {untold} is not told\n{document.ToHtml()}";
        }
        return null;
    }

    [Theory]
    [InlineData("p { left: 1px }", "beforeend", true)]
    [InlineData("p { left: 1px }", "afterbegin", true)]
    [InlineData("@media (min-width: 1px) { p { left: 1px } }", "afterbegin", true)]
    [InlineData("@layer a { p { left: 1px } } @keyframes k { to { left: 2px } }", "beforeend", true)]
    [InlineData("@layer a { p { left: 1px } }", "afterbegin", false)]
    [InlineData("@property --v { syntax: '*'; inherits: false } p { left: 1px }", "beforeend", false)]
    public void A_sheet_that_comes_is_read_without_the_others(string text, string place, bool isAlone)
    {
        HtmlDocument document = HtmlDocument.Parse("<!DOCTYPE html><head><style>p { top: 1px }</style></head><p>");
        using var engine = new StyleEngine(document);
        engine.Update();
        CascadeRuleSet rules = engine.KnownRules!;
        HtmlElement head = document.QuerySelector("head")!;
        HtmlElement style = StyleOf(document, text);
        head.InsertBefore(style, place == "afterbegin" ? head.FirstChild : null);
        engine.Update();
        Assert.Equal(isAlone, ReferenceEquals(rules, engine.KnownRules));
        Assert.Equal("1px", engine.GetComputedStyle(document.QuerySelector("p")!).GetPropertyValue("left"));
        head.RemoveChild(style);
        engine.Update();
        Assert.NotSame(rules, engine.KnownRules);
        Assert.Equal("auto", engine.GetComputedStyle(document.QuerySelector("p")!).GetPropertyValue("left"));
    }

    [Theory]
    [InlineData("@property --v { syntax: '<length>'; inherits: false; initial-value: 7px }", "--v", "7px")]
    [InlineData("@layer b { p { left: 2px } }", "left", "2px")]
    [InlineData("@layer a { p { left: 2px } } @layer b { p { left: 3px } }", "left", "3px")]
    public void What_a_sheet_that_comes_imports_counts(string imported, string property, string value)
    {
        HtmlDocument document = HtmlDocument.Parse(
            "<!DOCTYPE html><head><style>@layer a { p { left: 1px } } div { --v: 1px }</style></head><div><p id=p></div>"
        );
        using var engine = new StyleEngine(
            document,
            CssMedia.Default,
            (href, _) => new CssLoadedSheet(imported, href),
            observe: true
        );
        engine.Update();
        document.QuerySelector("head")!.AppendChild(StyleOf(document, "@import 'x.css';"));
        engine.Update();
        Assert.Equal(value, engine.GetComputedStyle(document.GetElementById("p")!).GetPropertyValue(property));
    }

    [Fact]
    public void A_restyle_for_changed_sheets_equals_one_of_the_document()
    {
        for (int seed = FirstSeed; seed < FirstSeed + Seeds; seed++)
            Assert.Null(CompareSheets(seed));
    }

    // The elements styled again for a sheet that comes and goes: those that a rule of it matches, and what they pass it on to.
    [Theory]
    [InlineData(".none { left: 0 }", 0)]
    [InlineData(".a { left: 0 }", 1)]
    [InlineData(".a { color: red }", 2)]
    [InlineData("ul:has(.a) { left: 0 }", 1)]
    [InlineData("p:hover { left: 0 }", 0)]
    [InlineData("p::before { content: 'x' }", 2)]
    [InlineData("@media print { p { left: 0 } }", 0)]
    [InlineData("@layer x { .a { left: 0 } }", 1)]
    [InlineData("@keyframes none { to { left: 0 } }", 0)]
    [InlineData("@keyframes k { to { left: 0 } }", 1)]
    [InlineData("@font-face { font-family: f; src: url(f) }", 0)]
    [InlineData("#none { left: 0 } .none p, .a > .none { color: red }", 0)]
    public void A_new_sheet_styles_what_its_rules_match(string css, int restyled)
    {
        HtmlDocument document = HtmlDocument.Parse(
            "<style>i { animation-name: k }</style><style id=at></style><ul><li><p class=a><b>x</b></p><p><i>y</i></p></li></ul><u></u>"
        );
        using var engine = new StyleEngine(document);
        engine.Update();
        HtmlElement style = document.GetElementById("at")!;
        foreach (bool comes in (bool[])[true, false, true])
        {
            engine.SetDisabled(style, !comes);
            if (comes && style.FirstChild is null)
                style.AppendChild(document.CreateTextNode(css));
            // One more, so that there is something to do in any case.
            document.QuerySelector("u")!.SetAttribute("style", comes ? "left: 1px" : "left: 2px");
            engine.Update();
            Assert.Equal(restyled + 1, engine.RestyledCount);
        }
    }

    // Written behind the others, one rule leaves what those reach alone, whatever is written before it.
    [Fact]
    public void Text_put_behind_a_sheet_styles_what_its_rules_match()
    {
        HtmlDocument document = HtmlDocument.Parse(
            "<style>@layer x; p { left: 1px; & b { colour: red } } @media all { li { left: 2px } }</style><ul><li><p>x<li><p id=a>y</ul>"
        );
        using var engine = new StyleEngine(document);
        engine.Update();
        document.QuerySelector("style")!.AppendChild(document.CreateTextNode("#a { top: 0 }"));
        engine.Update();
        Assert.Equal(1, engine.RestyledCount);
        Assert.Contains(engine.Issues, issue => issue.Subject == "colour");
    }

    // The sheet has the same selectors when it comes back, and what they saw before it went is of another document.
    [Fact]
    public void A_sheet_that_was_disabled_asks_has_again()
    {
        HtmlDocument document = HtmlDocument.Parse("<style>div:has(.x) { left: 1px }</style><div id=a><p id=b></p></div>");
        using var engine = new StyleEngine(document);
        string Left() => engine.GetComputedStyle(document.GetElementById("a")!).GetPropertyValue("left");
        Assert.Equal("auto", Left());
        HtmlElement style = document.QuerySelector("style")!;
        engine.SetDisabled(style, true);
        Assert.Equal("auto", Left());
        document.GetElementById("b")!.SetAttribute("class", "x");
        Assert.Equal("auto", Left());
        engine.SetDisabled(style, false);
        Assert.Equal("1px", Left());
    }

    // The rules stay, and the later layer is another.
    [Fact]
    public void Layers_in_another_order_style_all_of_their_rules()
    {
        HtmlDocument document = HtmlDocument.Parse(
            "<head><style>@layer a { p { left: 1px } } @layer b { p { left: 2px } }</style></head><p id=p>"
        );
        using var engine = new StyleEngine(document);
        string Left() => engine.GetComputedStyle(document.GetElementById("p")!).GetPropertyValue("left");
        Assert.Equal("2px", Left());
        HtmlElement order = StyleOf(document, "@layer b, a;");
        document.QuerySelector("head")!.InsertBefore(order, document.QuerySelector("style"));
        Assert.Equal("1px", Left());
        document.QuerySelector("head")!.RemoveChild(order);
        Assert.Equal("2px", Left());
    }

    // The elements of a tree that another sheet of it styles again, and what the document's sheets do not reach.
    [Theory]
    [InlineData("b { left: 0 }", 1)]
    [InlineData(".none { left: 0 }", 0)]
    [InlineData("::slotted(p) { left: 0 }", 1)]
    [InlineData("#m p { left: 0 }", 0)]
    [InlineData(":host { left: 0 }", 1)]
    [InlineData(":host-context(#m) b { left: 0 }", 1)]
    public void A_new_sheet_of_a_tree_styles_that_tree_alone(string css, int restyled)
    {
        using var page = new OneTree("", "<b id=b></b><slot></slot>", "<p id=p></p><u id=u></u>");
        var sheet = new ScriptedSheet(StyleSheet.Parse(css).Rules);
        foreach (bool comes in (bool[])[true, false, true])
        {
            page.Engine.Adopt(page["h"].ShadowRoot!, comes ? [sheet] : []);
            page["o"].SetAttribute("style", comes ? "left: 1px" : "left: 2px");
            page.Engine.Update();
            Assert.Equal(restyled + 1, page.Engine.RestyledCount);
        }
    }

    // A slot of the outer tree stands in the inner host: the inner tree's sheet reaches what it shows.
    [Fact]
    public void A_new_sheet_reaches_what_slots_of_slots_show()
    {
        using var page = new OneTree("", "<div id=i><slot></slot></div>");
        var inner = new HtmlShadowRoot(page["i"], isOpen: true);
        inner.AppendChild(page.Document.CreateElement("slot"));
        page["i"].AttachShadow(inner);
        Assert.Equal("auto", page.Value("p", "left"));
        page.Engine.Adopt(inner, [new ScriptedSheet(StyleSheet.Parse("::slotted(p) { left: 1px }").Rules)]);
        Assert.Equal("1px", page.Value("p", "left"));
        page.Engine.Adopt(inner, []);
        Assert.Equal("auto", page.Value("p", "left"));
    }

    [Fact]
    public void Keyframes_that_come_to_the_document_reach_its_trees()
    {
        using var page = new OneTree("", "<style>b { animation: k 1s both }</style><b id=b></b>");
        Assert.Equal("auto", page.Value("b", "left"));
        foreach (string left in (string[])["1px", "2px"])
        {
            HtmlElement style = page.Document.QuerySelector("style")!;
            while (style.FirstChild is { } old)
                style.RemoveChild(old);
            style.AppendChild(page.Document.CreateTextNode($"@keyframes k {{ to {{ left: {left} }} }}"));
            Assert.Equal(left, page.Value("b", "left"));
        }
    }

    // Many trees share one sheet: each asked all its rules again whether they animate anything.
    [Fact]
    public void Keyframes_ask_a_shared_sheet_once()
    {
        HtmlDocument document = HtmlDocument.Parse($"<style></style>{string.Concat(Enumerable.Repeat("<i></i>", 3_000))}");
        using var engine = new StyleEngine(document);
        var sheet = new ScriptedSheet(StyleSheet.Parse(string.Concat(Enumerable.Repeat("a::before{color:red}", 20_000))).Rules);
        foreach (HtmlElement host in document.QuerySelectorAll("i"))
        {
            var tree = new HtmlShadowRoot(host, isOpen: true);
            host.AttachShadow(tree);
            engine.Adopt(tree, [sheet]);
        }
        engine.Update();
        document.QuerySelector("style")!.AppendChild(document.CreateTextNode("@keyframes k { to { left: 1px } }"));

        var watch = System.Diagnostics.Stopwatch.StartNew();
        engine.Update();

        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 0.5);
    }

    // A pass that ends while it looks for the elements of a rule has the rule already.
    [Fact]
    public void A_rule_put_behind_others_is_added_once()
    {
        HtmlDocument document = HtmlDocument.Parse(
            $"<style>p {{ left: 1px }}</style>{string.Concat(Enumerable.Repeat("<p>", 50))}"
        );
        using var engine = new StyleEngine(document);
        engine.Update();
        ScriptedSheet sheet = engine.ScriptedSheetOf(document.QuerySelector("style")!)!;
        engine.SheetChanged(sheet);
        engine.Update();
        int rules = engine.KnownRules!.RuleCount;
        CssRule rule = StyleSheet.Parse("p { left: 2px }").Rules[0];
        sheet.Insert(1, rule);
        engine.RuleAppended(sheet, rule);
        for (int steps = 1; steps < 200; steps++)
        {
            engine.Meter = new Cut(steps);
            try
            {
                engine.Update();
                break;
            }
            catch (PassEndedException)
            {
                engine.Interrupted();
            }
        }
        engine.Meter = null;
        Assert.Equal("2px", engine.GetComputedStyle(document.QuerySelector("p")!).GetPropertyValue("left"));
        Assert.Equal(rules + 1, engine.KnownRules!.RuleCount);
    }
}
