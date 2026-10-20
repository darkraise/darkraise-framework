using System.Runtime.InteropServices;

namespace Darkraise.Win32UI.Automation.Interop;

internal static partial class NativeMethods
{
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

    // Tray icon callback messages
    internal const uint NIN_SELECT = 0x0400; // WM_USER

    // LoadImage constants
    internal const uint IMAGE_ICON = 1;
    internal const uint LR_DEFAULTSIZE = 0x00000040;
    internal const uint LR_SHARED = 0x00008000;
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
