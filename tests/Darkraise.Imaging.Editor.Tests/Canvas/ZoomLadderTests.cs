using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Canvas;

public sealed class ZoomLadderTests
{
    [Fact]
    public void AllStops_SpanTheFrUi01Range_Ascending_AndCarryEveryCanonicalStop()
    {
        var stops = ZoomLadder.AllStops;

        Assert.Equal(0.10, stops[0]);
        Assert.Equal(32.0, stops[^1]);
        for (var i = 1; i < stops.Length; i++)
            Assert.True(
                stops[i] > stops[i - 1],
                $"stop {i} ({stops[i]}) must be strictly greater than {stops[i - 1]}"
            );
        foreach (var canonical in new[] { 0.25, 0.5, 1.0, 2.0, 4.0, 8.0, 16.0, 32.0 })
            Assert.Contains(canonical, stops);
    }

    [Theory]
    [InlineData(0.12, 0.125)] // just below a rung: step up must land ON it, not past it
    [InlineData(0.125, 0.1667)]
    [InlineData(1.0, 1.25)]
    [InlineData(4.0, 6.0)]
    public void Step_Up_ReturnsTheSmallestStopStrictlyAbove(double from, double expected) =>
        Assert.Equal(expected, ZoomLadder.Step(from, +1));

    [Theory]
    [InlineData(0.13, 0.125)]
    [InlineData(0.125, 0.10)]
    [InlineData(1.0, 0.6667)]
    [InlineData(6.0, 4.0)]
    public void Step_Down_ReturnsTheLargestStopStrictlyBelow(double from, double expected) =>
        Assert.Equal(expected, ZoomLadder.Step(from, -1));

    [Fact]
    public void Step_SaturatesAtBothRails()
    {
        Assert.Equal(0.10, ZoomLadder.Step(0.10, -1));
        Assert.Equal(32.0, ZoomLadder.Step(32.0, +1));
    }

    [Theory]
    [InlineData(1.0, +3, 2.0)] // 1.0 -> 1.25 -> 1.5 -> 2.0
    [InlineData(1.0, -2, 0.50)] // 1.0 -> 0.6667 -> 0.50
    [InlineData(0.12, +2, 0.1667)] // a rung-by-rung walk still lands on 0.125 first
    public void Step_MovesTheWholeRungCount_NotJustItsSign(
        double from,
        int rungs,
        double expected
    ) => Assert.Equal(expected, ZoomLadder.Step(from, rungs));

    [Fact]
    public void Step_OverrunningTheRailsSaturates_RatherThanWrappingOrThrowing()
    {
        Assert.Equal(32.0, ZoomLadder.Step(1.0, +50));
        Assert.Equal(0.10, ZoomLadder.Step(1.0, -50));
        Assert.Equal(32.0, ZoomLadder.Step(1.0, int.MaxValue));
        Assert.Equal(0.10, ZoomLadder.Step(1.0, int.MinValue));
    }

    [Fact]
    public void Step_ByZeroRungs_LeavesTheScaleExactlyWhereItWas()
    {
        Assert.Equal(1.0, ZoomLadder.Step(1.0, 0));
        Assert.Equal(0.12, ZoomLadder.Step(0.12, 0)); // an off-ladder scale is NOT snapped
    }

    [Fact]
    public void Step_RoundTripsBitExactlyForEveryInteriorStop()
    {
        var stops = ZoomLadder.AllStops;
        for (var i = 1; i < stops.Length - 1; i++)
        {
            Assert.Equal(stops[i], ZoomLadder.Step(ZoomLadder.Step(stops[i], +1), -1));
            Assert.Equal(stops[i], ZoomLadder.Step(ZoomLadder.Step(stops[i], -1), +1));
        }
    }

    [Fact]
    public void Fit_TakesTheTighterAxis()
    {
        // 1000x4000 into 800x800: width alone would allow 0.776; height caps the fit at 0.194.
        Assert.Equal(
            (800 - 2 * ZoomLadder.FitMarginPx) / 4000.0,
            ZoomLadder.Fit(new SizeI(1000, 4000), new SizeI(800, 800)),
            9
        );
    }

    [Fact]
    public void Fit_ClampsAtTheTopRail_ForATinyDocument() =>
        Assert.Equal(32.0, ZoomLadder.Fit(new SizeI(4, 4), new SizeI(800, 600)));

    [Fact]
    public void Fit_RejectsANonPositiveExtent()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ZoomLadder.Fit(new SizeI(0, 100), new SizeI(800, 600))
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ZoomLadder.Fit(new SizeI(100, 100), new SizeI(800, 0))
        );
    }

    [Fact]
    public void FitIsExactLessTheMargin()
    {
        double fit = ZoomLadder.Fit(new SizeI(1000, 500), new SizeI(824, 1000));
        // A literal, not the constant: D77 fixes the margin at 12 px a side, so 800 of 824 px are usable.
        Assert.Equal(0.8, fit, 9);
    }

    [Fact]
    public void FitIsNotFlooredToARung() =>
        Assert.NotEqual(0.125, ZoomLadder.Fit(new SizeI(5000, 5000), new SizeI(800, 800)));

    [Fact]
    public void TheFitIsCentred()
    {
        // The origin is in document pixels (screen = (document - origin) x scale).
        Assert.Equal(
            new PointD(-100, -150),
            ZoomLadder.CenteredOrigin(new SizeI(1000, 500), new SizeI(1200, 800), scale: 1.0)
        );
        var half = ZoomLadder.CenteredOrigin(
            new SizeI(1000, 500),
            new SizeI(1200, 800),
            scale: 0.5
        );
        var view = new CanvasViewState(0.5, half);
        Assert.Equal(new PointD(350, 275), view.DocumentToScreen(new PointD(0, 0)));
    }
}
