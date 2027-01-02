using Darkraise.Css;
using Darkraise.Css.Cascade;
using Darkraise.Css.Motion;
using Darkraise.Css.Values;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Css.Cascade;

// After any change an engine that restyles what the change can reach has the styles of one that styles all of the document.
[Trait("Category", "Webview")]
public sealed partial class StyleChangeTests
{
    private static readonly string[] Names = ["a", "b", "c", "d"];
    private static readonly string[] Types =
    [
        "div",
        "p",
        "span",
        "ul",
        "li",
        "fieldset",
        "linearGradient",
        "table",
        "tr",
        "td",
        "a",
    ];

    private static readonly string[] Declarations =
    [
        "color: red",
        "margin-left: 3px",
        "font-size: 1.5em",
        "width: 3em",
        "border-top-width: 2px; border-top-style: solid; border-top-color: inherit",
        "border-top-color: var(--u)",
        "display: flex",
        "display: none",
        "--u: blue",
        "--u: inherit",
        "--v: var(--u)",
        "left: 2rem",
        "font: 20px monospace",
        "text-align: center",
        "margin-left: inherit",
        "background-color: currentColor",
        "font-weight: bolder",
        "color-scheme: dark",
        "width: 10cqw",
        "container: box / inline-size",
        "line-height: 2lh",
        "height: 1rlh",
        "--w: 2em",
        "--w: inherit",
        "width: var(--w)",
        "column-rule-width: thin; column-rule-style: solid",
        "margin-top: 0",
        "direction: rtl",
        "direction: ltr",
        "writing-mode: vertical-rl",
        "writing-mode: horizontal-tb",
        "margin-inline-start: 5px",
        "margin-left: 6px; margin-inline-start: 8px",
        "margin-block-end: inherit",
        "inline-size: 10cqi",
        "",
    ];

    private static readonly string[] Hints =
    [
        "bgcolor",
        "text",
        "link",
        "border",
        "bordercolor",
        "rules",
        "cellpadding",
        "cellspacing",
        "frame",
        "align",
        "valign",
        "nowrap",
        "href",
        "height",
    ];

    private static string Pick(Random random, string[] from) => from[random.Next(from.Length)];

    private static string Simple(Random random, int depth) =>
        random.Next(depth > 1 ? 10 : 31) switch
        {
            < 3 => "." + Pick(random, Names),
            3 => "." + Pick(random, Names).ToUpperInvariant(),
            4 => "#" + Pick(random, Names),
            5 => "[data-k]",
            6 => "[data-k=" + Pick(random, Names) + "]",
            7 => ":first-child",
            8 => ":hover",
            9 => ":nth-child(2n+1)",
            10 => ":last-child",
            11 => ":empty",
            12 => ":not(" + Complex(random, depth + 1) + ")",
            13 => ":is(" + Complex(random, depth + 1) + "," + Complex(random, depth + 1) + ")",
            14 => ":nth-last-child(odd of " + Complex(random, depth + 1) + ")",
            15 => ":only-of-type",
            16 => ":focus-within",
            17 => ":checked",
            18 => ":disabled",
            19 => ":where(" + Complex(random, depth + 1) + ")",
            20 => ":not(:has(" + Pick(random, ["", "> ", "+ "]) + Complex(random, 2) + "))",
            21 => ":nth-child(even of :not(" + Compound(random, 2) + "))",
            22 => ":active",
            23 => Pick(random, ["[class~=a]", "[id^=b]", "[class$=c i]", "[class]", ":root", ":target", ":enabled"]),
            24 => Pick(random, [":lang(en)", ":lang(fr)", ":dir(rtl)", ":host", ":host(.a)"]),
            _ => ":has(" + Pick(random, ["", "", "> ", "+ ", "~ "]) + Complex(random, 2) + ")",
        };

    private static string Compound(Random random, int depth)
    {
        string compound = random.Next(3) == 0 ? Pick(random, Types) : "";
        int count = random.Next(compound.Length > 0 ? 0 : 1, 3);
        for (int i = 0; i < count; i++)
            compound += Simple(random, depth);
        return compound;
    }

