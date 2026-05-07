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

    protected override BoxStyle ComputeBoxStyle() => new()
    {
        Background = Tokens.SurfaceHeader,
    };

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        // Bottom border
        ctx.DrawLine(0, contentArea.Height - 1, contentArea.Width, contentArea.Height - 1, Tokens.BorderSubtle);
    }

    protected internal override void OnPaint(PaintEventArgs e)
    {
        // HWND fallback: paint box chrome manually, then content
        var style = CurrentBoxStyle;
        var w = e.ClipBounds.Width;
        var h = e.ClipBounds.Height;

        if (style.Background.HasValue)
            e.Context.FillRectangle(0, 0, w, h, style.Background.Value);

        OnPaintContent(e.Context, new Layout.Rectangle(0, 0, w, h));
    }

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        InvalidateBoxStyle();
    }

    public override Size MeasureOverride(Size available) =>
        new(available.Width, Height > 0 ? Height : Tokens.ControlHeight + 8);
}
