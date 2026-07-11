namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Charting;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class ChartInteractionTests
{
    public ChartInteractionTests() => ThemeManager.Initialize();

    private static Chart TwoSeriesBars()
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
        chart.IsVisualNode = true;
        chart.ArrangeOverride(new Rectangle(0, 0, 400, 220));
        return chart;
    }

    private static Chart ThreeSlicePie()
    {
        var chart = new Chart
        {
            Kind = Chart.ChartKind.Pie,
            Labels = ["A", "B", "C"],
            Width = 300,
            Height = 220,
            Animate = false,
        };
        chart.AddSeries(new ChartSeries("", [50, 30, 20]));
        chart.IsVisualNode = true;
        chart.ArrangeOverride(new Rectangle(0, 0, 300, 220));
        return chart;
    }

    [Fact]
    public void LegendClick_TogglesSeries_RecomputesTicks_LastOneIsNoOp()
    {
        var chart = TwoSeriesBars();
        var palette = ThemeManager.Current.ChartColors;
        var before = new RecordingDrawingContext();
        VisualTreeRenderer.Render(chart, before, 400, 220);
        float tallestTwoBefore = before
            .Rects.Where(r => r.Op == "FillRoundedRectTopBottom" && r.Color == palette[1])
            .Max(r => r.H);

        var item = chart.LegendItemRectsForTests()[0];
        chart.OnMouseDown(MouseButton.Left, item.X + 2, item.Y + 2);

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(chart, ctx, 400, 220);
        var bars = ctx.Rects.Where(r => r.Op == "FillRoundedRectTopBottom").ToList();
        Assert.Equal(3, bars.Count); // only series "two"
        // ticks recomputed without the hidden series (0..30 → 0..25): series
        // "two"'s tallest bar (value 25) now spans the full plot height
        Assert.True(bars.Max(r => r.H) > tallestTwoBefore);

        // toggling the last visible entry is a no-op
        var item2 = chart.LegendItemRectsForTests()[1];
        chart.OnMouseDown(MouseButton.Left, item2.X + 2, item2.Y + 2);
        var ctx2 = new RecordingDrawingContext();
        VisualTreeRenderer.Render(chart, ctx2, 400, 220);
        Assert.Equal(3, ctx2.Rects.Count(r => r.Op == "FillRoundedRectTopBottom"));
    }

    [Fact]
    public void LegendHover_HandCursor_PlotHoverArrow()
    {
        var chart = TwoSeriesBars();
        var item = chart.LegendItemRectsForTests()[0];
        chart.OnMouseMove(item.X + 2, item.Y + 2);
        Assert.Equal(CursorType.Hand, chart.Cursor);

        chart.OnMouseMove(200, 120); // plot body
        Assert.Equal(CursorType.Arrow, chart.Cursor);
    }

    [Fact]
    public void PlotHover_PaintsCrosshairAndTooltip_LeaveClears()
    {
        var chart = TwoSeriesBars();
        chart.OnMouseMove(200, 120);

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(chart, ctx, 400, 220);
        // crosshair = vertical 1px line at the hovered band center; X > 100
        // separates it from the y-axis baseline at the plot's left edge. The
        // ForegroundMuted color (not Border) keeps it visible against the grid.
        Assert.Contains(
            ctx.Rects,
            r => r.Op == "DrawLine" && r.W == 0 && r.H > 100 && r.X > 100 && r.Color == ThemeManager.Current.ForegroundMuted
        );
        // tooltip = SurfaceOverlay body + 1px Border, painted via FillRoundedRectWithBorder
        // (data.md:208's tooltip row) plus a Raise2 shadow — matches the chart's own background
        // (SurfaceRaised) no longer, so the fill is directly assertable.
        Assert.Contains(
            ctx.Rects,
            r =>
                r.Op == "FillRoundedRectWithBorder"
                && r.Thickness == 1f
                && r.Color == ThemeManager.Current.SurfaceOverlay
                && r.BorderColor == ThemeManager.Current.Border
        );
        Assert.Contains(ctx.Shadows, s => s.Shadow == ThemeManager.Current.Raise2.Span[0]);

        chart.OnMouseLeave();
        var ctx2 = new RecordingDrawingContext();
        VisualTreeRenderer.Render(chart, ctx2, 400, 220);
        Assert.DoesNotContain(ctx2.Rects, r => r.Op == "DrawLine" && r.W == 0 && r.H > 100 && r.X > 100);
        Assert.DoesNotContain(ctx2.Rects, r => r.Op == "FillRoundedRectWithBorder");
    }

    [Fact]
    public void HorizontalHover_CrosshairFollowsRow_TooltipAnchorsBesideIt()
    {
        var chart = TwoSeriesBars();
        chart.Horizontal = true;
        chart.OnMouseMove(200, 120);

        var plot = chart.PlotRectForTests();
        float slot = plot.Height / 3f;
        int band = (int)((120 - plot.Y) / slot);
        float center = plot.Y + band * slot + slot / 2f;

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(chart, ctx, 400, 220);
        // crosshair = horizontal 1px ForegroundMuted line at the hovered ROW's center
        Assert.Contains(
            ctx.Rects,
            r =>
                r.Op == "DrawLine"
                && r.H == 0
                && r.W > 100
                && MathF.Abs(r.Y - (MathF.Floor(center) + 0.5f)) <= 1f
                && r.Color == ThemeManager.Current.ForegroundMuted
        );
        // tooltip sits beside the row: its vertical span contains the band center
        var tip = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRectWithBorder" && r.Thickness == 1f);
        Assert.True(tip.Y <= center && center <= tip.Y + tip.H + 1f);
    }

    [Fact]
    public void PieLegendToggle_HidesSlice_KeepsLegendAndOtherSlices()
    {
        var chart = ThreeSlicePie();
        var item = chart.LegendItemRectsForTests()[0];
        chart.OnMouseDown(MouseButton.Left, item.X + 2, item.Y + 2);

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(chart, ctx, 300, 220);
        Assert.Equal(2, ctx.Rects.Count(r => r.Op == "FillPath")); // two slices still paint
        Assert.Equal(3, chart.LegendItemRectsForTests().Length); // legend stays clickable (entry 0 muted)
    }

    [Fact]
    public void PieHiddenSlice_HoverResolvesOriginalSliceIndex()
    {
        var chart = ThreeSlicePie();
        var item = chart.LegendItemRectsForTests()[0];
        chart.OnMouseDown(MouseButton.Left, item.X + 2, item.Y + 2); // hide slice 0 ("A")

        // remaining slices re-span the circle: B (30) sweeps rel 0°-216°,
        // C (20) rel 216°-360°. Probe rel 300° (= absolute 210°) halfway out.
        var plot = chart.PlotRectForTests();
        float cx = plot.X + plot.Width / 2f;
        float cy = plot.Y + plot.Height / 2f;
        float r = Math.Min(plot.Width, plot.Height) / 2f - 4f;
        float rad = 210f * MathF.PI / 180f;
        chart.OnMouseMove((int)(cx + r * 0.5f * MathF.Cos(rad)), (int)(cy + r * 0.5f * MathF.Sin(rad)));
        Assert.Equal(2, chart.HoveredSliceForTests); // ORIGINAL index of "C"
    }
}
