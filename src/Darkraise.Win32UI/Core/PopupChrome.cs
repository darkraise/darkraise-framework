namespace Darkraise.Win32UI.Core;

using Darkraise.Win32UI.Graphics;

/// <summary>
/// The DWM frame every popup HWND (<c>Popover</c>, <c>MenuPopup</c>) wears: anti-aliased rounded corners plus
/// a themed 1px border. Both attributes are Windows-11-only and degrade to the stock frame below that; see
/// <see cref="DwmSafe"/>.
/// </summary>
internal static class PopupChrome
{
    /// <summary>A token colour as DWM's COLORREF (<c>0x00BBGGRR</c> — the reverse of ARGB byte order).</summary>
    internal static uint ColorRef(Color c) => (uint)(c.R | (c.G << 8) | (c.B << 16));

    /// <summary>Round the popup's corners. Call once, at creation — nothing re-pushes this.</summary>
    internal static void RoundCorners(IntPtr handle)
    {
        if (handle == IntPtr.Zero)
            return;
        int cornerPref = NativeConstants.DWMWCP_ROUND;
        DwmSafe.SetWindowAttribute(handle, NativeConstants.DWMWA_WINDOW_CORNER_PREFERENCE, ref cornerPref, sizeof(int));
    }

    /// <summary>Replace the popup's frame border colour — the seam a live theme switch re-pushes through.</summary>
    internal static void SetBorderColor(IntPtr handle, Color border)
    {
        if (handle == IntPtr.Zero)
            return;
        uint value = ColorRef(border);
        DwmSafe.SetWindowAttribute(handle, NativeConstants.DWMWA_BORDER_COLOR, ref value, sizeof(uint));
    }
}
