using System.Linq;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Adjustments;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

[Collection("ThemeManager")]
public sealed class HistogramPainterTests
{
    public HistogramPainterTests() => ThemeInitializer.Initialize();

    private static readonly Rectangle Rect = new(0, 0, 256, 100);

    private static HistogramData Luma(params (int Bin, int Count)[] counts)
    {
        var luma = new int[256];
        foreach (var (bin, count) in counts)
            luma[bin] = count;
        return new HistogramData
        {
            Red = new int[256],
            Green = new int[256],
            Blue = new int[256],
            Luma = luma,
            PixelCount = counts.Sum(c => (long)c.Count),
            IsPreviewQuality = false,
        };
    }

    [Fact]
    public void NormalizesAgainstTheTallestBin()
    {
        // Bin 10 is the tallest (100) and fills the whole rect height; bin 200 is a quarter of that
        // and must come out at a quarter of the rect height — never against a fixed pixel-count scale,
        // which would leave a lightly-populated document's graph reading as nearly empty.
        var data = Luma((10, 100), (200, 25));
        var ctx = new RecordingDrawingContext();

        HistogramPainter.Paint(ctx, Rect, data, preview: false);

        var tall = Assert.Single(ctx.Fills, f => Math.Abs(f.X - 10) < 0.01f);
        var quarter = Assert.Single(ctx.Fills, f => Math.Abs(f.X - 200) < 0.01f);
        Assert.Equal(100d, (double)tall.H, precision: 3);
        Assert.Equal(25d, (double)quarter.H, precision: 3);
    }

    [Fact]
    public void AnAllZeroHistogramPaintsNothing()
    {
        // Every bin at zero has no tallest bin to normalize against — dividing by it would be a
        // divide-by-zero, not a graph. The real behaviour under test is "paints zero rectangles", not
        // merely "does not throw".
        var data = Luma();
        var ctx = new RecordingDrawingContext();

        HistogramPainter.Paint(ctx, Rect, data, preview: false);

        Assert.Empty(ctx.Fills);
    }

    [Fact]
    public void ANullHistogramPaintsNothing()
    {
        var ctx = new RecordingDrawingContext();

        HistogramPainter.Paint(ctx, Rect, data: null, preview: false);

        Assert.Empty(ctx.Fills);
    }

    [Fact]
    public void AZeroSizeRectPaintsNothing()
    {
        var data = Luma((10, 100));
        var ctx = new RecordingDrawingContext();

        HistogramPainter.Paint(ctx, new Rectangle(0, 0, 0, 0), data, preview: false);

        Assert.Empty(ctx.Fills);
    }

    [Fact]
    public void PreviewQualitySelectsADimmerToneThanExact()
    {
        var data = Luma((10, 100));
        var exactCtx = new RecordingDrawingContext();
        var previewCtx = new RecordingDrawingContext();

        HistogramPainter.Paint(exactCtx, Rect, data, preview: false);
        HistogramPainter.Paint(previewCtx, Rect, data, preview: true);

        var exactColor = Assert.Single(exactCtx.Fills).Color;
        var previewColor = Assert.Single(previewCtx.Fills).Color;
        // "Dimmer" means less opaque, not merely "a different color": a preview graph must still read as
        // the same shape, only fainter, so only the alpha channel is expected to move.
        Assert.NotEqual(exactColor, previewColor);
        Assert.True(
            previewColor.A < exactColor.A,
            $"expected the preview alpha ({previewColor.A}) to be dimmer than the exact alpha ({exactColor.A})"
        );
        Assert.Equal(exactColor.R, previewColor.R);
        Assert.Equal(exactColor.G, previewColor.G);
        Assert.Equal(exactColor.B, previewColor.B);
    }
}
