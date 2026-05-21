namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

/// <summary>
/// A themed card container — Panel with the Raised surface role, border, rounded corners, and a subtle drop shadow.
/// Common pattern for grouping related content with visual separation.
/// </summary>
public class Card : Panel
{
    public Card()
    {
        Surface = SurfaceLevel.Raised;
        ShowBorder = true;
        // Defaults come from current tokens; ComputeBoxStyle re-reads them on
        // every theme/density/radius axis change so live switching reshapes
        // the card without callers refreshing properties manually.
        CornerRadius = Tokens.RadiusLg;
        Padding = new Padding(Tokens.ContainerPadding);
        Layout = new StackLayout(Orientation.Vertical, Tokens.StackGap);
    }

    protected override BoxStyle ComputeBoxStyle()
    {
        // The card's drop shadow follows the global Elevation axis at the
        // "medium" level — auto mode in the web template. Explicit
        // elevation overrides could be wired through a property later.
        var baseStyle = base.ComputeBoxStyle();
        return baseStyle with
        {
            Radius = new CornerRadius(Tokens.RadiusLg),
            Shadows = Tokens.ElevationMedium,
        };
    }

    protected internal override void OnThemeChanged()
    {
        // Re-pull CornerRadius / Padding / Layout gap from tokens so axis
        // changes flow into the property-driven base layout pass too.
        CornerRadius = Tokens.RadiusLg;
        Padding = new Padding(Tokens.ContainerPadding);
        if (Layout is StackLayout sl)
            Layout = new StackLayout(sl.Orientation, Tokens.StackGap);
        base.OnThemeChanged();
    }

    /// <summary>
    /// Override layout: when Card has explicit height and a single child,
    /// fill the child to available space (so ScrollViewer fills the Card).
    /// When multiple children, use StackLayout normally.
    /// </summary>
    public override void PerformLayout()
    {
        var ep = GetEffectivePadding();
        Rectangle bounds;

        if (IsVisualNode)
        {
            if (Width <= 0 || Height <= 0) return;
            bounds = new Rectangle(0, 0, Width, Height);
        }
        else
        {
            if (Handle == IntPtr.Zero) return;
            NativeMethods.GetClientRect(Handle, out var rect);
            bounds = new Rectangle(0, 0, rect.Width, rect.Height);
        }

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
