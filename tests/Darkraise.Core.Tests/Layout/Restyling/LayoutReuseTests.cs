using System.Globalization;
using System.Text;
using Darkraise.Css;
using Darkraise.Css.Cascade;
using Darkraise.Layout;
using Darkraise.Layout.Text;
using Darkraise.Text.Html.Core;
using static System.FormattableString;

namespace Darkraise.Tests.Layout.Restyling;

// A layout that takes over what a change left alone is the one that a layout of the whole document makes.
[Trait("Category", "Webview")]
public sealed partial class LayoutReuseTests
{
    private sealed class Page : IDisposable
    {
        internal Page(string html)
        {
            Document = HtmlDocument.Parse(html);
            Styles = new StyleEngine(Document, new CssMedia { ViewportWidth = 600, ViewportHeight = 400 });
            Again();
        }

        internal HtmlDocument Document { get; }

        internal StyleEngine Styles { get; }

        internal DocumentLayout Layout { get; private set; } = null!;

        internal Dictionary<HtmlElement, ImageSize?> Images { get; } = new(ReferenceEqualityComparer.Instance);

        internal HashSet<HtmlElement> Broken { get; } = new(ReferenceEqualityComparer.Instance);

        // That of each picture in generated content.
        internal ImageSize? Picture { get; set; }

        internal DocumentLayout Again()
        {
            Layout = Run(Layout, keeps: true);
            _made = Styles.Versions;
            return Layout;
        }

        private StyleVersions _made;

        // As a page does for styles that move nothing; false where they ask for a layout.
        internal bool Restyle()
        {
            Styles.Update();
            return Styles.Versions.Layout == _made.Layout
                && Layout.Restyle(Styles.Versions.Overflow != _made.Overflow, new LayoutBudget(Styles.Meter));
        }

        internal DocumentLayout Whole() => Run(null, keeps: false);

        private DocumentLayout Run(DocumentLayout? last, bool keeps) =>
            DocumentLayout.Run(
                Document,
                Styles,
                WebUnitLayout.Measurer(),
                SimpleLineBreaker.Instance,
                600,
                400,
                element => Images.GetValueOrDefault(element),
                backgroundSizes: (_, _) => Picture,
                last: last,
                keeps: keeps,
                isBroken: Broken.Contains
            );

        internal HtmlElement this[string id] => Document.GetElementById(id)!;

        public void Dispose() => Styles.Dispose();
    }

    // The first difference of two layouts; null where they are the same.
    private static string? Difference(DocumentLayout layout, DocumentLayout whole)
    {
        if (layout.Root is null || whole.Root is null)
            return layout.Root == whole.Root ? null : "root";
        if (Difference(layout.Root, whole.Root, "") is { } difference)
            return difference;
        return
            Math.Abs(layout.ScrollWidth - whole.ScrollWidth) < 0.01f
            && Math.Abs(layout.ScrollHeight - whole.ScrollHeight) < 0.01f
            && layout.Issues.Count == whole.Issues.Count
            ? null
            : $"{layout.ScrollWidth}x{layout.ScrollHeight} is {whole.ScrollWidth}x{whole.ScrollHeight}";
    }

    private static string? Difference(LayoutBox box, LayoutBox whole, string path)
    {
        path += "/" + box;
        // The letter of a box inside the element that asks for it has its style made for it each time.
        bool isLetter = box.IsInFirstLetter || box.Pseudo == "::first-letter";
        bool isSame = ReferenceEquals(box.Style, whole.Style) || isLetter && StylesApart(box.Style, whole.Style) == "";
        if (box.ToString() != whole.ToString() || !isSame)
            return $"{path} is {whole}, its style {(isSame ? "the same" : "another")}: {StylesApart(box.Style, whole.Style)}, in {string.Join(' ', box.Children)} is {string.Join(' ', whole.Children)}";
        // What a closed details element holds shows nowhere.
        if (box.HidesContent && whole.HidesContent)
            return null;
        // What is in a box says most of why the box is another.
        if (box.Marker is { } marker && whole.Marker is { } other && Difference(marker, other, path + "/marker") is { } own)
            return own;
        if (box.Children.Count == whole.Children.Count)
            for (int i = 0; i < box.Children.Count; i++)
                if (Difference(box.Children[i], whole.Children[i], path + "[" + i + "]") is { } inner)
                    return inner;
        (List<string> parts, List<string> wanted) = (Describe(box), Describe(whole));
        for (int i = 0; i < Math.Max(parts.Count, wanted.Count); i++)
            if (parts.ElementAtOrDefault(i) != wanted.ElementAtOrDefault(i))
                return $"{path}\n  {parts.ElementAtOrDefault(i)}\n  {wanted.ElementAtOrDefault(i)}";
        return null;
    }

