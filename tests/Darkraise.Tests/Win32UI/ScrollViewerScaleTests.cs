namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;

/// <summary>
/// A scroll offset is in logical units, so a UI-scale change does not move it — but the viewport it
/// is clamped against does change, because the window keeps its physical bounds and the logical
/// client area shrinks as the zoom grows.
/// </summary>
public class ScrollViewerScaleTests
{
    private static ScrollViewer Scroller(int viewportHeight)
    {
        // Visual-node mode: PerformLayout measures against Width/Height instead of a client rect,
        // which a handle-less control has none of.
        var scroller = new ScrollViewer
        {
            Width = 200,
            Height = viewportHeight,
            IsVisualNode = true,
        };
        scroller.Add(new Panel { Width = 200, Height = 2000 });
        scroller.PerformLayout();
        return scroller;
    }

    [Fact]
    public void AnOffsetThatStillFitsIsKept()
    {
        var scroller = Scroller(400);
        scroller.ScrollTo(500);

        scroller.Height = 300; // the smaller logical viewport a zoom-in produces
        scroller.PerformLayout();

        Assert.Equal(500, scroller.ScrollY);
    }

    [Fact]
    public void AnOffsetPastTheNewExtentIsClamped()
    {
        var scroller = Scroller(400);
        scroller.ScrollTo(scroller.MaxScrollY);
        int before = scroller.ScrollY;

        scroller.Height = 1900; // a much larger logical viewport: far less to scroll through
        scroller.PerformLayout();

        Assert.True(scroller.ScrollY < before, $"expected the offset to clamp down from {before}, saw {scroller.ScrollY}");
        Assert.True(scroller.ScrollY <= scroller.MaxScrollY, "the offset must not exceed the new extent");
    }
}
