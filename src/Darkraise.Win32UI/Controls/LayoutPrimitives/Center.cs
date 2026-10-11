namespace Darkraise.Win32UI.Controls.LayoutPrimitives;

using Darkraise.Win32UI.Layout;

/// <summary>
/// Single-child container that centers its content on both axes. Implemented
/// as a <see cref="StackPanel"/> with <see cref="StackJustify.Center"/> and
/// <see cref="StackAlign.Center"/> — using the existing layout machinery
/// avoids duplicating measure/arrange code.
/// </summary>
/// <remarks>
/// The web template's <c>Center</c> accepts an <c>inline</c> flag (renders
/// inline-flex instead of flex) and a <c>minHeight</c> hint (None/Screen/Full).
/// In Win32UI, <c>Inline</c> toggles the orientation between vertical and
/// horizontal — the visual effect is the same when a single child is
/// centered. The web template's <c>minHeight</c> hint has no Win32UI
/// equivalent; use the base <see cref="Control.MinHeight"/> (an actual pixel
/// floor, wired through <see cref="Control.Measure"/>) instead.
/// </remarks>
public class Center : Panel
{
    private bool _inline;

    public Center()
    {
        Layout = new StackLayout(Orientation.Vertical) { Align = StackAlign.Center, Justify = StackJustify.Center };
    }

    /// <summary>True to lay out the (single) child along the horizontal axis instead of vertical.</summary>
    public bool Inline
    {
        get => _inline;
        set
        {
            if (_inline == value)
                return;
            _inline = value;
            Layout = new StackLayout(value ? Orientation.Horizontal : Orientation.Vertical)
            {
                Align = StackAlign.Center,
                Justify = StackJustify.Center,
            };
            RequestHostLayout();
            Invalidate();
        }
    }
}
