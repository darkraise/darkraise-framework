using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Layout.Text;
using Darkraise.Text.Fonts;

namespace Darkraise.Tests.Layout;

/// <summary>
/// A page from left to right is laid out by the code for such pages alone: nothing that right-to-left pages need is made for it,
/// and the measurer is asked for the same runs.
/// </summary>
[Trait("Category", "Webview")]
public sealed class LeftToRightInvariantTests
{
    private sealed class CountingMeasurer : ITextMeasurer
    {
        private readonly FontFileTextMeasurer _inner = WebUnitLayout.Measurer();

        internal int Runs { get; private set; }

        internal int RunsInContext { get; private set; }

        public FontHandle ResolveFont(FontQuery query) => _inner.ResolveFont(query);

        public FontLineMetrics GetMetrics(FontHandle font) => _inner.GetMetrics(font);

        public void MeasureRun(FontHandle font, ReadOnlySpan<char> text, Span<float> caretOffsets, out FontLineMetrics metrics)
        {
            Runs++;
            _inner.MeasureRun(font, text, caretOffsets, out metrics);
        }

        public void MeasureRun(
            FontHandle font,
            ReadOnlySpan<char> text,
            TextRunContext? context,
            Span<float> caretOffsets,
            out FontLineMetrics metrics
        )
        {
            RunsInContext++;
            _inner.MeasureRun(font, text, caretOffsets, out metrics);
        }
    }

    // How many runs each page is measured in.
    [Theory]
    [InlineData("blind/contact-sheet", 2)]
    [InlineData("blind/export-metrics", 88)]
    [InlineData("blind/render-grid", 25)]
    [InlineData("blind/sprite-compare", 16)]
    [InlineData("blind/turntable-strip", 8)]
    [InlineData("blind/variant-picker", 6)]
    [InlineData("pages/ab-toggle", 10)]
    [InlineData("pages/before-after-slider", 5)]
    [InlineData("pages/dense-2000", 1236)]
    [InlineData("pages/gallery-grid", 88)]
    [InlineData("pages/lightbox", 10)]
    [InlineData("pages/metrics-table", 86)]
    [InlineData("pages/pixel-art", 7)]
    [InlineData("pages/review-notes", 32)]
    [InlineData("pages/side-by-side", 16)]
    [InlineData("pages/sticky-long", 84)]
    [InlineData("pages/tabs", 12)]
    [InlineData("pages/transparency", 9)]
    public void Nothing_is_made_for_another_direction(string page, int runs)
    {
        string path = RepositoryFiles.Path($"tests/assets/verification/webview/{page}.html");
        var measurer = new CountingMeasurer();

        DocumentLayout layout = WebUnitLayout
            .Load(File.ReadAllText(path), directory: Path.GetDirectoryName(path), measurer: measurer)
            .Layout;

        int boxes = 0;
        var pending = new Stack<LayoutBox>([layout.Root!, .. layout.TopLayer]);
        while (pending.TryPop(out LayoutBox? box))
        {
            boxes++;
            Assert.Equal((default, default), (box.Flow, box.OuterFlow));
            Assert.Null(box.Crossing);
            Assert.False(box.Style.IsTurned);
            Assert.Equal(default, box.Style.Flow);
            Assert.Null(box.FragmentSides);
            foreach (LineBox line in box.Lines ?? [])
                Assert.DoesNotContain(line.Fragments, fragment => fragment.Level != 0);
            if (box.Marker is { } marker)
                pending.Push(marker);
            foreach (LayoutBox child in box.Children)
                pending.Push(child);
        }
        Assert.True(boxes > 10, $"{boxes} boxes");
        Assert.DoesNotContain(layout.Paint().Items, item => item is TextRunItem { Context: not null });
        Assert.Equal((runs, 0), (measurer.Runs, measurer.RunsInContext));
    }
}