    private static string Complex(Random random, int depth)
    {
        string selector = Compound(random, depth);
        for (int i = random.Next(3); i > 0; i--)
            selector += Pick(random, [" ", " ", " > ", " + ", " ~ "]) + Compound(random, depth);
        return selector;
    }

    private static string Sheet(Random random)
    {
        string sheet = "html { --u: green } @property --w { syntax: '<length>'; inherits: false; initial-value: 1px }";
        for (int i = random.Next(2, 12); i > 0; i--)
        {
            string rule = Complex(random, 0) + (random.Next(8) == 0 ? "::before" : "") + " { " + Pick(random, Declarations);
            if (random.Next(5) == 0)
                rule += "; &" + Simple(random, 0) + Pick(random, [" ", " > ", " ~ "]) + Compound(random, 0) + " { width: 7px }";
            if (random.Next(8) == 0)
                rule +=
                    "; "
                    + Pick(random, [":has(&)", ":not(:has(> &))", "&:has(.a &)", ".b &:has(+ .c)", ":is(&, .d) > p"])
                    + " { left: 9px }";
            rule += " }";
            sheet += random.Next(10) switch
            {
                0 => "@container box (min-width: 100px) { " + rule + " }",
                1 => "@container style(--u: blue) { " + rule + " }",
                _ => rule,
            };
        }
        return sheet;
    }

    private static HtmlElement Tree(HtmlDocument document, Random random, int size)
    {
        HtmlElement root = Make(document, random);
        List<HtmlElement> all = [root];
        for (int i = 1; i < size; i++)
        {
            HtmlElement parent = all[random.Next(all.Count)];
            HtmlElement child = Make(document, random);
            parent.AppendChild(child);
            if (random.Next(3) == 0)
                child.AppendChild(document.CreateTextNode("x"));
            all.Add(child);
        }
        return root;
    }

    private static HtmlElement Make(HtmlDocument document, Random random)
    {
        string type = random.Next(12) == 0 ? "input" : Pick(random, Types);
        HtmlElement element =
            type == "linearGradient"
                ? HtmlElement.InNamespace(new ForeignName("http://www.w3.org/2000/svg", type))
                : document.CreateElement(type);
        if (element.LocalName == "input")
            element.SetAttribute("type", "checkbox");
        Change(element, random);
        return element;
    }

    private static void Change(HtmlElement element, Random random)
    {
        switch (random.Next(11))
        {
            case 9:
                element.SetAttribute(Pick(random, ["lang", "dir"]), Pick(random, ["en", "fr", "rtl", "ltr", "auto"]));
                break;
            case 10:
                string hint = Pick(random, Hints);
                if (random.Next(3) == 0)
                    element.RemoveAttribute(hint);
                else
                    element.SetAttribute(hint, Pick(random, ["1", "3", "red", "blue", "all", "rows", "center", "", "#"]));
                break;
            case 8:
                if (random.Next(2) == 0)
                    element.SetAttribute("disabled", "");
                else
                    element.RemoveAttribute("disabled");
                break;
            case 0:
                element.SetAttribute("id", Pick(random, Names));
                break;
            case 1:
                element.SetAttribute("data-k", Pick(random, Names));
                break;
            case 2:
                element.RemoveAttribute("data-k");
                break;
            case 3:
                element.SetAttribute("style", Pick(random, Declarations));
                break;
            case 4:
                element.SetAttribute(Pick(random, ["checked", "hidden", "width"]), "1");
                break;
            case 5:
                element.RemoveAttribute(Pick(random, ["checked", "hidden", "style"]));
                break;
            default:
                element.SetAttribute(
                    "class",
                    Pick(random, Names)
                        + " "
                        + (random.Next(4) == 0 ? Pick(random, Names).ToUpperInvariant() : Pick(random, Names))
                );
                break;
        }
    }

