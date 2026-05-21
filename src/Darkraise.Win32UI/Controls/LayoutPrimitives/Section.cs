namespace Darkraise.Win32UI.Controls.LayoutPrimitives;

using Darkraise.Win32UI.Layout;

/// <summary>
/// Vertical section wrapper — mirrors the web template's <c>&lt;Section&gt;</c>.
/// Lays its children out as a vertical Stack with a configurable spacing
/// ladder and an optional 1px theme-aware border.
/// </summary>
public class Section : Panel
{
    public enum SectionSpacing { None, Sm, Md, Lg, Xl, Density }

    private SectionSpacing _spacing = SectionSpacing.Md;

    public Section()
    {
        Layout = BuildLayout();
    }

    public SectionSpacing Spacing
    {
        get => _spacing;
        set
        {
            _spacing = value;
            Layout = BuildLayout();
            if (IsVisualNode) PerformLayout();
        }
    }

    /// <summary>Toggle a 1px theme-aware border (uses <see cref="Panel.ShowBorder"/>).</summary>
    public bool Bordered
    {
        get => ShowBorder;
        set { ShowBorder = value; InvalidateBoxStyle(); }
    }

    private StackLayout BuildLayout() => new(Orientation.Vertical, ResolveSpacing(_spacing));

    private int ResolveSpacing(SectionSpacing s) => s switch
    {
        SectionSpacing.None    => 0,
        SectionSpacing.Sm      => 16,
        SectionSpacing.Md      => 32,
        SectionSpacing.Lg      => 48,
        SectionSpacing.Xl      => 64,
        SectionSpacing.Density => Tokens.ContainerPadding * 2,
        _                      => 32,
    };

    protected internal override void OnThemeChanged()
    {
        if (_spacing == SectionSpacing.Density)
        {
            Layout = BuildLayout();
            if (IsVisualNode) PerformLayout();
        }
        base.OnThemeChanged();
    }
}
