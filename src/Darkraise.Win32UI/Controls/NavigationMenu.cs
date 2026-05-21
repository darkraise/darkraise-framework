namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Layout;

/// <summary>
/// Horizontal site navigation with hover-revealed submenus — mirrors
/// the web template's <c>&lt;NavigationMenu&gt;</c>. Conceptually a
/// horizontal Stack of top-level entries, each optionally hosting a
/// <see cref="HoverCard"/> with a richer submenu Content.
/// </summary>
/// <remarks>
/// First-cut: just the horizontal Stack scaffold. Per-entry hover-card
/// submenus are app-side compositions today; a dedicated <c>NavItem</c>
/// type that auto-wires the hover behaviour lands in a follow-up.
/// </remarks>
public class NavigationMenu : Panel
{
    public NavigationMenu()
    {
        Padding = new Padding(0);
        Layout = new StackLayout(Orientation.Horizontal, 16) { Align = StackAlign.Center };
    }
}
