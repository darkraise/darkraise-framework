namespace Darkraise.Tests.Win32UI;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// D-13, the state half: data.md legend states — hovering an item raises its label to Foreground
/// and dims the OTHER series in the plot to 30% opacity; pressing fills the item's RadiusSm
/// bounds with the host-relative press step (Surface3 above the chart's own Surface1 plate).
/// The alignment/swatch-geometry halves of D-13 stay open.
/// </summary>
[Collection("ThemeManager")]
public class ChartLegendStateTests
{
    public ChartLegendStateTests() => ThemeManager.Initialize();

    private static Chart Arranged()
    {
        var chart = ChartRenderTests.GroupedBars();
        chart.IsVisualNode = true;
        chart.ArrangeOverride(new Rectangle(0, 0, 400, 220));
        return chart;
    }

    private static (int X, int Y) LegendCenter(Chart chart, int index)
    {
        var r = chart.LegendItemRectsForTests()[index];
        return ((int)(r.X + r.Width / 2), (int)(r.Y + r.Height / 2));
    }

    [Fact]
    public void LegendHover_LabelRisesToForeground_OthersStayMuted()
    {
        var chart = Arranged();
        var (x, y) = LegendCenter(chart, 0);
        chart.OnMouseMove(x, y);

        var ctx = ChartRenderTests.Render(chart);
        var t = ThemeManager.Current;

        Assert.Contains(ctx.Texts, l => l.Text == "one" && l.Color == t.Foreground);
        Assert.Contains(ctx.Texts, l => l.Text == "two" && l.Color == t.ForegroundMuted);
    }

    [Fact]
    public void LegendHover_DimsOtherSeries_To30Percent()
    {
        var chart = Arranged();
        var (x, y) = LegendCenter(chart, 0);
        chart.OnMouseMove(x, y);

        var ctx = ChartRenderTests.Render(chart);
        var palette = ThemeManager.Current.ChartColors;
        var bars = ctx.Rects.Where(r => r.Op == "FillRoundedRectTopBottom").ToList();

        var dimmed = palette[1].WithAlpha((byte)(palette[1].A * 0.3f));
        Assert.Equal(3, bars.Count(b => b.Color == palette[0])); // hovered series at full opacity
        Assert.Equal(3, bars.Count(b => b.Color == dimmed)); // the other series dims in the plot
    }

    [Fact]
    public void LegendPressed_FillsPressStep_OnItsBounds_AndClearsOnRelease()
    {
        var chart = Arranged();
        var (x, y) = LegendCenter(chart, 0);
        chart.OnMouseMove(x, y);
        chart.OnMouseDown(MouseButton.Left, x, y);

        var t = ThemeManager.Current;
        // The chart plates itself on Surface1, so the press step above a base host is Surface3.
        var pressed = ChartRenderTests.Render(chart);
        Assert.Contains(pressed.Rects, r => r.Op == "FillRoundedRect" && r.Color == t.Surface3);

        chart.OnMouseUp(MouseButton.Left, x, y);
        var released = ChartRenderTests.Render(chart);
        Assert.DoesNotContain(released.Rects, r => r.Op == "FillRoundedRect" && r.Color == t.Surface3);
    }
}