    // The first element of which two layouts answer otherwise, those without a box among them.
    private static string? PlacesApart(DocumentLayout layout, DocumentLayout whole, IEnumerable<HtmlElement> elements)
    {
        // What a closed details element holds shows nowhere.
        var hidden = new HashSet<HtmlElement>(ReferenceEqualityComparer.Instance);
        var boxes = new Stack<(LayoutBox Box, bool IsHidden)>([(whole.Root!, false)]);
        while (boxes.TryPop(out (LayoutBox Box, bool IsHidden) at))
        {
            if (at is { IsHidden: true, Box.Element: { } held })
                hidden.Add(held);
            foreach (LayoutBox child in at.Box.Children)
                boxes.Push((child, at.IsHidden || at.Box.HidesContent));
        }
        foreach (HtmlElement element in elements)
        {
            if (!hidden.Contains(element) && (Answers(layout), Answers(whole)) is var (answer, wanted) && answer != wanted)
                return $"{element.LocalName} answers\n  {answer}\n  {wanted}";

            string Answers(DocumentLayout of) =>
                Invariant($"{Rounded(of.UntransformedBox(element))} {Rounded(of.BorderBox(element))} {of.ScrollerOf(element)}")
                + (
                    of.BoxOf(element) is { } box
                        ? Invariant($" {box} at {box.PaintX:0.##},{box.PaintY:0.##} {box.Width}x{box.Height}")
                        : " no box"
                );
        }
        return null;

        static string Rounded(LayoutRect? rect) =>
            rect is { } at ? Invariant($"{at.X:0.##},{at.Y:0.##} {at.Width:0.##}x{at.Height:0.##}") : "nowhere";
    }

    private static string StylesApart(ComputedStyle a, ComputedStyle b) =>
        string.Join(
            ", ",
            Darkraise
                .Css.Values.CssProperties.Longhands.Where(p => a.GetPropertyValue(p.Name) != b.GetPropertyValue(p.Name))
                .Select(p => $"{p.Name}: {a.GetPropertyValue(p.Name)} is {b.GetPropertyValue(p.Name)}")
        );

    private static List<string> Describe(LayoutBox box)
    {
        List<string> parts =
        [
            // A text lies where its fragments do.
            box.Kind == BoxKind.Text
                ? ""
                : Invariant($"stands at {box.X:0.##},{box.Y:0.##} {box.Width}x{box.Height}"),
            Invariant($"painted at {box.PaintX:0.##},{box.PaintY:0.##}"),
            Invariant($"sticky by {box.StickyX},{box.StickyY}"),
            Invariant($"margin {box.Margin}"),
            Invariant($"border {box.Border}"),
            Invariant($"padding {box.Padding}"),
            Invariant($"scrolled to {box.ScrollX},{box.ScrollY} of {box.ScrollWidth:0.##}x{box.ScrollHeight:0.##}"),
            Invariant($"baselines {box.Baseline} {box.ContainerBaseline}"),
            Invariant($"insets {box.Insets?.Top:0.##} {box.Insets?.Left:0.##} in {box.ContainingBlock}"),
            Invariant($"{box.Part} floats {box.IsFloat} {box.HoldsFloats} out {box.IsOutOfFlow} inline {box.ChildrenInline}"),
            Invariant($"{box.Children.Count} boxes {box.Text}"),
            Invariant($"{box.Decorations.Count} decorations"),
            Invariant($"area {box.ItemArea} {box.GridArea} justify {box.Justify} item {box.IsInItem}"),
            Invariant($"marker {box.Marker is not null}"),
            Invariant($"columns {box.FlowColumns}"),
            Invariant($"slices {string.Join(' ', box.Slices ?? [])}"),
            Invariant($"static {(box.IsOutOfFlow ? (box.StaticX, box.StaticY) : default)}"),
        ];
        foreach (LayoutRect rect in box.Fragments ?? [])
            parts.Add(Invariant($"part {rect}"));
        foreach (LineBox line in box.ChildrenInline ? box.Lines ?? [] : [])
        {
            parts.Add(
                Invariant($"line {line.Top} {line.Height} {line.Baseline} {line.Left} {line.ContentWidth} {line.EllipsisAt}")
            );
            foreach (LineFragment fragment in line.Fragments)
                parts.Add(Invariant($"{fragment.Kind} {fragment.Box} {fragment.Start} {fragment.End} {fragment.Rect}"));
        }
        if (box.Tracks is { } tracks)
            foreach (float size in tracks.Columns.Sizes.Concat(tracks.Rows.Sizes))
                parts.Add(Invariant($"track {size}"));
        return parts;
    }

