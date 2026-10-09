namespace Darkraise.Win32UI.Automation.Input;

/// <summary>
/// Keyboard modifier key flags.
/// </summary>
[Flags]
public enum ModifierKeys
{
    None = 0,
    Ctrl = 1,
    Shift = 2,
    Alt = 4,
    Win = 8,
}
