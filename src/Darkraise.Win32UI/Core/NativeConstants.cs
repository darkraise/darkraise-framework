namespace Darkraise.Win32UI.Core;

internal static class NativeConstants
{
    // Window messages
    internal const uint WM_SETICON = 0x0080;
    internal const uint WM_CREATE = 0x0001;
    internal const uint WM_DESTROY = 0x0002;
    internal const uint WM_MOVE = 0x0003;
    internal const uint WM_SIZE = 0x0005;

    // WM_SIZE wParam. MAXHIDE (4) / MAXSHOW (3) are deliberately absent: they arrive at OTHER top-level
    // windows when a sibling is maximized/restored and say nothing about this window's own state.
    internal const int SIZE_RESTORED = 0;
    internal const int SIZE_MINIMIZED = 1;
    internal const int SIZE_MAXIMIZED = 2;

    internal const uint WM_ACTIVATE = 0x0006;
    internal const uint WM_SETFOCUS = 0x0007;
    internal const uint WM_KILLFOCUS = 0x0008;
    internal const uint WM_ENABLE = 0x000A;
    internal const uint WM_CLOSE = 0x0010;
    internal const uint WM_PAINT = 0x000F;
    internal const uint WM_ERASEBKGND = 0x0014;
    internal const uint WM_SETTINGCHANGE = 0x001A;

    // Sent to every top-level window of a process when that PROCESS gains or loses the foreground.
    // Distinct from WM_ACTIVATE, which is per-window: only this one says "the whole app went away",
    // which is what separates an alt-tab from one popup handing capture to another.
    internal const uint WM_ACTIVATEAPP = 0x001C;
    internal const uint WM_SETCURSOR = 0x0020;
    internal const uint WM_NCCALCSIZE = 0x0083;
    internal const uint WM_ENTERSIZEMOVE = 0x0231;
    internal const uint WM_EXITSIZEMOVE = 0x0232;
    internal const uint WM_NCHITTEST = 0x0084;
    internal const uint WM_NCPAINT = 0x0085;
    internal const uint WM_NCACTIVATE = 0x0086;
    internal const uint WM_GETMINMAXINFO = 0x0024;
    internal const uint WM_SYSCOMMAND = 0x0112;
    internal const uint WM_NCMOUSEMOVE = 0x00A0;
    internal const uint WM_NCLBUTTONDOWN = 0x00A1;
    internal const uint WM_NCLBUTTONUP = 0x00A2;
    internal const uint WM_NCLBUTTONDBLCLK = 0x00A3;
    internal const uint WM_NCRBUTTONDOWN = 0x00A4;
    internal const uint WM_NCRBUTTONUP = 0x00A5;
    internal const uint WM_NCMOUSELEAVE = 0x02A2;

    // Hit-test result codes returned from WM_NCHITTEST
    internal const int HTNOWHERE = 0;
    internal const int HTCLIENT = 1;
    internal const int HTCAPTION = 2;
    internal const int HTSYSMENU = 3;
    internal const int HTMINBUTTON = 8;
    internal const int HTMAXBUTTON = 9;
    internal const int HTLEFT = 10;
    internal const int HTRIGHT = 11;
    internal const int HTTOP = 12;
    internal const int HTTOPLEFT = 13;
    internal const int HTTOPRIGHT = 14;
    internal const int HTBOTTOM = 15;
    internal const int HTBOTTOMLEFT = 16;
    internal const int HTBOTTOMRIGHT = 17;
    internal const int HTCLOSE = 20;
    internal const int HTHELP = 21;

