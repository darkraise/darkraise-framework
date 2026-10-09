namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Charting;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class ChartRenderTests
{
    public ChartRenderTests() => ThemeManager.Initialize();

    internal static RecordingDrawingContext Render(Chart chart, int w = 400, int h = 220)
    {
        chart.IsVisualNode = true;
        chart.ArrangeOverride(new Rectangle(0, 0, w, h));
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(chart, ctx, w, h);
        return ctx;
    }

    internal static Chart GroupedBars()
    {
        var chart = new Chart
        {
            Kind = Chart.ChartKind.Bar,
            Labels = ["A", "B", "C"],
            Width = 400,
            Height = 220,
            Animate = false,
        };
        chart.AddSeries(new ChartSeries("one", [10, 20, 30]));
        chart.AddSeries(new ChartSeries("two", [5, 15, 25]));
        return chart;
    }

    [Fact]
    public void GroupedBars_PaintSixBars_WithPaletteColors()
    {
        var ctx = Render(GroupedBars());
        var palette = ThemeManager.Current.ChartColors;
        var bars = ctx.Rects.Where(r => r.Op == "FillRoundedRectTopBottom").ToList();
        Assert.Equal(6, bars.Count);
        Assert.Equal(3, bars.Count(b => b.Color == palette[0]));
        Assert.Equal(3, bars.Count(b => b.Color == palette[1]));
    }

    [Fact]
    public void BackCompat_SeriesProperty_RendersOneSeriesNoLegend()
    {
        var chart = new Chart
        {
            Kind = Chart.ChartKind.Bar,
            Labels = ["A", "B", "C"],
            Series = [10, 20, 30],
            Width = 400,
            Height = 220,
            Animate = false,
        };
        var ctx = Render(chart);
        var palette = ThemeManager.Current.ChartColors;
        var bars = ctx.Rects.Where(r => r.Op == "FillRoundedRectTopBottom").ToList();
        Assert.Equal(3, bars.Count);
        Assert.All(bars, b => Assert.Equal(palette[0], b.Color));
        // no legend swatches: the only FillRoundedRect is the control's own
        // full-size box background — anything narrower would be a swatch
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRoundedRect" && r.W < 50);
    }

    [Fact]
    public void StackedBars_SegmentsStack_HeightsAccumulate()
    {
        var chart = GroupedBars();
        chart.Stacked = true;
        var ctx = Render(chart);
        var bars = ctx.Rects.Where(r => r.Op == "FillRoundedRectTopBottom").ToList();
        Assert.Equal(6, bars.Count);
        // per category, the two segments share one X and butt against each other
        var byX = bars.GroupBy(b => MathF.Round(b.X)).ToList();
        Assert.Equal(3, byX.Count);
        foreach (var g in byX)
        {
            var seg = g.OrderBy(b => b.Y).ToList();
            Assert.Equal(2, seg.Count);
            Assert.Equal(seg[0].Y + seg[0].H, seg[1].Y, 1f); // upper segment ends where lower starts
        }
    }

    [Fact]
    public void HorizontalBars_RunLeftToRight()
    {
        var chart = GroupedBars();
        chart.Horizontal = true;
        var ctx = Render(chart);
        // horizontal bars round their value end via FillRoundedRectSides
        var bars = ctx.Rects.Where(r => r.Op == "FillRoundedRectSides").ToList();
        Assert.Equal(6, bars.Count);
        Assert.All(bars, b => Assert.True(b.W > 0 && b.H > 0));
        // wider than tall for the largest value's bar
        Assert.Contains(bars, b => b.W > b.H);
    }

    [Fact]
    public void Gridlines_DrawOnHalfPixel_OnePixelThick()
    {
        var ctx = Render(GroupedBars());
        var grid = ctx.Rects.Where(r => r.Op == "DrawLine" && r.H == 0 && r.Thickness == 1f).ToList();
        Assert.True(grid.Count >= 3); // one per tick (the bottom baseline also matches)
        Assert.All(grid, g => Assert.Equal(0.5f, g.Y - MathF.Floor(g.Y), 3));
    }

    [Fact]
    public void Axes_PaintOnePixelBaselines()
    {
        var ctx = Render(GroupedBars());
        // left baseline: vertical 1px line spanning the plot height
        Assert.Contains(ctx.Rects, r => r.Op == "DrawLine" && r.W == 0 && r.H > 100 && r.Thickness == 1f);
        // bottom baseline: horizontal 1px line spanning the plot width
        Assert.Contains(ctx.Rects, r => r.Op == "DrawLine" && r.H == 0 && r.W > 200 && r.Thickness == 1f);
    }

    [Fact]
    public void DegeneratePlotRect_PaintsLegendOnly_NoNegativeGeometry()
    {
        var chart = GroupedBars();
        chart.Width = 20; // narrower than the y-axis band
        chart.Height = 220;
        var ctx = Render(chart, 20, 220);
        Assert.All(ctx.Rects, r => Assert.True(r.W >= 0 && r.H >= 0));
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRoundedRectTopBottom");
    }

    [Fact]
    public void HiddenAxesAndGrid_PaintNoLinesOrLabels()
    {
        var chart = GroupedBars();
        chart.ShowAxes = false;
        chart.ShowGrid = false;
        chart.ShowLegend = false;
        var ctx = Render(chart);
        Assert.Equal(6, ctx.Rects.Count(r => r.Op == "FillRoundedRectTopBottom")); // bars still paint
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "DrawLine");
    }

    [Fact]
    public void LineChart_StrokesOnePathPerSeries()
    {
        var chart = GroupedBars();
        chart.Kind = Chart.ChartKind.Line;
        var ctx = Render(chart);
        Assert.Equal(2, ctx.Rects.Count(r => r.Op == "StrokePath" && r.Thickness == 2f));
    }

    [Fact]
    public void AreaChart_FillsAndStrokes()
    {
        var chart = GroupedBars();
        chart.Kind = Chart.ChartKind.Area;
        var ctx = Render(chart);
        Assert.Equal(2, ctx.Rects.Count(r => r.Op == "FillPath"));
        Assert.Equal(2, ctx.Rects.Count(r => r.Op == "StrokePath"));
    }

    [Fact]
    public void ShowPoints_PaintsMarkerPerValue()
    {
        var chart = GroupedBars();
        chart.Kind = Chart.ChartKind.Line;
        chart.ShowPoints = true;
        var ctx = Render(chart);
        // 2 series x 3 values = 6 markers (ring + fill each → at least 6 fills)
        Assert.True(ctx.Rects.Count(r => r.Op == "FillEllipse") >= 6);
    }

    [Fact]
    public void Scatter_PlotsRingedPointsOnNumericXAxis()
    {
        var chart = new Chart
        {
            Kind = Chart.ChartKind.Scatter,
            Width = 400,
            Height = 220,
            Animate = false,
            ShowLegend = false,
        };
        chart.AddSeries(new ChartSeries("pts", [(0.0, 0.0), (10.0, 100.0)]));
        var ctx = Render(chart);
        var dots = ctx.Rects.Where(r => r.Op == "FillEllipse").ToList();
        Assert.Equal(4, dots.Count); // 2 points x (Surface1 ring + series fill)
        var left = dots.OrderBy(d => d.X).First();
        var right = dots.OrderBy(d => d.X).Last();
        Assert.True(right.Y < left.Y); // larger Y value sits higher on screen
        // the numeric X scale draws vertical gridlines at X ticks (+ the left baseline)
        Assert.True(ctx.Rects.Count(r => r.Op == "DrawLine" && r.W == 0 && r.Thickness == 1f) >= 3);
    }

    [Fact]
    public void MixedChart_BarSeriesPlusLineOverride()
    {
        var chart = new Chart
        {
            Kind = Chart.ChartKind.Bar,
            Labels = ["A", "B", "C"],
            Width = 400,
            Height = 220,
            Animate = false,
        };
        chart.AddSeries(new ChartSeries("bars", [10, 20, 30]));
        chart.AddSeries(new ChartSeries("line", [5, 15, 25]) { Kind = Chart.ChartKind.Line });
        var ctx = Render(chart);
        Assert.Equal(3, ctx.Rects.Count(r => r.Op == "FillRoundedRectTopBottom"));
        Assert.Equal(1, ctx.Rects.Count(r => r.Op == "StrokePath" && r.Thickness == 2f));
    }

    [Fact]
    public void NoScheduler_EnterSnapsToFullGeometry()
    {
        var chart = new Chart
        {
            Kind = Chart.ChartKind.Bar,
            Labels = ["A", "B", "C"],
            Width = 400,
            Height = 220,
            // Animate stays default true: the first paint must hit the snap branch
        };
        chart.AddSeries(new ChartSeries("one", [10, 20, 30]));
        chart.AddSeries(new ChartSeries("two", [5, 15, 25]));
        var ctx = Render(chart);
        // no OwnerWindow/FrameScheduler → snapped; never latch _animating without a ticker
        Assert.False(chart.IsAnimatingForTests);
        var bars = ctx.Rects.Where(r => r.Op == "FillRoundedRectTopBottom").ToList();
        Assert.Equal(6, bars.Count);
        // tallest bar reaches its full height (value 30 of domain 0..30)
        Assert.Contains(bars, b => b.H > 100);
    }

    [Fact]
    public void EnterAnimation_ArmsAtFirstPaint_NotAtDataChange()
    {
        var chart = GroupedBars();
        chart.Animate = true;
        Assert.False(chart.HasAnimatedEnterForTests); // AddSeries alone must not consume the sweep
        Render(chart);
        Assert.True(chart.HasAnimatedEnterForTests); // first paint with data arms (and here, snaps)
    }

    [Fact]
    public void ShapeMismatchAfterEnter_RerunsEnterSweep()
    {
        var chart = GroupedBars();
        chart.Animate = true;
        Render(chart);
        Assert.True(chart.HasAnimatedEnterForTests);

        chart.AddSeries(new ChartSeries("three", [1, 2])); // different shape → no lerp possible
        Assert.False(chart.HasAnimatedEnterForTests); // enter sweep re-arms…
        Render(chart);
        Assert.True(chart.HasAnimatedEnterForTests); // …on the next paint
    }

    [Fact]
    public void UpdateLerp_MidTweenRendersBetweenOldAndNew()
    {
        static Chart Make(double[] values)
        {
            var c = new Chart
            {
                Kind = Chart.ChartKind.Bar,
                Labels = ["A", "B", "C"],
                Width = 400,
                Height = 220,
                Animate = false,
                ShowLegend = false,
                YMin = 0,
                YMax = 100, // pin the domain so only the values move
            };
            c.AddSeries(new ChartSeries("one", values));
            return c;
        }
        static float Tallest(RecordingDrawingContext ctx) =>
            ctx.Rects.Where(r => r.Op == "FillRoundedRectTopBottom").Max(r => r.H);

        float oldH = Tallest(Render(Make([10, 20, 30])));
        float newH = Tallest(Render(Make([20, 40, 60])));

        var mid = Make([20, 40, 60]);
        mid.BeginUpdateForTests(
            [
                [10.0, 20, 30],
            ],
            0.5f
        ); // eased(0.5) == 0.5 → lerped values [15, 30, 45]
        float midH = Tallest(Render(mid));
        Assert.True(midH > oldH && midH < newH); // strictly between — fails if the lerp source was overwritten
    }

    [Fact]
    public void TickSeam_AdvancesProgress_AndSettles()
    {
        var chart = GroupedBars();
        chart.BeginEnterForTests();
        Assert.True(chart.IsAnimatingForTests);
        chart.TickForTests(10_000f); // way past the duration
        Assert.False(chart.IsAnimatingForTests);
    }

    [Fact]
    public void UpdateLerp_NonFiniteEndpoints_RenderFiniteGeometry()
    {
        var chart = GroupedBars();
        chart.IsVisualNode = true;
        chart.ArrangeOverride(new Rectangle(0, 0, 400, 220));
        _ = Render(chart); // first paint arms + snaps (no scheduler)

        // Same-shape replacement where the OLD snapshot carries a NaN gap.
        chart.ClearSeries();
        chart.AddSeries(new ChartSeries("one", [10, double.NaN, 30]));
        chart.AddSeries(new ChartSeries("two", [5, 15, 25]));
        _ = Render(chart);
        chart.ClearSeries();
        chart.AddSeries(new ChartSeries("one", [12, 22, 32]));
        chart.AddSeries(new ChartSeries("two", [6, 16, 26]));
        chart.BeginEnterForTests(); // force an active tween
        chart.TickForTests(150f); // mid-tween

        var ctx = Render(chart);
        Assert.All(ctx.Rects, r => Assert.True(float.IsFinite(r.X) && float.IsFinite(r.Y) && float.IsFinite(r.W)));
    }

    [Fact]
    public void DefaultPadding_InsetsContentFromBoxEdges()
    {
        var chart = GroupedBars(); // 400x220, default padding
        Assert.Equal(new Darkraise.Win32UI.Layout.Padding(12), chart.Padding);

        var ctx = Render(chart);
        // Bars, gridlines, and the first legend swatch all sit inside the 12px
        // inset; only the surface background fills the full box. Guards against
        // the flush-to-edge regression and against the hit-test/paint content
        // areas drifting apart.
        Assert.All(ctx.Rects.Where(r => r.Op == "FillRoundedRectTopBottom"), b => Assert.True(b.X >= 12, $"bar X={b.X}"));
        Assert.All(ctx.Rects.Where(r => r.Op == "DrawLine"), l => Assert.True(l.X >= 12, $"line X={l.X}"));
        var swatch = ctx.Rects.First(r => r.Op == "FillRoundedRect" && r.W == 12 && r.H == 12);
        Assert.Equal(12, swatch.X);
    }

    [Fact]
    public void Crosshair_PaintsInFrontOfBars()
    {
        var chart = GroupedBars();
        chart.IsVisualNode = true;
        chart.ArrangeOverride(new Rectangle(0, 0, 400, 220));
        chart.OnMouseMove(200, 120); // hover a column

        var ctx = Render(chart);
        var indexed = ctx.Rects.Select((r, idx) => (r, idx)).ToList();
        int lastBar = indexed.Where(t => t.r.Op == "FillRoundedRectTopBottom").Max(t => t.idx);
        var cross = indexed.Single(t => t.r.Op == "DrawLine" && t.r.W == 0 && t.r.Color == ThemeManager.Current.ForegroundMuted);
        Assert.True(cross.idx > lastBar, "crosshair must paint after (in front of) the bars");
    }

    [Fact]
    public void HoverBand_PaintsFullColumnBehindBars()
    {
        var chart = GroupedBars();
        chart.IsVisualNode = true;
        chart.ArrangeOverride(new Rectangle(0, 0, 400, 220));
        chart.OnMouseMove(200, 120);

        var ctx = Render(chart);
        var indexed = ctx.Rects.Select((r, idx) => (r, idx)).ToList();
        var band = indexed.Single(t =>
            t.r.Op == "FillRectangle" && t.r.Color == ThemeManager.Current.ForegroundMuted.WithAlpha(28)
        );
        int firstBar = indexed.Where(t => t.r.Op == "FillRoundedRectTopBottom").Min(t => t.idx);
        Assert.True(band.idx < firstBar, "hover band must paint before (behind) the bars");
        Assert.True(band.r.H > 100, "band spans the full plot height");
    }

    private static Chart ScatterChart()
    {
        var chart = new Chart
        {
            Kind = Chart.ChartKind.Scatter,
            Width = 400,
            Height = 220,
            Animate = false,
            ShowLegend = false,
        };
        chart.AddSeries(new ChartSeries("pts", [(0.0, 0.0), (10.0, 100.0)]));
        chart.IsVisualNode = true;
        chart.ArrangeOverride(new Rectangle(0, 0, 400, 220));
        return chart;
    }

    [Fact]
    public void ScatterHover_EasesTowardTargetAndRetracts()
    {
        var chart = ScatterChart();

        chart.BeginScatterHoverForTests((0, 1));
        Assert.Equal(0f, chart.ScatterHoverForTests);
        chart.TickForTests(75f); // 75 / 150 = 0.5
        Assert.Equal(0.5f, chart.ScatterHoverForTests, 0.001f);
        chart.TickForTests(150f); // settles
        Assert.Equal(1f, chart.ScatterHoverForTests);

        chart.BeginScatterHoverForTests((-1, -1)); // pointer leaves
        chart.TickForTests(150f);
        Assert.Equal(0f, chart.ScatterHoverForTests);
    }

    [Fact]
    public void HoveredScatterDot_GrowsAndGetsHighlightBorder()
    {
        var chart = ScatterChart();

        var idle = Render(chart);
        Assert.DoesNotContain(idle.Rects, r => r.Op == "DrawEllipse"); // no border at rest
        Assert.DoesNotContain(idle.Rects, r => r.Op == "FillEllipse" && r.W == 12f); // no grown dot

        chart.BeginScatterHoverForTests((0, 1));
        chart.TickForTests(150f); // amount settles to 1

        var hov = Render(chart);
        Assert.Contains(hov.Rects, r => r.Op == "FillEllipse" && r.W == 12f); // hovered fill grew 6 -> 12
        Assert.Contains(hov.Rects, r => r.Op == "DrawEllipse" && r.Color == ThemeManager.Current.Foreground); // highlight border
    }

    // ── Reduced motion (Task 5.3, M-27): EnterDurationMs/UpdateDurationMs's read point (_durationMs)
    // clamps via MotionSettings ──

    [Fact]
    public void TickSeam_EnterMidFlight_SettlesOneTickAfterAnimationsAreDisabled()
    {
        var chart = GroupedBars();
        chart.BeginEnterForTests();
        chart.TickForTests(120f); // half of the 240ms EnterDurationMs
        Assert.True(chart.IsAnimatingForTests);

        using var scope = new MotionSettingsScope(false); // OS animations turned off mid-flight
        chart.TickForTests(1f); // _durationMs now reads 0 live — one more tick settles fully
        Assert.False(chart.IsAnimatingForTests);
    }
}
