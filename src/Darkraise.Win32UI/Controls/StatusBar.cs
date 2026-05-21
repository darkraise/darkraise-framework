namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public class StatusBar : ContainerControl
{
    public StatusBar()
    {
        Layout = new StackLayout(Orientation.Horizontal, spacing: 8);
        UsesBoxModel = true;
    }

    protected override BoxStyle ComputeBoxStyle() => new()
    {
        Background = Tokens.SurfaceHeader,
    };

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        // Top border
        ctx.DrawLine(0, 0, contentArea.Width, 0, Tokens.BorderSubtle);
    }

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        InvalidateBoxStyle();
    }

    public override Size MeasureOverride(Size available) =>
        new(available.Width, Height > 0 ? Height : 28);
}
