namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Xunit;

/// <summary>
/// A window left to the system's cascade position is grown to its DPI-scaled size where it stands, which ran a
/// 1400x900 window at 200% past the right edge and under the taskbar: (60,49) and 2538x1333 in a 2560x1344 work
/// area. <see cref="Window.FitInsideWorkArea"/> is the step that brings it back, in physical screen pixels.
/// </summary>
public class WindowWorkAreaFitTests
{
    private static readonly RECT WorkArea = new(0, 0, 2560, 1344);

    [Fact]
    public void AWindowPastTheRightAndBottomEdges_MovesInside_AndKeepsItsSize()
    {
        var fitted = Window.FitInsideWorkArea(new RECT(60, 49, 60 + 2538, 49 + 1333), WorkArea);

        Assert.Equal(new RECT(22, 11, 2560, 1344), fitted);
    }

    [Fact]
    public void AWindowLargerThanTheWorkArea_ShrinksToIt()
    {
        var fitted = Window.FitInsideWorkArea(new RECT(207, 196, 207 + 2800, 196 + 1800), WorkArea);

        Assert.Equal(WorkArea, fitted);
    }

    [Fact]
    public void AWindowInsideTheWorkArea_StaysWhereItIs()
    {
        var inside = new RECT(100, 80, 1900, 1280);

        Assert.Equal(inside, Window.FitInsideWorkArea(inside, WorkArea));
    }

    [Fact]
    public void AWorkAreaAwayFromTheOrigin_HoldsTheWindowOffItsLeftAndTopEdges()
    {
        // A monitor to the left of the primary, with its taskbar on top.
        var work = new RECT(-1920, 48, 0, 1080);

        var fitted = Window.FitInsideWorkArea(new RECT(-1950, 10, -1950 + 800, 10 + 600), work);

        Assert.Equal(new RECT(-1920, 48, -1920 + 800, 48 + 600), fitted);
    }

    [Fact]
    public void AnUnusableWorkArea_ChangesNothing()
    {
        var window = new RECT(60, 49, 2598, 1382);

        Assert.Equal(window, Window.FitInsideWorkArea(window, default));
    }
}
