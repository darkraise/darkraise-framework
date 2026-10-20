using System.Linq;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

[Collection("ThemeManager")]
public sealed class DevelopHistogramViewTests
{
    public DevelopHistogramViewTests() => ThemeInitializer.Initialize();

    /// <summary>An analysis of <paramref name="count"/> pixels, every channel in bin <paramref name="bin"/>
    /// except <paramref name="red255"/> pixels whose red sits at 255. Built the way the pump fills one:
    /// the bin arrays are the result's own, and the counts are set through its internal setters.</summary>
    private static FrameAnalysisResult Analysis(int bin, int count, int red255 = 0)
    {
        var result = new FrameAnalysisResult
        {
            PixelCount = count,
            Width = count,
            Height = 1,
        };
        result.R[bin] = count - red255;
        result.R[255] += red255;
        result.G[bin] = count;
        result.B[bin] = count;
        result.Luma[bin] = count;
        return result;
    }

    [Fact]
    public void WithNoAnalysisNothingIsLit()
    {
        var view = new DevelopHistogramView();

        Assert.False(view.ShadowsClipped);
        Assert.False(view.HighlightsClipped);
        Assert.Null(view.ShadowPercentText);
        Assert.Null(view.HighlightPercentText);
    }

    [Fact]
    public void MidtonesClipNowhere()
    {
        var view = new DevelopHistogramView();

        view.ShowAnalysis(Analysis(bin: 128, count: 1000));

        Assert.False(view.ShadowsClipped);
        Assert.False(view.HighlightsClipped);
    }

    [Fact]
    public void AllBlackLightsTheShadowTriangle_AtAHundredPercent()
    {
        var view = new DevelopHistogramView();

        view.ShowAnalysis(Analysis(bin: 0, count: 1000));

        Assert.True(view.ShadowsClipped);
        Assert.False(view.HighlightsClipped);
        Assert.Equal("100.0%", view.ShadowPercentText);
    }

    /// <summary>One channel is enough, and the share shown is that channel's.</summary>
    [Fact]
    public void ASingleClippedChannelLightsTheHighlightTriangle_WithItsShare()
    {
        var view = new DevelopHistogramView();

        view.ShowAnalysis(Analysis(bin: 128, count: 1000, red255: 4));

        Assert.True(view.HighlightsClipped);
        Assert.False(view.ShadowsClipped);
        Assert.Equal("0.4%", view.HighlightPercentText);
    }

    [Fact]
    public void TheInfoRowAndALitPercentAreDrawn()
    {
        var view = new DevelopHistogramView { Info = "6000 × 4000 px · 16-bit", Width = EditorMetrics.PanelWidth };
        view.ShowAnalysis(Analysis(bin: 0, count: 1000));
        var ctx = new RecordingDrawingContext();

        view.PaintHistogram(ctx, new Rectangle(0, 0, EditorMetrics.PanelWidth, view.Height));

        Assert.Contains(ctx.Texts, t => t.Value == "6000 × 4000 px · 16-bit" && t.Y >= EditorMetrics.DevelopHistogramH);
        Assert.Contains(ctx.Texts, t => t.Value == "100.0%");
    }

    [Fact]
    public void WithTheOverlayOn_EachTriangleSitsOnASelectionPlate_AndWithItOffThereIsNone()
    {
        var tokens = ThemeManager.Current;
        var view = new DevelopHistogramView { Width = EditorMetrics.PanelWidth };
        var area = new Rectangle(0, 0, EditorMetrics.PanelWidth, view.Height);
        var off = new RecordingDrawingContext();
        view.PaintHistogram(off, area);
        Assert.DoesNotContain(off.RoundedFills, f => f.Color == tokens.SelectionFill);

        view.OverlayOn = true;
        var on = new RecordingDrawingContext();
        view.PaintHistogram(on, area);

        float inset = tokens.SpacingXs;
        float side = EditorMetrics.ClipTriangle;
        float plate = side + inset * 2;
        Assert.Equal(
            [
                new RecordingDrawingContext.RoundedFill(0, 0, plate, plate, tokens.RadiusSm, tokens.SelectionFill),
                new RecordingDrawingContext.RoundedFill(
                    area.Width - side - inset * 2,
                    0,
                    plate,
                    plate,
                    tokens.RadiusSm,
                    tokens.SelectionFill
                ),
            ],
            on.RoundedFills.Where(f => f.Color == tokens.SelectionFill)
        );
    }

    /// <summary>The pump hands the same result object back with new bins once a newer frame replaces it, so
    /// what the view shows must not move when the source does.</summary>
    [Fact]
    public void AShownAnalysisIsACopy()
    {
        var view = new DevelopHistogramView { Width = EditorMetrics.PanelWidth };
        var source = Analysis(bin: 0, count: 1000);
        view.ShowAnalysis(source);
        var area = new Rectangle(0, 0, EditorMetrics.PanelWidth, view.Height);
        var before = new RecordingDrawingContext();
        view.PaintHistogram(before, area);

        source.R[0] = 0;
        source.G[0] = 0;
        source.B[0] = 0;
        source.Luma[0] = 0;
        source.R[128] = 1000;
        source.G[128] = 1000;
        source.B[128] = 1000;
        source.Luma[128] = 1000;

        var after = new RecordingDrawingContext();
        view.PaintHistogram(after, area);
        Assert.NotEmpty(before.Fills);
        Assert.Equal(before.Fills, after.Fills);
        Assert.Equal(before.Paths.Count, after.Paths.Count);
        Assert.True(view.ShadowsClipped);
        Assert.Equal("100.0%", view.ShadowPercentText);
    }

    [Fact]
    public void ShowingNothingClearsTheTriangles()
    {
        var view = new DevelopHistogramView();
        view.ShowAnalysis(Analysis(bin: 0, count: 1000));

        view.ShowAnalysis(null);

        Assert.False(view.ShadowsClipped);
    }

    [Fact]
    public void TheViewIsAsTallAsItsPlotAndInfoRow() =>
        Assert.Equal(EditorMetrics.DevelopHistogramH + EditorMetrics.StatusHeight, new DevelopHistogramView().Height);

    /// <summary>Under 256 px the bins are merged to whole-pixel columns first; PaintRgb on the raw bins would draw
    /// 1 px bars at fractional offsets less than a pixel apart, which overlap and compound their alpha.</summary>
    [Fact]
    public void AHistogramNarrowerThan256_DrawsNoBinNarrowerThanAPixel()
    {
        var source = new FrameAnalysisResult
        {
            PixelCount = 1000,
            Width = 1000,
            Height = 1,
        };
        for (int bin = 100; bin < 110; bin++)
        {
            source.R[bin] = 100;
            source.G[bin] = 100;
            source.B[bin] = 100;
            source.Luma[bin] = 100;
        }
        var view = new DevelopHistogramView { Width = 100 };
        view.ShowAnalysis(source);
        var ctx = new RecordingDrawingContext();

        view.PaintHistogram(ctx, new Rectangle(0, 0, 100, view.Height));

        var starts = ctx.Fills.Select(f => f.X).Distinct().Order().ToList();
        Assert.True(starts.Count > 1);
        Assert.All(ctx.Fills, f => Assert.True(f.W >= 1f));
        for (int i = 1; i < starts.Count; i++)
            Assert.True(starts[i] - starts[i - 1] >= 0.99f, $"bars start {starts[i - 1]} and {starts[i]}");
    }
}
