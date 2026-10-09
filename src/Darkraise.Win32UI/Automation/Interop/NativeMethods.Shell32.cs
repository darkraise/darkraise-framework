using System.Runtime.InteropServices;

namespace Darkraise.Win32UI.Automation.Interop;

internal static partial class NativeMethods
{
    // Tray icon - shell32.dll
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool Shell_NotifyIconW(uint dwMessage, ref NOTIFYICONDATA lpData);

    // Icon extraction - shell32.dll
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    internal static extern uint ExtractIconExW(
        string lpszFile,
        int nIconIndex,
        nint[]? phiconLarge,
        nint[]? phiconSmall,
        uint nIcons
    );

    // Icon functions - user32.dll
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool DestroyIcon(nint hIcon);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetIconInfo(nint hIcon, out ICONINFO piconinfo);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    internal static extern nint LoadImageW(nint hInst, nint name, uint type, int cx, int cy, uint fuLoad);

    [DllImport("user32.dll")]
    internal static extern nint LoadIconW(nint hInstance, nint lpIconName);

    // Shell_NotifyIcon messages
    internal const uint NIM_ADD = 0x00000000;
    internal const uint NIM_MODIFY = 0x00000001;
    internal const uint NIM_DELETE = 0x00000002;

    // NOTIFYICONDATA uFlags
    internal const uint NIF_MESSAGE = 0x00000001;
    internal const uint NIF_ICON = 0x00000002;
    internal const uint NIF_TIP = 0x00000004;

    // Tray icon callback messages
    internal const uint WM_TRAYICON = 0x8000; // WM_APP
    internal const uint NIN_SELECT = 0x0400; // WM_USER

    // LoadImage constants
    internal const uint IMAGE_ICON = 1;
    internal const uint LR_DEFAULTSIZE = 0x00000040;
    internal const uint LR_SHARED = 0x00008000;

    // Standard icon IDs
    internal static readonly nint IDI_APPLICATION = 32512;
}

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
internal struct NOTIFYICONDATA
{
    public uint CbSize;
    public nint HWnd;
    public uint UID;
    public uint UFlags;
    public uint UCallbackMessage;
    public nint HIcon;

    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
    public string SzTip;
}

[StructLayout(LayoutKind.Sequential)]
internal struct ICONINFO
{
    [MarshalAs(UnmanagedType.Bool)]
    public bool FIcon;
    public uint XHotspot;
    public uint YHotspot;
    public nint HbmMask;
    public nint HbmColor;
}
