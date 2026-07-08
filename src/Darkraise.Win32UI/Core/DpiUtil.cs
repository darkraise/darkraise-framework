namespace Darkraise.Win32UI.Core;

/// <summary>
/// Boundary conversions between logical units (1 unit == 1 px at 96 DPI) and physical pixels.
/// The visual tree, layout, and input all run in logical units; these helpers convert at the
/// window boundary (window placement, client rects, mouse and screen coordinates).
/// </summary>
internal static class DpiUtil
{
    /// <summary>DPI scale of the monitor hosting <paramref name="hwnd"/>; 1.0 when the handle is unusable.</summary>
    internal static float ScaleFor(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
            return 1f;
        uint dpi = NativeMethods.GetDpiForWindow(hwnd);
        return dpi == 0 ? 1f : dpi / 96f;
    }

    internal static int ToPhysical(int logical, float scale) => (int)MathF.Round(logical * scale);

    internal static int ToLogical(int physical, float scale) => (int)MathF.Round(physical / scale);
}
