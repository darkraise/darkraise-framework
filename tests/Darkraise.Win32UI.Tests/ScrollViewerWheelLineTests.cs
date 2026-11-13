namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A viewer of equal lines (WheelLineHeight) scrolls the system's wheel lines per notch and rests on a line boundary,
/// as a native edit does; the default 48 px notch would leave it between lines.
/// </summary>
[Collection("ThemeManager")]
public sealed class ScrollViewerWheelLineTests : IDisposable
{
    private const int Line = 18;

    private readonly SmoothScrollerClock _clock = new();

    public ScrollViewerWheelLineTests()
    {
        ThemeManager.Initialize();
        ScrollViewer.WheelScrollLinesForTests = () => 3;
    }

    public void Dispose()
    {
        ScrollViewer.WheelScrollLinesForTests = null;
        _clock.Dispose();
    }

    private static ScrollViewer Viewer(int contentHeight, int lineHeight = Line)
    {
        var viewer = new ScrollViewer { WheelLineHeight = lineHeight };
        viewer.Add(new Panel { Height = contentHeight });
        viewer.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(viewer);
        viewer.ArrangeOverride(new Rectangle(0, 0, 200, 3 * Line));
        return viewer;
    }

    private int Wheel(ScrollViewer viewer, int delta)
    {
        ((IScrollable)viewer).HandleScroll(delta, horizontal: false);
        _clock.Advance(1_000);
        return viewer.ScrollY;
    }

    [Fact]
    public void ANotch_ScrollsTheSystemsLinesPerNotch_AndStopsAtTheEndOnALine()
    {
        var viewer = Viewer(8 * Line);

        Assert.Equal(3 * Line, Wheel(viewer, -NativeConstants.WHEEL_DELTA));
        Assert.Equal(5 * Line, Wheel(viewer, -NativeConstants.WHEEL_DELTA));
        Assert.Equal(2 * Line, Wheel(viewer, NativeConstants.WHEEL_DELTA));
    }

    [Fact]
    public void WithoutALineHeight_ANotchStillScrolls48Pixels()
    {
        var viewer = Viewer(8 * Line, lineHeight: 0);

        Assert.Equal(48, Wheel(viewer, -NativeConstants.WHEEL_DELTA));
    }

    [Fact]
    public void SmallDeltas_AddUpToWholeLines()
    {
        var viewer = Viewer(8 * Line);

        Assert.Equal(0, Wheel(viewer, -30));
        Assert.Equal(Line, Wheel(viewer, -30));
        Assert.Equal(2 * Line, Wheel(viewer, -30));
        Assert.Equal(3 * Line, Wheel(viewer, -30));
    }

    [Fact]
    public void ASmallDelta_ShortOfALine_IsHeldWhileThereIsRoomToScroll()
    {
        var viewer = Viewer(8 * Line);

        Assert.True(((IScrollable)viewer).HandleScroll(-30, horizontal: false));
        Assert.False(((IScrollable)viewer).HandleScroll(30, horizontal: false));
    }

    [Fact]
    public void AScreenPerNotch_ScrollsTheWholeLinesThatFit()
    {
        ScrollViewer.WheelScrollLinesForTests = () => -1; // WHEEL_PAGESCROLL
        var viewer = Viewer(8 * Line);

        Assert.Equal(3 * Line, Wheel(viewer, -NativeConstants.WHEEL_DELTA));
    }

    [Fact]
    public void FromBetweenLines_ANotchComesToRestOnALine()
    {
        var viewer = Viewer(8 * Line);
        viewer.ScrollTo(Line + 12);

        Assert.Equal(4 * Line, Wheel(viewer, -NativeConstants.WHEEL_DELTA));
        viewer.ScrollTo(Line + 12);
        Assert.Equal(0, Wheel(viewer, NativeConstants.WHEEL_DELTA));
    }

    [Fact]
    public void AnEndThatIsNotALine_IsReached_AndANotchBackRestsOnALine()
    {
        var viewer = Viewer(8 * Line + 10);

        Assert.Equal(3 * Line, Wheel(viewer, -NativeConstants.WHEEL_DELTA));
        Assert.Equal(viewer.MaxScrollY, Wheel(viewer, -NativeConstants.WHEEL_DELTA));
        Assert.Equal(3 * Line, Wheel(viewer, NativeConstants.WHEEL_DELTA));
    }
}