    // WM_SYSCOMMAND wParam values
    internal const int SC_SIZE = 0xF000;
    internal const int SC_MOVE = 0xF010;
    internal const int SC_MINIMIZE = 0xF020;
    internal const int SC_MAXIMIZE = 0xF030;
    internal const int SC_NEXTWINDOW = 0xF040;
    internal const int SC_PREVWINDOW = 0xF050;
    internal const int SC_CLOSE = 0xF060;
    internal const int SC_RESTORE = 0xF120;
    internal const int SC_KEYMENU = 0xF100;
    internal const int SC_MOUSEMENU = 0xF090;
    internal const uint WM_KEYDOWN = 0x0100;
    internal const uint WM_KEYUP = 0x0101;
    internal const uint WM_CHAR = 0x0102;
    internal const uint WM_SYSKEYDOWN = 0x0104;
    internal const uint WM_SYSKEYUP = 0x0105;
    internal const uint WM_SYSCHAR = 0x0106;
    internal const uint WM_TIMER = 0x0113;
    internal const uint WM_MOUSEMOVE = 0x0200;
    internal const uint WM_LBUTTONDOWN = 0x0201;
    internal const uint WM_LBUTTONUP = 0x0202;
    internal const uint WM_RBUTTONDOWN = 0x0204;
    internal const uint WM_RBUTTONUP = 0x0205;
    internal const uint WM_RBUTTONDBLCLK = 0x0206;
    internal const uint WM_LBUTTONDBLCLK = 0x0203;
    internal const uint WM_MBUTTONDOWN = 0x0207;
    internal const uint WM_MBUTTONUP = 0x0208;
    internal const uint WM_MBUTTONDBLCLK = 0x0209;
    internal const uint WM_MOUSEWHEEL = 0x020A;
    internal const uint WM_MOUSEHWHEEL = 0x020E;
    internal const int MK_SHIFT = 0x0004;
    internal const int MK_CONTROL = 0x0008;

    // MK_ALT is not a winuser.h mouse-message bit; it is defined by oleidl.h for the grfKeyState
    // passed to IDropTarget, where Alt means "create a shortcut".
    internal const int MK_ALT = 0x0020;
    internal const int GWLP_WNDPROC = -4;
    internal const uint WM_CAPTURECHANGED = 0x0215;
    internal const uint WM_MOUSELEAVE = 0x02A3;
    internal const uint WM_DPICHANGED = 0x02E0;
    internal const uint WM_APP = 0x8000;
    internal const uint WM_USER = 0x0400;

    // Window styles
    internal const uint WS_OVERLAPPED = 0x00000000;
    internal const uint WS_CAPTION = 0x00C00000;
    internal const uint WS_SYSMENU = 0x00080000;
    internal const uint WS_THICKFRAME = 0x00040000;
    internal const uint WS_MINIMIZEBOX = 0x00020000;
    internal const uint WS_MAXIMIZEBOX = 0x00010000;
    internal const uint WS_OVERLAPPEDWINDOW =
        WS_OVERLAPPED | WS_CAPTION | WS_SYSMENU | WS_THICKFRAME | WS_MINIMIZEBOX | WS_MAXIMIZEBOX;
    internal const uint WS_CHILD = 0x40000000;
    internal const uint WS_VISIBLE = 0x10000000;
    internal const uint WS_CLIPCHILDREN = 0x02000000;
    internal const uint WS_CLIPSIBLINGS = 0x04000000;
    internal const uint WS_POPUP = 0x80000000;
    internal const uint WS_BORDER = 0x00800000;
    internal const uint WS_VSCROLL = 0x00200000;
    internal const uint WS_HSCROLL = 0x00100000;

    // Extended window styles
    internal const uint WS_EX_TOPMOST = 0x00000008;
    internal const uint WS_EX_TOOLWINDOW = 0x00000080;
    internal const uint WS_EX_COMPOSITED = 0x02000000;
    internal const uint WS_EX_LAYERED = 0x00080000;
    internal const uint WS_EX_NOACTIVATE = 0x08000000;
    internal const uint WS_EX_DROPSHADOW = 0x00020000;

    // SetLayeredWindowAttributes flags
    internal const uint LWA_COLORKEY = 0x00000001;
    internal const uint LWA_ALPHA = 0x00000002;

    // Class styles
    internal const uint CS_HREDRAW = 0x0002;
    internal const uint CS_VREDRAW = 0x0001;
    internal const uint CS_DBLCLKS = 0x0008;
    internal const uint CS_OWNDC = 0x0020;
    internal const uint CS_DROPSHADOW = 0x00020000;

    // ShowWindow commands
    internal const int SW_HIDE = 0;
    internal const int SW_SHOWNORMAL = 1;
    internal const int SW_SHOW = 5;
    internal const int SW_SHOWNOACTIVATE = 4;
    internal const int SW_MINIMIZE = 6;
    internal const int SW_MAXIMIZE = 3;
    internal const int SW_RESTORE = 9;

    // Mouse tracking flags
    internal const uint TME_LEAVE = 0x00000002;
    internal const uint TME_HOVER = 0x00000001;
    internal const uint TME_NONCLIENT = 0x00000010;

