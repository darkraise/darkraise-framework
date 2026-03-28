namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public class StatusBar : ContainerControl
{
    public StatusBar()
    {
        Layout = new StackLayout(Orientation.Horizontal, spacing: 8);
    }

    protected internal override void OnPaint(PaintEventArgs e)
    {
        var w = e.ClipBounds.Width;
        var h = e.ClipBounds.Height;

        // Background
        e.Context.FillRectangle(0, 0, w, h, Tokens.Surface1);

        // Top border
        e.Context.DrawLine(0, 0, w, 0, Tokens.Border);
    }

    public override Size MeasureOverride(Size available) =>
        new(available.Width, Height > 0 ? Height : 28);
}
