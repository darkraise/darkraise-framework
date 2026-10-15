using System.Linq;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Testing.Fakes;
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

    private static int[] Bins(params (int Bin, int Count)[] counts)
    {
        var bins = new int[256];
        foreach (var (bin, count) in counts)
            bins[bin] = count;
        return bins;
    }

    private const int R = 1;
    private const int G = 2;
    private const int B = 4;

    [Fact]
    public void Rgb_ABinWhereAllThreeMeet_IsOneBandInTheSharedColour()
    {
        var ctx = new RecordingDrawingContext();
        var even = Bins((50, 100));

        HistogramPainter.PaintRgb(ctx, Rect, even, even, even, new int[256], preview: false);

        var band = Assert.Single(ctx.Fills, f => Math.Abs(f.X - 50) < 0.01f);
        Assert.Equal(100d, (double)band.H, precision: 3);
        Assert.Equal(HistogramPainter.OverlapColor(R | G | B, preview: false), band.Color);
    }

    [Fact]
    public void Rgb_StacksTheSharedBandUnderTheTallerChannel()
    {
        var ctx = new RecordingDrawingContext();

        HistogramPainter.PaintRgb(ctx, Rect, Bins((10, 100)), Bins((10, 50)), new int[256], new int[256], preview: false);

        var bands = ctx.Fills.Where(f => Math.Abs(f.X - 10) < 0.01f).OrderByDescending(f => f.Y).ToList();
        Assert.Equal(2, bands.Count);
        // Bottom band: red and green together, half the height.
        Assert.Equal(50d, (double)bands[0].H, precision: 3);
        Assert.Equal(HistogramPainter.OverlapColor(R | G, preview: false), bands[0].Color);
        // Top band: red alone, from half height to the top.
        Assert.Equal(50d, (double)bands[1].H, precision: 3);
        Assert.Equal(0d, (double)bands[1].Y, precision: 3);
        Assert.Equal(HistogramPainter.OverlapColor(R, preview: false), bands[1].Color);
    }

    [Fact]
    public void Rgb_SharesOneScaleAcrossEveryChannel()
    {
        var ctx = new RecordingDrawingContext();

        HistogramPainter.PaintRgb(ctx, Rect, Bins((0, 100)), new int[256], Bins((255, 25)), new int[256], preview: false);

        var blue = Assert.Single(ctx.Fills, f => Math.Abs(f.X - 255) < 0.01f);
        Assert.Equal(25d, (double)blue.H, precision: 3);
        Assert.Equal(HistogramPainter.OverlapColor(B, preview: false), blue.Color);
    }

    [Fact]
    public void Rgb_DrawsTheLumaAsOneLineOverTheAreas()
    {
        var ctx = new RecordingDrawingContext();

        HistogramPainter.PaintRgb(
            ctx,
            Rect,
            Bins((10, 100)),
            Bins((10, 100)),
            Bins((10, 100)),
            Bins((10, 100), (20, 50)),
            preview: false
        );

        var line = Assert.Single(ctx.Paths);
        Assert.False(line.Filled);
        Assert.Equal(256, line.Points.Count);
        Assert.Equal(0d, (double)line.Points[10].Y, precision: 3); // the tallest luma bin touches the top
        Assert.Equal(50d, (double)line.Points[20].Y, precision: 3);
    }

    [Fact]
    public void Rgb_AnAllZeroHistogramPaintsNothing()
    {
        var ctx = new RecordingDrawingContext();
        var empty = new int[256];

        HistogramPainter.PaintRgb(ctx, Rect, empty, empty, empty, empty, preview: false);

        Assert.Empty(ctx.Fills);
        Assert.Empty(ctx.Paths);
    }

    [Fact]
    public void Rgb_AZeroSizeRectPaintsNothing()
    {
        var ctx = new RecordingDrawingContext();
        var bins = Bins((10, 100));

        HistogramPainter.PaintRgb(ctx, new Rectangle(0, 0, 0, 0), bins, bins, bins, bins, preview: false);

        Assert.Empty(ctx.Fills);
    }

    [Fact]
    public void Rgb_APreviewIsTheSameHuesFainter()
    {
        foreach (int channels in new[] { R, G, B, R | G, G | B, R | B, R | G | B })
        {
            var exact = HistogramPainter.OverlapColor(channels, preview: false);
            var preview = HistogramPainter.OverlapColor(channels, preview: true);
            Assert.Equal((exact.R, exact.G, exact.B), (preview.R, preview.G, preview.B));
            Assert.True(preview.A < exact.A);
        }
    }

    [Fact]
    public void Rgb_ThePairColoursAreTheScreenOfTheirChannels()
    {
        var red = HistogramPainter.OverlapColor(R, preview: false);
        var green = HistogramPainter.OverlapColor(G, preview: false);
        var yellow = HistogramPainter.OverlapColor(R | G, preview: false);

        Assert.True(red.R > red.G && red.R > red.B);
        Assert.True(green.G > green.R && green.G > green.B);
        Assert.True(yellow.R > yellow.B && yellow.G > yellow.B);
    }

    [Fact]
    public void MergeBins_SumsNeighbouringBinsIntoTheRequestedColumns()
    {
        var source = new int[256];
        source[0] = 1;
        source[1] = 2;
        source[127] = 4;
        source[128] = 8;
        source[255] = 16;
        var target = new int[256];

        HistogramPainter.MergeBins(source, target, 128);

        Assert.Equal(3, target[0]);
        Assert.Equal(4, target[63]);
        Assert.Equal(8, target[64]);
        Assert.Equal(16, target[127]);
        Assert.Equal(source.Sum(), target.Take(128).Sum());
    }
}
