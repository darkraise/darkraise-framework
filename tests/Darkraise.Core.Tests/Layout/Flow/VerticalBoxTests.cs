using Darkraise.Css;
using Darkraise.Layout;
using Darkraise.Layout.Text;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Layout.Flow;

/// <summary>Vertical pages, and boxes of one writing mode in another, against Chrome 150's boxes.</summary>
[Trait("Category", "Webview")]
public sealed class VerticalBoxTests
{
    // Chrome makes each text a layout unit, 1/64 px, longer than its letters, and boxes below each other add them up.
    private const float Tolerance = 0.12f;

    [Theory]
    [InlineData("atomics", "light-1280")]
    [InlineData("blocks-lr", "light-1280")]
    [InlineData("blocks-rl", "light-1280")]
    [InlineData("borders-of-flow", "light-1280")]
    [InlineData("cells", "light-1280")]
    [InlineData("containers", "light-1280")]
    [InlineData("floats", "light-1280")]
    [InlineData("images", "light-1280")]
    [InlineData("islands", "light-1280")]
    [InlineData("lists", "light-1280")]
    [InlineData("logical-sides", "light-1280")]
    [InlineData("margins", "light-1280")]
    [InlineData("percentages", "light-1280")]
    [InlineData("positioned", "light-1280")]
    [InlineData("ratios", "light-1280")]
    [InlineData("root", "light-1280")]
    [InlineData("root-lr", "light-1280")]
    [InlineData("sticky", "light-1280")]
    [InlineData("sticky", "scrolled")]
    public void Page_matches_Chrome(string page, string variant)
    {
        List<string> differences = WebUnitLayout.Compare($"units/vertical/{page}", variant, Tolerance);

        Assert.True(differences.Count == 0, WebUnitLayout.Report(differences));
    }

    // Every number of the boxes and lines, and which style each has.
    private static List<object?> State(LayoutBox root)
    {
        var state = new List<object?>();
        var pending = new Stack<LayoutBox>([root]);
        while (pending.TryPop(out LayoutBox? box))
        {
            state.AddRange([box.X, box.Y, box.Width, box.Height, box.Margin, box.Border, box.Padding, box.Style]);
            state.AddRange([box.StaticX, box.StaticY, box.StaticEdgeX, box.StaticEdgeY]);
            state.AddRange([.. (box.Fragments ?? []).Select(rect => (object)rect)]);
            foreach (LineBox line in box.Lines ?? [])
            {
                state.AddRange([line.IsVertical, line.Top, line.Height, line.Baseline, line.Left]);
                state.AddRange([.. line.Fragments.Select(fragment => (object)fragment)]);
            }
            foreach (LayoutBox child in box.Children)
                pending.Push(child);
        }
        return state;
    }

    [Theory]
    [InlineData("root")]
    [InlineData("root-lr")]
    public void A_page_turned_into_its_frame_and_back_is_the_same_bit_for_bit(string page)
    {
        string html = File.ReadAllText(RepositoryFiles.Path($"tests/assets/verification/webview/units/vertical/{page}.html"));
        DocumentLayout layout = WebUnitLayout.Load(html).Layout;
        List<object?> before = State(layout.Root!);

        VerticalFlow.ToFrame(layout.Root!, layout.Context!);
        List<object?> turned = State(layout.Root!);
        VerticalFlow.FromFrame(layout.Root!, layout.Context!);

        Assert.NotEqual(before, turned);
        Assert.Equal(before, State(layout.Root!));
    }

    [Fact]
    public void After_layout_every_box_has_the_style_of_its_element()
    {
        string html = File.ReadAllText(
            RepositoryFiles.Path("tests/assets/verification/webview/units/vertical/borders-of-flow.html")
        );
        LayoutBox root = WebUnitLayout.Load(html).Layout.Root!;

        Assert.DoesNotContain(State(root).OfType<ComputedStyle>(), style => style.IsTurned);
    }

    [Theory]
    [InlineData("<div style='display: flex'>a</div>", "a box with display: flex")]
    [InlineData("<div style='display: inline-grid'>a</div>", "a box with display: inline-grid")]
    [InlineData("<table><tr><td>a</td></tr></table>", "a box with display: table")]
    [InlineData("<div style='display: table-cell'>a</div>b", "a box with display: table")]
    [InlineData("<input>", "form fields")]
    [InlineData("<button>a</button>", "form fields")]
    [InlineData("<p><img>a</p>", null)]
    [InlineData("<div style='display: flex; writing-mode: horizontal-tb'>a</div>", null)]
    public void What_stays_horizontal_in_vertical_text_is_reported_once_for_each_kind(string content, string? expected)
    {
        DocumentLayout layout = WebUnitLayout.Load($"<body style='writing-mode: vertical-rl'>{content}{content}</body>").Layout;

        Assert.Equal(
            expected is null ? [] : [expected],
            layout.Issues.Where(issue => issue.Kind == LayoutIssueKind.WritingMode).Select(issue => issue.Subject)
        );
    }

