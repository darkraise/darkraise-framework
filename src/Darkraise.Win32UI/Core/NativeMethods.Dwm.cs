using System.Runtime.InteropServices;

namespace Darkraise.Win32UI.Core;

internal static partial class NativeMethods
{
    [LibraryImport("dwmapi.dll")]
    internal static partial int DwmGetColorizationColor(out uint color, out int opaqueBlend);

    // DWM — Desktop Window Manager for themed title bar

    [LibraryImport("dwmapi.dll")]
    internal static partial int DwmSetWindowAttribute(IntPtr hwnd, int dwAttribute, ref int pvAttribute, int cbAttribute);

    [LibraryImport("dwmapi.dll")]
    internal static partial int DwmSetWindowAttribute(IntPtr hwnd, int dwAttribute, ref uint pvAttribute, int cbAttribute);

    // UxTheme — for themed scrollbars
    [LibraryImport("uxtheme.dll", SetLastError = true)]
    internal static partial int SetWindowTheme(
        IntPtr hwnd,
        [MarshalAs(UnmanagedType.LPWStr)] string? pszSubAppName,
        [MarshalAs(UnmanagedType.LPWStr)] string? pszSubIdList
    );

    // Undocumented UxTheme ordinal 135 — SetPreferredAppMode
    // Enables dark mode for common controls (scrollbars, menus, etc.)
    // 0 = Default, 1 = AllowDark, 2 = ForceDark, 3 = ForceLight, 4 = Max
    [LibraryImport("uxtheme.dll", EntryPoint = "#135")]
    internal static partial int SetPreferredAppMode(int mode);

    // Undocumented UxTheme ordinal 136 — FlushMenuThemes
    [LibraryImport("uxtheme.dll", EntryPoint = "#136")]
    internal static partial void FlushMenuThemes();
}