    // GetAncestor flags
    internal const uint GA_ROOT = 2;

    // WM_ACTIVATE wParam values
    internal const int WA_INACTIVE = 0;
    internal const int WA_ACTIVE = 1;
    internal const int WA_CLICKACTIVE = 2;

    // FlashWindowEx (FLASHWINFO.dwFlags) — attention flash for a blocked-owner cue
    internal const uint FLASHW_STOP = 0x00000000;
    internal const uint FLASHW_CAPTION = 0x00000001;
    internal const uint FLASHW_TRAY = 0x00000002;
    internal const uint FLASHW_ALL = FLASHW_CAPTION | FLASHW_TRAY;
    internal const uint FLASHW_TIMER = 0x00000004;
    internal const uint FLASHW_TIMERNOFG = 0x0000000C;

    // Cursor IDs (system cursors use MAKEINTRESOURCE)
    internal const int IDC_ARROW = 32512;
    internal const int IDC_IBEAM = 32513;
    internal const int IDC_WAIT = 32514;
    internal const int IDC_CROSS = 32515;
    internal const int IDC_SIZEALL = 32646;
    internal const int IDC_SIZEWE = 32644;
    internal const int IDC_SIZENS = 32645;
    internal const int IDC_HAND = 32649;
    internal const int IDC_SIZENWSE = 32642;
    internal const int IDC_SIZENESW = 32643;
    internal const int IDC_NO = 32648;
    internal const int IDC_HELP = 32651;

    // DPI awareness
    internal static readonly IntPtr DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = (IntPtr)(-4);

    // GDI raster operations
    internal const uint SRCCOPY = 0x00CC0020;

    // GDI background modes
    internal const int TRANSPARENT = 1;
    internal const int OPAQUE = 2;

    // GetDeviceCaps indices
    internal const int LOGPIXELSX = 88;
    internal const int LOGPIXELSY = 90;

    // GDI+ status
    internal const int GpStatus_Ok = 0;

    // GDI+ units
    internal const int UnitPixel = 2;

    // GDI+ string format flags
    internal const int StringFormatFlagsNoWrap = 0x00001000;
    internal const int StringFormatFlagsNoClip = 0x00004000;
    internal const int StringFormatFlagsLineLimit = 0x00002000;
    internal const int StringFormatFlagsMeasureTrailingSpaces = 0x00000800;

    // GDI+ string alignment
    internal const int StringAlignmentNear = 0;
    internal const int StringAlignmentCenter = 1;
    internal const int StringAlignmentFar = 2;

    // GDI+ pixel offset mode
    internal const int PixelOffsetModeNone = 3;
    internal const int PixelOffsetModeHalf = 4;

    // GDI+ smoothing mode
    internal const int SmoothingModeDefault = 0;
    internal const int SmoothingModeNone = 3;
    internal const int SmoothingModeAntiAlias = 4;
    internal const int SmoothingModeHighQuality = 2;

    // GDI+ combine mode
    internal const int CombineModeReplace = 0;
    internal const int CombineModeExclude = 4;

    // GDI+ text rendering hint
    internal const int TextRenderingHintClearTypeGridFit = 5;

    // Scroll bar messages
    internal const uint WM_VSCROLL = 0x0115;
    internal const uint WM_HSCROLL = 0x0114;

    // Scroll bar identifiers
    internal const int SB_HORZ = 0;
    internal const int SB_VERT = 1;
    internal const int SB_BOTH = 3;

    // Scroll bar requests (wParam low word)
    internal const int SB_LINEUP = 0;
    internal const int SB_LINEDOWN = 1;
    internal const int SB_PAGEUP = 2;
    internal const int SB_PAGEDOWN = 3;
    internal const int SB_THUMBPOSITION = 4;
    internal const int SB_THUMBTRACK = 5;
    internal const int SB_TOP = 6;
    internal const int SB_BOTTOM = 7;
    internal const int SB_ENDSCROLL = 8;

    // SCROLLINFO fMask flags
    internal const uint SIF_RANGE = 0x0001;
    internal const uint SIF_PAGE = 0x0002;
    internal const uint SIF_POS = 0x0004;
    internal const uint SIF_TRACKPOS = 0x0010;
    internal const uint SIF_ALL = SIF_RANGE | SIF_PAGE | SIF_POS | SIF_TRACKPOS;

