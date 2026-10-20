using System.Runtime.InteropServices;
using Darkraise.Win32UI.Automation.Interop;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;

namespace Darkraise.Win32UI.Automation.Screen;

/// <summary>
/// Represents a display monitor.
/// </summary>
public readonly struct ScreenInfo : IEquatable<ScreenInfo>
{
    /// <summary>Monitor handle (HMONITOR).</summary>
    public nint Handle { get; }

    public ScreenInfo(nint handle) => Handle = handle;

    public bool IsNull => Handle == 0;

    /// <summary>Gets the monitor bounds.</summary>
    public AutoRect Rect
    {
        get
        {
            var info = GetMonitorInfo();
            return new AutoRect(info.rcMonitor.Left, info.rcMonitor.Top, info.rcMonitor.Right, info.rcMonitor.Bottom);
        }
    }

    /// <summary>Gets the work area (excludes taskbar).</summary>
    public AutoRect WorkArea
    {
        get
        {
            var info = GetMonitorInfo();
            return new AutoRect(info.rcWork.Left, info.rcWork.Top, info.rcWork.Right, info.rcWork.Bottom);
        }
    }

    /// <summary>Gets the device name.</summary>
    public unsafe string DeviceName
    {
        get
        {
            var info = GetMonitorInfo();
            var name = new ReadOnlySpan<char>(info.szDevice, 32);
            var end = name.IndexOf('\0');
            return (end < 0 ? name : name[..end]).ToString();
        }
    }

    /// <summary>True if this is the primary monitor.</summary>
    public bool IsPrimary
    {
        get
        {
            var info = GetMonitorInfo();
            return (info.dwFlags & 1) != 0; // MONITORINFOF_PRIMARY
        }
    }

    /// <summary>Gets the primary monitor.</summary>
    public static ScreenInfo Primary =>
        new(NativeMethods.MonitorFromPoint(new POINT(0, 0), NativeConstants.MONITOR_DEFAULTTOPRIMARY));

    /// <summary>Gets all monitors.</summary>
    public static ScreenInfo[] All
    {
        get
        {
            var list = new List<ScreenInfo>();
            NativeMethods.EnumDisplayMonitors(
                0,
                0,
                (hMonitor, _, ref _, _) =>
                {
                    list.Add(new ScreenInfo(hMonitor));
                    return true;
                },
                0
            );
            return [.. list];
        }
    }

    /// <summary>Gets the monitor that contains the specified window.</summary>
    public static ScreenInfo Of(WindowHandle window) =>
        new(NativeMethods.MonitorFromWindow(window.Handle, NativeConstants.MONITOR_DEFAULTTONEAREST));

    /// <summary>Gets the monitor that contains the specified point.</summary>
    public static ScreenInfo Of(AutoPoint point) =>
        new(NativeMethods.MonitorFromPoint(new POINT(point.X, point.Y), NativeConstants.MONITOR_DEFAULTTONEAREST));

    /// <summary>Gets the monitor containing the mouse cursor.</summary>
    public static ScreenInfo OfMouse
    {
        get
        {
            NativeMethods.GetCursorPos(out var pt);
            return new(NativeMethods.MonitorFromPoint(pt, NativeConstants.MONITOR_DEFAULTTONEAREST));
        }
    }

    /// <summary>Gets the monitor of the active window.</summary>
    public static ScreenInfo OfActiveWindow => Of(WindowHandle.Active);

    /// <summary>Checks if a point is within any visible screen.</summary>
    public static bool IsInAnyScreen(AutoPoint point)
    {
        var hMon = NativeMethods.MonitorFromPoint(new POINT(point.X, point.Y), NativeConstants.MONITOR_DEFAULTTONULL);
        return hMon != 0;
    }

    /// <summary>Gets the DPI for this monitor as a (dpiX, dpiY) tuple.</summary>
    public (uint dpiX, uint dpiY) Dpi
    {
        get
        {
            if (NativeMethods.GetDpiForMonitor(Handle, 0, out var dpiX, out var dpiY) == 0)
                return (dpiX, dpiY);
            return (96, 96); // fallback
        }
    }

    /// <summary>Gets the horizontal scale factor (1.0 = 100%, 1.25 = 125%, etc.).</summary>
    public double ScaleFactor => Dpi.dpiX / 96.0;

    MONITORINFOEX GetMonitorInfo()
    {
        var info = new MONITORINFOEX { cbSize = (uint)Marshal.SizeOf<MONITORINFOEX>() };
        NativeMethods.GetMonitorInfo(Handle, ref info);
        return info;
    }

    public bool Equals(ScreenInfo other) => Handle == other.Handle;

    public override bool Equals(object? obj) => obj is ScreenInfo other && Equals(other);

    public override int GetHashCode() => Handle.GetHashCode();

    public static bool operator ==(ScreenInfo a, ScreenInfo b) => a.Handle == b.Handle;

    public static bool operator !=(ScreenInfo a, ScreenInfo b) => a.Handle != b.Handle;

    public override string ToString() => $"Screen({DeviceName} {Rect})";
}
