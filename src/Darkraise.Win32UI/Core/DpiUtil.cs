namespace Darkraise.Win32UI.Core;

/// <summary>
/// Boundary conversions between logical units (1 unit == 1 px at 96 DPI) and physical pixels.
/// The visual tree, layout, and input all run in logical units; these helpers convert at the
/// window boundary (window placement, client rects, mouse and screen coordinates).
/// </summary>
internal static class DpiUtil
{
    /// <summary>DPI scale of the monitor hosting <paramref name="hwnd"/>; 1.0 when the handle is unusable.
    /// Frame metrics and screen placement use this; content never does.</summary>
    internal static float MonitorScaleFor(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
            return 1f;
        uint dpi = WindowDpi(hwnd);
        return dpi == 0 ? 1f : dpi / 96f;
    }

    /// <summary>GetDpiForWindow, or the scale a driven process asked for (<see cref="Controls.Window.DrivenMonitorScale"/>).</summary>
    internal static uint WindowDpi(IntPtr hwnd) =>
        Controls.Window.DrivenMonitorScale is { } scale ? (uint)MathF.Round(96f * scale) : NativeMethods.GetDpiForWindow(hwnd);

    /// <summary>UI scale for content hosted by <paramref name="hwnd"/>: the monitor scale times the app zoom.
    /// With no usable handle the monitor part is 1.0, so windowless measurement still follows zoom.</summary>
    internal static float ScaleFor(IntPtr hwnd) => MonitorScaleFor(hwnd) * UiZoom.Factor;

    internal static int ToPhysical(int logical, float scale) => (int)MathF.Round(logical * scale);

    internal static int ToPhysical(float logical, float scale) => (int)MathF.Round(logical * scale);

    internal static int ToLogical(int physical, float scale) => (int)MathF.Round(physical / scale);

    /// <summary>
    /// Convert a logical bounds rect to physical pixels for a Win32 sizing call. Both edges are
    /// rounded rather than the offset and the extent independently, so siblings stay flush and a
    /// child cannot round its way past the parent it was laid out to fit.
    /// </summary>
    internal static (int X, int Y, int Width, int Height) ToPhysicalBounds(int x, int y, int width, int height, float scale)
    {
        int left = ToPhysical(x, scale),
            top = ToPhysical(y, scale);
        return (left, top, ToPhysical(x + width, scale) - left, ToPhysical(y + height, scale) - top);
    }
}