    // Mouse wheel delta
    internal const int WHEEL_DELTA = 120;

    // Window messages — text and control notification
    internal const uint WM_SETTEXT = 0x000C;
    internal const uint WM_GETTEXT = 0x000D;
    internal const uint WM_GETTEXTLENGTH = 0x000E;
    internal const uint WM_COMMAND = 0x0111;
    internal const uint WM_CTLCOLOREDIT = 0x0133;
    internal const uint WM_SETFONT = 0x0030;

    // EDIT control styles
    internal const uint ES_LEFT = 0x0000;
    internal const uint ES_PASSWORD = 0x0020;
    internal const uint ES_AUTOVSCROLL = 0x0040;
    internal const uint ES_AUTOHSCROLL = 0x0080;
    internal const uint ES_MULTILINE = 0x0004;
    internal const uint ES_READONLY = 0x0800;
    internal const uint ES_WANTRETURN = 0x1000;

    // Clipboard messages (sent to a focused EDIT)
    internal const uint WM_CUT = 0x0300;
    internal const uint WM_COPY = 0x0301;
    internal const uint WM_PASTE = 0x0302;
    internal const uint WM_CLEAR = 0x0303;

    // EDIT control messages
    internal const uint EM_GETSEL = 0x00B0;
    internal const uint EM_SETSEL = 0x00B1;
    internal const uint EM_LINESCROLL = 0x00B6;
    internal const uint EM_SCROLLCARET = 0x00B7;
    internal const uint EM_GETLINECOUNT = 0x00BA;
    internal const uint EM_LINEINDEX = 0x00BB;
    internal const uint EM_LINELENGTH = 0x00C1;
    internal const uint EM_GETLINE = 0x00C4;
    internal const uint EM_REPLACESEL = 0x00C2;
    internal const uint EM_SETLIMITTEXT = 0x00C5;
    internal const uint EM_LINEFROMCHAR = 0x00C9;
    internal const uint EM_EMPTYUNDOBUFFER = 0x00CD;
    internal const uint EM_GETFIRSTVISIBLELINE = 0x00CE;
    internal const uint EM_SETREADONLY = 0x00CF;
    internal const uint EM_POSFROMCHAR = 0x00D6;
    internal const uint EM_CHARFROMPOS = 0x00D7;

    // EDIT control notifications (HIWORD of WM_COMMAND wParam)
    internal const int EN_CHANGE = 0x0300;
    internal const int EN_UPDATE = 0x0400;

    // Font quality
    internal const int DEFAULT_CHARSET = 1;
    internal const int CLEARTYPE_QUALITY = 5;

    // System metrics
    internal const int SM_CXSCREEN = 0;
    internal const int SM_CXCURSOR = 13; // cursor width at the DPI GetSystemMetricsForDpi is asked for
    internal const int SM_CYSCREEN = 1;
    internal const int SM_CXBORDER = 5;
    internal const int SM_CYBORDER = 6;
    internal const int SM_CYCAPTION = 4;
    internal const int SM_CXFRAME = 32; // resizable-frame width
    internal const int SM_CYFRAME = 33; // resizable-frame height
    internal const int SM_CXSIZE = 30;
    internal const int SM_CYSIZE = 31;
    internal const int SM_CXPADDEDBORDER = 92; // Vista+ padded resize-border
    internal const int SM_CMONITORS = 80;
    internal const int SM_CXDRAG = 68; // width of the click-tolerance rectangle around a press
    internal const int SM_CYDRAG = 69; // height of the click-tolerance rectangle around a press

    // GetWindowLong / SetWindowLong indices
    internal const int GWL_STYLE = -16;
    internal const int GWL_EXSTYLE = -20;

    // SetWindowPos constants
    internal const uint SWP_NOSIZE = 0x0001;
    internal const uint SWP_NOMOVE = 0x0002;
    internal const uint SWP_NOZORDER = 0x0004;
    internal const uint SWP_NOACTIVATE = 0x0010;
    internal const uint SWP_FRAMECHANGED = 0x0020;
    internal const uint SWP_SHOWWINDOW = 0x0040;

    // GDI+ line cap
    internal const int LineCapFlat = 0;
    internal const int LineCapRound = 2;

