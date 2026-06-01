namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Header bar building block — mirrors the web template's
/// <c>&lt;LayoutHeader&gt;</c>. Renders BrandLogo on the left, free
/// content in the middle, and right-aligned controls (UserMenu /
/// NotificationBell) on the right.
/// </summary>
public class LayoutHeader : Panel
{
    public LayoutHeader()
    {
        Surface = SurfaceLevel.Header;
        Padding = new Padding(16, 0);
        Layout = new StackLayout(Orientation.Horizontal, 16) { Align = StackAlign.Center };
        ShowBorder = false;
    }

    public new LayoutHeader Add(Control control)
    {
        base.Add(control);
        return this;
    }
}
