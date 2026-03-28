namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;

/// <summary>
/// A themed card container — Panel with Surface1 background, border, and rounded corners.
/// Common pattern for grouping related content with visual separation.
/// </summary>
public class Card : Panel
{
    public Card()
    {
        Surface = SurfaceLevel.Surface1;
        ShowBorder = true;
        CornerRadius = 8;
        Padding = new Padding(16);
        // Use vertical StackLayout so Card sizes to content when no explicit height
        Layout = new StackLayout(Orientation.Vertical, 8);
    }

    /// <summary>
    /// Override layout: when Card has explicit height and a single child,
    /// fill the child to available space (so ScrollViewer fills the Card).
    /// When multiple children, use StackLayout normally.
    /// </summary>
    public override void PerformLayout()
    {
        if (Handle == IntPtr.Zero) return;

        NativeMethods.GetClientRect(Handle, out var rect);
        var ep = GetEffectivePadding();
        var bounds = new Rectangle(0, 0, rect.Width, rect.Height);
        var inner = new Rectangle(
            ep.Left, ep.Top,
            bounds.Width - ep.Horizontal,
            bounds.Height - ep.Vertical);

        // Single child + fixed height → fill child to inner bounds
        // This lets ScrollViewer fill the Card and scroll internally
        if (HasExplicitHeight && Children.Count == 1)
        {
            Children[0].ArrangeOverride(inner);
            return;
        }

        // Multiple children → use StackLayout for content-sized layout
        if (Layout is not null)
            Layout.Arrange(Children, bounds, ep);
        else
            foreach (var child in Children)
                child.ArrangeOverride(inner);
    }
}