    private static readonly string[] Declarations =
    [
        "display: flex",
        "display: flex; flex-direction: column",
        "display: flex; flex-wrap: wrap; align-items: center",
        "display: flex; align-items: baseline",
        "display: inline-flex",
        "display: flex; flex-flow: column wrap; height: 90px",
        "display: grid; grid-template-columns: 1fr 2fr",
        "display: grid; grid-template-columns: repeat(3, auto); gap: 5px",
        "display: inline-block",
        "display: inline",
        "display: table",
        "display: table-cell; vertical-align: middle",
        "display: contents",
        "display: list-item",
        "display: none",
        "display: flow-root",
        "float: left",
        "float: right; width: 80px",
        "clear: both",
        "position: relative; top: 7px; left: 3px",
        "position: relative; top: 10%",
        "position: absolute",
        "position: absolute; right: 0; bottom: 5px",
        "position: absolute; inset: 10px 20% 0 auto",
        "position: fixed; top: 2px",
        "position: sticky; top: 0",
        "transform: scale(2)",
        "overflow: auto; height: 60px",
        "overflow: hidden",
        "width: 50%",
        "width: 120px",
        "width: max-content",
        "min-width: 40%",
        "max-width: 90px",
        "height: 40px",
        "height: 50%",
        "min-height: 70px",
        "aspect-ratio: 2",
        "aspect-ratio: 1; height: 100%",
        "margin: 10px",
        "margin: 15px auto",
        "margin-top: -8px",
        "padding: 4px 9px",
        "padding: 5%",
        "border: 2px solid",
        "text-align: center",
        "text-align: -webkit-center",
        "vertical-align: top",
        "line-height: 30px",
        "font-size: 20px",
        "white-space: nowrap; text-overflow: ellipsis; overflow: hidden; width: 60px",
        "text-decoration: underline",
        "color: red",
        "flex: 1",
        "flex: 0 0 70px",
        "align-self: flex-end",
        "justify-self: center",
        "justify-content: space-between",
        "order: 1",
        "grid-column: span 2",
        "counter-increment: list-item",
        "counter-reset: c",
        "counter-increment: c",
        "counter-increment: c 2 d",
        "counter-reset: d 3",
        "counter-set: c 7",
        "contain: style",
        "contain: size; width: 30px",
        "container-type: inline-size",
        "column-gap: 6px",
        "box-sizing: border-box; width: 100%",
        "background: linear-gradient(red, blue)",
        "direction: rtl",
        "white-space: pre-wrap",
        "text-transform: uppercase",
        "list-style: upper-roman inside",
        "list-style: none",
        "display: inline-grid; grid-auto-flow: column dense",
        "display: grid; grid-template-rows: 50% 1fr; height: 80px",
        "display: grid; place-items: center; gap: 10%",
        "display: grid; grid-column: 1 / -1; grid-template-columns: subgrid; padding: 3px",
        "display: grid; grid-row: span 2; grid-template-rows: subgrid",
        "display: grid; grid-area: auto / span 2; grid-template: subgrid [a] / subgrid; column-gap: 1px",
        "display: table-cell",
        "display: table-row",
        "display: table-caption",
        "border-collapse: collapse; border: 3px solid",
        "text-indent: 2em",
        "letter-spacing: 3px",
        "word-break: break-all",
        "min-width: min-content",
        "height: fit-content; max-height: 100%",
        "overflow: clip",
        "visibility: hidden",
        "margin: 0 -10px -5px",
        "position: absolute; left: 50%; width: 50%; height: 100%",
        "position: sticky; bottom: 0; height: 10px",
        "flex-basis: 40%; flex-shrink: 2",
        "table-layout: fixed; width: 200px",
        "vertical-align: 5px",
        "will-change: transform",
        "contain: layout",
        "columns: 2",
        "columns: 3; column-gap: 4px; height: 50px",
        "columns: 80px; column-fill: auto; height: 60px",
        "columns: 2; display: flow-root; column-rule: 1px solid",
        "column-span: all",
        "break-inside: avoid",
        "break-before: column",
        "will-change: position",
        "height: stretch",
        "text-box-trim: trim-both",
        "list-style-image: url(p.png)",
        "list-style: square inside url(p.png)",
        "text-wrap: pretty; width: 130px",
        "display: inline-grid",
        "display: grid; grid-template-columns: auto auto; aspect-ratio: 2",
        "position: relative; display: grid; grid: 20px 30px / 40px 50px",
        "position: absolute; grid-area: 2 / 2; inset: 0",
        "border-image: linear-gradient(red, blue) 1 / 5px",
    ];