    private static void Mutate(HtmlDocument document, StyleEngine engine, Random random)
    {
        HtmlElement body = document.QuerySelector("body")!;
        List<HtmlElement> all = [.. body.DescendantElements()];
        HtmlElement at = all.Count == 0 ? body : all[random.Next(all.Count)];
        switch (random.Next(12))
        {
            case 0:
                at.AppendChild(Tree(document, random, random.Next(1, 5)));
                break;
            case 1 when at != body:
                at.ParentNode!.InsertBefore(Tree(document, random, random.Next(1, 3)), at);
                break;
            case 2 when at != body && all.Count > 6:
                at.ParentNode!.RemoveChild(at);
                break;
            case 3:
                at.AppendChild(document.CreateTextNode(Pick(random, ["y", "\u05D0"])));
                break;
            case 4 when at.FirstChild is { } first:
                at.RemoveChild(first);
                break;
            case 5:
                engine.SetHovered(at);
                break;
            case 6:
                engine.SetFocused(at, visible: true);
                break;
            case 7:
                Change(random.Next(3) > 0 ? body : document.DocumentElement!, random);
                break;
            default:
                Change(at, random);
                break;
        }
    }

    private static List<string> Snapshot(HtmlDocument document, StyleEngine engine) =>
        [
            .. FlatTree
                .ComposedDescendants(document)
                .OfType<HtmlElement>()
                .SelectMany(
                    (element, i) =>
                    {
                        string name = $"{i} {element.LocalName}";
                        ComputedStyle style = engine.GetComputedStyle(element);
                        ComputedStyle before = engine.GetComputedStyle(element, "::before");
                        return CssProperties
                            .Longhands.Select(p => $"{name} {p.Name}={style.GetPropertyValue(p.Name)}")
                            .Append($"{name} --u={style.GetPropertyValue("--u")} --v={style.GetPropertyValue("--v")}")
                            .Append($"{name} --w={style.GetPropertyValue("--w")}")
                            .Append($"{name} own margins {style.OwnMargins}")
                            .Append(
                                $"{name}::before {before.GetPropertyValue("color")} {before.GetPropertyValue("width")} {before.GetPropertyValue("content")} {before.GetPropertyValue("top")}"
                            );
                    }
                ),
        ];

    // What differs first, or null; more seeds: DARKRAISE_STYLE_SEEDS, from DARKRAISE_STYLE_FIRST on.
    private static string? Compare(int seed)
    {
        var random = new Random(seed);
        string sheet = Sheet(random);
        HtmlDocument document = HtmlDocument.Parse(
            $"{(seed % 4 == 0 ? "" : "<!DOCTYPE html>")}<style>{sheet}</style><body></body>"
        );
        HtmlElement body = document.QuerySelector("body")!;
        for (int i = 0; i < 4; i++)
            body.AppendChild(Tree(document, random, random.Next(1, 8)));
        using var engine = new StyleEngine(document) { Motion = seed % 3 == 0 ? new StyleMotion() : null };
        engine.Update();
        for (int step = 0; step < 6; step++)
        {
            for (int i = random.Next(1, 4); i > 0; i--)
                Mutate(document, engine, random);
            if (seed % 5 == 0)
                Interrupt(engine, random);
            List<string> updated = Snapshot(document, engine);
            using var fresh = new StyleEngine(document, CssMedia.Default, loadSheet: null, observe: false);
            fresh.SetHovered(engine.Context.Hovered);
            fresh.SetFocused(engine.Context.Focused, visible: true);
            List<string> whole = Snapshot(document, fresh);
            for (int i = 0; i < whole.Count; i++)
                if (whole[i] != updated[i])
                    return $"seed {seed} step {step}: {updated[i]} and not {whole[i]}\n{sheet}\n{document.ToHtml()}";
        }
        return null;
    }

    [Fact]
    public void A_restyle_of_what_a_change_reaches_equals_one_of_the_document()
    {
        for (int seed = FirstSeed; seed < FirstSeed + Seeds; seed++)
            Assert.Null(Compare(seed));
    }

    private static int Seeds =>
        int.TryParse(Environment.GetEnvironmentVariable("DARKRAISE_STYLE_SEEDS"), out int asked) ? asked : 150;

    private static int FirstSeed =>
        int.TryParse(Environment.GetEnvironmentVariable("DARKRAISE_STYLE_FIRST"), out int asked) ? asked : 0;

