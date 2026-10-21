namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;

public static partial class View
{
    /// <summary>Creates a field that records a key chord.</summary>
    public static Controls.HotkeyInput HotkeyInput(HotkeyInputMode mode = HotkeyInputMode.Default, KeySequence? value = null) =>
        new() { Mode = mode, Value = value };
}
