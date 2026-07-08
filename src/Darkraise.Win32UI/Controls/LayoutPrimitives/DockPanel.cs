namespace Darkraise.Win32UI.Controls.LayoutPrimitives;

using Darkraise.Win32UI.Layout;

/// <summary>
/// WPF-style <c>DockPanel</c>: each child docks to an edge (Top / Bottom / Left
/// / Right) consuming space in declaration order, and — when
/// <see cref="LastChildFill"/> is set — the final child fills whatever remains.
/// Children with no explicit dock default to <see cref="DockPosition.Left"/>.
/// </summary>
public class DockPanel : Panel
{
    private readonly DockLayout _dock = new() { DefaultPosition = DockPosition.Left, LastChildFill = true };

    public DockPanel() => Layout = _dock;

    /// <summary>When true (default), the last child fills the remaining space.</summary>
    public bool LastChildFill
    {
        get => _dock.LastChildFill;
        set
        {
            if (_dock.LastChildFill == value)
                return;
            _dock.LastChildFill = value;
            RequestHostLayout();
            Invalidate();
        }
    }

    public void SetDock(Control child, DockPosition position)
    {
        if (_dock.GetDockPosition(child) == position)
            return;
        _dock.SetDockPosition(child, position);
        RequestHostLayout();
        Invalidate();
    }

    public DockPosition GetDock(Control child) => _dock.GetDockPosition(child);
}
