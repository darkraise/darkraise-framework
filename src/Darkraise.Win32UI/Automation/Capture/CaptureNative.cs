using System.Runtime.InteropServices;
using Darkraise.Win32UI.Automation.Interop;
using Darkraise.Win32UI.Automation.Types;

namespace Darkraise.Win32UI.Automation.Capture;

/// <summary>The Win32 calls the capture overlay needs that the automation interop does not declare.</summary>
internal static unsafe partial class CaptureNative
{
    internal const nint DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = -4;
    internal const uint CS_DBLCLKS = 0x0008;
    internal const int SW_SHOW = 5;
    internal const nint IDC_CROSS = 32515;
    internal const int VK_SHIFT = 0x10;
    internal const int VK_RETURN = 0x0D;
    internal const int VK_ESCAPE = 0x1B;
    internal const int VK_LEFT = 0x25;
    internal const int VK_UP = 0x26;
    internal const int VK_RIGHT = 0x27;
    internal const int VK_DOWN = 0x28;
    internal const int COLORONCOLOR = 3;
    internal const uint DT_NOPREFIX = 0x00000800;
    internal const uint DT_END_ELLIPSIS = 0x00008000;
    const uint DWMWA_EXTENDED_FRAME_BOUNDS = 9;
    const uint DWMWA_CLOAKED = 14;

    [StructLayout(LayoutKind.Sequential)]
    internal struct WNDCLASSEXW
    {
        public uint cbSize;
        public uint style;
        public delegate* unmanaged<nint, uint, nint, nint, nint> lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public nint hInstance;
        public nint hIcon;
        public nint hCursor;
        public nint hbrBackground;
        public char* lpszMenuName;
        public char* lpszClassName;
        public nint hIconSm;
    }

    [LibraryImport("user32.dll")]
    internal static partial nint SetThreadDpiAwarenessContext(nint dpiContext);

    /// <summary>Makes the calling thread per-monitor v2 aware, so its coordinates are physical pixels.</summary>
    internal static void UsePerMonitorV2() => _ = SetThreadDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);

    [LibraryImport("dwmapi.dll")]
    internal static partial int DwmGetWindowAttribute(nint hwnd, uint attribute, void* value, uint size);

    internal static bool IsCloaked(nint window)
    {
        var cloaked = 0;
        return DwmGetWindowAttribute(window, DWMWA_CLOAKED, &cloaked, sizeof(int)) >= 0 && cloaked != 0;
    }

    /// <summary>The window's visible bounds without its invisible resize borders; null when DWM cannot tell.</summary>
    internal static AutoRect? ExtendedFrameBounds(nint window)
    {
        var rect = default(RECT);
        return DwmGetWindowAttribute(window, DWMWA_EXTENDED_FRAME_BOUNDS, &rect, (uint)sizeof(RECT)) >= 0
            ? new AutoRect(rect.Left, rect.Top, rect.Right, rect.Bottom)
            : null;
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial ushort RegisterClassExW(in WNDCLASSEXW windowClass);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool UnregisterClassW(string className, nint instance);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool AttachThreadInput(uint attach, uint attachTo, [MarshalAs(UnmanagedType.Bool)] bool doAttach);

    [LibraryImport("user32.dll")]
    internal static partial nint SetCapture(nint window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ReleaseCapture();

    [LibraryImport("user32.dll")]
    internal static partial nint LoadCursorW(nint instance, nint cursorName);

    [LibraryImport("user32.dll")]
    internal static partial nint SetCursor(nint cursor);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool StretchBlt(
        nint hdcDest,
        int xDest,
        int yDest,
        int widthDest,
        int heightDest,
        nint hdcSource,
        int xSource,
        int ySource,
        int widthSource,
        int heightSource,
        int rop
    );

    [LibraryImport("gdi32.dll")]
    internal static partial int SetStretchBltMode(nint hdc, int mode);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GdiFlush();

    [LibraryImport("gdi32.dll")]
    internal static partial int IntersectClipRect(nint hdc, int left, int top, int right, int bottom);

    [LibraryImport("gdi32.dll")]
    internal static partial int SelectClipRgn(nint hdc, nint region);
}
