namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Charting;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// D-5 (data.md Chart keyboard): Tab focuses the chart; Left/Right move the keyboard crosshair
/// through the SAME hover state the mouse drives; Home/End jump; Ctrl+Left/Right cycle legend
/// entries and Space toggles the current one; Esc clears. §10 full keyboard operability.
/// </summary>
[Collection("ThemeManager")]
public class ChartKeyboardTests
{
    public ChartKeyboardTests() => ThemeManager.Initialize();

    private const int VkEsc = 0x1B;
    private const int VkSpace = 0x20;
    private const int VkEnd = 0x23;
    private const int VkHome = 0x24;
    private const int VkLeft = 0x25;
    private const int VkRight = 0x27;

    private static Chart BarChart()
    {
        var chart = new Chart { Kind = Chart.ChartKind.Bar, Labels = ["Jan", "Feb", "Mar", "Apr"] };
        chart.AddSeries(new ChartSeries("Revenue", [1.0, 2.0, 3.0, 4.0]));
        chart.AddSeries(new ChartSeries("Cost", [4.0, 3.0, 2.0, 1.0]));
        return chart;
    }

    [Fact]
    public void Chart_IsFocusable_AndRingsOnKeyboardFocus()
    {
        var chart = BarChart();
        Assert.True(chart.Focusable);
        Assert.Null(chart.CurrentBoxStyle.FocusRing);
        chart.IsFocusVisible = true;
        Assert.NotNull(chart.CurrentBoxStyle.FocusRing);
    }

    [Fact]
    public void ArrowKeys_MoveTheKeyboardCrosshair_HomeEndJump()
    {
        var chart = BarChart();
        Assert.Equal(-1, chart.HoveredCategoryForTests);

        Assert.True(chart.OnKeyDown(VkRight, ctrl: false));
        Assert.Equal(0, chart.HoveredCategoryForTests); // enters at the first category

        chart.OnKeyDown(VkRight, ctrl: false);
        Assert.Equal(1, chart.HoveredCategoryForTests);
        chart.OnKeyDown(VkLeft, ctrl: false);
        Assert.Equal(0, chart.HoveredCategoryForTests);

        chart.OnKeyDown(VkEnd, ctrl: false);
        Assert.Equal(3, chart.HoveredCategoryForTests);
        chart.OnKeyDown(VkHome, ctrl: false);
        Assert.Equal(0, chart.HoveredCategoryForTests);
    }

    [Fact]
    public void CtrlArrows_CycleLegend_SpaceToggles_FloorOfOneHolds()
    {
        var chart = BarChart();
        Assert.Equal(-1, chart.HoveredLegendForTests);

        Assert.True(chart.OnKeyDown(VkRight, ctrl: true));
        Assert.Equal(0, chart.HoveredLegendForTests);
        chart.OnKeyDown(VkRight, ctrl: true);
        Assert.Equal(1, chart.HoveredLegendForTests);

        Assert.True(chart.OnKeyDown(VkSpace, ctrl: false));
        Assert.True(chart.IsHiddenForTests(1)); // Space hides the cursor's series

        chart.OnKeyDown(VkLeft, ctrl: true);
        Assert.Equal(0, chart.HoveredLegendForTests);
        chart.OnKeyDown(VkSpace, ctrl: false);
        Assert.False(chart.IsHiddenForTests(0)); // data.md: at least one entry stays visible

        chart.OnKeyDown(VkRight, ctrl: true);
        chart.OnKeyDown(VkSpace, ctrl: false);
        Assert.False(chart.IsHiddenForTests(1)); // Space re-shows a hidden entry
    }

    [Fact]
    public void Esc_ClearsTheCrosshair_ButBubblesWhenIdle()
    {
        var chart = BarChart();
        Assert.False(chart.OnKeyDown(VkEsc, ctrl: false)); // idle: Esc must bubble (overlay stack)

        chart.OnKeyDown(VkRight, ctrl: false);
        Assert.True(chart.OnKeyDown(VkEsc, ctrl: false));
        Assert.Equal(-1, chart.HoveredCategoryForTests);
    }

    [Fact]
    public void FocusLoss_ClearsTheKeyboardCrosshair()
    {
        // The keyboard crosshair drives the same state the mouse writes, but only mouse-leave
        // cleared it — Tab-away must not leave the band/tooltip painted on an unfocused chart.
        var chart = BarChart();
        chart.IsFocused = true;
        chart.OnKeyDown(VkRight, ctrl: false);
        chart.OnKeyDown(VkRight, ctrl: true); // legend cursor too
        Assert.Equal(0, chart.HoveredCategoryForTests);
        Assert.Equal(0, chart.HoveredLegendForTests);

        chart.IsFocused = false;
        chart.OnLostFocus(); // the router's focus-change path

        Assert.Equal(-1, chart.HoveredCategoryForTests);
        Assert.Equal(-1, chart.HoveredLegendForTests);
    }

    [Fact]
    public void Pie_ArrowsWalkVisibleSlices()
    {
        var chart = new Chart { Kind = Chart.ChartKind.Pie, Labels = ["A", "B", "C"] };
        chart.AddSeries(new ChartSeries("S", [1.0, 2.0, 3.0]));

        chart.OnKeyDown(VkRight, ctrl: false);
        Assert.Equal(0, chart.HoveredSliceForTests);
        chart.OnKeyDown(VkRight, ctrl: false);
        Assert.Equal(1, chart.HoveredSliceForTests);
        chart.OnKeyDown(VkEnd, ctrl: false);
        Assert.Equal(2, chart.HoveredSliceForTests);
    }
}
