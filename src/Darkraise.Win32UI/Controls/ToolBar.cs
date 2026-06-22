namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public class ToolBar : ContainerControl
{
    public ToolBar()
    {
        Layout = new StackLayout(Orientation.Horizontal, spacing: 2);
        UsesBoxModel = true;
    }

    protected override BoxStyle ComputeBoxStyle() =>
        new()
        {
            Background = Tokens.SurfaceHeader,
            // Bottom separator as a real box-model border (per-edge bottom thickness) rather than a
            // hand-painted DrawLine — the renderer draws it under the toolbar.
            BorderColor = Tokens.BorderSubtle,
            BorderThickness = new BorderThickness(0, 0, 0, 1),
        };

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        InvalidateBoxStyle();
    }

    public override Size MeasureOverride(Size available) =>
        new(HasExplicitWidth ? Width : available.Width, Height > 0 ? Height : Tokens.ControlHeight + 8);
}
