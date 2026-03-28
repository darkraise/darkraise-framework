namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Layout;

public class Divider : Control
{
    public Orientation Orientation { get; set; } = Orientation.Horizontal;

    protected internal override void OnPaint(PaintEventArgs e)
    {
        if (Orientation == Orientation.Horizontal)
            Renderer.DrawDivider(e.Context,
                0, e.ClipBounds.Height / 2f,
                e.ClipBounds.Width, e.ClipBounds.Height / 2f);
        else
            Renderer.DrawDivider(e.Context,
                e.ClipBounds.Width / 2f, 0,
                e.ClipBounds.Width / 2f, e.ClipBounds.Height);
    }

    public override Size MeasureOverride(Size available) =>
        Orientation == Orientation.Horizontal
            ? new Size(available.Width, Height > 0 ? Height : 1)
            : new Size(Width > 0 ? Width : 1, available.Height);
}
