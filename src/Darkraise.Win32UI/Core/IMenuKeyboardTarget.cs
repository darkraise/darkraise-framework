namespace Darkraise.Win32UI.Core;

/// <summary>
/// A menu surface that consumes in-menu navigation keys (arrows / Home / End / Enter / Space) and
/// typed characters (type-ahead). Implemented by the in-tree <see cref="Controls.MenuItemsView"/>
/// (which drives DropdownMenu). A <see cref="Controls.Popover"/> forwards forwarded keys to its
/// content only when the content is one of these, so a plain form-hosting popover is unaffected.
/// </summary>
internal interface IMenuKeyboardTarget
{
    /// <summary>Handle a navigation key; return <c>true</c> if consumed.</summary>
    bool HandleNavigationKey(int keyCode);

    /// <summary>Handle a typed character for type-ahead; return <c>true</c> if consumed.</summary>
    bool HandleNavigationChar(char c);
}