    // Where the columns of a box break is where its content lies.
    [Theory]
    [InlineData("break-inside: avoid", true)]
    [InlineData("break-before: column", true)]
    [InlineData("orphans: 4", true)]
    [InlineData("color: red", false)]
    public void What_a_break_depends_on_asks_for_a_layout(string declaration, bool isLayout)
    {
        HtmlDocument document = HtmlDocument.Parse("<!DOCTYPE html><p id=at>x</p>");
        using var engine = new StyleEngine(document, CssMedia.Default, loadSheet: null, observe: true);
        engine.Update();
        int before = engine.Versions.Layout;
        document.GetElementById("at")!.SetAttribute("style", declaration);
        engine.Update();
        Assert.Equal(isLayout, engine.Versions.Layout != before);
    }

    // An img in a picture has the sides of the source it shows, so that one that comes, goes or changes gives it others.
    [Fact]
    public void A_source_gives_its_picture_other_sides()
    {
        HtmlDocument document = HtmlDocument.Parse("<!DOCTYPE html><picture><source width=5><img id=at width=7></picture>");
        using var engine = new StyleEngine(document, CssMedia.Default, loadSheet: null, observe: true)
        {
            SourceShown = image => image.ParentElement!.QuerySelector("source"),
        };
        HtmlElement image = document.GetElementById("at")!;
        HtmlElement source = document.QuerySelector("source")!;
        string Width() => engine.GetComputedStyle(image).GetPropertyValue("width");
        Assert.Equal("5px", Width());
        source.SetAttribute("width", "9");
        Assert.Equal("9px", Width());
        source.ParentNode!.RemoveChild(source);
        Assert.Equal("7px", Width());
        image.ParentNode!.InsertBefore(source, image);
        Assert.Equal("9px", Width());
    }

    // What was noted at an element that then went is asked for where it was.
    [Theory]
    [InlineData("body:has(.x) { left: 5px }", "body")]
    [InlineData("div:has(> p > .x) { left: 5px }", "div")]
    [InlineData("ul:has(+ p .x) { left: 5px }", "ul")]
    public void An_element_changed_and_then_removed_turns_what_has_it(string css, string at)
    {
        HtmlDocument document = HtmlDocument.Parse($"<style>{css}</style><div><ul></ul><p><b class=x>y</b></p></div>");
        using var engine = new StyleEngine(document);
        HtmlElement holder = document.QuerySelector(at)!;
        Assert.Equal("5px", engine.GetComputedStyle(holder).GetPropertyValue("left"));
        HtmlElement one = document.QuerySelector(".x")!;
        one.RemoveAttribute("class");
        one.ParentNode!.RemoveChild(one);
        Assert.Equal("auto", engine.GetComputedStyle(holder).GetPropertyValue("left"));
    }

    // What a state of an element, which no name tells, styles again: what a selector that asks for the state reaches.
    [Theory]
    [InlineData("", 0)]
    [InlineData("b:hover { left: 0 }", 0)]
    [InlineData("p:hover { left: 0 }", 1)]
    [InlineData(":hover { left: 0 }", 1)]
    [InlineData(":hover > * { left: 0 }", 1)]
    [InlineData(":hover .deep, :hover .none { left: 0 }", 1)]
    [InlineData("p:hover ~ .last { left: 0 }", 1)]
    public void A_state_styles_only_what_a_selector_that_asks_for_it_reaches(string css, int restyled)
    {
        // More than a few hundred rules that ask for the state make it no other.
        string others = string.Concat(Enumerable.Range(0, 400).Select(i => $".n{i}:hover {{ top: 0 }} "));
        HtmlDocument document = HtmlDocument.Parse(
            $"<style>{css} {others}</style><div><ul><li><p id=at>x<b class=deep>y</b></p><p class=last>z</p></li></ul></div>"
        );
        using var engine = new StyleEngine(document);
        engine.SetHovered(document.QuerySelector("li"));
        engine.Update();
        engine.SetHovered(document.GetElementById("at"));
        bool isDirty = engine.IsDirty;
        engine.Update();
        Assert.Equal(restyled, isDirty ? engine.RestyledCount : 0);
    }

    [Theory]
    [InlineData(":nth-child(1 of .x) { left: 1px }")]
    [InlineData("html:nth-last-child(1 of .x) { left: 1px }")]
    [InlineData(":nth-child(1 of :hover:lang(en)) { left: 1px }")]
    public void The_document_element_counts_among_its_siblings(string css)
    {
        HtmlDocument document = HtmlDocument.Parse($"<!DOCTYPE html><style>{css}</style><p>");
        HtmlElement root = document.DocumentElement!;
        using var engine = new StyleEngine(document);
        engine.SetHovered(root);
        engine.Update();
        Assert.Equal("auto", engine.GetComputedStyle(root).GetPropertyValue("left"));
        root.SetAttribute("class", "x");
        root.SetAttribute("lang", "en");
        Assert.Equal("1px", engine.GetComputedStyle(root).GetPropertyValue("left"));
    }

