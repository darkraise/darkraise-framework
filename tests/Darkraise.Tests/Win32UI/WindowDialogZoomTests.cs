namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;

/// <summary>
/// A dialog is sized from its content, so a UI-scale change resizes its window rather than reflowing
/// into the same bounds. It grows about its own centre, and it never outgrows the monitor.
/// </summary>
public class WindowDialogZoomTests
{
    private static RECT Rect(int left, int top, int right, int bottom) =>
        new()
        {
            Left = left,
            Top = top,
            Right = right,
            Bottom = bottom,
        };

    [Fact]
    public void ClampToWorkArea_ClampsBothAxes()
    {
        var clamped = WindowDialog.ClampToWorkArea(new Size(2000, 4200), new Size(1920, 1040), uiScale: 2f);

        Assert.Equal(960, clamped.Width);
        Assert.Equal(520, clamped.Height);
    }

    [Fact]
    public void ClampToWorkArea_LeavesASizeThatFits()
    {
        var clamped = WindowDialog.ClampToWorkArea(new Size(480, 400), new Size(1920, 1040), uiScale: 1f);

        Assert.Equal(480, clamped.Width);
        Assert.Equal(400, clamped.Height);
    }

    [Fact]
    public void ClampToWorkArea_KeepsTheMinimumHeightFloor()
    {
        var clamped = WindowDialog.ClampToWorkArea(new Size(480, 400), new Size(1920, 60), uiScale: 1f);

        Assert.Equal(140, clamped.Height);
    }

    [Fact]
    public void ClampToWorkArea_AnUnknownWorkAreaChangesNothing()
    {
        var clamped = WindowDialog.ClampToWorkArea(new Size(480, 4200), new Size(0, 0), uiScale: 1f);

        Assert.Equal(480, clamped.Width);
        Assert.Equal(4200, clamped.Height);
    }

    [Fact]
    public void CentredResize_GrowsAboutTheCentre()
    {
        var next = WindowDialog.CentredResize(Rect(100, 100, 500, 400), new Size(600, 500));

        Assert.Equal(600, next.Width);
        Assert.Equal(500, next.Height);
        // The centre was (300, 250) and stays there.
        Assert.Equal(300, next.X + next.Width / 2);
        Assert.Equal(250, next.Y + next.Height / 2);
    }

    [Fact]
    public void CentredResize_ShrinksAboutTheCentreToo()
    {
        var next = WindowDialog.CentredResize(Rect(100, 100, 500, 400), new Size(200, 100));

        Assert.Equal(300, next.X + next.Width / 2);
        Assert.Equal(250, next.Y + next.Height / 2);
    }
}
