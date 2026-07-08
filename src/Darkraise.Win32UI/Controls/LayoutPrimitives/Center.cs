namespace Darkraise.Win32UI.Controls.LayoutPrimitives;

using Darkraise.Win32UI.Layout;

/// <summary>
/// Single-child container that centers its content on both axes. Implemented
/// as a <see cref="Stack"/> with <see cref="StackJustify.Center"/> and
/// <see cref="StackAlign.Center"/> — using the existing layout machinery
/// avoids duplicating measure/arrange code.
/// </summary>
/// <remarks>
/// The web template's <c>Center</c> accepts an <c>inline</c> flag (renders
/// inline-flex instead of flex) and a <c>minHeight</c> hint (None/Screen/Full).
/// In Win32UI:
/// <list type="bullet">
///   <item><c>Inline</c> toggles the orientation between vertical and horizontal
///   — the visual effect is the same when a single child is centered.</item>
///   <item><c>MinHeight</c> hints translate to forcing the control to fill its
///   parent (<c>Screen</c>/<c>Full</c>) or to its content size (<c>None</c>).
///   In retained mode there is no notion of <c>100vh</c>, so <c>Screen</c>
///   and <c>Full</c> both expand to the parent's bounds.</item>
/// </list>
/// </remarks>
public class Center : Panel
{
    public enum CenterMinHeight
    {
        None,
        Screen,
        Full,
    }

    private bool _inline;
    private CenterMinHeight _minHeight = CenterMinHeight.None;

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

    /// <summary>
    /// Min-height hint. <see cref="CenterMinHeight.Screen"/>/<see cref="CenterMinHeight.Full"/>
    /// expand the control to its parent's bounds so the centered child has
    /// room. Web template's "100vh" semantics don't apply in retained mode.
    /// </summary>
    public CenterMinHeight MinHeight
    {
        get => _minHeight;
        set
        {
            if (_minHeight == value)
                return;
            _minHeight = value;
            InvalidateBoxStyle();
            RequestHostLayout();
        }
    }
}