    // GDI+ line join
    internal const int LineJoinMiter = 0;
    internal const int LineJoinBevel = 1;
    internal const int LineJoinRound = 2;

    // GDI+ dash cap
    internal const int DashCapFlat = 0;
    internal const int DashCapRound = 2;

    // DWM window attributes
    internal const int DWMWA_TRANSITIONS_FORCEDISABLED = 3;
    internal const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    internal const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    internal const int DWMWA_BORDER_COLOR = 34;
    internal const int DWMWA_CAPTION_COLOR = 35;
    internal const int DWMWA_TEXT_COLOR = 36;

    // DWM window corner preference values
    internal const int DWMWCP_DEFAULT = 0;
    internal const int DWMWCP_DONOTROUND = 1;
    internal const int DWMWCP_ROUND = 2;
    internal const int DWMWCP_ROUNDSMALL = 3;

    // Region combine modes
    internal const int RGN_OR = 2;

    // Polygon fill modes
    internal const int WINDING = 2;

    // Monitor flags
    internal const uint MONITOR_DEFAULTTOPRIMARY = 0x00000001;
    internal const uint MONITOR_DEFAULTTONEAREST = 0x00000002;

    // Icon size selectors (for WM_SETICON wParam)
    internal const int ICON_SMALL = 0;
    internal const int ICON_BIG = 1;

    // Small-icon metric — the size the shell paints a tray/notification icon at.
    internal const int SM_CXSMICON = 49;

    // Parent handle for a message-only window (receives directed messages, never shown).
    internal static readonly IntPtr HWND_MESSAGE = (IntPtr)(-3);

    // SystemParametersInfo actions (reduced motion, M-27)
    internal const uint SPI_GETCLIENTAREAANIMATION = 0x1042;
    internal const uint SPI_GETWHEELSCROLLLINES = 0x0068;
    internal const int WHEEL_PAGESCROLL = -1; // UINT_MAX read as int: one screen per notch

    // Window Messages
    internal const int WM_NULL = 0x0000;
    internal const int WM_QUIT = 0x0012;
    internal const int WM_DISPLAYCHANGE = 0x007E;
    internal const int WM_HOTKEY = 0x0312;
    internal const int WM_SHOWWINDOW = 0x0018;
    internal const int WM_WINDOWPOSCHANGING = 0x0046;
    internal const int WM_WINDOWPOSCHANGED = 0x0047;

    // ShowWindow commands
    internal const int SW_SHOWMINIMIZED = 2;
    internal const int SW_SHOWMAXIMIZED = 3;
    internal const int SW_SHOWMINNOACTIVE = 7;
    internal const int SW_SHOWNA = 8;
    internal const int SW_SHOWDEFAULT = 10;
    internal const int SW_FORCEMINIMIZE = 11;

    // Window Styles
    internal const uint WS_MINIMIZE = 0x20000000;
    internal const uint WS_DISABLED = 0x08000000;
    internal const uint WS_MAXIMIZE = 0x01000000;

    // Extended Window Styles
    internal const uint WS_EX_TRANSPARENT = 0x00000020;
    internal const uint WS_EX_APPWINDOW = 0x00040000;

    // GetWindowLong indices
    internal const int GWL_WNDPROC = -4;
    internal const int GWLP_HINSTANCE = -6;
    internal const int GWLP_HWNDPARENT = -8;
    internal const int GWLP_ID = -12;

    // SetWindowPos flags
    internal const uint SWP_HIDEWINDOW = 0x0080;
    internal const uint SWP_ASYNCWINDOWPOS = 0x4000;

    internal static readonly nint HWND_TOP = 0;
    internal static readonly nint HWND_BOTTOM = 1;
    internal static readonly nint HWND_TOPMOST = -1;
    internal static readonly nint HWND_NOTOPMOST = -2;

    // SendMessageTimeout flags
    internal const uint SMTO_ABORTIFHUNG = 0x0002;
    internal const uint SMTO_BLOCK = 0x0001;
    internal const uint SMTO_NORMAL = 0x0000;

    // Input types
    internal const uint INPUT_MOUSE = 0;
    internal const uint INPUT_KEYBOARD = 1;
    internal const uint INPUT_HARDWARE = 2;

