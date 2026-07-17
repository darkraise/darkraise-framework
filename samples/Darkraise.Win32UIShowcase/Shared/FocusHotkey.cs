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
        window.PreviewKeyDown += pressed =>
        {
            if (pressed != chord)
                return false;
            window.SetFocus(target, focusVisible: true);
            return true;
        };
}
