using System.Runtime.InteropServices;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.AutomationApp.Internals;

internal static partial class WinApi
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    internal static extern bool DrawIconEx(
        nint hdc,
        int xLeft,
        int yTop,
        nint hIcon,
        int cxWidth,
        int cyWidth,
        int istepIfAniCur = 0,
        nint hbrFlickerFreeDraw = default,
        uint diFlags = 3u
    );

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    internal static extern uint SetTextColor(nint hdc, uint color);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    internal static extern int SetBkMode(nint hdc, int mode);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern unsafe int DrawTextExW(
        nint hdc,
        char* lpchText,
        int cchText,
        ref RECT lprc,
        TFFlags format,
        void* lpdtp
    );

    internal static unsafe int DrawText(nint hdc, ReadOnlySpan<char> s, ref RECT lprc, TFFlags format)
    {
        if (format.HasFlag(TFFlags.MODIFYSTRING))
            throw new NotSupportedException("MODIFYSTRING");

        fixed (char* lpchText = s)
        {
            return DrawTextExW(hdc, lpchText, s.Length, ref lprc, format, null);
        }
    }

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    internal static extern nint SelectObject(nint hdc, nint h);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    internal static extern bool DeleteObject(IntPtr ho);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    internal static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    internal static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetTextExtentPoint32W")]
    internal static extern bool GetTextExtentPoint32(IntPtr hdc, string lpString, int c, out SIZE psizl);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetTextExtentPoint32W")]
    internal static extern unsafe bool GetTextExtentPoint32(IntPtr hdc, char* lpString, int c, out SIZE psizl);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode, EntryPoint = "CreateFontW")]
    internal static extern IntPtr CreateFontW(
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

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode, EntryPoint = "CreateFontIndirectW")]
    internal static extern IntPtr CreateFontIndirect(in LOGFONT lplf);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    internal static extern nint SetTimer(nint hWnd, nint nIDEvent, uint uElapse, TIMERPROC lpTimerFunc);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    internal static extern bool KillTimer(nint hWnd, nint uIDEvent);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    internal static extern bool DrawEdge(IntPtr hdc, ref RECT qrc, uint edge, uint grfFlags);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    internal static extern nint SendMessageTimeoutW(
        nint hWnd,
        uint msg,
        nint wParam,
        nint lParam,
        uint fuFlags,
        uint uTimeout,
        out nint lpdwResult
    );

    [LibraryImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SystemParametersInfo(uint uiAction, uint uiParam, nint pvParam, uint fWinIni);

    internal const uint SPI_GETICONTITLELOGFONT = 0x001F;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct LOGFONT
    {
        public int lfHeight;
        public int lfWidth;
        public int lfEscapement;
        public int lfOrientation;
        public int lfWeight;
        public byte lfItalic;
        public byte lfUnderline;
        public byte lfStrikeOut;
        public byte lfCharSet;
        public byte lfOutPrecision;
        public byte lfClipPrecision;
        public byte lfQuality;
        public byte lfPitchAndFamily;
        public unsafe fixed char lfFaceName[32];
    }

    internal delegate void TIMERPROC(nint param1, int param2, nint param3, uint param4);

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
}
