using System.Runtime.InteropServices;

namespace Darkraise.Win32UI.Core;

internal static partial class NativeMethods
{
    // Device context
    [LibraryImport("gdi32.dll")]
    internal static partial IntPtr CreateCompatibleDC(IntPtr hdc);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool DeleteDC(IntPtr hdc);

    [LibraryImport("gdi32.dll")]
    internal static partial IntPtr CreateCompatibleBitmap(IntPtr hdc, int cx, int cy);

    [LibraryImport("gdi32.dll")]
    internal static partial IntPtr SelectObject(IntPtr hdc, IntPtr h);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool DeleteObject(IntPtr ho);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool BitBlt(IntPtr hdc, int x, int y, int cx, int cy, IntPtr hdcSrc, int x1, int y1, uint rop);

    [LibraryImport("gdi32.dll")]
    internal static partial IntPtr CreateDIBSection(
        IntPtr hdc,
        in BITMAPINFOHEADER bmi,
        uint usage,
        out IntPtr bits,
        IntPtr section,
        uint offset
    );

    // Background and text colors
    [LibraryImport("gdi32.dll")]
    internal static partial int SetBkMode(IntPtr hdc, int mode);

    [LibraryImport("gdi32.dll")]
    internal static partial uint SetTextColor(IntPtr hdc, uint color);

    [LibraryImport("gdi32.dll")]
    internal static partial uint SetBkColor(IntPtr hdc, uint color);

    // GDI objects
    [LibraryImport("gdi32.dll")]
    internal static partial IntPtr CreateSolidBrush(uint color);

    [LibraryImport("gdi32.dll")]
    internal static partial IntPtr CreatePen(int iStyle, int cWidth, uint color);

    // Device capabilities
    [LibraryImport("gdi32.dll")]
    internal static partial int GetDeviceCaps(IntPtr hdc, int index);

    // Regions
    [LibraryImport("gdi32.dll")]
    internal static partial IntPtr CreateRoundRectRgn(int x1, int y1, int x2, int y2, int w, int h);

    [LibraryImport("gdi32.dll")]
    internal static partial IntPtr CreatePolygonRgn([MarshalAs(UnmanagedType.LPArray)] POINT[] pptl, int cPoint, int iMode);

    [LibraryImport("gdi32.dll")]
    internal static partial int CombineRgn(IntPtr hrgnDst, IntPtr hrgnSrc1, IntPtr hrgnSrc2, int iMode);

    [LibraryImport("gdi32.dll")]
    internal static partial IntPtr CreateRectRgn(int left, int top, int right, int bottom);

    [LibraryImport("gdi32.dll")]
    internal static partial uint GetRegionData(IntPtr region, uint size, out UpdateRegion data);

    [LibraryImport("gdi32.dll")]
    internal static partial IntPtr CreateBitmap(int nWidth, int nHeight, uint nPlanes, uint nBitCount, IntPtr lpBits);

    // Font creation
    [LibraryImport("gdi32.dll", EntryPoint = "CreateFontW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial IntPtr CreateFontW(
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
        string? lpszFace
    );

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetTextExtentPoint32W")]
    internal static extern bool GetTextExtentPoint32(IntPtr hdc, string lpString, int c, out SIZE psizl);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetTextExtentPoint32W")]
    internal static extern unsafe bool GetTextExtentPoint32(IntPtr hdc, char* lpString, int c, out SIZE psizl);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode, EntryPoint = "CreateFontIndirectW")]
    internal static extern IntPtr CreateFontIndirect(in LOGFONT lplf);
}
