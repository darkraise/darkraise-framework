namespace Darkraise.Win32UI.Controls.LayoutPrimitives;

using Darkraise.Win32UI.Layout;

/// <summary>
/// WPF-style <c>WrapPanel</c>: children flow along the main axis and wrap to a
/// new line (or column, when <see cref="Orientation"/> is vertical) once the
/// current one is full.
/// </summary>
public class WrapPanel : Panel
{
    private Orientation _orientation = Orientation.Horizontal;
    private int _hSpacing = 8;
    private int _vSpacing = 8;

    public WrapPanel() => Layout = BuildLayout();

    public Orientation Orientation
    {
        get => _orientation;
        set
        {
            _orientation = value;
            Rebuild();
        }
    }

    /// <summary>Horizontal gap between items on the same line.</summary>
    public int HSpacing
    {
        get => _hSpacing;
        set
        {
            _hSpacing = value;
            Rebuild();
        }
    }

    /// <summary>Vertical gap between wrapped lines.</summary>
    public int VSpacing
    {
        get => _vSpacing;
        set
        {
            _vSpacing = value;
            Rebuild();
        }
    }

    private FlowLayout BuildLayout() => new(_hSpacing, _vSpacing) { Orientation = _orientation };

    private void Rebuild()
    {
        Layout = BuildLayout();
        if (IsVisualNode)
            PerformLayout();
    }
}
