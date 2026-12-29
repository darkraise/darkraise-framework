using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Controls;

internal readonly record struct PopoverPosition(int X, int Y, PopoverPlacement ResolvedPlacement, int ArrowOffset);

internal static class PopoverPositioner
{
    internal const int ArrowWidth = 16;
    internal const int ArrowHeight = 8;

    // overlays.md:13: the arrow "never rests closer than RadiusLg to a corner" — this clamp
    // implements exactly that rule.
    private static int MinArrowPadding => Theming.ThemeManager.Current.RadiusLg;

    public static PopoverPosition Calculate(
        RECT triggerScreenRect,
        int popoverWidth,
        int popoverHeight,
        PopoverPlacement placement,
        int offset,
        bool showArrow
    )
    {
        int totalOffset = offset + (showArrow ? ArrowHeight : 0);

        var workArea = WorkAreaFor(triggerScreenRect);

        var (x, y) = ComputeRawPosition(triggerScreenRect, popoverWidth, popoverHeight, placement, totalOffset);

        var resolved = placement;
        if (!FitsOnScreen(x, y, popoverWidth, popoverHeight, workArea))
        {
            var flipped = FlipPrimaryAxis(placement);
            var (fx, fy) = ComputeRawPosition(triggerScreenRect, popoverWidth, popoverHeight, flipped, totalOffset);
            if (
                FitsOnScreen(fx, fy, popoverWidth, popoverHeight, workArea)
                || AvailableSpace(flipped, triggerScreenRect, workArea) > AvailableSpace(placement, triggerScreenRect, workArea)
            )
            {
                (x, y, resolved) = (fx, fy, flipped);
            }
        }

        // Clamp to work area on secondary axis
        (x, y) = ClampToWorkArea(x, y, popoverWidth, popoverHeight, workArea);

        int arrowOffset = CalculateArrowOffset(triggerScreenRect, x, y, popoverWidth, popoverHeight, resolved);

        return new PopoverPosition(x, y, resolved, arrowOffset);
    }

