using System.Runtime.InteropServices;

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

    /// <summary>
    /// For a driven process that must put nothing on screen: popup windows (popovers, dropdowns, tooltips, menus,
    /// notification banners) are created and run as usual, but are never made visible. They are top-level windows of
    /// their own, so hiding the window they belong to does not hide them. Off by default: an app whose window starts
    /// hidden (one that lives in the tray) still wants its menus seen.
    /// </summary>
    public static bool DrivenPopupsOffScreen { get; set; }

    /// <summary>
    /// For a process driven by posted input: the pointer's position in screen pixels, or null to ask the real cursor.
    /// A posted mouse message does not move the cursor, so whatever reads it (a tooltip anchored to the pointer, a
    /// context menu opening under it) would follow the person's mouse instead of the driver's. Null by default.
    /// </summary>
    public static Func<(int X, int Y)?>? DrivenCursorPosition { get; set; }

    private static readonly byte[] DrivenState = new byte[256];

    /// <summary>
    /// Writes the driven modifiers into the thread's key state just before a key message is translated and handled:
    /// TranslateMessage and native edit fields read that state, not <see cref="DrivenKeyState"/>, and it can change
    /// under the driver between posting a key and its turn in the queue.
    /// </summary>
    internal static void ApplyDrivenKeys()
    {
        if (DrivenKeyState is not { } driven || !GetKeyboardState(DrivenState))
            return;
        bool changed = false;
        foreach (int vk in (ReadOnlySpan<int>)[0x10, 0x11, 0x12, 0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5])
        {
            if (driven(vk) is not { } down)
                continue;
            byte value = (byte)((DrivenState[vk] & 0x01) | (down ? 0x80 : 0));
            if (value != DrivenState[vk])
            {
                DrivenState[vk] = value;
                changed = true;
            }
        }

        if (changed)
            _ = SetKeyboardState(DrivenState);
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetKeyboardState([Out] byte[] state);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetKeyboardState([In] byte[] state);
}
