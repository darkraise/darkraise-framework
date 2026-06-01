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
            _dock.LastChildFill = value;
            if (IsVisualNode)
                PerformLayout();
        }
    }

    public void SetDock(Control child, DockPosition position)
    {
        _dock.SetDockPosition(child, position);
        if (IsVisualNode)
            PerformLayout();
    }

    public DockPosition GetDock(Control child) => _dock.GetDockPosition(child);
}
