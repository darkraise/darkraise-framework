namespace Darkraise.Win32UI.Tests;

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
        chart.TickForTests(75f); // 75 / 150 = 0.5
        Assert.Equal(0.5f, chart.SliceHoverForTests(1), 0.001f);
        chart.TickForTests(150f); // settles
        Assert.Equal(1f, chart.SliceHoverForTests(1));

        chart.BeginSliceHoverForTests(-1); // hover leaves
        chart.TickForTests(150f);
        Assert.Equal(0f, chart.SliceHoverForTests(1));
    }

    // Reduced motion (Task 5.3, M-27): HoverDurationMs's read point clamps via MotionSettings.
    [Fact]
    public void SliceHover_MidFlight_SettlesOneTickAfterAnimationsAreDisabled()
    {
        var chart = Pie();
        chart.IsVisualNode = true;
        chart.ArrangeOverride(new Rectangle(0, 0, 300, 220));

        chart.BeginSliceHoverForTests(1);
        chart.TickForTests(75f); // half of the 150ms HoverDurationMs
        Assert.True(chart.SliceHoverForTests(1) is > 0f and < 1f);

        using var scope = new MotionSettingsScope(false); // OS animations turned off mid-flight
        chart.TickForTests(1f); // HoverDurationMs now reads 0 live — one more tick settles fully
        Assert.Equal(1f, chart.SliceHoverForTests(1));
    }

    [Fact]
    public void SliceClick_RaisesSliceActivatedWithOriginalIndex()
    {
        var chart = Pie();
        chart.IsVisualNode = true;
        chart.ArrangeOverride(new Rectangle(0, 0, 300, 220));
        var activated = new List<int>();
        chart.SliceActivated += activated.Add;

        var plot = chart.PlotRectForTests();
        chart.OnMouseDown(MouseButton.Left, plot.X + plot.Width * 3 / 4, plot.Y + plot.Height / 2);
        chart.OnMouseDown(MouseButton.Right, plot.X + plot.Width * 3 / 4, plot.Y + plot.Height / 2);
        chart.OnMouseDown(MouseButton.Left, 1, 1);

        Assert.Equal([0], activated);
    }

    [Fact]
    public void Enter_OnKeyboardHoveredSlice_RaisesSliceActivated()
    {
        const int VkReturn = 0x0D;
        const int VkRight = 0x27;
        var chart = Pie();
        chart.IsVisualNode = true;
        chart.ArrangeOverride(new Rectangle(0, 0, 300, 220));
        var activated = new List<int>();
        chart.SliceActivated += activated.Add;

        Assert.False(chart.OnKeyDown(VkReturn, ctrl: false));
        chart.OnKeyDown(VkRight, ctrl: false);
        chart.OnKeyDown(VkRight, ctrl: false);
        Assert.True(chart.OnKeyDown(VkReturn, ctrl: false));

        Assert.Equal([1], activated);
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

    [Fact]
    public void Donut_ShowLegendValues_AppendsValueToLegendLabel()
    {
        var chart = Pie(Chart.ChartKind.Donut);
        chart.ShowLegend = true;
        chart.ShowLegendValues = true;
        var ctx = ChartRenderTests.Render(chart, 300, 220);
        Assert.Contains(ctx.Texts, t => t.Text.StartsWith('A') && t.Text.Contains("50"));
        Assert.DoesNotContain(ctx.Texts, t => t.Text == "A");
    }

    [Fact]
    public void Donut_WithoutShowLegendValues_LegendLabelIsPlain()
    {
        var chart = Pie(Chart.ChartKind.Donut);
        chart.ShowLegend = true;
        chart.ShowLegendValues = false;
        var ctx = ChartRenderTests.Render(chart, 300, 220);
        Assert.Contains(ctx.Texts, t => t.Text == "A");
        Assert.DoesNotContain(ctx.Texts, t => t.Text.Contains("50"));
    }

    [Fact]
    public void ShowLegendValues_WidensLegendItemRect()
    {
        var withValues = Pie(Chart.ChartKind.Donut);
        withValues.ShowLegend = true;
        withValues.ShowLegendValues = true;

        var withoutValues = Pie(Chart.ChartKind.Donut);
        withoutValues.ShowLegend = true;
        withoutValues.ShowLegendValues = false;

        Assert.True(withValues.LegendItemRectsForTests()[0].Width > withoutValues.LegendItemRectsForTests()[0].Width);
    }

    [Fact]
    public void Bars_ShowLegendValues_LeavesSeriesLegendPlain()
    {
        var chart = new Chart
        {
            Kind = Chart.ChartKind.Bar,
            Labels = ["A", "B", "C"],
            Width = 300,
            Height = 220,
            Animate = false,
            ShowLegendValues = true,
        };
        chart.AddSeries(new ChartSeries("one", [10, 20, 30]));
        chart.AddSeries(new ChartSeries("two", [5, 15, 25]));
        var ctx = ChartRenderTests.Render(chart, 300, 220);
        Assert.Contains(ctx.Texts, t => t.Text == "one");
    }

    [Fact]
    public void Donut_ShowCenterTotal_DrawsSumInHole()
    {
        var chart = Pie(Chart.ChartKind.Donut);
        chart.ShowCenterTotal = true;
        var ctx = ChartRenderTests.Render(chart, 300, 220);
        Assert.Contains(ctx.Texts, t => t.Text == "100");
    }

    [Fact]
    public void Donut_CenterTotal_IgnoresNonFiniteSlices()
    {
        var chart = Pie(Chart.ChartKind.Donut);
        chart.ClearSeries();
        chart.AddSeries(new ChartSeries("", [50, double.NaN, 30]));
        chart.ShowCenterTotal = true;
        var ctx = ChartRenderTests.Render(chart, 300, 220);
        Assert.Contains(ctx.Texts, t => t.Text == "80");
    }

    [Fact]
    public void Donut_CenterCaption_DrawnBelowTotal()
    {
        var chart = Pie(Chart.ChartKind.Donut);
        chart.ShowCenterTotal = true;
        chart.CenterCaption = "Total";
        var ctx = ChartRenderTests.Render(chart, 300, 220);
        var total = Assert.Single(ctx.Texts, t => t.Text == "100");
        var caption = Assert.Single(ctx.Texts, t => t.Text == "Total");
        Assert.True(caption.Y > total.Y);
    }

    [Fact]
    public void Pie_ShowCenterTotal_DrawsNothing()
    {
        var chart = Pie(Chart.ChartKind.Pie);
        chart.ShowCenterTotal = true;
        var ctx = ChartRenderTests.Render(chart, 300, 220);
        Assert.DoesNotContain(ctx.Texts, t => t.Text == "100");
    }

    [Fact]
    public void Donut_CenterTotal_ExcludesHiddenSlice()
    {
        var chart = Pie(Chart.ChartKind.Donut);
        chart.ShowLegend = true;
        chart.ShowCenterTotal = true;
        // Hide slice "C" (value 20) via its legend entry: the total must drop to 80.
        var item = chart.LegendItemRectsForTests()[2];
        chart.OnMouseDown(MouseButton.Left, item.X + 2, item.Y + 2);
        var ctx = ChartRenderTests.Render(chart, 300, 220);
        Assert.Contains(ctx.Texts, t => t.Text == "80");
        Assert.DoesNotContain(ctx.Texts, t => t.Text == "100");
    }

    [Fact]
    public void Donut_CenterTotal_UnaffectedByHover()
    {
        var chart = Pie(Chart.ChartKind.Donut);
        chart.ShowCenterTotal = true;
        ChartRenderTests.Render(chart, 300, 220); // arrange + first paint
        var plot = chart.PlotRectForTests();
        chart.OnMouseMove(plot.X + plot.Width * 3 / 4, plot.Y + plot.Height / 2);
        Assert.True(chart.HoveredSliceForTests >= 0, "a slice must be hovered for this to prove independence");
        var ctx = ChartRenderTests.Render(chart, 300, 220);
        Assert.Contains(ctx.Texts, t => t.Text == "100"); // still the full total, not the hovered slice
    }
}
