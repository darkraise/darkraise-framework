namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;

public class Panel : ContainerControl
{
    public Color? BackgroundColor { get; set; }
    public Color? BorderColor { get; set; }
    public int CornerRadius { get; set; }

    protected override void OnPaint(PaintEventArgs e)
    {
        var bg = BackgroundColor ?? Tokens.Surface1;
        var border = BorderColor;
        var radius = CornerRadius > 0 ? CornerRadius : 0;

        if (radius > 0)
        {
            GdiPlusRenderer.FillRoundedRect(e.Graphics, 0, 0, e.ClipBounds.Width, e.ClipBounds.Height, radius, bg);
            if (border.HasValue)
                GdiPlusRenderer.DrawRoundedRect(e.Graphics, 0, 0, e.ClipBounds.Width, e.ClipBounds.Height, radius, border.Value);
        }
        else
        {
            GdiPlusRenderer.FillRectangle(e.Graphics, 0, 0, e.ClipBounds.Width, e.ClipBounds.Height, bg);
            if (border.HasValue)
                GdiPlusRenderer.DrawRectangle(e.Graphics, 0, 0, e.ClipBounds.Width, e.ClipBounds.Height, border.Value);
        }
    }
}
