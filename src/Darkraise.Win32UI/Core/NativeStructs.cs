using System.Runtime.InteropServices;

namespace Darkraise.Win32UI.Core;

[StructLayout(LayoutKind.Sequential)]
internal struct POINT
{
    public int X;
    public int Y;

    public POINT(int x, int y)
    {
        X = x;
        Y = y;
    }
}

[StructLayout(LayoutKind.Sequential)]
internal struct BITMAPINFOHEADER
{
    public uint biSize;
    public int biWidth,
        biHeight;
    public ushort biPlanes,
        biBitCount;
    public uint biCompression,
        biSizeImage;
    public int biXPelsPerMeter,
        biYPelsPerMeter;
    public uint biClrUsed,
        biClrImportant;
}

[StructLayout(LayoutKind.Sequential)]
internal struct SIZE
{
    public int Width;
    public int Height;

    public SIZE(int width, int height)
    {
        Width = width;
        Height = height;
    }
}

[StructLayout(LayoutKind.Sequential)]
internal struct RECT
{
    public int Left;
    public int Top;
    public int Right;
    public int Bottom;

    public RECT(int left, int top, int right, int bottom)
    {
        Left = left;
        Top = top;
        Right = right;
        Bottom = bottom;
    }

    public readonly int Width => Right - Left;
    public readonly int Height => Bottom - Top;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MSG
{
    public IntPtr hwnd;
    public uint message;
    public nint wParam;
    public nint lParam;
    public uint time;
    public POINT pt;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct PAINTSTRUCT
{
    public IntPtr hdc;
    public int fErase;
    public RECT rcPaint;
    public int fRestore;
    public int fIncUpdate;
    public fixed byte rgbReserved[32];
}

[StructLayout(LayoutKind.Sequential)]
internal struct WNDCLASSEXW
{
    public uint cbSize;
    public uint style;
    public IntPtr lpfnWndProc;
    public int cbClsExtra;
    public int cbWndExtra;
    public IntPtr hInstance;
    public IntPtr hIcon;
    public IntPtr hCursor;
    public IntPtr hbrBackground;
    public IntPtr lpszMenuName;
    public IntPtr lpszClassName;
    public IntPtr hIconSm;
}

[StructLayout(LayoutKind.Sequential)]
internal struct TRACKMOUSEEVENT
{
    public uint cbSize;
    public uint dwFlags;
    public IntPtr hwndTrack;
    public uint dwHoverTime;
}

[StructLayout(LayoutKind.Sequential)]
internal struct FLASHWINFO
{
    public uint cbSize;
    public IntPtr hwnd;
    public uint dwFlags;
    public uint uCount;
    public uint dwTimeout;
}

[StructLayout(LayoutKind.Sequential)]
internal struct GpRectF
{
    public float X;
    public float Y;
    public float Width;
    public float Height;
}

[StructLayout(LayoutKind.Sequential)]
internal struct GpPointF
{
    public float X;
    public float Y;
}

[StructLayout(LayoutKind.Sequential)]
internal struct GdiplusStartupInput
{
    public uint GdiplusVersion;
    public IntPtr DebugEventCallback;
    public int SuppressBackgroundThread;
    public int SuppressExternalCodecs;

    public static GdiplusStartupInput Default => new() { GdiplusVersion = 1 };
}

[StructLayout(LayoutKind.Sequential)]
internal struct GdiRect
{
    public int X,
        Y,
        Width,
        Height;
}

[StructLayout(LayoutKind.Sequential)]
internal struct GdiBitmapData
{
    public int Width;
    public int Height;
    public int Stride;
    public int PixelFormat;
    public IntPtr Scan0;
    public IntPtr Reserved;
}

[StructLayout(LayoutKind.Sequential)]
internal struct CREATESTRUCT
{
    public IntPtr lpCreateParams;
    public IntPtr hInstance;
    public IntPtr hMenu;
    public IntPtr hwndParent;
    public int cy,
        cx,
        y,
        x;
    public int style;
    public IntPtr lpszName;
    public IntPtr lpszClass;
    public uint dwExStyle;
}

[StructLayout(LayoutKind.Sequential)]
internal struct SCROLLINFO
{
    public uint cbSize;
    public uint fMask;
    public int nMin;
    public int nMax;
    public uint nPage;
    public int nPos;
    public int nTrackPos;
}

[UnmanagedFunctionPointer(CallingConvention.StdCall)]
internal delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

/// <summary>
/// A TIMERPROC: the callback of a timer created with <c>SetTimer</c>, called from whichever message loop on the
/// timer's thread retrieves its WM_TIMER, a dialog's modal loop included.
/// </summary>
internal delegate void TimerProc(nint hWnd, uint msg, nuint idEvent, uint time);

[StructLayout(LayoutKind.Sequential)]
internal struct MONITORINFO
{
    public uint cbSize;
    public RECT rcMonitor;
    public RECT rcWork;
    public uint dwFlags;
}

[StructLayout(LayoutKind.Sequential)]
internal struct WINDOWPOS
{
    public IntPtr hwnd;
    public IntPtr hwndInsertAfter;
    public int x;
    public int y;
    public int cx;
    public int cy;
    public uint flags;
}

[StructLayout(LayoutKind.Sequential)]
internal struct NCCALCSIZE_PARAMS
{
    public RECT rgrc0; // proposed new window rectangle (we mutate this)
    public RECT rgrc1; // current window rectangle (in)
    public RECT rgrc2; // current client rectangle (in)
    public IntPtr lppos; // pointer to WINDOWPOS
}

[StructLayout(LayoutKind.Sequential)]
internal struct MINMAXINFO
{
    public POINT ptReserved;
    public POINT ptMaxSize;
    public POINT ptMaxPosition;
    public POINT ptMinTrackSize;
    public POINT ptMaxTrackSize;
}

[StructLayout(LayoutKind.Sequential)]
internal struct ICONINFO
{
    public int fIcon; // BOOL: 1 = icon, 0 = cursor
    public int xHotspot;
    public int yHotspot;
    public IntPtr hbmMask;
    public IntPtr hbmColor;
}

[Flags]
internal enum TFFlags : uint
{
    TOP = 0x00000000,
    LEFT = TOP,
    CENTER = 0x00000001,
    RIGHT = 0x00000002,
    VCENTER = 0x00000004,
    BOTTOM = 0x00000008,
    WORDBREAK = 0x00000010,
    SINGLELINE = 0x00000020,
    EXPANDTABS = 0x00000040,
    TABSTOP = 0x00000080,
    NOCLIP = 0x00000100,
    EXTERNALLEADING = 0x00000200,
    CALCRECT = 0x00000400,
    NOPREFIX = 0x00000800,
    INTERNAL = 0x00001000,
    EDITCONTROL = 0x00002000,
    PATH_ELLIPSIS = 0x00004000,
    END_ELLIPSIS = 0x00008000,
    MODIFYSTRING = 0x00010000,
    RTLREADING = 0x00020000,
    WORD_ELLIPSIS = 0x00040000,
    NOFULLWIDTHCHARBREAK = 0x00080000,
    HIDEPREFIX = 0x00100000,
    PREFIXONLY = 0x00200000,
}
