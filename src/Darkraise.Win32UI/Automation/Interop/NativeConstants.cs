namespace Darkraise.Win32UI.Automation.Interop;

internal static class NativeConstants
{
    // Window Messages
    internal const int WM_NULL = 0x0000;
    internal const uint WM_CLOSE = 0x0010;
    internal const int WM_QUIT = 0x0012;
    internal const uint WM_GETTEXT = 0x000D;
    internal const uint WM_GETTEXTLENGTH = 0x000E;
    internal const uint WM_SETTEXT = 0x000C;
    internal const uint WM_KEYDOWN = 0x0100;
    internal const uint WM_KEYUP = 0x0101;
    internal const uint WM_SYSKEYDOWN = 0x0104;
    internal const uint WM_SYSKEYUP = 0x0105;
    internal const uint WM_CHAR = 0x0102;
    internal const uint WM_SYSCHAR = 0x0106;
    internal const uint WM_LBUTTONDOWN = 0x0201;
    internal const uint WM_LBUTTONUP = 0x0202;
    internal const uint WM_LBUTTONDBLCLK = 0x0203;
    internal const uint WM_RBUTTONDOWN = 0x0204;
    internal const uint WM_RBUTTONUP = 0x0205;
    internal const uint WM_RBUTTONDBLCLK = 0x0206;
    internal const uint WM_MBUTTONDOWN = 0x0207;
    internal const uint WM_MBUTTONUP = 0x0208;
    internal const uint WM_MBUTTONDBLCLK = 0x0209;
    internal const uint WM_MOUSEWHEEL = 0x020A;
    internal const uint WM_MOUSEMOVE = 0x0200;
    internal const int WM_HOTKEY = 0x0312;
    internal const uint WM_COPY = 0x0301;
    internal const uint WM_CUT = 0x0300;
    internal const uint WM_PASTE = 0x0302;
    internal const uint WM_COMMAND = 0x0111;
    internal const uint WM_ACTIVATE = 0x0006;
    internal const uint WM_ACTIVATEAPP = 0x001C;
    internal const uint WM_SETFOCUS = 0x0007;
    internal const uint WM_KILLFOCUS = 0x0008;
    internal const int WM_SHOWWINDOW = 0x0018;
    internal const int WM_WINDOWPOSCHANGING = 0x0046;
    internal const int WM_WINDOWPOSCHANGED = 0x0047;

    // ShowWindow commands
    internal const int SW_HIDE = 0;
    internal const int SW_SHOWNORMAL = 1;
    internal const int SW_SHOWMINIMIZED = 2;
    internal const int SW_SHOWMAXIMIZED = 3;
    internal const int SW_SHOWNOACTIVATE = 4;
    internal const int SW_SHOW = 5;
    internal const int SW_MINIMIZE = 6;
    internal const int SW_SHOWMINNOACTIVE = 7;
    internal const int SW_SHOWNA = 8;
    internal const int SW_RESTORE = 9;
    internal const int SW_SHOWDEFAULT = 10;
    internal const int SW_FORCEMINIMIZE = 11;

    // Window Styles
    internal const uint WS_OVERLAPPED = 0x00000000;
    internal const uint WS_POPUP = 0x80000000;
    internal const uint WS_CHILD = 0x40000000;
    internal const uint WS_MINIMIZE = 0x20000000;
    internal const uint WS_VISIBLE = 0x10000000;
    internal const uint WS_DISABLED = 0x08000000;
    internal const uint WS_MAXIMIZE = 0x01000000;
    internal const uint WS_CAPTION = 0x00C00000;
    internal const uint WS_BORDER = 0x00800000;
    internal const uint WS_SYSMENU = 0x00080000;
    internal const uint WS_THICKFRAME = 0x00040000;
    internal const uint WS_MINIMIZEBOX = 0x00020000;
    internal const uint WS_MAXIMIZEBOX = 0x00010000;

    // Extended Window Styles
    internal const uint WS_EX_TOPMOST = 0x00000008;
    internal const uint WS_EX_TRANSPARENT = 0x00000020;
    internal const uint WS_EX_TOOLWINDOW = 0x00000080;
    internal const uint WS_EX_APPWINDOW = 0x00040000;
    internal const uint WS_EX_LAYERED = 0x00080000;
    internal const uint WS_EX_NOACTIVATE = 0x08000000;

    // GetWindowLong indices
    internal const int GWL_STYLE = -16;
    internal const int GWL_EXSTYLE = -20;
    internal const int GWL_WNDPROC = -4;
    internal const int GWLP_HINSTANCE = -6;
    internal const int GWLP_HWNDPARENT = -8;
    internal const int GWLP_ID = -12;

    // SetWindowPos flags
    internal const uint SWP_NOSIZE = 0x0001;
    internal const uint SWP_NOMOVE = 0x0002;
    internal const uint SWP_NOZORDER = 0x0004;
    internal const uint SWP_NOACTIVATE = 0x0010;
    internal const uint SWP_SHOWWINDOW = 0x0040;
    internal const uint SWP_HIDEWINDOW = 0x0080;
    internal const uint SWP_FRAMECHANGED = 0x0020;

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

    // Monitor flags
    internal const int MONITOR_DEFAULTTONULL = 0;
    internal const uint MONITOR_DEFAULTTOPRIMARY = 1;
    internal const uint MONITOR_DEFAULTTONEAREST = 2;

    // GDI constants
    internal const uint SRCCOPY = 0x00CC0020;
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

    // PrintWindow flags
    internal const uint PW_CLIENTONLY = 0x1;
    internal const uint PW_RENDERFULLCONTENT = 0x2;

    // Virtual screen metrics
    internal const int SM_XVIRTUALSCREEN = 76;
    internal const int SM_YVIRTUALSCREEN = 77;
    internal const int SM_CXVIRTUALSCREEN = 78;
    internal const int SM_CYVIRTUALSCREEN = 79;
    internal const int SM_CXSCREEN = 0;
    internal const int SM_CYSCREEN = 1;

    // Core declares these in NativeConstants with these types; NativeMethods held them here before the merge.
    internal const uint WM_DESTROY = 0x0002;
    internal const uint WM_PAINT = 0x000F;
    internal const uint WM_ERASEBKGND = 0x0014;
    internal const uint WM_SYSCOMMAND = 0x0112;
    internal const uint WM_TIMER = 0x0113;
    internal const uint GA_ROOT = 2;
    internal const uint LWA_COLORKEY = 0x00000001;
    internal const uint LWA_ALPHA = 0x00000002;
    internal const int TRANSPARENT = 1;
    internal const int DEFAULT_CHARSET = 1;
    internal const int CLEARTYPE_QUALITY = 5;
}
