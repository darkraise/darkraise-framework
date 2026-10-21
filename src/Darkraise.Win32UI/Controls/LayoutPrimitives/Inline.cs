namespace Darkraise.Win32UI.Controls.LayoutPrimitives;

using Darkraise.Win32UI.Layout;

/// <summary>
/// Horizontal layout primitive — sibling to <see cref="StackPanel"/>. Inherits
/// the gap/align/justify/wrap machinery and overrides the orientation.
/// Matches the web template's <c>&lt;Inline&gt;</c> primitive
/// (defaults <c>gap="sm"</c>, <c>align="center"</c>).
/// </summary>
public class Inline : StackPanel
{
    public Inline()
    {
        // Web default: Inline centers its children on the cross-axis, with its own
        // (tighter) default gap rather than inheriting StackPanel's Density default.
        Align = StackAlign.Center;
        Gap = StackGap.Sm;
    }

    private protected override Orientation StackOrientation => Orientation.Horizontal;
}
