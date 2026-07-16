namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls.Charting;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

// ChartLayoutEngine's legend metrics read ThemeManager.Current live, so this class must
// serialize with the theme-mutating collections or the token values shift mid-test.
[Collection("ThemeManager")]
public class ChartLayoutTests
{
    public ChartLayoutTests()
    {
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
    }

    private static float Measure(string s) => s.Length * 7f; // deterministic fake measure

    private static (string Name, int Index)[] Entries(params string[] names) => [.. names.Select((n, i) => (n, i))];

    [Fact]
    public void NoLegendNoAxes_PlotFillsContent()
    {
        var l = ChartLayoutEngine.Compute(new Rectangle(0, 0, 400, 200), [], false, false, 0f, 14f, Measure);
        Assert.Equal(new Rectangle(0, 0, 400, 200), l.PlotRect);
        Assert.Empty(l.LegendItems);
    }

    [Fact]
    public void Axes_CarveYBandFromLabelWidth_AndXBand()
    {
        var l = ChartLayoutEngine.Compute(new Rectangle(0, 0, 400, 200), [], false, true, 28f, 14f, Measure);
        Assert.Equal(28 + 8, l.PlotRect.X); // y band = label width + 8
        Assert.Equal(400 - 36, l.PlotRect.Width);
        Assert.Equal(200 - 20, l.PlotRect.Height); // x band = line height + 6
    }

    [Fact]
    public void Legend_LaysOutItemsWithSwatches_AndWraps()
    {
        // item width = 12 swatch + 6 gap + nameW; spacing 16
        var l = ChartLayoutEngine.Compute(
            new Rectangle(0, 0, 200, 200),
            Entries("aaaa", "bbbb", "cccc"),
            true,
            false,
            0f,
            14f,
            Measure
        );
        Assert.Equal(3, l.LegendItems.Length);
        // each item = 12+6+28 = 46; three fit in 200 - (46*3 + 16*2 = 170) → one row
        Assert.All(l.LegendItems, i => Assert.Equal(0, i.Rect.Y));
        Assert.True(l.PlotRect.Y >= 20 + 8); // one row + gap

        var wrapped = ChartLayoutEngine.Compute(
            new Rectangle(0, 0, 100, 200),
            Entries("aaaa", "bbbb", "cccc"),
            true,
            false,
            0f,
            14f,
            Measure
        );
        Assert.True(wrapped.LegendItems[2].Rect.Y > wrapped.LegendItems[0].Rect.Y); // wrapped to a later row
        Assert.True(wrapped.PlotRect.Y > l.PlotRect.Y);
    }

    [Fact]
    public void LegendItemRects_AreHitTestable()
    {
        var l = ChartLayoutEngine.Compute(new Rectangle(0, 0, 400, 200), Entries("one"), true, false, 0f, 14f, Measure);
        var r = l.LegendItems[0].Rect;
        Assert.True(r.Width >= 12 + ChartLayoutEngine.SwatchGap + 21);
        Assert.Equal(20, r.Height);
    }

    [Fact]
    public void LegendItems_PreserveSuppliedIndices()
    {
        // unnamed/named series mixes pass non-contiguous indices — they must
        // survive into LegendItem.Index so toggles hit the right series
        var l = ChartLayoutEngine.Compute(new Rectangle(0, 0, 400, 200), [("a", 0), ("c", 2)], true, false, 0f, 14f, Measure);
        Assert.Equal(0, l.LegendItems[0].Index);
        Assert.Equal(2, l.LegendItems[1].Index);
    }

    [Fact]
    public void Legend_OversizedItem_ClampsToContentWidth()
    {
        var l = ChartLayoutEngine.Compute(
            new Rectangle(0, 0, 80, 200),
            Entries("averyveryverylongseriesname"), // measures 27*7=189 > 80
            true,
            false,
            0f,
            14f,
            Measure
        );
        var r = l.LegendItems[0].Rect;
        Assert.True(r.X + r.Width <= 80);
    }
}