    private static readonly string[] Letters =
    [
        "font-size: 30px",
        "float: left; font-size: 30px",
        "color: red",
        "text-transform: uppercase; margin-right: 4px",
    ];

    private static readonly string[] Pseudos =
    [
        "content: 'x'",
        "content: counter(c)",
        "content: counters(list-item, '.')",
        "content: counters(c, '-') counter(d)",
        "content: 'x'; counter-increment: c",
        "content: open-quote",
        "content: ''; position: absolute; inset: 0",
        "content: ''; display: block; height: 6px",
        "content: ''; display: table; clear: both",
        "content: url(p.png)",
        "content: 'x' url(p.png) counter(c)",
    ];

    private static readonly string[] Holders =
    [
        "div",
        "div",
        "div",
        "div",
        "section",
        "p",
        "span",
        "span",
        "a",
        "ul",
        "ol",
        "li",
        "li",
        "button",
        "fieldset",
        "legend",
        "details",
        "summary",
        "table",
        "tr",
        "td",
        "caption",
        "tbody",
        "col",
        "select",
        "option",
        "label",
        "pre",
        "h2",
        "dd",
    ];

    private static readonly string[] Leaves =
    [
        "img",
        "br",
        "input",
        "textarea",
        "wbr",
        "svg",
        "canvas",
        "object",
        "hr",
        "progress",
        "meter",
    ];

    private static readonly string[] Words = ["a", "some", "words that go on for a while", "longerword", "x y", " "];

    private static T Pick<T>(Random random, T[] from) => from[random.Next(from.Length)];

    private const int Classes = 24;

    private static string Sheet(Random random)
    {
        var css = new StringBuilder("img { width: auto }");
        for (int i = 0; i < Classes; i++)
        {
            css.Append(CultureInfo.InvariantCulture, $".c{i} {{ {Pick(random, Declarations)} }}");
            if (random.Next(4) == 0)
                css.Append(CultureInfo.InvariantCulture, $".c{i} {{ {Pick(random, Declarations)} }}");
            if (random.Next(random.Next(4) == 0 ? 2 : 12) == 0)
                css.Append(
                    CultureInfo.InvariantCulture,
                    $".c{i}::{Pick(random, ["before", "after"])} {{ {Pick(random, Pseudos)} }}"
                );
            if (random.Next(12) == 0)
                css.Append(CultureInfo.InvariantCulture, $".c{i}::first-letter {{ {Pick(random, Letters)} }}");
            if (random.Next(10) == 0)
                css.Append(
                    CultureInfo.InvariantCulture,
                    $"@container (width > {random.Next(50, 500)}px) {{ .c{i} {{ {Pick(random, Declarations)} }} }}"
                );
        }
        return css.ToString();
    }

    private static HtmlNode Make(HtmlDocument document, Random random, int depth)
    {
        if (depth > 5 || random.Next(3) == 0)
        {
            if (random.Next(4) > 0)
                return document.CreateTextNode(Pick(random, Words));
            HtmlElement leaf = document.CreateElement(Pick(random, Leaves));
            Dress(leaf, random);
            return leaf;
        }
        HtmlElement element = document.CreateElement(Pick(random, Holders));
        Dress(element, random);
        for (int i = random.Next(5); i > 0; i--)
            element.AppendChild(Make(document, random, depth + 1));
        return element;
    }

    private static void Dress(HtmlElement element, Random random)
    {
        string names = "";
        for (int i = random.Next(3); i > 0; i--)
            names += " c" + random.Next(Classes);
        if (names.Length > 0)
            element.SetAttribute("class", names.Trim());
    }

    // Sheets behind the first one, each of a few rules, or animations that give elements and their pseudo-elements content.
    private static string ChangeSheet(HtmlDocument document, Random random)
    {
        HtmlElement head = document.QuerySelector("head")!;
        if (random.Next(3) > 0 && head.ChildNodes.Skip(1).Any())
        {
            head.RemoveChild(Pick(random, [.. head.ChildNodes.Skip(1)]));
            return "a sheet less";
        }
        string at = random.Next(3) > 0 ? "" : Pick(random, ["::before", "::after", "::first-letter"]);
        string text = random.Next(4) switch
        {
            0 => $"@keyframes k {{ to {{ {Pick(random, random.Next(2) == 0 ? Pseudos : Declarations)} }} }}",
            1 => $".c{random.Next(Classes)}{at} {{ animation: k 1s both }}",
            _ =>
                $".c{random.Next(Classes)}{at} {{ {Pick(random, at switch { "" => Declarations, "::first-letter" => Letters, _ => Pseudos })} }}",
        };
        HtmlElement style = document.CreateElement("style");
        style.AppendChild(document.CreateTextNode(text));
        head.InsertBefore(style, random.Next(2) == 0 ? null : head.FirstChild!.NextSibling);
        return "a sheet more: " + text;
    }

