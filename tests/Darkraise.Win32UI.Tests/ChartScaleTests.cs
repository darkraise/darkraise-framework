namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls.Charting;

public class ChartScaleTests
{
    [Theory]
    [InlineData(0, 100, 20, 0, 100)] // rawStep 25, norm 2.5 → step 20, 6 ticks
    [InlineData(0, 7, 2, 0, 8)] // rawStep 1.75 → step 2; max rounds up to a step multiple
    [InlineData(-40, 60, 20, -40, 60)] // negative domain, rawStep 25 → step 20, 6 ticks
    [InlineData(3, 3, 0.5, 2, 4)] // degenerate min==max → ±1, rawStep 0.5 (norm 5) → step 0.5
    public void NiceTicks_ProducesNiceSteps(double min, double max, double step, double niceMin, double niceMax)
    {
        var t = ChartScale.NiceTicks(min, max);
        Assert.Equal(step, t.Step, 3);
        Assert.Equal(niceMin, t.Min, 3);
        Assert.Equal(niceMax, t.Max, 3);
    }

    [Fact]
    public void Domain_BarsIncludeZero_HeadroomOtherwise()
    {
        // bars clamp to zero and get NO headroom
        var bars = ChartScale.Domain([new ChartSeries("a", [50, 80])], includeZero: true, stacked: false, null, null);
        Assert.Equal(0, bars.Min);
        Assert.Equal(80, bars.Max);

        // non-bar: 5% of the 30-unit range = 1.5, only on the side away from zero
        var line = ChartScale.Domain([new ChartSeries("a", [50, 80])], includeZero: false, stacked: false, null, null);
        Assert.Equal(50, line.Min); // no forced zero, no pad toward zero
        Assert.True(line.Max > 80 && line.Max <= 82); // 80 + 1.5 headroom
    }

    [Fact]
    public void Domain_Stacked_SumsPerCategory_MixedSigns()
    {
        var d = ChartScale.Domain(
            [new ChartSeries("a", [10, -5]), new ChartSeries("b", [20, -15])],
            includeZero: true,
            stacked: true,
            null,
            null
        );
        Assert.True(d.Max >= 30); // 10+20
        Assert.True(d.Min <= -20); // -5 + -15
    }

    [Fact]
    public void Domain_StackedAllPositive_ClampsToZeroWithoutHeadroom()
    {
        var d = ChartScale.Domain(
            [new ChartSeries("a", [10, 20]), new ChartSeries("b", [30, 40])],
            includeZero: true,
            stacked: true,
            null,
            null
        );
        Assert.Equal(0, d.Min); // clamped end gets no headroom pushing it below zero
        Assert.True(d.Max >= 60); // 20+40
    }

    [Fact]
    public void Domain_ExplicitOverridesWin()
    {
        var d = ChartScale.Domain([new ChartSeries("a", [5, 9])], false, false, yMin: 0, yMax: 100);
        Assert.Equal(0, d.Min);
        Assert.Equal(100, d.Max);
    }

    [Fact]
    public void MapValue_InvertedForScreenY()
    {
        // domain 0..100 onto plot y=10 h=100: value 0 → bottom (110), 100 → top (10)
        Assert.Equal(110f, ChartScale.MapValue(0, 0, 100, 10, 100, inverted: true));
        Assert.Equal(10f, ChartScale.MapValue(100, 0, 100, 10, 100, inverted: true));
        Assert.Equal(60f, ChartScale.MapValue(50, 0, 100, 10, 100, inverted: true));
        Assert.Equal(60f, ChartScale.MapValue(50, 0, 100, 10, 100, inverted: false));
    }

    [Fact]
    public void CategoryBand_CentersAndPads()
    {
        var (center, start, width) = ChartScale.CategoryBand(0, 4, 0, 400);
        Assert.Equal(50f, center);
        Assert.Equal(10f, start, 1); // 20% inner padding → 10px each side of the 100px band
        Assert.Equal(80f, width, 1);
    }

    [Fact]
    public void FormatTick_IntegerStepsHaveNoDecimals()
    {
        Assert.Equal("25", ChartScale.FormatTick(25, 25, null));
        Assert.Equal("2.5", ChartScale.FormatTick(2.5, 0.5, null));
        Assert.Equal("$25", ChartScale.FormatTick(25, 25, v => $"${v:0}"));
    }

    [Fact]
    public void Domain_SkipsNonFiniteValues()
    {
        var d = ChartScale.Domain(
            [new ChartSeries("a", [10, double.NaN, 30, double.PositiveInfinity])],
            includeZero: false,
            stacked: false,
            null,
            null
        );
        Assert.True(double.IsFinite(d.Min) && double.IsFinite(d.Max));
        Assert.True(d.Min <= 10 && d.Max >= 30);
    }

    [Fact]
    public void Domain_AllNonFinite_FallsBackToUnitRange()
    {
        var d = ChartScale.Domain([new ChartSeries("a", [double.NaN, double.NaN])], false, false, null, null);
        Assert.Equal(0, d.Min);
        Assert.True(d.Max >= 1);
    }

    [Fact]
    public void XDomain_UnionsAcrossSeries_AndWidensDegenerates()
    {
        var (min, max) = ChartScale.XDomain([
            new ChartSeries("a", [(1.0, 5.0), (4.0, 2.0)]),
            new ChartSeries("b", [(-2.0, 1.0), (3.0, 9.0)]),
        ]);
        Assert.Equal(-2, min);
        Assert.Equal(4, max);

        Assert.Equal((4d, 6d), ChartScale.XDomain([new ChartSeries("a", [(5.0, 1.0)])])); // single point → ±1
        Assert.Equal((0d, 1d), ChartScale.XDomain([])); // empty → 0..1
    }
}
