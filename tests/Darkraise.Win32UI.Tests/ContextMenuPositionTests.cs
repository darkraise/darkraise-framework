namespace Darkraise.Win32UI.Tests;

using System.Runtime.InteropServices;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

// Guards the tray-menu fix: MenuPopup.Show now anchors through PopoverPositioner with a zero-size rect at the
// cursor + BottomStart, so a context menu opened near a screen edge (e.g. the bottom-right tray area) flips and
// clamps onto the monitor work area instead of running off-screen. These assert the exact inputs that wiring uses.
// PopoverPositioner's arrow clamp reads ThemeManager.Current live, so this class must serialize
// with the theme-mutating collections.
[Collection("ThemeManager")]
public class ContextMenuPositionTests
{
    public ContextMenuPositionTests()
    {
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
    }

    private static RECT WorkAreaAt(int x, int y)
    {
        var monitor = NativeMethods.MonitorFromPoint(new POINT { X = x, Y = y }, NativeConstants.MONITOR_DEFAULTTONEAREST);
        var info = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
        NativeMethods.GetMonitorInfo(monitor, ref info);
        return info.rcWork;
    }

    [Fact]
    public void MenuAtBottomRightCorner_StaysWithinWorkArea_AndFlipsAbove()
    {
        var work = WorkAreaAt(0, 0);
        int cx = work.Right - 2;
        int cy = work.Bottom - 2; // the tray corner
        var anchor = new RECT
        {
            Left = cx,
            Top = cy,
            Right = cx,
            Bottom = cy,
        };
        const int w = 180;
        const int h = 220;

        var pos = PopoverPositioner.Calculate(anchor, w, h, PopoverPlacement.BottomStart, offset: 0, showArrow: false);

        Assert.True(pos.Y >= work.Top && pos.Y + h <= work.Bottom, $"Y={pos.Y} h={h} work.Bottom={work.Bottom}");
        Assert.True(pos.X >= work.Left && pos.X + w <= work.Right, $"X={pos.X} w={w} work.Right={work.Right}");
        Assert.True(pos.Y < cy, "menu should open above the cursor, not below it");
    }

    [Fact]
    public void MenuWithRoomBelow_OpensAtTheAnchorPoint()
    {
        var work = WorkAreaAt(0, 0);
        int cx = work.Left + 20;
        int cy = work.Top + 20; // ample room below
        var anchor = new RECT
        {
            Left = cx,
            Top = cy,
            Right = cx,
            Bottom = cy,
        };

        var pos = PopoverPositioner.Calculate(anchor, 180, 220, PopoverPlacement.BottomStart, offset: 0, showArrow: false);

        Assert.Equal(cx, pos.X);
        Assert.Equal(cy, pos.Y);
    }
}
