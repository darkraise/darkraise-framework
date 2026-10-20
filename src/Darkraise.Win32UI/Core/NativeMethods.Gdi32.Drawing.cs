using System.Runtime.InteropServices;

namespace Darkraise.Win32UI.Core;

internal static partial class NativeMethods
{
    [DllImport("gdi32.dll")]
    internal static extern uint GetPixel(nint hdc, int x, int y);

    [LibraryImport("gdi32.dll")]
    internal static partial nint CreateDIBSection(
        nint hdc,
        ref BITMAPINFO pbmi,
        uint usage,
        out nint ppvBits,
        nint hSection,
        uint offset
    );

    [DllImport("gdi32.dll")]
    internal static extern int GetDIBits(
        nint hdc,
        nint hbm,
        uint start,
        uint cLines,
        nint lpvBits,
        ref BITMAPINFO lpbmi,
        uint usage
    );

    // GDI text and brush functions for OSD rendering
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    internal static extern int DrawTextW(nint hdc, string lpchText, int cchText, ref RECT lprc, uint format);

    [DllImport("user32.dll")]
    internal static extern int FrameRect(nint hDC, ref RECT lprc, nint hbr);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool Rectangle(nint hdc, int left, int top, int right, int bottom);

    [DllImport("gdi32.dll")]
    internal static extern nint GetStockObject(int i);

    // Pen styles
    internal const int PS_SOLID = 0;
    internal const int PS_INSIDEFRAME = 6;

    // Stock objects
    internal const int NULL_BRUSH = 5;
    internal const int NULL_PEN = 8;

    // GDI constants
    internal const uint DT_CENTER = 0x00000001;
    internal const uint DT_VCENTER = 0x00000004;
    internal const uint DT_SINGLELINE = 0x00000020;
    internal const uint DT_CALCRECT = 0x00000400;
    internal const int FW_NORMAL = 400;
    internal const int FW_BOLD = 700;
    internal const uint OUT_DEFAULT_PRECIS = 0;
    internal const uint CLIP_DEFAULT_PRECIS = 0;
    internal const uint DEFAULT_PITCH = 0;
}
