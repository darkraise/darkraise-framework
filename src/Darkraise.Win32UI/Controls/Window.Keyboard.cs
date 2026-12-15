namespace Darkraise.Win32UI.Controls;

/// <summary>What a window offers people who work by keyboard alone.</summary>
public partial class Window
{
    /// <summary>
    /// The virtual-key code that shows a pointer moved by keys, for work that is otherwise done by dragging; 0 (the
    /// default) offers none. The pointer starts in the middle of the focused control. Arrows move it by 8 units (Shift 40,
    /// Ctrl 1), Space presses and releases the left button and Insert the right one, each with the modifiers held at the
    /// press; Enter clicks, twice for a double click, and the Menu key clicks right; Page Up and Page Down turn the wheel;
    /// Home goes back to the middle; Esc gives up a pressed gesture, then leaves, as the key itself does. Every other key
    /// goes where it went before. Applies to every window of the app.
    /// </summary>
    public static int KeyboardPointerKey { get; set; }

    /// <summary>
    /// Whether a key or mouse button is down, as the framework's own controls read it: a pointer moved by keys
    /// (<see cref="KeyboardPointerKey"/>) and a driver (<see cref="DrivenKeyState"/>) answer for the keys they stand in for.
    /// </summary>
    public static bool IsKeyDown(int virtualKey) => Core.InputState.IsKeyDown(virtualKey);

    /// <summary>Where the pointer moved by keys stands in this window, in its units, or null while it is off.</summary>
    public (int X, int Y)? KeyboardPointer => _inputRouter?.KeyboardPointer;

    /// <summary>Whether the pointer moved by keys holds a button down.</summary>
    public bool KeyboardPointerPressed => _inputRouter?.KeyboardPointerPressed == true;

    /// <summary>Whether the last thing done in this window was a key, not a click: focus the app then moves shows its ring.</summary>
    public bool LastInputWasKey => _inputRouter?.LastInputWasKeyboard == true;

    /// <summary>The controls Tab stops at inside <paramref name="within"/>, in its order: for an app's own way to jump between parts of a window.</summary>
    public static IReadOnlyList<Control> TabStops(Control within) => Core.FocusManager.GetFocusableControls(within);

    /// <summary>
    /// When the focused control is hidden or taken out of this window, the control now nearest to its place takes the
    /// focus, so that a keyboard user goes on where they were. Off by default: the focus is then simply gone.
    /// </summary>
    public bool KeepsFocusPlace { get; set; }
}
