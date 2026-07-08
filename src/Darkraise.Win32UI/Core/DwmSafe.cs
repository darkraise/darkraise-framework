namespace Darkraise.Win32UI.Core;

/// <summary>
/// Guards <c>DwmSetWindowAttribute</c> calls that use Windows-11-only attributes (IDs 33+:
/// corner preference, border/caption/text color). Windows 10 rejects them with E_INVALIDARG,
/// so the framework's Windows 10 floor is a defined no-op that keeps the stock DWM frame.
/// </summary>
internal static class DwmSafe
{
    internal static bool IsWindows11OrGreater { get; } = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000);

    internal static int SetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size) =>
        attribute >= NativeConstants.DWMWA_WINDOW_CORNER_PREFERENCE && !IsWindows11OrGreater
            ? 0
            : NativeMethods.DwmSetWindowAttribute(hwnd, attribute, ref value, size);

    internal static int SetWindowAttribute(IntPtr hwnd, int attribute, ref uint value, int size) =>
        attribute >= NativeConstants.DWMWA_WINDOW_CORNER_PREFERENCE && !IsWindows11OrGreater
            ? 0
            : NativeMethods.DwmSetWindowAttribute(hwnd, attribute, ref value, size);
}
