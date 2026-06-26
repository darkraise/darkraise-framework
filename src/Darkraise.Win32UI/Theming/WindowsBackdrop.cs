namespace Darkraise.Win32UI.Theming;

using Darkraise.Win32UI.Core;

/// <summary>
/// Windows 11 Mica system-backdrop helpers. Every call is a safe no-op on an OS that does not support
/// the effect, so callers never need their own version guard.
/// </summary>
public static class WindowsBackdrop
{
    // Windows 11 RTM is build 22000. The documented DWMWA_SYSTEMBACKDROP_TYPE lands at 22621 (22H2);
    // the legacy DWMWA_MICA_EFFECT toggle covers the 22000–22620 window.
    private const int Win11Build = 22000;
    private const int SystemBackdropBuild = 22621;

    /// <summary>True when the running OS can render a Mica system backdrop (Windows 11 or later).</summary>
    public static bool IsMicaSupported { get; } = OperatingSystem.IsWindowsVersionAtLeast(10, 0, Win11Build);

    /// <summary>
    /// Enable or disable the Mica system backdrop on a window. No-op when <see cref="IsMicaSupported"/>
    /// is false or <paramref name="hwnd"/> is null. Uses the documented backdrop attribute on 22621+ and
    /// the legacy Mica toggle on earlier Windows 11 builds.
    /// </summary>
    public static void ApplyMica(IntPtr hwnd, bool enable)
    {
        if (hwnd == IntPtr.Zero || !IsMicaSupported)
            return;

        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, SystemBackdropBuild))
        {
            int backdrop = enable ? NativeConstants.DWMSBT_MAINWINDOW : NativeConstants.DWMSBT_NONE;
            NativeMethods.DwmSetWindowAttribute(hwnd, NativeConstants.DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, sizeof(int));
        }
        else
        {
            int on = enable ? 1 : 0;
            NativeMethods.DwmSetWindowAttribute(hwnd, NativeConstants.DWMWA_MICA_EFFECT, ref on, sizeof(int));
        }
    }
}
