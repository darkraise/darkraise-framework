namespace Darkraise.Win32UI.Core;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

/// <summary>
/// The DWM frame every popup HWND (<c>Popover</c>, <c>MenuPopup</c>) wears: anti-aliased rounded corners plus
/// a themed 1px border. Both attributes are Windows-11-only and degrade to the stock frame below that; see
/// <see cref="DwmSafe"/>.
/// </summary>
internal static class PopupChrome
{
    /// <summary>A token colour as DWM's COLORREF (<c>0x00BBGGRR</c> — the reverse of ARGB byte order).</summary>
    internal static uint ColorRef(Color c) => (uint)(c.R | (c.G << 8) | (c.B << 16));

    /// <summary>
    /// Map the theme's <see cref="Radius"/> axis onto DWM's <c>DWM_WINDOW_CORNER_PREFERENCE</c> enum. DWM
    /// exposes only four corner shapes — none finer than "small" or "full" — so this mapping is lossy by OS
    /// design: <see cref="Radius.Rounded"/> and <see cref="Radius.Pill"/> both resolve to <c>DWMWCP_ROUND</c>
    /// because there is no larger DWM corner to give Pill its own, more generous curve. An exact per-pixel
    /// match would need a self-drawn rounded surface (a layered window or window region) instead of this
    /// system frame attribute — out of scope for the popup chrome as it stands today.
    /// </summary>
    // Explicit switch with a throwing discard — so a fifth Radius member can't silently round to
    // DWMWCP_ROUND; adding one forces a deliberate arm here instead of being absorbed unnoticed.
    internal static int CornerPreferenceFor(Radius radius) =>
        radius switch
        {
            Radius.Sharp => NativeConstants.DWMWCP_DONOTROUND,
            Radius.Subtle => NativeConstants.DWMWCP_ROUNDSMALL,
            Radius.Rounded => NativeConstants.DWMWCP_ROUND,
            Radius.Pill => NativeConstants.DWMWCP_ROUND,
            _ => throw new ArgumentOutOfRangeException(nameof(radius)),
        };

    /// <summary>
    /// Round the popup's corners to match the active <see cref="Radius"/> axis. Called at open (reading the
    /// live theme, not a captured value) and re-called on every subsequent theme change so a Radius edit
    /// made while the popup is still open takes effect immediately instead of on the next open.
    /// </summary>
    internal static void RoundCorners(IntPtr handle, Radius radius)
    {
        if (handle == IntPtr.Zero)
            return;
        int cornerPref = CornerPreferenceFor(radius);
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
