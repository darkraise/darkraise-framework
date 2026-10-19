using Darkraise.Win32UI.Automation.Interop;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;

namespace Darkraise.Win32UI.Automation.Capture;

/// <summary>A top-level window and the visible bounds that hold the point it was found at.</summary>
internal readonly record struct WindowUnder(nint Handle, AutoRect Bounds);

/// <summary>The top-level windows in z-order, as the capture overlay's hit test reads them.</summary>
internal interface ITopLevelWindows
{
    /// <summary>The next window below <paramref name="window"/> in z-order, 0 after the last.</summary>
    nint Below(nint window);

    bool IsVisible(nint window);

    bool IsCloaked(nint window);

    /// <summary>Whether the window is the shell's desktop, which counts as no window.</summary>
    bool IsDesktop(nint window);

    uint ProcessId(nint window);

    AutoRect Bounds(nint window);
}

/// <summary>The real z-order.</summary>
internal sealed class DesktopWindows : ITopLevelWindows
{
    internal static readonly DesktopWindows Instance = new();

    public nint Below(nint window) => NativeMethods.GetWindow(window, NativeMethods.GW_HWNDNEXT);

    public bool IsVisible(nint window) => NativeMethods.IsWindowVisible(window);

    public bool IsCloaked(nint window) => CaptureNative.IsCloaked(window);

    public bool IsDesktop(nint window) =>
        window == NativeMethods.GetShellWindow() || new WindowHandle(window).ClassName is "Progman" or "WorkerW";

    public uint ProcessId(nint window)
    {
        _ = NativeMethods.GetWindowThreadProcessId(window, out var processId);
        return processId;
    }

    public AutoRect Bounds(nint window) => CaptureNative.ExtendedFrameBounds(window) ?? new WindowHandle(window).Rect;
}

/// <summary>Hit testing for the capture overlay, which never hit-tests through itself.</summary>
internal static class CaptureHitTest
{
    /// <summary>
    /// The first top-level window below <paramref name="overlay"/> in z-order that is visible, not cloaked, not the
    /// desktop, not owned by <paramref name="excludedProcess"/> (0 excludes none) and whose visible bounds hold
    /// <paramref name="point"/>; null when none does.
    /// </summary>
    internal static WindowUnder? WindowBelow(nint overlay, AutoPoint point, ITopLevelWindows windows, uint excludedProcess)
    {
        for (var window = windows.Below(overlay); window != 0; window = windows.Below(window))
        {
            if (!windows.IsVisible(window))
                continue;
            var bounds = windows.Bounds(window);
            if (!bounds.Contains(point) || windows.IsCloaked(window) || windows.IsDesktop(window))
                continue;
            if (excludedProcess != 0 && windows.ProcessId(window) == excludedProcess)
                continue;
            return new WindowUnder(window, bounds);
        }
        return null;
    }
}
