namespace Darkraise.Win32UI.Controls;

/// <summary>
/// Mobile-only navigation drawer — mirrors the web template's
/// <c>&lt;MobileDrawer&gt;</c>. In a desktop framework this is just a
/// thin alias on <see cref="Drawer"/> with the side defaulted to left.
/// </summary>
/// <remarks>
/// The web template uses MobileDrawer to swap from a desktop sidebar
/// to a hamburger-triggered drawer at narrow viewports. Win32UI has no
/// concept of mobile viewports; this alias exists so call sites
/// porting from the web don't need a rename.
/// </remarks>
public class MobileDrawer : Drawer
{
    public MobileDrawer()
    {
        Side = DrawerSide.Left;
        Extent = 280;
    }
}
