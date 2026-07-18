namespace Darkraise.Win32UI.Controls;

/// <summary>Keyboard modifier state carried on input event args. FX-03.</summary>
[Flags]
public enum KeyModifiers
{
    None = 0,
    Ctrl = 1,
    Shift = 2,
    Alt = 4,
}