    // Mouse event flags
    internal const uint MOUSEEVENTF_MOVE = 0x0001;
    internal const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    internal const uint MOUSEEVENTF_LEFTUP = 0x0004;
    internal const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
    internal const uint MOUSEEVENTF_RIGHTUP = 0x0010;
    internal const uint MOUSEEVENTF_MIDDLEDOWN = 0x0020;
    internal const uint MOUSEEVENTF_MIDDLEUP = 0x0040;
    internal const uint MOUSEEVENTF_XDOWN = 0x0080;
    internal const uint MOUSEEVENTF_XUP = 0x0100;
    internal const uint MOUSEEVENTF_WHEEL = 0x0800;
    internal const uint MOUSEEVENTF_HWHEEL = 0x1000;
    internal const uint MOUSEEVENTF_ABSOLUTE = 0x8000;
    internal const uint MOUSEEVENTF_VIRTUALDESK = 0x4000;

    // Keyboard event flags
    internal const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
    internal const uint KEYEVENTF_KEYUP = 0x0002;
    internal const uint KEYEVENTF_UNICODE = 0x0004;
    internal const uint KEYEVENTF_SCANCODE = 0x0008;

    // X button values
    internal const uint XBUTTON1 = 0x0001;
    internal const uint XBUTTON2 = 0x0002;

    // Hook types
    internal const int WH_KEYBOARD_LL = 13;
    internal const int WH_MOUSE_LL = 14;
    internal const int WH_KEYBOARD = 2;
    internal const int WH_MOUSE = 7;

    // Clipboard formats
    internal const uint CF_TEXT = 1;
    internal const uint CF_UNICODETEXT = 13;
    internal const uint CF_BITMAP = 2;
    internal const uint CF_DIB = 8;
    internal const uint CF_HDROP = 15;
    internal const uint CF_DIBV5 = 17;

    // Monitor flags
    internal const int MONITOR_DEFAULTTONULL = 0;

    // GDI constants
    internal const int DIB_RGB_COLORS = 0;
    internal const int BI_RGB = 0;

    // Process access rights
    internal const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    // GlobalAlloc flags
    internal const uint GMEM_MOVEABLE = 0x0002;
    internal const uint GMEM_ZEROINIT = 0x0040;
    internal const uint GHND = GMEM_MOVEABLE | GMEM_ZEROINIT;

    // WinEvent constants
    internal const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
    internal const uint EVENT_OBJECT_CREATE = 0x8000;
    internal const uint EVENT_OBJECT_DESTROY = 0x8001;
    internal const uint EVENT_OBJECT_SHOW = 0x8002;
    internal const uint EVENT_OBJECT_HIDE = 0x8003;
    internal const uint EVENT_OBJECT_NAMECHANGE = 0x800C;
    internal const uint EVENT_SYSTEM_MINIMIZESTART = 0x0016;
    internal const uint EVENT_SYSTEM_MINIMIZEEND = 0x0017;
    internal const uint WINEVENT_OUTOFCONTEXT = 0x0000;
    internal const uint WINEVENT_SKIPOWNPROCESS = 0x0002;

    // MSAA Object IDs
    internal const int OBJID_SELF = 0;
    internal const int OBJID_WINDOW = 0;
    internal const int OBJID_CLIENT = -4;
    internal const int CHILDID_SELF = 0;

    // accSelect flags (oleacc.h).
    internal const int SELFLAG_TAKEFOCUS = 0x1;
    internal const int SELFLAG_TAKESELECTION = 0x2;
    internal const int SELFLAG_EXTENDSELECTION = 0x4;
    internal const int SELFLAG_ADDSELECTION = 0x8;
    internal const int SELFLAG_REMOVESELECTION = 0x10;

    // PrintWindow flags
    internal const uint PW_CLIENTONLY = 0x1;
    internal const uint PW_RENDERFULLCONTENT = 0x2;

    // Virtual screen metrics
    internal const int SM_XVIRTUALSCREEN = 76;
    internal const int SM_YVIRTUALSCREEN = 77;
    internal const int SM_CXVIRTUALSCREEN = 78;
    internal const int SM_CYVIRTUALSCREEN = 79;

    // Message waits
    internal const uint PM_NOREMOVE = 0x0000;
    internal const uint PM_REMOVE = 0x0001;
    internal const uint QS_ALLINPUT = 0x04FF;
    internal const uint MWMO_INPUTAVAILABLE = 0x0004;
    internal const uint INFINITE = 0xFFFFFFFF;
}
