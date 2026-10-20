using System.Linq;
using System.Globalization;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

// Inside Darkraise.Imaging.* the bare name binds to the Darkraise.Imaging.Color namespace first.
using Color = Darkraise.Win32UI.Graphics.Color;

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
        Assert.Equal(new Color(0xEC, 0xEC, 0xEC, 210), band.Color);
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
        Assert.Equal(new Color(0xF2, 0xDC, 0x58, 210), bands[0].Color);
        // Top band: red alone, from half height to the top.
        Assert.Equal(50d, (double)bands[1].H, precision: 3);
        Assert.Equal(0d, (double)bands[1].Y, precision: 3);
        Assert.Equal(new Color(0xF0, 0x52, 0x52, 210), bands[1].Color);
    }

    [Fact]
    public void Rgb_SharesOneScaleAcrossEveryChannel()
    {
        var ctx = new RecordingDrawingContext();

        HistogramPainter.PaintRgb(ctx, Rect, Bins((0, 100)), new int[256], Bins((255, 25)), new int[256], preview: false);

        var blue = Assert.Single(ctx.Fills, f => Math.Abs(f.X - 255) < 0.01f);
        Assert.Equal(25d, (double)blue.H, precision: 3);
        Assert.Equal(new Color(0x4A, 0x7C, 0xF2, 210), blue.Color);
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
        Assert.Equal(ThemeManager.Current.Foreground.WithAlpha(200), line.Color);
        Assert.Equal(1.5f, line.Thickness);
        Assert.NotEmpty(ctx.Fills);
        Assert.IsType<RecordingDrawingContext.PathPaint>(ctx.Calls[^1]);
    }

    [Fact]
    public void Rgb_APreviewLumaLineIsFainter()
    {
        var ctx = new RecordingDrawingContext();
        var bins = Bins((10, 100));

        HistogramPainter.PaintRgb(ctx, Rect, bins, bins, bins, bins, preview: true);

        var line = Assert.Single(ctx.Paths);
        Assert.Equal(ThemeManager.Current.Foreground.WithAlpha(110), line.Color);
        Assert.Equal(1.5f, line.Thickness);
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
        Assert.Empty(ctx.Paths);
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

    [Theory]
    [InlineData(R, 0xF0, 0x52, 0x52)]
    [InlineData(G, 0x4C, 0xC8, 0x5A)]
    [InlineData(R | G, 0xF2, 0xDC, 0x58)]
    [InlineData(B, 0x4A, 0x7C, 0xF2)]
    [InlineData(R | B, 0xF2, 0x66, 0xE6)]
    [InlineData(G | B, 0x56, 0xD8, 0xE8)]
    [InlineData(R | G | B, 0xEC, 0xEC, 0xEC)]
    public void Rgb_InTheDarkTheme_EachOverlapHasItsOwnHue(int channels, int r, int g, int b)
    {
        var hue = new Color((byte)r, (byte)g, (byte)b);

        Assert.Equal(hue.WithAlpha(210), HistogramPainter.OverlapColor(channels, preview: false));
        Assert.Equal(hue.WithAlpha(120), HistogramPainter.OverlapColor(channels, preview: true));
    }

    [Fact]
    public void Rgb_InTheLightTheme_TheHuesAndAlphasAreTheLightOnes()
    {
        (int Channels, Color Hue)[] light =
        [
            (R, new Color(0xCA, 0x30, 0x30)),
            (G, new Color(0x20, 0x70, 0x2B)),
            (R | G, new Color(0x74, 0x5D, 0x11)),
            (B, new Color(0x30, 0x5A, 0xD2)),
            (R | B, new Color(0x9D, 0x39, 0xAB)),
            (G | B, new Color(0x17, 0x6B, 0x79)),
            (R | G | B, new Color(0x5E, 0x5E, 0x5E)),
        ];
        ThemeManager.SetTheme(AppTheme.Light);
        try
        {
            foreach (var (channels, hue) in light)
            {
                Assert.Equal(hue.WithAlpha(180), HistogramPainter.OverlapColor(channels, preview: false));
                Assert.Equal(hue.WithAlpha(100), HistogramPainter.OverlapColor(channels, preview: true));
            }
        }
        finally
        {
            ThemeManager.SetTheme(AppTheme.Dark);
        }
    }

    // Owner call OC-12: in the light theme each refined overlap fill, drawn over the plot, clears 3:1 against it.
    [Fact]
    public void Rgb_LightOverlapFills_ClearThreeToOneAgainstThePlot()
    {
        ThemeManager.SetTheme(AppTheme.Light);
        try
        {
            var plot = ThemeManager.Current.SurfaceSunken;
            foreach (int channels in new[] { R, G, B, R | G, G | B, R | B, R | G | B })
            {
                double ratio = Contrast(Over(HistogramPainter.OverlapColor(channels, preview: false), plot), plot);
                Assert.True(
                    ratio >= 3.0,
                    $"channels {channels}: {ratio.ToString("F2", CultureInfo.InvariantCulture)}:1 against the plot"
                );
            }
        }
        finally
        {
            ThemeManager.SetTheme(AppTheme.Dark);
        }
    }

    private static Color Over(Color fill, Color under)
    {
        double alpha = fill.A / 255.0;
        byte Mix(byte f, byte u) => (byte)Math.Round((f * alpha) + (u * (1 - alpha)));
        return new Color(Mix(fill.R, under.R), Mix(fill.G, under.G), Mix(fill.B, under.B));
    }

    private static double Contrast(Color a, Color b)
    {
        double la = ColorHelper.GetLuminance(a);
        double lb = ColorHelper.GetLuminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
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

    [Theory]
    [InlineData(100)]
    [InlineData(85)]
    [InlineData(1)]
    public void MergeBins_AtAnUnevenRatio_KeepsEveryBinOnce_AndSpreadsThemEvenly(int count)
    {
        var source = Enumerable.Repeat(1, 256).ToArray();
        var target = new int[256];

        HistogramPainter.MergeBins(source, target, count);

        var columns = target.Take(count).ToArray();
        Assert.Equal(256, columns.Sum());
        Assert.All(columns, c => Assert.InRange(c, 256 / count, (256 + count - 1) / count));
    }
}
