using System.Runtime.InteropServices;

namespace Darkraise.Win32UI.Core;

/// <summary>
/// Resolves the usable area of the primary monitor — the work area, which excludes any docked
/// taskbar or app bar — for placing top-level windows that must clear the taskbar (screen-scoped
/// notification banners, dialogs centered without an owner). Bounds are in physical screen pixels,
/// the same space <see cref="NativeMethods.GetMonitorInfo(nint, ref MONITORINFO)"/> and <c>SM_CXSCREEN</c>/<c>SM_CYSCREEN</c>
/// already use — callers must not run the result through <see cref="DpiUtil.ToPhysical(int, float)"/>.
/// </summary>
internal static class ScreenArea
{
    /// <summary>
    /// The primary monitor's work area. Falls back to the full screen bounds
    /// (<c>SM_CXSCREEN</c>/<c>SM_CYSCREEN</c>) when the monitor lookup fails, so callers never
    /// regress below the plain screen-relative placement they used before this helper existed.
    /// </summary>
    public static RECT GetWorkArea()
    {
        var monitor = NativeMethods.MonitorFromWindow(IntPtr.Zero, NativeConstants.MONITOR_DEFAULTTOPRIMARY);
        var info = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
        bool ok = monitor != IntPtr.Zero && NativeMethods.GetMonitorInfo(monitor, ref info);
        return Resolve(ok, info);
    }

    /// <summary>
    /// The work area of the monitor <paramref name="hwnd"/> sits on. An owned window opens on its
    /// OWNER's monitor, so a dialog sizing itself against the screen must ask about that monitor and
    /// not the primary one — the two differ on every multi-monitor desktop. Falls back to the primary
    /// lookup when there is no window yet to ask about.
    /// </summary>
    public static RECT GetWorkArea(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
            return GetWorkArea();
        var monitor = NativeMethods.MonitorFromWindow(hwnd, NativeConstants.MONITOR_DEFAULTTONEAREST);
        var info = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
        bool ok = monitor != IntPtr.Zero && NativeMethods.GetMonitorInfo(monitor, ref info);
        return Resolve(ok, info);
    }

    /// <summary>
    /// The work area of the monitor nearest the physical screen point (<paramref name="x"/>, <paramref name="y"/>),
    /// so a window placed at a saved position is kept on the monitor that position is on.
    /// </summary>
    public static RECT GetWorkAreaAt(int x, int y)
    {
        var monitor = NativeMethods.MonitorFromPoint(new POINT(x, y), NativeConstants.MONITOR_DEFAULTTONEAREST);
        var info = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
        bool ok = monitor != IntPtr.Zero && NativeMethods.GetMonitorInfo(monitor, ref info);
        return Resolve(ok, info);
    }

    /// <summary>
    /// Pure resolution step, split out from <see cref="GetWorkArea()"/> so it is unit-testable without
    /// a real monitor: <paramref name="info"/>'s work area when the lookup succeeded, otherwise the
    /// full-screen fallback.
    /// </summary>
    internal static RECT Resolve(bool monitorInfoSucceeded, in MONITORINFO info) =>
        monitorInfoSucceeded ? info.rcWork : FullScreenFallback();

    /// <summary>The whole primary monitor, top-left origin — used only when <c>GetMonitorInfo</c> fails.</summary>
    internal static RECT FullScreenFallback() =>
        new()
        {
            Left = 0,
            Top = 0,
            Right = NativeMethods.GetSystemMetrics(NativeConstants.SM_CXSCREEN),
            Bottom = NativeMethods.GetSystemMetrics(NativeConstants.SM_CYSCREEN),
        };
}
