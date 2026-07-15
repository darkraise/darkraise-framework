namespace Darkraise.Tests.Win32UI;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Charting;
using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// D-12 Busy half (Task 8.3 Wave 1c): data.md DataGrid Busy row — "header stays; body swaps to
/// skeleton rows (per-column bars at Surface2, pulse), footprint preserved" — and Chart Busy row —
/// "Skeleton: gridlines plus Surface2 pulse blocks where the plot would be; legend hidden".
/// TreeView's Busy row (lazy-load chevron spinner) already ships via TreeNode.IsLoading.
/// </summary>
[Collection("ThemeManager")]
public class DataGridChartBusyTests
{
    private const int VkDown = 0x28;
    private const int VkRight = 0x27;

    public DataGridChartBusyTests() => ThemeManager.Initialize();

    private static bool SameRgb(Color a, Color b) => a.R == b.R && a.G == b.G && a.B == b.B;

    private sealed record Row(string Name, string Role);

    private static DataGrid MakeGrid(int rows = 5)
    {
        var grid = new DataGrid { Width = 300, Height = 400 };
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Name",
                Flex = 1,
                ValueGetter = o => ((Row)o!).Name,
            }
        );
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Role",
                Flex = 1,
                ValueGetter = o => ((Row)o!).Role,
            }
        );
        grid.ItemsSource = Enumerable.Range(0, rows).Select(i => new Row($"N{i}", $"R{i}")).ToList();
        return grid;
    }

    private static RecordingDrawingContext PaintGrid(DataGrid grid)
    {
        var ctx = new RecordingDrawingContext();
        grid.PaintContentForTest(ctx, new Rectangle(0, 0, 300, 400));
        return ctx;
    }

    [Fact]
    public void DataGrid_IsBusy_HeaderStays_BodySwapsToSkeletonBars()
    {
        var t = ThemeManager.Current;
        var grid = MakeGrid();
        grid.IsBusy = true;

        var ctx = PaintGrid(grid);

        Assert.Contains(ctx.Texts, tx => tx.Text == "Name"); // the header band still renders while busy …
        Assert.DoesNotContain(ctx.Texts, tx => tx.Text == "N0"); // … cell values are gone
        // Per-column Surface2 bars: at least one bar per column across several rows.
        var bars = ctx.Rects.Where(r => r.Op == "FillRoundedRect" && SameRgb(r.Color, t.Surface2)).ToList();
        Assert.True(bars.Count >= 4);
    }

    [Fact]
    public void DataGrid_IsBusy_InputIgnored_FootprintPreserved()
    {
        var grid = MakeGrid();
        grid.SelectedIndex = 0;
        grid.IsBusy = true;

        Assert.False(grid.OnKeyDown(VkDown));
        Assert.Equal(0, grid.SelectedIndex);

        grid.RouteLeftClickForTest(150, 200); // a body click lands on skeleton, not a row
        Assert.Equal(0, grid.SelectedIndex);

        Assert.False(((IScrollable)grid).HandleScroll(-120, horizontal: false));
        Assert.Equal(400, grid.Height); // footprint preserved
    }

    [Fact]
    public void DataGrid_ClearingBusy_RestoresRows()
    {
        var grid = MakeGrid();
        grid.IsBusy = true;
        grid.IsBusy = false;

        Assert.Contains(PaintGrid(grid).Texts, tx => tx.Text == "N0");
    }

    // ── Chart ──

    private static Chart BarChart()
    {
        var chart = new Chart
        {
            Kind = Chart.ChartKind.Bar,
            Labels = ["Jan", "Feb", "Mar"],
            Width = 400,
            Height = 300,
        };
        chart.AddSeries(new ChartSeries("Revenue", [1.0, 2.0, 3.0]));
        return chart;
    }

    private static RecordingDrawingContext PaintChart(Chart chart)
    {
        var ctx = new RecordingDrawingContext();
        chart.OnPaintContent(ctx, new Rectangle(0, 0, 400, 300));
        return ctx;
    }

    [Fact]
    public void Chart_IsBusy_PaintsGridlinesAndPulseBlocks_HidesLegend()
    {
        var t = ThemeManager.Current;
        var chart = BarChart();
        chart.IsBusy = true;

        var ctx = PaintChart(chart);

        Assert.DoesNotContain(ctx.Texts, tx => tx.Text == "Revenue"); // legend hidden
        Assert.DoesNotContain(ctx.Texts, tx => tx.Text == "Jan"); // no axis labels either — skeleton only
        Assert.Contains(ctx.Rects, r => r.Op == "DrawLine" && SameRgb(r.Color, t.BorderSubtle)); // gridlines
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && SameRgb(r.Color, t.Surface2)); // pulse blocks
    }

    [Fact]
    public void Chart_IsBusy_SuppressesTheHoverForeground()
    {
        var chart = BarChart();
        chart.OnKeyDown(VkRight, ctrl: false); // arm the keyboard crosshair state
        chart.IsBusy = true;

        var ctx = new RecordingDrawingContext();
        chart.OnPaintForeground(ctx, new Rectangle(0, 0, 400, 300));

        Assert.Empty(ctx.Rects); // no crosshair band / tooltip over the skeleton
        Assert.Empty(ctx.Texts);
    }

    [Fact]
    public void Chart_ClearingBusy_RestoresThePlot()
    {
        var chart = BarChart();
        chart.IsBusy = true;
        chart.IsBusy = false;

        Assert.Contains(PaintChart(chart).Texts, tx => tx.Text == "Jan");
    }
}
