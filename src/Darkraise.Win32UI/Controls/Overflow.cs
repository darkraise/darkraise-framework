namespace Darkraise.Win32UI.Controls;

/// <summary>
/// CSS-style overflow behaviour for a container's children (design-system.md §13.2).
/// <c>Scroll</c>/<c>Auto</c> is deliberately absent — scrolling content is <see cref="ScrollViewer"/>'s
/// own job (§13.4), not a value of this enum.
/// </summary>
public enum Overflow
{
    Visible,
    Hidden,
}
