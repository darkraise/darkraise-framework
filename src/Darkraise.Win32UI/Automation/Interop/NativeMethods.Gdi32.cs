using System.Runtime.InteropServices;

namespace Darkraise.Win32UI.Automation.Interop;

internal static partial class NativeMethods
{
    [DllImport("gdi32.dll")]
    internal static extern nint CreateCompatibleDC(nint hdc);

    [DllImport("gdi32.dll")]
    internal static extern nint CreateCompatibleBitmap(nint hdc, int cx, int cy);

    [DllImport("gdi32.dll")]
    internal static extern nint SelectObject(nint hdc, nint h);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool BitBlt(nint hdc, int x, int y, int cx, int cy, nint hdcSrc, int x1, int y1, int rop);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool DeleteDC(nint hdc);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool DeleteObject(nint ho);

    [DllImport("gdi32.dll")]
    internal static extern uint GetPixel(nint hdc, int x, int y);

    [DllImport("gdi32.dll")]
    internal static extern nint CreateDIBSection(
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
    [DllImport("gdi32.dll")]
    internal static extern nint CreateSolidBrush(uint color);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    internal static extern nint CreateFontW(
        int cHeight,
        int cWidth,
        int cEscapement,
        int cOrientation,
        int cWeight,
        uint bItalic,
        uint bUnderline,
        uint bStrikeOut,
        uint iCharSet,
        uint iOutPrecision,
        uint iClipPrecision,
        uint iQuality,
        uint iPitchAndFamily,
        string? pszFaceName
    );

    [DllImport("gdi32.dll")]
    internal static extern int SetBkMode(nint hdc, int mode);

    [DllImport("gdi32.dll")]
    internal static extern uint SetTextColor(nint hdc, uint color);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    internal static extern int DrawTextW(nint hdc, string lpchText, int cchText, ref RECT lprc, uint format);

    [DllImport("user32.dll")]
    internal static extern int FillRect(nint hDC, ref RECT lprc, nint hbr);

    [DllImport("user32.dll")]
    internal static extern int FrameRect(nint hDC, ref RECT lprc, nint hbr);

    [DllImport("gdi32.dll")]
    internal static extern nint CreatePen(int iStyle, int cWidth, uint color);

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
    internal const int TRANSPARENT = 1;
    internal const uint DT_CENTER = 0x00000001;
    internal const uint DT_VCENTER = 0x00000004;
    internal const uint DT_SINGLELINE = 0x00000020;
    internal const uint DT_CALCRECT = 0x00000400;
    internal const int FW_NORMAL = 400;
    internal const int FW_BOLD = 700;
    internal const uint DEFAULT_CHARSET = 1;
    internal const uint OUT_DEFAULT_PRECIS = 0;
    internal const uint CLIP_DEFAULT_PRECIS = 0;
    internal const uint CLEARTYPE_QUALITY = 5;
    internal const uint DEFAULT_PITCH = 0;
}
