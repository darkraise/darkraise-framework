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

    // layout.md WrapPanel Anatomy: both gaps default to SpacingSm x SpacingSm on the token
    // ladder; an explicit consumer set wins. Null = unset, resolved live so a theme/density
    // change re-resolves via the OnThemeChanged rebuild.
    private int? _hSpacing;
    private int? _vSpacing;

    public WrapPanel() => Layout = BuildLayout();

    public Orientation Orientation
    {
        get => _orientation;
        set
        {
            if (_orientation == value)
                return;
            _orientation = value;
            Rebuild();
        }
    }

    /// <summary>Horizontal gap between items on the same line. Defaults to <c>Tokens.SpacingSm</c>.</summary>
    public int HSpacing
    {
        get => _hSpacing ?? Tokens.SpacingSm;
        set
        {
            if (_hSpacing == value)
                return;
            _hSpacing = value;
            Rebuild();
        }
    }

    /// <summary>Vertical gap between wrapped lines. Defaults to <c>Tokens.SpacingSm</c>.</summary>
    public int VSpacing
    {
        get => _vSpacing ?? Tokens.SpacingSm;
        set
        {
            if (_vSpacing == value)
                return;
            _vSpacing = value;
            Rebuild();
        }
    }

    private FlowLayout BuildLayout() => new(HSpacing, VSpacing) { Orientation = _orientation };

    private void Rebuild()
    {
        Layout = BuildLayout();
        RequestHostLayout();
        Invalidate();
    }

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        Rebuild();
    }
}
