namespace Darkraise.Win32UI.Core;

using Darkraise.Win32UI.Controls;

/// <summary>
/// An open overlay that participates in a window's owner-scoped Esc dismissal stack
/// (<see cref="InputRouter.PushOverlay"/> / <see cref="InputRouter.PopOverlay"/>). Implemented by
/// <see cref="Popover"/> — covering Popover/Tooltip/HoverCard/DropdownMenu, one registration per
/// open popup — and by the root <see cref="MenuPopup"/> of a Menu/ContextMenu/TabControl-overflow
/// chain; submenus below the root never register on their own.
/// </summary>
internal interface IDismissibleOverlay
{
    /// <summary>
    /// Close one Esc-worth of this overlay: the whole thing for a Popover, or just the deepest
    /// open submenu for a MenuPopup chain (the chain itself only closes once no submenu remains
    /// open). Returns the control focus should move to, or <c>null</c> to leave focus where it is
    /// — a submenu-only close, or a trigger that isn't a valid focus target.
    /// </summary>
    Control? DismissForEscape();

    /// <summary>
    /// Close at once, with no leave animation, because the owner window is being destroyed: when this returns the
    /// overlay holds no window, render target or capture registration. The window walks a snapshot of its overlay
    /// stack and empties it, so an implementation may pop itself but must rely on nothing else the router does. The
    /// default does nothing, for an overlay with no window of its own.
    /// </summary>
    void CloseNow() { }
}
