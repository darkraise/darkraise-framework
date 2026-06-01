namespace Darkraise.Win32UI.Controls.LayoutPrimitives;

using Darkraise.Win32UI.Layout;

/// <summary>
/// WPF-style <c>Canvas</c>: positions children at absolute coordinates. Anchor
/// from the top-left via Left/Top, from the opposite edge via Right/Bottom, or
/// stretch between two edges by setting both.
/// </summary>
public class Canvas : Panel
{
    private readonly CanvasLayout _canvas = new();

    public Canvas() => Layout = _canvas;

    public void SetPosition(Control child, float? left = null, float? top = null, float? right = null, float? bottom = null)
    {
        _canvas.SetPosition(child, left, top, right, bottom);
        if (IsVisualNode)
            PerformLayout();
    }

    /// <summary>Add a child and place its top-left corner at (<paramref name="left"/>, <paramref name="top"/>).</summary>
    public void Place(Control child, float left, float top)
    {
        Add(child);
        SetPosition(child, left, top);
    }
}
