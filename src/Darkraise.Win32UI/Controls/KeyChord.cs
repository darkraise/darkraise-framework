namespace Darkraise.Win32UI.Controls;

/// <summary>
/// A key press together with its modifier state, delivered by
/// <see cref="Window.PreviewKeyDown"/> so apps can implement global shortcuts
/// (e.g. Ctrl+Shift+P) without P/Invoking the modifier state themselves.
/// <see cref="KeyCode"/> is the Win32 virtual-key code.
/// </summary>
public readonly record struct KeyChord(int KeyCode, bool Ctrl, bool Shift, bool Alt);
