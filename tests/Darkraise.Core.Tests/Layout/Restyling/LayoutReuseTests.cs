using System.Globalization;
using System.Text;
using Darkraise.Css;
using Darkraise.Layout;
using Darkraise.Layout.Text;
using Darkraise.Text.Html.Core;
using static System.FormattableString;

namespace Darkraise.Tests.Layout.Restyling;

// A layout that takes over what a change left alone is the one that a layout of the whole document makes.
[Trait("Category", "Webview")]
public sealed class LayoutReuseTests
{
    private sealed class Page : IDisposable
    {
        internal Page(string html)
        {
            Document = HtmlDocument.Parse(html);
            Styles = new StyleEngine(Document, new CssMedia { ViewportWidth = 600, ViewportHeight = 400 });
            Layout = Run(null, keeps: true);
        }

        internal HtmlDocument Document { get; }

        internal StyleEngine Styles { get; }

        internal DocumentLayout Layout { get; private set; }

        internal Dictionary<HtmlElement, ImageSize?> Images { get; } = new(ReferenceEqualityComparer.Instance);

        internal DocumentLayout Again() => Layout = Run(Layout, keeps: true);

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
                last: last,
                keeps: keeps
            );

        internal HtmlElement this[string id] => Document.GetElementById(id)!;

        public void Dispose() => Styles.Dispose();
    }

    // The first difference of two layouts; null where they are the same.
    private static string? Difference(DocumentLayout layout, DocumentLayout whole)
    {
        if (
            (layout.ScrollWidth, layout.ScrollHeight, layout.Issues.Count)
            != (whole.ScrollWidth, whole.ScrollHeight, whole.Issues.Count)
        )
            return $"{layout.ScrollWidth}x{layout.ScrollHeight} is {whole.ScrollWidth}x{whole.ScrollHeight}";
        if (layout.Root is null || whole.Root is null)
            return layout.Root == whole.Root ? null : "root";
        return Difference(layout.Root, whole.Root, "");
    }

    private static string? Difference(LayoutBox box, LayoutBox whole, string path)
    {
        path += "/" + box;
        if (box.ToString() != whole.ToString() || !ReferenceEquals(box.Style, whole.Style))
            return $"{path} is {whole}, its style {(ReferenceEquals(box.Style, whole.Style) ? "the same" : "another")}";
        (List<string> parts, List<string> wanted) = (Describe(box), Describe(whole));
        for (int i = 0; i < Math.Max(parts.Count, wanted.Count); i++)
            if (parts.ElementAtOrDefault(i) != wanted.ElementAtOrDefault(i))
                return $"{path}\n  {parts.ElementAtOrDefault(i)}\n  {wanted.ElementAtOrDefault(i)}";
        if (box.Marker is { } marker && Difference(marker, whole.Marker!, path + "/marker") is { } own)
            return own;
        for (int i = 0; i < box.Children.Count; i++)
            if (Difference(box.Children[i], whole.Children[i], path + "[" + i + "]") is { } inner)
                return inner;
        return null;
    }

    private static List<string> Describe(LayoutBox box)
    {
        List<string> parts =
        [
            Invariant($"stands at {box.X},{box.Y} {box.Width}x{box.Height}"),
            Invariant($"painted at {box.PaintX},{box.PaintY}"),
            Invariant($"sticky by {box.StickyX},{box.StickyY}"),
            Invariant($"margin {box.Margin}"),
            Invariant($"border {box.Border}"),
            Invariant($"padding {box.Padding}"),
            Invariant($"scrolled to {box.ScrollX},{box.ScrollY} of {box.ScrollWidth}x{box.ScrollHeight}"),
            Invariant($"baselines {box.Baseline} {box.ContainerBaseline}"),
            Invariant($"insets {box.Insets} in {box.ContainingBlock}"),
            Invariant($"{box.Part} floats {box.IsFloat} {box.HoldsFloats} out {box.IsOutOfFlow} inline {box.ChildrenInline}"),
            Invariant($"{box.Children.Count} boxes {box.Text}"),
            Invariant($"{box.Decorations.Count} decorations"),
            Invariant($"area {box.ItemArea} {box.GridArea} justify {box.Justify} item {box.IsInItem}"),
            Invariant($"marker {box.Marker is not null}"),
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

    private static string Change(Page page, Random random)
    {
        HtmlElement body = page.Document.Body!;
        HtmlElement[] all = [.. body.DescendantElements()];
        HtmlElement one = all.Length == 0 ? body : Pick(random, all);
        switch (random.Next(12))
        {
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
                if (one == body || one == to || to.Ancestors().Contains(one))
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
                return "images";
            case 9:
                string name = Pick(
                    random,
                    ["open", "value", "start", "width", "title", "colspan", "rowspan", "type", "selected"]
                );
                if (random.Next(3) == 0)
                {
                    one.RemoveAttribute(name);
                    return $"{one.LocalName} has no {name}";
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
    public void A_layout_over_the_boxes_of_the_last_one_equals_one_of_the_document()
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
            using var page = new Page($"<!DOCTYPE html><style>{sheet}</style><body>");
            for (int i = random.Next(3, 9); i > 0; i--)
                page.Document.Body!.AppendChild(Make(page.Document, random, 0));
            page.Again();
            var log = new List<string>();
            for (int step = 0; step < 12; step++)
            {
                string before = page.Document.Body!.OuterHtml;
                for (int i = random.Next(1, 3); i > 0; i--)
                    log.Add(Change(page, random));
                DocumentLayout layout = page.Again();
                DocumentLayout whole = page.Whole();
                if (Difference(layout, whole) is { } difference)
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
                                        + page.Document.Body!.OuterHtml
                                    : ""
                            )
                    );
                    break;
                }
                taken += layout.Context!.BoxLayouts;
                all += whole.Context!.BoxLayouts;
            }
        }
        Assert.True(failures.Count == 0, $"{failures.Count} of {seeds}: {string.Join('\n', failures.Take(4))}");
        Assert.True(taken < all * 2 / 3, $"{taken} of {all} boxes were laid out again");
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
