namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UI.Tests.ThumbnailGridTestSupport;

/// <summary>
/// asset-grid UX-7 and UX-9: when the items move under a resting pointer (a Ctrl+wheel size step, a wheel scroll that
/// settles, a scroll that jumps under reduced motion), the hover and the tooltip follow the item now under the
/// pointer, with no further mouse move. The router's cursor seam holds the pointer still.
/// </summary>
[Collection("ThemeManager")]
public class ThumbnailGridHoverRefreshTests
{
    private const int CursorX = 150;
    private const int CursorY = 150;

    public ThumbnailGridHoverRefreshTests() => ThemeManager.Initialize();

    [Fact]
    public void ACtrlWheelSizeStep_MovesTheHoverAndTheTooltip_ToTheItemNowUnderTheRestingPointer()
    {
        var (grid, router) = Host();
        int before = grid.HoveredIndexForTest;
        Assert.Equal($"item {before}", grid.ItemTooltipForTest?.Text);

        Assert.True(grid.OnMouseWheel(new MouseWheelInput(NativeConstants.WHEEL_DELTA, false, KeyModifiers.Ctrl, 0, 0)));
        Assert.True(grid.ThumbnailSize > 64);
        ((IFrameTickable)grid).OnFrameTick(16f);

        int now = ItemUnderCursor(grid);
        Assert.NotEqual(before, now);
        Assert.Equal(now, grid.HoveredIndexForTest);
        Assert.Equal($"item {now}", grid.ItemTooltipForTest?.Text);
        Assert.Same(grid, router.HoveredControl);
    }

    [Fact]
    public void AWheelScroll_MovesTheHoverAndTheTooltip_OnceTheScrollSettles()
    {
        using var clock = new SmoothScrollerClock();
        var (grid, _) = Host();
        int before = grid.HoveredIndexForTest;

        Assert.True(((IScrollable)grid).HandleScroll(-NativeConstants.WHEEL_DELTA, false));
        ((IFrameTickable)grid).OnFrameTick(16f);
        Assert.Equal(before, grid.HoveredIndexForTest); // mid-ease, the hover waits for the scroll to settle

        for (int frame = 0; frame < 120; frame++) // two seconds of frames: the ease settles well within them
        {
            clock.Advance(16);
            ((IFrameTickable)grid).OnFrameTick(16f);
        }

        Assert.True(grid.ScrollOffsetForTest > 0);
        int now = ItemUnderCursor(grid);
        Assert.NotEqual(before, now);
        Assert.Equal(now, grid.HoveredIndexForTest);
        Assert.Equal($"item {now}", grid.ItemTooltipForTest?.Text);
    }

    [Fact]
    public void UnderReducedMotion_AWheelScrollJumps_AndTheHoverFollowsOnTheNextFrame()
    {
        using var motion = new MotionSettingsScope(false);
        using var clock = new SmoothScrollerClock(); // the clock never moves: any ease would stay at its start
        var (grid, _) = Host();
        int before = grid.HoveredIndexForTest;

        Assert.True(((IScrollable)grid).HandleScroll(-NativeConstants.WHEEL_DELTA, false));
        Assert.True(grid.ScrollOffsetForTest > 0); // jumped at once, with no frame and no time

        ((IFrameTickable)grid).OnFrameTick(16f);
        int now = ItemUnderCursor(grid);
        Assert.NotEqual(before, now);
        Assert.Equal(now, grid.HoveredIndexForTest);
        Assert.Equal($"item {now}", grid.ItemTooltipForTest?.Text);
    }

    private static (ThumbnailGrid Grid, InputRouter Router) Host()
    {
        var window = new Window { Width = 400, Height = 300 };
        var grid = MakeGrid(200);
        window.Add(grid);
        grid.OwnerWindow = window; // a handle-less Window does not propagate it
        var router = new InputRouter(window) { CursorWindowPositionForTests = (CursorX, CursorY) };
        window.SetInputRouterForTest(router);

        router.HandleMouseMove(CursorX, CursorY);
        Assert.Same(grid, router.HoveredControl);
        Assert.Equal(ItemUnderCursor(grid), grid.HoveredIndexForTest);
        Assert.True(grid.HoveredIndexForTest >= 0);
        return (grid, router);
    }

    private static int ItemUnderCursor(ThumbnailGrid grid)
    {
        for (int index = 0; index < grid.ItemCount; index++)
        {
            Rectangle rect = grid.ItemRectForTest(index);
            if (CursorX >= rect.X && CursorX < rect.Right && CursorY >= rect.Y && CursorY < rect.Bottom)
                return index;
        }

        return -1;
    }
}
