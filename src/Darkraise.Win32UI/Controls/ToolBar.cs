namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public class ToolBar : ContainerControl
{
    public ToolBar()
    {
        Layout = new StackLayout(Orientation.Horizontal, spacing: 2);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var w = e.ClipBounds.Width;
        var h = e.ClipBounds.Height;

        // Background
        GdiPlusRenderer.FillRectangle(e.Graphics, 0, 0, w, h, Tokens.Surface1);

        // Bottom border
        GdiPlusRenderer.DrawLine(e.Graphics, 0, h - 1, w, h - 1, Tokens.Border);
    }

    public override Size MeasureOverride(Size available) =>
        new(available.Width, Height > 0 ? Height : Tokens.ControlHeight + 8);
}
