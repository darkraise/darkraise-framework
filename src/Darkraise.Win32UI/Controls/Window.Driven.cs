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

    /// <summary>
    /// For a process whose windows are driven by posted input: answers whether a key is down (true or false), or
    /// null to ask the keyboard. A posted key message carries no modifier state, and the thread's key state the
    /// controls read follows the machine's real keyboard, so a key someone presses at the machine (or another
    /// program's synthesized input) would reach a driven window as a modifier the driver never pressed. The driver
    /// answers for the keys it drives instead. Null by default.
    /// </summary>
    public static Func<int, bool?>? DrivenKeyState { get; set; }
}
