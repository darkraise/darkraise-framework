namespace Darkraise.Win32UI.Controls;

/// <summary>
/// Virtualized variant of <see cref="DropdownMenu"/>. Mirrors the web template's
/// <c>&lt;VirtualizedDropdownMenu&gt;</c>. The shared <see cref="MenuItemsView"/> now caps its
/// height at <see cref="DropdownMenu.MaxVisibleItems"/> rows, scrolls (mouse wheel + scrollbar),
/// and paints only the visible rows, so a list of thousands of items stays responsive — the
/// distinct type is kept as a clear entry point for large lists and web-template parity.
/// </summary>
public class VirtualizedDropdownMenu : DropdownMenu { }
