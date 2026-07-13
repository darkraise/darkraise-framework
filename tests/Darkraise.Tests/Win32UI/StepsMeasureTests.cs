namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Task 6.6 (§13.1): Steps reports its own content width under an unbounded measure instead of
/// echoing the offered constraint back verbatim.
/// </summary>
[Collection("ThemeManager")]
public class StepsMeasureTests
{
    public StepsMeasureTests() => ThemeManager.Initialize();

    [Fact]
    public void Unbounded_ReportsStepCountTimesDiscSize_PlusConnectorGaps()
    {
        var steps = new Steps { Labels = ["One", "Two", "Three"] };
        var size = steps.MeasureOverride(new Size(int.MaxValue, 200));
        Assert.True(size.Width < int.MaxValue / 2, $"width must be finite, was {size.Width}");

        // Mirrors Steps.OnPaintContent's own geometry (circleSize=28, labelOverhang=30) plus the
        // Tokens.SpacingXl connector gap this fallback converges to once arranged at exactly this
        // width (trackWidth - circleSize*n split n-1 ways reproduces SpacingXl again).
        const int circleSize = 28;
        const int labelOverhang = 30;
        int expected = labelOverhang * 2 + circleSize * 3 + ThemeManager.Current.SpacingXl * 2;
        Assert.Equal(expected, size.Width);
    }

    [Fact]
    public void Unbounded_NoLabels_ReportsOverhangOnly()
    {
        var steps = new Steps();
        var size = steps.MeasureOverride(new Size(int.MaxValue, 200));
        Assert.Equal(60, size.Width);
    }

    [Fact]
    public void Bounded_ReportsAvailableWidth()
    {
        var steps = new Steps { Labels = ["One", "Two"] };
        Assert.Equal(400, steps.MeasureOverride(new Size(400, 200)).Width);
    }
}