    private static string Change(Page page, Random random)
    {
        HtmlElement body = page.Document.Body!;
        HtmlElement[] all =
        [
            .. FlatTree.ComposedDescendants(body).Skip(1).OfType<HtmlElement>().Where(e => e.LocalName != "style"),
        ];
        HtmlElement one = all.Length == 0 ? body : Pick(random, all);
        if (page.Document.HasShadowTrees && random.Next(3) == 0)
            return ChangeTree(page, one, random);
        switch (random.Next(13))
        {
            case 11:
                return ChangeSheet(page.Document, random);
            case 0 or 1:
                Dress(one, random);
                return $"class of {one.LocalName} is {one.GetAttributeValue("class")}";
            case 2:
                string style = Pick(random, Declarations);
                one.SetAttribute("style", style);
                return $"style of {one.LocalName} is {style}";
            case 3 or 4:
                HtmlTextNode[] texts = [.. all.Append(body).SelectMany(e => e.ChildNodes).OfType<HtmlTextNode>()];
                if (texts.Length == 0)
                    return "";
                Pick(random, texts).Text = Pick(random, Words);
                return "text";
            case 5:
                HtmlNode made = Make(page.Document, random, 3);
                one.InsertBefore(made, random.Next(2) == 0 ? one.FirstChild : null);
                return $"{made} into {one.LocalName}";
            case 6:
                if (one != body)
                    one.ParentNode!.RemoveChild(one);
                return $"{one.LocalName} goes";
            case 7:
                HtmlElement to = Pick(random, all.Length == 0 ? [body] : all);
                if (one == body || one == to || IsIn(to, one))
                    return "";
                one.ParentNode!.RemoveChild(one);
                if (random.Next(2) == 0 && one.FirstChild is HtmlTextNode text)
                    text.Text = "while away";
                to.AppendChild(one);
                return $"{one.LocalName} moves into {to.LocalName}";
            case 8:
                foreach (HtmlElement image in all.Where(e => e.LocalName == "img"))
                    if (random.Next(2) == 0)
                        page.Images[image] = new ImageSize(random.Next(5, 200), random.Next(5, 200));
                foreach (HtmlElement shown in all.Where(e => e.LocalName == "object"))
                    if (random.Next(3) > 0 || !page.Broken.Remove(shown))
                        page.Broken.Add(shown);
                if (random.Next(2) == 0)
                    page.Picture = new ImageSize(random.Next(5, 90), random.Next(5, 90));
                return "images";
            case 9:
                string name = Pick(
                    random,
                    [
                        "open",
                        "value",
                        "start",
                        "width",
                        "title",
                        "colspan",
                        "rowspan",
                        "type",
                        "selected",
                        "border",
                        "cellpadding",
                    ]
                );
                if (random.Next(3) == 0)
                {
                    one.RemoveAttribute(name);
                    return $"{one.LocalName} has no {name}";
                }
                if (one.LocalName == "object")
                {
                    one.SetAttribute("data", Pick(random, ["p.png", "p.html", "p.swf"]));
                    if (one.FirstChild is null)
                        one.AppendChild(page.Document.CreateTextNode("instead"));
                }
                one.SetAttribute(name, random.Next(1, 60).ToString(CultureInfo.InvariantCulture));
                return $"{name} of {one.LocalName}";
            case 10:
                page.Layout.ScrollTo(random.Next(3) == 0 ? null : one, random.Next(40), random.Next(40));
                return "scroll";
            default:
                body.SetAttribute("style", Pick(random, Declarations));
                return "body " + body.GetAttributeValue("style");
        }
    }

    [Fact]
    public void A_layout_over_the_boxes_of_the_last_one_equals_one_of_the_document() => Compare(hasTrees: false);

    [Fact]
    public void It_does_with_shadow_trees_and_what_their_slots_show() => Compare(hasTrees: true);