    // The bound is on the changes, whatever is between them: a box past it has the mode of its container.
    [Theory]
    [InlineData(8, false)]
    [InlineData(9, true)]
    [InlineData(100, true)]
    public void Modes_inside_each_other_are_laid_out_to_a_depth(int changes, bool isReported)
    {
        string html = "";
        for (int i = 0; i < changes; i++)
            html += $"<div style='writing-mode: {(i % 2 == 0 ? "vertical-rl" : "horizontal-tb")}'>a";

        DocumentLayout layout = WebUnitLayout.Load(html).Layout;

        Assert.Equal(isReported, layout.Issues.Any(issue => issue.Kind == LayoutIssueKind.WritingMode));
        // A box is laid out for its width and in its place, and in each layout of the box around it.
        Assert.InRange(layout.Context!.BoxLayouts, changes, 2000);
    }

    [Theory]
    [InlineData("width: 1e30px; height: 1e30px")]
    [InlineData("margin: 1e30px; padding: 1e30px")]
    [InlineData("margin: -1e30px; width: calc(1px / 0)")]
    [InlineData("font-size: 1e9px; height: 0")]
    [InlineData("aspect-ratio: 1e300 / 1e-300")]
    [InlineData("aspect-ratio: 1e-300 / 1e300; position: absolute")]
    [InlineData("aspect-ratio: 1e37 / 1; position: absolute; margin: 1e30px")]
    public void Sizes_without_measure_give_finite_boxes(string style)
    {
        LayoutBox root = WebUnitLayout
            .Load(
                $"<body style='writing-mode: vertical-rl'><div style='{style}'>aa bb<p style='writing-mode: horizontal-tb'>a</p></div>"
            )
            .Layout.Root!;

        Assert.All(State(root).OfType<float>(), value => Assert.True(float.IsFinite(value)));
    }

    // Whatever a page of the corpus holds can be in vertical text.
    [Theory]
    [InlineData("vertical-rl")]
    [InlineData("vertical-lr")]
    public void Every_unit_page_has_finite_boxes_in_vertical_text(string mode)
    {
        string units = RepositoryFiles.Path("tests/assets/verification/webview/units");
        foreach (string file in Directory.EnumerateFiles(units, "*.html", SearchOption.AllDirectories))
        {
            string html = $"{File.ReadAllText(file)}<style>html, body {{ writing-mode: {mode} }}</style>";

            DocumentLayout layout = WebUnitLayout.Load(html, directory: Path.GetDirectoryName(file)).Layout;

            layout.Paint();
            List<object?> state = State(layout.Root!);
            Assert.True(state.OfType<float>().All(float.IsFinite), file);
            Assert.True(state.OfType<ComputedStyle>().All(style => !style.IsTurned), file);
        }
    }

