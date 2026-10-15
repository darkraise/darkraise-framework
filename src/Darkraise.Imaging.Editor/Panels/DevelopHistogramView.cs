using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Controls;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

namespace Darkraise.Imaging.Editor.Panels;

using Color = Darkraise.Win32UI.Graphics.Color;

/// <summary>
/// The Develop panel's histogram (spec §6.5): the view's RGB histogram from the canvas's frame analysis
/// (§6.1), a clipping triangle at each top corner that lights when the view clips at that end, with the
/// clipped share beside it, and an info row (size and bit depth). Display only; the triangles become
/// overlay switches with the clipping display (§7.4).
/// </summary>
internal sealed class DevelopHistogramView : Control
{
    private static readonly ValueFormat Share = new("%", 1, Scale: 100);

    private readonly int[] _red = new int[FrameAnalysisResult.BinCount];
    private readonly int[] _green = new int[FrameAnalysisResult.BinCount];
    private readonly int[] _blue = new int[FrameAnalysisResult.BinCount];
    private readonly int[] _luma = new int[FrameAnalysisResult.BinCount];
    private readonly int[][] _merged =
    [
        new int[FrameAnalysisResult.BinCount],
        new int[FrameAnalysisResult.BinCount],
        new int[FrameAnalysisResult.BinCount],
        new int[FrameAnalysisResult.BinCount],
    ];
    private bool _hasAnalysis;
    private ClippingStats? _clipping;
    private string _info = "";

    public DevelopHistogramView() => Height = EditorMetrics.DevelopHistogramH + EditorMetrics.StatusHeight;

    /// <summary>
    /// Shows <paramref name="analysis"/>, or nothing for null. The bins are copied: the pump reuses its results,
    /// so a reference kept past the next one would change under the paint.
    /// </summary>
    public void ShowAnalysis(FrameAnalysisResult? analysis)
    {
        _hasAnalysis = analysis is { PixelCount: > 0 };
        if (analysis is not null && _hasAnalysis)
        {
            analysis.R.CopyTo(_red, 0);
            analysis.G.CopyTo(_green, 0);
            analysis.B.CopyTo(_blue, 0);
            analysis.Luma.CopyTo(_luma, 0);
            _clipping = ClippingStats.From(_red, _green, _blue, analysis.PixelCount, ClippingLimits.Default);
        }
        else
        {
            _clipping = null;
        }
        Invalidate();
    }

    /// <summary>The info row: the picture's size and bit depth.</summary>
    public string Info
    {
        get => _info;
        set
        {
            if (_info == value)
                return;
            _info = value;
            Invalidate();
        }
    }

    internal bool ShadowsClipped => ShadowShare > 0;

    internal bool HighlightsClipped => HighlightShare > 0;

    internal string? ShadowPercentText => ShadowsClipped ? Share.Format(ShadowShare) : null;

    internal string? HighlightPercentText => HighlightsClipped ? Share.Format(HighlightShare) : null;

    // The worst channel, since one clipped channel is already lost detail.
    private double ShadowShare => _clipping is { } c ? Math.Max(c.ShadowR, Math.Max(c.ShadowG, c.ShadowB)) : 0;

    private double HighlightShare => _clipping is { } c ? Math.Max(c.HighlightR, Math.Max(c.HighlightG, c.HighlightB)) : 0;

    // The framework declares OnPaintContent protected internal, which an override may only narrow to
    // protected across an assembly boundary (CS0507), so it forwards to an internal twin a test can drive.
    protected override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea) => PaintHistogram(ctx, contentArea);

    internal void PaintHistogram(IDrawingContext ctx, Rectangle area)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var tokens = Tokens;
        int plotH = EditorMetrics.DevelopHistogramH;
        int inset = tokens.SpacingXs;
        int side = EditorMetrics.ClipTriangle;
        ctx.FillRoundedRect(area.X, area.Y, area.Width, plotH, tokens.RadiusSm, tokens.SurfaceSunken);
        if (_hasAnalysis)
            PaintBins(ctx, new Rectangle(area.X, area.Y, area.Width, plotH));

        float left = area.X + inset,
            right = area.X + area.Width - inset,
            top = area.Y + inset;
        PaintTriangle(ctx, left, top, side, side, ShadowsClipped);
        PaintTriangle(ctx, right, top, -side, side, HighlightsClipped);
        float labelW = area.Width / 3f;
        if (ShadowPercentText is { } shadows)
            ThemeRenderer.DrawText(
                ctx,
                shadows,
                tokens.Foreground,
                left + side + inset,
                top,
                labelW,
                side,
                tokens.FontSizeSm,
                tokens.FontWeightNormal,
                hAlign: 0,
                vAlign: 1
            );
        if (HighlightPercentText is { } highlights)
            ThemeRenderer.DrawText(
                ctx,
                highlights,
                tokens.Foreground,
                right - side - inset - labelW,
                top,
                labelW,
                side,
                tokens.FontSizeSm,
                tokens.FontWeightNormal,
                hAlign: 2,
                vAlign: 1
            );

        ThemeRenderer.DrawText(
            ctx,
            _info,
            tokens.ForegroundMuted,
            area.X,
            area.Y + plotH,
            area.Width,
            EditorMetrics.StatusHeight,
            tokens.FontSizeSm,
            tokens.FontWeightNormal,
            hAlign: 0,
            vAlign: 1
        );
    }

    // Under 256 px wide a bin would be narrower than a pixel and the semi-transparent fills would compound, so
    // neighbouring bins are summed until each drawn bar is at least a pixel wide.
    private void PaintBins(IDrawingContext ctx, Rectangle plot)
    {
        int count = Math.Clamp(plot.Width, 1, FrameAnalysisResult.BinCount);
        if (count == FrameAnalysisResult.BinCount)
        {
            HistogramPainter.PaintRgb(ctx, plot, _red, _green, _blue, _luma, preview: false);
            return;
        }
        HistogramPainter.MergeBins(_red, _merged[0], count);
        HistogramPainter.MergeBins(_green, _merged[1], count);
        HistogramPainter.MergeBins(_blue, _merged[2], count);
        HistogramPainter.MergeBins(_luma, _merged[3], count);
        HistogramPainter.PaintRgb(
            ctx,
            plot,
            _merged[0].AsSpan(0, count),
            _merged[1].AsSpan(0, count),
            _merged[2].AsSpan(0, count),
            _merged[3].AsSpan(0, count),
            preview: false
        );
    }

    /// <summary>A right triangle in a corner: its right angle at (<paramref name="x"/>, <paramref name="y"/>),
    /// its legs running <paramref name="dx"/> across and <paramref name="dy"/> down.</summary>
    private static void PaintTriangle(IDrawingContext ctx, float x, float y, float dx, float dy, bool lit)
    {
        var tokens = Tokens;
        Color color = lit ? tokens.Foreground : tokens.ForegroundSubtle;
        using var path = ctx.CreatePath();
        path.MoveTo(x, y);
        path.LineTo(x + dx, y);
        path.LineTo(x, y + dy);
        path.CloseFigure();
        ctx.FillPath(path, color);
    }
}