    private static void Compare(bool hasTrees, bool turns = false)
    {
        int seeds = int.TryParse(Environment.GetEnvironmentVariable("DARKRAISE_LAYOUT_SEEDS"), out int asked) ? asked : 60;
        int first = int.TryParse(Environment.GetEnvironmentVariable("DARKRAISE_LAYOUT_FIRST"), out int from) ? from : 0;
        var failures = new List<string>();
        long taken = 0;
        long all = 0;
        for (int seed = first; seed < first + seeds; seed++)
        {
            var random = new Random(seed);
            string sheet = Sheet(random);
            using var page = new Page($"{(seed % 4 == 3 ? "" : "<!DOCTYPE html>")}<style>{sheet}</style><body>");
            for (int i = random.Next(3, 9); i > 0; i--)
                page.Document.Body!.AppendChild(Make(page.Document, random, 0));
            if (hasTrees)
                foreach (HtmlElement host in page.Document.Body!.DescendantElements().ToList())
                    if (HtmlShadowRoot.CanHost(host) && random.Next(3) == 0)
                        Attach(page, host, random);
            page.Again();
            var log = new List<string>();
            var seen = new HashSet<HtmlElement>(ReferenceEqualityComparer.Instance);
            for (int step = 0; step < 12; step++)
            {
                string before = Written(page.Document.Body!);
                for (int i = random.Next(1, 3); i > 0; i--)
                {
                    log.Add(turns && random.Next(3) == 0 ? Turn(page, random) : Change(page, random));
                    if (random.Next(4) == 0 && page.Restyle())
                        log.Add("restyled");
                }
                seen.UnionWith(FlatTree.ComposedDescendants(page.Document).OfType<HtmlElement>());
                DocumentLayout layout;
                DocumentLayout whole;
                try
                {
                    layout = page.Again();
                    whole = page.Whole();
                }
                catch (Exception error) when (error is InvalidOperationException or NullReferenceException)
                {
                    failures.Add(
                        $"seed {seed}, step {step}: {error}\n{(seeds == 1 ? sheet + Written(page.Document.Body!) : "")}"
                    );
                    break;
                }
                // Containers that the page's queries of them size to and fro end at either.
                if (layout.Issues.Concat(whole.Issues).Any(issue => issue.Kind == LayoutIssueKind.ContainerPasses))
                    break;
                if ((Difference(layout, whole) ?? PlacesApart(layout, whole, seen)) is { } difference)
                {
                    failures.Add(
                        $"seed {seed}, step {step}: {string.Join("; ", log.TakeLast(3))}\n{difference}"
                            + (
                                seeds == 1
                                    ? "\n"
                                        + sheet.Replace("}.", "}\n.", StringComparison.Ordinal)
                                        + "\n"
                                        + before
                                        + "\n"
                                        + Written(page.Document.Body!)
                                    : ""
                            )
                    );
                    break;
                }
                taken += layout.Context!.BoxLayouts;
                all += whole.Context!.BoxLayouts;
            }
        }
        Assert.True(
            failures.Count == 0,
            $"{failures.Count} of {seeds}: {string.Join('\n', failures.Take(Environment.GetEnvironmentVariable("DARKRAISE_LAYOUT_SEEDS") is null ? 4 : 40))}"
        );
        Assert.True(turns || taken < all * 2 / 3, $"{taken} of {all} boxes were laid out again");
    }

    [Fact]
    public void A_box_looked_through_for_a_first_letter_keeps_the_numbers_before_it()
    {
        using var page = new Page(
            "<!DOCTYPE html><style>#a::first-letter { color: red } #b { position: absolute }</style>"
                + "<ol><div id=a><li id=b>x</li><div>y</div></div><li id=c>z</li></ol>"
        );
        page["c"].AppendChild(page.Document.CreateTextNode("!"));
        Assert.Null(Difference(page.Again(), page.Whole()));
    }

    // A new line through a text needs no layout, and the layout after it finds the text as it was.
    [Fact]
    public void A_layout_knows_the_lines_that_a_restyle_drew()
    {
        using var page = new Page("<!DOCTYPE html><div id=at><p>some</p></div><p id=x>a</p>");
        page["at"].SetAttribute("style", "text-decoration: underline");
        Assert.True(page.Restyle());
        ((HtmlTextNode)page["x"].FirstChild!).Text = "b";
        Assert.Null(Difference(page.Again(), page.Whole()));
        page["at"].RemoveAttribute("style");
        Assert.Null(Difference(page.Again(), page.Whole()));
    }