    /// <summary>The work area of the monitor nearest <paramref name="anchor"/>'s top-left corner — what a popup opened there must fit.</summary>
    internal static RECT WorkAreaFor(RECT anchor)
    {
        var pt = new POINT { X = anchor.Left, Y = anchor.Top };
        var monitor = NativeMethods.MonitorFromPoint(pt, NativeConstants.MONITOR_DEFAULTTONEAREST);
        var info = new MONITORINFO { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
        NativeMethods.GetMonitorInfo(monitor, ref info);
        return info.rcWork;
    }

    private static (int X, int Y) ComputeRawPosition(RECT trigger, int pw, int ph, PopoverPlacement placement, int offset)
    {
        int triggerCx = trigger.Left + trigger.Width / 2;
        int triggerCy = trigger.Top + trigger.Height / 2;

        return placement switch
        {
            PopoverPlacement.Top => (triggerCx - pw / 2, trigger.Top - ph - offset),
            PopoverPlacement.TopStart => (trigger.Left, trigger.Top - ph - offset),
            PopoverPlacement.TopEnd => (trigger.Right - pw, trigger.Top - ph - offset),

            PopoverPlacement.Bottom => (triggerCx - pw / 2, trigger.Bottom + offset),
            PopoverPlacement.BottomStart => (trigger.Left, trigger.Bottom + offset),
            PopoverPlacement.BottomEnd => (trigger.Right - pw, trigger.Bottom + offset),

            PopoverPlacement.Left => (trigger.Left - pw - offset, triggerCy - ph / 2),
            PopoverPlacement.LeftStart => (trigger.Left - pw - offset, trigger.Top),
            PopoverPlacement.LeftEnd => (trigger.Left - pw - offset, trigger.Bottom - ph),

            PopoverPlacement.Right => (trigger.Right + offset, triggerCy - ph / 2),
            PopoverPlacement.RightStart => (trigger.Right + offset, trigger.Top),
            PopoverPlacement.RightEnd => (trigger.Right + offset, trigger.Bottom - ph),

            _ => (triggerCx - pw / 2, trigger.Bottom + offset),
        };
    }

    internal static bool FitsOnScreen(int x, int y, int w, int h, RECT work) =>
        x >= work.Left && y >= work.Top && x + w <= work.Right && y + h <= work.Bottom;

    private static PopoverPlacement FlipPrimaryAxis(PopoverPlacement p) =>
        p switch
        {
            PopoverPlacement.Top => PopoverPlacement.Bottom,
            PopoverPlacement.TopStart => PopoverPlacement.BottomStart,
            PopoverPlacement.TopEnd => PopoverPlacement.BottomEnd,
            PopoverPlacement.Bottom => PopoverPlacement.Top,
            PopoverPlacement.BottomStart => PopoverPlacement.TopStart,
            PopoverPlacement.BottomEnd => PopoverPlacement.TopEnd,
            PopoverPlacement.Left => PopoverPlacement.Right,
            PopoverPlacement.LeftStart => PopoverPlacement.RightStart,
            PopoverPlacement.LeftEnd => PopoverPlacement.RightEnd,
            PopoverPlacement.Right => PopoverPlacement.Left,
            PopoverPlacement.RightStart => PopoverPlacement.LeftStart,
            PopoverPlacement.RightEnd => PopoverPlacement.LeftEnd,
            _ => p,
        };

    private static int AvailableSpace(PopoverPlacement p, RECT trigger, RECT work) =>
        p switch
        {
            PopoverPlacement.Top or PopoverPlacement.TopStart or PopoverPlacement.TopEnd => trigger.Top - work.Top,
            PopoverPlacement.Bottom or PopoverPlacement.BottomStart or PopoverPlacement.BottomEnd => work.Bottom - trigger.Bottom,
            PopoverPlacement.Left or PopoverPlacement.LeftStart or PopoverPlacement.LeftEnd => trigger.Left - work.Left,
            PopoverPlacement.Right or PopoverPlacement.RightStart or PopoverPlacement.RightEnd => work.Right - trigger.Right,
            _ => 0,
        };

    private static (int X, int Y) ClampToWorkArea(int x, int y, int w, int h, RECT work)
    {
        if (x < work.Left)
            x = work.Left;
        if (y < work.Top)
            y = work.Top;
        if (x + w > work.Right)
            x = work.Right - w;
        if (y + h > work.Bottom)
            y = work.Bottom - h;
        return (x, y);
    }

    private static int CalculateArrowOffset(RECT trigger, int popX, int popY, int popW, int popH, PopoverPlacement resolved)
    {
        bool isVertical =
            resolved
            is PopoverPlacement.Top
                or PopoverPlacement.TopStart
                or PopoverPlacement.TopEnd
                or PopoverPlacement.Bottom
                or PopoverPlacement.BottomStart
                or PopoverPlacement.BottomEnd;

        if (isVertical)
        {
            int triggerCx = trigger.Left + trigger.Width / 2;
            return ClampArrowCenter(triggerCx - popX, popW);
        }
        else
        {
            int triggerCy = trigger.Top + trigger.Height / 2;
            return ClampArrowCenter(triggerCy - popY, popH);
        }
    }

    /// <summary>
    /// Keeps the arrow inside the popover. Math.Clamp throws when min exceeds max, which is
    /// exactly what happens on a popover narrower than the padding plus arrow width — a tiny
    /// popup crashed instead of simply centring its arrow.
    /// </summary>
    private static int ClampArrowCenter(int arrowCenter, int extent)
    {
        int min = MinArrowPadding + ArrowWidth / 2;
        int max = extent - MinArrowPadding - ArrowWidth / 2;

        if (max <= min)
            return extent / 2;

        return Math.Clamp(arrowCenter, min, max);
    }
}
