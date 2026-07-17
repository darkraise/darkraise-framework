namespace Darkraise.Win32UIShowcase.Shared;

using Darkraise.Win32UI.Controls;

/// <summary>
/// Window-scoped shortcut wiring over the <see cref="Window.PreviewKeyDown"/> seam
/// (shared doc §2.7): on the given chord, keyboard focus moves to the target input
/// and the key is marked handled.
/// </summary>
public static class FocusHotkey
{
    public static void Attach(Window window, KeyChord chord, Control target) =>
        window.PreviewKeyDown += CreateHandler(window, chord, target);

    /// <summary>
    /// The handler <see cref="Attach"/> subscribes. A chord already focused on its target is
    /// left unhandled — an unmodified key hotkey (Settings' "/") must still type into the
    /// target once it has focus.
    /// </summary>
    public static Func<KeyChord, bool> CreateHandler(Window window, KeyChord chord, Control target) =>
        pressed =>
        {
            if (pressed != chord || target.IsFocused)
                return false;
            window.SetFocus(target, focusVisible: true);
            return true;
        };
}