    // What answers for an element goes with its boxes, and comes with new ones, while what is around them stays.
    [Fact]
    public void An_element_answers_by_the_boxes_it_has_now()
    {
        using var page = new Page(
            "<!DOCTYPE html><style>* { margin: 0 } p, #x { height: 20px }</style><p>a</p>"
                + "<div id=x style='transform: translateX(5px)'><i id=in>b</i></div><p id=y style='overflow: auto'>c</p>"
        );
        (HtmlElement box, HtmlElement inner, HtmlElement below) = (page["x"], page["in"], page["y"]);
        Assert.Equal(5, page.Layout.BorderBox(inner)!.Value.X);
        Assert.Equal(40, page.Layout.BorderBox(below)!.Value.Y);
        box.SetAttribute("style", "display: none");
        DocumentLayout layout = page.Again();
        Assert.Null(layout.BorderBox(box));
        Assert.Null(layout.BorderBox(inner));
        Assert.Null(layout.BoxOf(box));
        Assert.Equal(20, layout.BorderBox(below)!.Value.Y);
        Assert.NotNull(layout.ScrollerOf(below));
        box.RemoveAttribute("style");
        below.RemoveAttribute("style");
        layout = page.Again();
        Assert.Equal(0, layout.BorderBox(inner)!.Value.X);
        Assert.Equal(20, layout.BorderBox(box)!.Value.Y);
        Assert.Equal(40, layout.BorderBox(below)!.Value.Y);
        Assert.Null(layout.ScrollerOf(below));
    }

    // Boxes that no change of their element tells of: a sheet gives them, or the frame of an animation that a pseudo-element names.
    [Theory]
    [InlineData("#x::before { content: 'x' }", 3)]
    [InlineData("#x { color: red }", 3)]
    [InlineData("#x::first-letter { font-size: 30px }", 3)]
    [InlineData("#x { height: 50px }", 3)]
    [InlineData("#none, .none::before { content: 'x' }", 0)]
    [InlineData("@keyframes k { to { content: 'x' } }", 3)]
    public void A_new_sheet_lays_out_what_its_rules_reach(string css, int laidOut)
    {
        string blocks = string.Concat(Enumerable.Range(0, 100).Select(i => $"<div><p>word {i} <b>bold</b></p></div>"));
        using var page = new Page(
            $"<!DOCTYPE html><style>#x::after {{ animation: k 1s both }}</style>{blocks}<div><p id=x>text</p></div>{blocks}"
        );
        HtmlElement style = page.Document.CreateElement("style");
        style.AppendChild(page.Document.CreateTextNode(css));
        foreach (bool comes in (bool[])[true, false, true])
        {
            if (comes)
                page.Document.QuerySelector("head")!.AppendChild(style);
            else
                style.ParentNode!.RemoveChild(style);
            DocumentLayout layout = page.Again();
            Assert.Null(Difference(layout, page.Whole()));
            Assert.InRange(layout.Context!.BoxLayouts, laidOut, laidOut + 3);
        }
    }

    // The animation is of a tree, its keyframes are the document's.
    [Fact]
    public void Keyframes_of_the_document_make_boxes_in_a_tree()
    {
        using var page = new Page("<!DOCTYPE html><style id=s></style><div id=h></div>");
        var root = new HtmlShadowRoot(page["h"], isOpen: true);
        HtmlNode holder = HtmlDocument.Parse("<body><style>p::before { animation: k 1s both }</style><p>x</p>").Body!;
        while (holder.FirstChild is { } child)
            root.AppendChild(child);
        page["h"].AttachShadow(root);
        Assert.Null(Difference(page.Again(), page.Whole()));
        foreach (string content in (string[])["a", "longer", ""])
        {
            HtmlElement style = page["s"];
            while (style.FirstChild is { } old)
                style.RemoveChild(old);
            style.AppendChild(page.Document.CreateTextNode($"@keyframes k {{ to {{ content: '{content}' }} }}"));
            Assert.Null(Difference(page.Again(), page.Whole()));
        }
    }

    // A marker stands by the lines of an item as it is laid out now, whatever its last measure was.
    [Fact]
    public void A_marker_follows_an_item_that_is_stretched_otherwise()
    {
        using var page = new Page(
            "<!DOCTYPE html><style>* { margin: 0 }</style><div id=at style='display:flex'><li style='width:200px'><a>"
                + "<div style='display:flex;flex-wrap:wrap;align-items:center;height:stretch'><span>a</span></div></a></li></div>"
        );
        foreach (int height in (int[])[400, 390, 380])
        {
            page["at"].SetAttribute("style", $"display:flex;height:{height}px");
            Assert.Null(Difference(page.Again(), page.Whole()));
        }
    }

