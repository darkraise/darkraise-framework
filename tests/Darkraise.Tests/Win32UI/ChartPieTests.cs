namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Charting;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class ChartPieTests
{
    public ChartPieTests() => ThemeManager.Initialize();

    private static Chart Pie(Chart.ChartKind kind = Chart.ChartKind.Pie)
    {
        var chart = new Chart
        {
            Kind = kind,
            Labels = ["A", "B", "C"],
            Width = 300,
            Height = 220,
            Animate = false,
            ShowLegend = false,
        };
        chart.AddSeries(new ChartSeries("", [50, 30, 20]));
        return chart;
    }

    [Fact]
    public void Pie_FillsAndSeparatesSlices()
    {
        var ctx = ChartRenderTests.Render(Pie(), 300, 220);
        Assert.Equal(3, ctx.Rects.Count(r => r.Op == "FillPath"));
        // 2px Surface1 separator stroke along every slice outline
        Assert.Equal(3, ctx.Rects.Count(r => r.Op == "StrokePath" && r.Thickness == 2f));
    }

    [Fact]
    public void SingleSlicePie_StillPaintsTheFullCircle()
    {
        var chart = Pie();
        chart.ClearSeries();
        chart.Labels = ["only"];
        chart.AddSeries(new ChartSeries("", [42]));
        var ctx = ChartRenderTests.Render(chart, 300, 220);
        Assert.Equal(1, ctx.Rects.Count(r => r.Op == "FillPath"));
    }

    [Fact]
    public void SliceHitTest_FindsSliceByAngle_AndRespectsDonutHole()
    {
        var plot = new Rectangle(0, 0, 200, 200); // center (100,100), r=96
        (int Index, double Value)[] slices = [(0, 50), (1, 25), (2, 25)];
        // 12 o'clock start, clockwise: slice 0 covers rel 0°-180° (the right half)
        Assert.Equal(0, PieChartRenderer.HitTestSlice(plot, 0f, slices, 150, 100)); // 3 o'clock, rel 90°
        Assert.Equal(2, PieChartRenderer.HitTestSlice(plot, 0f, slices, 60, 80)); // upper-left, rel ≈297° → slice 2
        Assert.Equal(-1, PieChartRenderer.HitTestSlice(plot, 0f, slices, 100, 2)); // distance 98 > radius 96
        Assert.Equal(-1, PieChartRenderer.HitTestSlice(plot, 0f, slices, 2, 2)); // corner outside the circle
        Assert.Equal(-1, PieChartRenderer.HitTestSlice(plot, 0.6f, slices, 100, 100)); // donut hole
    }

    [Fact]
    public void Pie_SkipsNonFiniteSlices()
    {
        var chart = Pie();
        chart.ClearSeries();
        chart.AddSeries(new ChartSeries("", [50, double.NaN, 30]));
        var ctx = ChartRenderTests.Render(chart, 300, 220);
        var fills = ctx.Rects.Where(r => r.Op == "FillPath").ToList();
        Assert.Equal(2, fills.Count); // NaN slice renders nothing
        Assert.All(fills, f => Assert.True(float.IsFinite(f.X) && float.IsFinite(f.W)));
    }

    [Fact]
    public void PieTooltip_PercentageIgnoresNonFiniteSlices()
    {
        var chart = Pie();
        chart.ClearSeries();
        chart.AddSeries(new ChartSeries("", [50, double.NaN, 50]));
        chart.IsVisualNode = true;
        chart.ArrangeOverride(new Darkraise.Win32UI.Layout.Rectangle(0, 0, 300, 220));
        chart.OnMouseMove(220, 110); // right side of the pie — first slice
        var ctx = new RecordingDrawingContext();
        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(chart, ctx, 300, 220);
        // The tooltip renders; a NaN peer slice must not poison the percentage
        // (unobservable text via the fake, but the paint path must not produce
        // non-finite geometry).
        Assert.All(ctx.Rects, r => Assert.True(float.IsFinite(r.X) && float.IsFinite(r.Y)));
    }

    [Fact]
    public void SliceHover_EasesTowardTargetAndRetracts()
    {
        var chart = Pie();
        chart.IsVisualNode = true;
        chart.ArrangeOverride(new Rectangle(0, 0, 300, 220));

        chart.BeginSliceHoverForTests(1);
        Assert.Equal(0f, chart.SliceHoverForTests(1));
        chart.TickForTests(70f); // 70 / 140 = 0.5
        Assert.Equal(0.5f, chart.SliceHoverForTests(1), 0.001f);
        chart.TickForTests(140f); // settles
        Assert.Equal(1f, chart.SliceHoverForTests(1));

        chart.BeginSliceHoverForTests(-1); // hover leaves
        chart.TickForTests(140f);
        Assert.Equal(0f, chart.SliceHoverForTests(1));
    }

    [Fact]
    public void HoveredSlice_GetsFadingHighlightBorder()
    {
        var chart = Pie();
        chart.IsVisualNode = true;
        chart.ArrangeOverride(new Rectangle(0, 0, 300, 220));

        var idle = ChartRenderTests.Render(chart, 300, 220);
        Assert.DoesNotContain(idle.Rects, r => r.Op == "StrokePath" && r.Color == ThemeManager.Current.Foreground);

        var plot = chart.PlotRectForTests();
        // Slice 0 (value 50) spans the right half; probe right of center, headless
        // OnMouseMove snaps the hover amount to 1.
        chart.OnMouseMove(plot.X + plot.Width * 3 / 4, plot.Y + plot.Height / 2);
        var hov = ChartRenderTests.Render(chart, 300, 220);
        Assert.Contains(hov.Rects, r => r.Op == "StrokePath" && r.Color == ThemeManager.Current.Foreground);
    }
}
