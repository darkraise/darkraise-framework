namespace Darkraise.Win32UI.Core;

/// <summary>
/// An open overlay (on <see cref="InputRouter"/>'s Esc-dismissal stack) that additionally accepts
/// forwarded in-menu navigation keys. Alongside the base interface's Esc handling, the router
/// forwards arrows / Home / End / Enter / Space and typed characters to the topmost such overlay.
/// Implemented by the root <see cref="Controls.MenuPopup"/> (handles directly) and by
/// <see cref="Controls.Popover"/> (forwards to its content when the content is an
/// <see cref="IMenuKeyboardTarget"/>; a generic form-hosting popover returns <c>false</c>, so
/// forms keep their own key handling).
/// </summary>
internal interface IKeyboardNavigableOverlay : IDismissibleOverlay
{
    /// <summary>Handle a forwarded navigation key; return <c>true</c> if consumed.</summary>
    bool HandleNavigationKey(int keyCode);

    /// <summary>Handle a forwarded character (type-ahead); return <c>true</c> if consumed.</summary>
    bool HandleNavigationChar(char c);

    /// <summary>
    /// True when this overlay is an active menu keyboard target — the owner window's WM_KEYDOWN /
    /// WM_CHAR then bypass the focused-TextBox EDIT-divert so an open menu, not a focused field's
    /// native EDIT, receives arrows / type-ahead (e.g. a context menu opened with Shift+F10 over a
    /// focused field).
    /// </summary>
    bool IsMenuKeyboardTarget { get; }
}