    // A baseline is found from where the flow puts a box, not from where its position moves it. The boxes between the columns and
    // what is in them are gone through again for the absolute one.
    [Theory]
    [InlineData("columns:2;display:flow-root")]
    [InlineData("display:flow-root")]
    public void A_baseline_leaves_out_what_a_position_moves(string style)
    {
        using var page = new Page(
            "<!DOCTYPE html><style>p { margin: 0; position: relative; top: 7px } i { position: absolute } td { vertical-align: baseline }</style>"
                + $"<table><tr><td><div style='position:relative;{style}'><div><p>some</p><i>x</i></div></div></td><td id=x>a</td></tr></table>"
        );
        foreach (string text in (string[])["b", "a b"])
        {
            ((HtmlTextNode)page["x"].FirstChild!).Text = text;
            Assert.Null(Difference(page.Again(), page.Whole()));
        }
    }

    // A column of several lines measures its width by laying its items out, also after it was laid out in the same layout.
    [Fact]
    public void Items_stand_as_laid_out_after_their_column_is_measured()
    {
        using var page = new Page(
            "<!DOCTYPE html><section id=at><p></p><div style='display:grid'><details></details>"
                + "<div style='display:flex;flex-flow:column wrap'><div id=x style='height:10px'></div><p></p></div></div></section>"
        );
        page["x"].AppendChild(page.Document.CreateElement("svg"));
        page["x"].AppendChild(page.Document.CreateTextNode("longerwordsomelongerword"));
        Assert.Null(Difference(page.Again(), page.Whole()));
        page["at"].AppendChild(page.Document.CreateTextNode("b"));
        Assert.Null(Difference(page.Again(), page.Whole()));
    }

    // Items have numbers and notes count on: those before a change stand, and so do those after it while their numbers do. The
    // root, the body and the list are laid out again, the item that changed or came with its marker and paragraph, and of each
    // item after it the item, its marker and, for another note, its paragraph.
    [Theory]
    [InlineData("text", 6)]
    [InlineData("more", 306)]
    [InlineData("item", 207)]
    public void What_counts_is_laid_out_again_where_its_number_is_another(string change, int laidOut)
    {
        string items = string.Concat(Enumerable.Range(0, 100).Select(i => $"<li><p>word <a>note</a></p></li>"));
        using var page = new Page(
            "<!DOCTYPE html><style>ol { counter-reset: n } p { margin: 0 } a { counter-increment: n } a::before { content: counter(n) }</style>"
                + $"<ol>{items}<li id=x><p id=y>text</p></li>{items}</ol>"
        );
        Assert.True(page.Layout.Context!.BoxLayouts > 600);
        HtmlElement item = page["x"];
        if (change == "text")
            ((HtmlTextNode)page["y"].FirstChild!).Text = "other";
        else if (change == "more")
            page["y"].AppendChild(page.Document.CreateElement("a"));
        else
            item.ParentElement!.InsertBefore(page.Document.CreateElement("li"), item);
        DocumentLayout layout = page.Again();
        Assert.Null(Difference(layout, page.Whole()));
        Assert.Equal(laidOut, layout.Context!.BoxLayouts);
    }

    // A table row that is a closed details holds no cell that is laid out: its text stands nowhere, and is moved from there.
    [Fact]
    public void A_box_that_no_layout_places_does_not_wander()
    {
        using var page = new Page(
            "<!DOCTYPE html><details style='display: table-row'><p style='position: relative; left: 3px; top: 7px'>x</p></details>"
                + "<p id=a>some</p>"
        );
        for (int i = 0; i < 3; i++)
        {
            page["a"].SetAttribute("style", $"width: {100 + i}px");
            page.Again();
            Assert.Null(Difference(page.Layout, page.Whole()));
        }
    }

    [Theory]
    // Text in a box of a list of blocks: its box and those around it.
    [InlineData("x", "text", 4)]
    // A color: nothing is laid out, the element is built again and those around it.
    [InlineData("x", "color: red", 4)]
    // A height: the blocks behind it move, which are not laid out for that.
    [InlineData("x", "height: 50px", 4)]
    public void A_change_lays_out_the_boxes_around_it_alone(string id, string change, int laidOut)
    {
        string blocks = string.Concat(Enumerable.Range(0, 200).Select(i => $"<div><p>word {i} <b>bold</b></p></div>"));
        using var page = new Page($"<main>{blocks}<div><p id=x>text</p></div>{blocks}</main>");
        Assert.True(page.Layout.Context!.BoxLayouts > 800);
        if (change == "text")
            ((HtmlTextNode)page[id].FirstChild!).Text = "other";
        else
            page[id].SetAttribute("style", change);
        DocumentLayout layout = page.Again();
        Assert.Null(Difference(layout, page.Whole()));
        Assert.Equal(laidOut + 1, layout.Context!.BoxLayouts);
    }
}
