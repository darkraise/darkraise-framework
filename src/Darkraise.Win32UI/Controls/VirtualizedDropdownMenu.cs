namespace Darkraise.Win32UI.Controls;

/// <summary>
/// Virtualized variant of <see cref="DropdownMenu"/>. Mirrors the web
/// template's <c>&lt;VirtualizedDropdownMenu&gt;</c>. Today it's a thin
/// subclass — virtualization (windowing visible rows for huge lists)
/// lands when ScrollViewer grows row-windowing support.
/// </summary>
public class VirtualizedDropdownMenu : DropdownMenu { }