    // The elements styled again for one change of a page, whatever its sheet holds beside the names of the change.
    [Theory]
    [InlineData("", "class", "x", 0)]
    [InlineData(".x { color: red }", "class", "x", 2)]
    [InlineData(".x { left: 0 }", "class", "x", 1)]
    [InlineData(".x .deep { left: 0 }", "class", "x", 1)]
    [InlineData(".x ~ .last { left: 0 }", "class", "x", 1)]
    [InlineData(".y + p { left: 0 } .x { top: 0 }", "class", "x", 1)]
    [InlineData("", "style", "left: 0", 1)]
    [InlineData("body:has(.x) { left: 0 }", "class", "x", 1)]
    [InlineData("body:has(.x) .deep { left: 0 }", "class", "x", 1)]
    [InlineData("body:has(.y) .deep { left: 0 }", "class", "x", 0)]
    [InlineData("li:has(> .x) { left: 0 } div:has(.x) { left: 0 }", "class", "x", 2)]
    [InlineData(".x > * { left: 0 }", "class", "x", 1)]
    [InlineData(".x ~ * { left: 0 }", "class", "x", 2)]
    [InlineData(".x ~ * > * { left: 0 }", "class", "x", 4)]
    [InlineData(".x * { left: 0 }", "class", "x", 2)]
    [InlineData(".x > :first-child + * { left: 0 }", "class", "x", 1)]
    [InlineData(":is(.x ~ *) { left: 0 }", "class", "x", 2)]
    [InlineData(":is(.x > *) { left: 0 }", "class", "x", 1)]
    [InlineData("li > :not(.y) ~ * { left: 0 }", "class", "x", 0)]
    [InlineData("li > :not(.y) ~ * { left: 0 }", "class", "y", 2)]
    [InlineData("p:nth-child(1 of .x) { left: 0 }", "class", "x", 2)]
    [InlineData("", "disabled", "", 1)]
    [InlineData(":disabled { left: 0 } :enabled + * { left: 0 }", "disabled", "", 3)]
    [InlineData(":lang(fr) { left: 0 }", "lang", "fr", 2)]
    [InlineData(":lang(fr) > i { left: 0 }", "lang", "fr", 1)]
    [InlineData(":read-write { left: 0 }", "contenteditable", "", 2)]
    public void A_change_styles_only_what_a_selector_reaches(string css, string name, string value, int restyled)
    {
        HtmlDocument document = HtmlDocument.Parse(
            $"<style>{css}</style><div><ul><li><p id=at>x<b class=deep>y</b></p><p class=last>z</p></li></ul></div>"
        );
        using var engine = new StyleEngine(document);
        engine.Update();
        document.GetElementById("at")!.SetAttribute(name, value);
        bool isDirty = engine.IsDirty;
        engine.Update();
        Assert.Equal(restyled, isDirty ? engine.RestyledCount : 0);
    }

    [Theory]
    [InlineData("", 1)]
    [InlineData("p:first-child { left: 0 }", 1)]
    [InlineData("li:last-child { left: 0 }", 3)]
    [InlineData("li:not(:last-child) { left: 0 }", 3)]
    [InlineData("ul:has(li) { left: 0 }", 1)]
    [InlineData("ul:has(.none) { left: 0 }", 1)]
    [InlineData("ul:has(li + li + li) { left: 0 }", 2)]
    public void An_added_element_styles_itself_and_the_siblings_that_can_tell(string css, int restyled)
    {
        HtmlDocument document = HtmlDocument.Parse($"<style>{css}</style><ul id=at><li>a<li>b</ul><p>c</p>");
        using var engine = new StyleEngine(document);
        engine.Update();
        document.GetElementById("at")!.AppendChild(document.CreateElement("li"));
        engine.Update();
        Assert.Equal(restyled, engine.RestyledCount);
    }
}