    // A measurer that cannot set vertical text gets a page that is horizontal in all its parts, the logical sides too.
    [Fact]
    public void Without_vertical_text_the_page_is_horizontal_and_says_so()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            "<body style='writing-mode: vertical-rl; margin: 0'><p id=a style='margin-block: 5px 7px'>aa</p><p id=b>a</p>",
            measurer: new HorizontalMeasurer()
        );

        Assert.Equal(new LayoutRect(0, 5, 1280, 16), layout.BorderBox(document.GetElementById("a")!));
        LayoutIssue issue = Assert.Single(layout.Issues);
        Assert.Equal((LayoutIssueKind.WritingMode, "text of this page"), (issue.Kind, issue.Subject));
    }

    // As Chrome says it for what runs to the right and down; the rest can not be scrolled to.
    [Theory]
    [InlineData("vertical-lr", "width: 150px; height: 20px", 164, 90)]
    [InlineData("vertical-rl", "width: 150px; height: 20px", 114, 90)]
    [InlineData("vertical-lr", "width: 20px; height: 150px", 114, 160)]
    [InlineData("vertical-rl", "width: 20px; height: 150px", 114, 160)]
    [InlineData("vertical-rl; direction: rtl", "width: 20px; height: 150px", 114, 90)]
    [InlineData("vertical-lr", "width: 20px; height: 20px; margin-right: 150px", 184, 90)]
    [InlineData("vertical-lr", "width: 20px; height: 80px; margin: 0 2px 30px 4px", 114, 120)]
    [InlineData("vertical-rl", "width: 20px; height: 80px; margin: 0 2px 30px 4px", 114, 120)]
    [InlineData("vertical-lr", "float: left; width: 150px; height: 20px; margin: 1px 2px 3px 4px", 170, 90)]
    public void A_scroll_container_ends_where_its_content_does(string mode, string style, float width, float height)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            "<div id=a style='width: 100px; height: 80px; overflow: auto; padding: 3px 5px 7px 9px;"
                + $" writing-mode: {mode}'><div style='{style}'></div></div>"
        );

        LayoutBox box = layout.BoxOf(document.GetElementById("a")!)!;
        Assert.Equal((width, height), (box.ScrollWidth, box.ScrollHeight));
    }

    // Chrome's bullets, numbers and triangles are those of a horizontal line, turned with it: seen in its pictures.
    [Theory]
    [InlineData("disc", "ltr")]
    [InlineData("disc", "rtl")]
    [InlineData("decimal", "ltr")]
    [InlineData("decimal", "rtl")]
    [InlineData("disclosure-closed", "ltr")]
    public void A_marker_stands_before_its_line_as_in_horizontal_text(string type, string direction)
    {
        LayoutBox horizontal = Item("horizontal-tb");

        foreach (string mode in (string[])["vertical-rl", "vertical-lr"])
        foreach (string orientation in (string[])["mixed", "sideways"])
        {
            LayoutBox item = Item($"{mode}; text-orientation: {orientation}");

            LayoutBox expected = horizontal.Marker!;
            LayoutBox marker = item.Marker!;
            Assert.Equal((30, 200), (item.Width, item.Height));
            // A symbol's box has no height and stands on the baseline, which goes through the middle of the letters.
            float middle = type != "decimal" && orientation == "mixed" ? 6 : 0;
            Assert.Equal((30 - expected.Y - expected.Height + middle, expected.X), (marker.X, marker.Y));
            Assert.Equal((expected.Height, expected.Width), (marker.Width, marker.Height));
        }

        LayoutBox Item(string mode)
        {
            (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
                $"<ul dir={direction} style='margin: 0; padding: 0; width: 200px; height: 200px; font-size: 20px; line-height: 30px;"
                    + $" list-style-type: {type}; writing-mode: {mode}'><li id=a>aa</li></ul>"
            );
            return layout.BoxOf(document.GetElementById("a")!)!;
        }
    }

    // A cell is laid out for its width, for its height and at that of its row, in each layout of the cell around it.
    [Theory]
    [InlineData("<table><tr><td style='writing-mode: vertical-rl'>a<p>b</p>", "<td>a", 4)]
    [InlineData("<div style='display: grid; grid-template-rows: auto 1fr'><div style='writing-mode: vertical-rl'>a", "", 4)]
    [InlineData("<div style='display: flex'><div style='writing-mode: vertical-rl'>a", "", 4)]
    [InlineData("<table><tr><td style='writing-mode: vertical-rl'>a", "", 100)]
    public void Vertical_cells_in_each_other_end_within_the_budget(string open, string close, int depth)
    {
        string html = string.Concat(Enumerable.Repeat(open, depth)) + string.Concat(Enumerable.Repeat(close, depth));

        DocumentLayout layout = WebUnitLayout.Load($"<body style='height: 300px'>{html}").Layout;

        Assert.All(State(layout.Root!).OfType<float>(), value => Assert.True(float.IsFinite(value)));
        Assert.InRange(layout.Context!.BoxLayouts, 1, 20_000);
    }

    private sealed class HorizontalMeasurer : ITextMeasurer
    {
        private readonly FontFileTextMeasurer _inner = WebUnitLayout.Measurer();

        public FontHandle ResolveFont(FontQuery query) => _inner.ResolveFont(query);

        public FontLineMetrics GetMetrics(FontHandle font) => _inner.GetMetrics(font);

        public void MeasureRun(FontHandle font, ReadOnlySpan<char> text, Span<float> caretOffsets, out FontLineMetrics metrics) =>
            _inner.MeasureRun(font, text, caretOffsets, out metrics);
    }
}
