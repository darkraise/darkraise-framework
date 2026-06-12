namespace Darkraise.Tests.Win32UI;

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
        var palette = ChartColors.Get(ThemeManager.Accent, ThemeManager.Theme);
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
        var palette = ChartColors.Get(ThemeManager.Accent, ThemeManager.Theme);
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
}
