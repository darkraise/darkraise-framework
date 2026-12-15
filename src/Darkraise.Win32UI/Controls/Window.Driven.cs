namespace Darkraise.Win32UI.Controls;

/// <summary>Settings for a window driven by posted input (a proof harness) rather than by a person.</summary>
public partial class Window
{
    /// <summary>
    /// Whether the window asks Windows for <c>WM_MOUSELEAVE</c> when the pointer leaves it (true by default). A window
    /// driven by posted mouse messages turns it off: the real cursor is elsewhere, so Windows would report the pointer
    /// gone at once and a posted move could never leave anything hovered.
    /// </summary>
    public bool TracksMouseLeave { get; set; } = true;
}
