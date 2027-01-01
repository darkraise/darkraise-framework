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
    [InlineData("blocks-lr")]
    [InlineData("blocks-rl")]
    [InlineData("borders-of-flow")]
    [InlineData("logical-sides")]
    [InlineData("margins")]
    [InlineData("root")]
    [InlineData("root-lr")]
    public void Page_matches_Chrome(string page)
    {
        List<string> differences = WebUnitLayout.Compare($"units/vertical/{page}", "light-1280", Tolerance);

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

    private sealed class HorizontalMeasurer : ITextMeasurer
    {
        private readonly FontFileTextMeasurer _inner = WebUnitLayout.Measurer();

        public FontHandle ResolveFont(FontQuery query) => _inner.ResolveFont(query);

        public FontLineMetrics GetMetrics(FontHandle font) => _inner.GetMetrics(font);

        public void MeasureRun(FontHandle font, ReadOnlySpan<char> text, Span<float> caretOffsets, out FontLineMetrics metrics) =>
            _inner.MeasureRun(font, text, caretOffsets, out metrics);
    }
}
