namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

public class Divider : Control
{
    public Divider() { UsesBoxModel = true; }

    public Orientation Orientation { get; set; } = Orientation.Horizontal;

    protected override BoxStyle ComputeBoxStyle() => BoxStyle.Default;

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        if (Orientation == Orientation.Horizontal)
            Renderer.DrawDivider(ctx,
                contentArea.X, contentArea.Y + contentArea.Height / 2f,
                contentArea.X + contentArea.Width, contentArea.Y + contentArea.Height / 2f);
        else
            Renderer.DrawDivider(ctx,
                contentArea.X + contentArea.Width / 2f, contentArea.Y,
                contentArea.X + contentArea.Width / 2f, contentArea.Y + contentArea.Height);
    }

    protected internal override void OnPaint(PaintEventArgs e)
    {
        var w = e.ClipBounds.Width;
        var h = e.ClipBounds.Height;
        OnPaintContent(e.Context, new Layout.Rectangle(0, 0, w, h));
    }

    public override Size MeasureOverride(Size available) =>
        Orientation == Orientation.Horizontal
            ? new Size(available.Width, Height > 0 ? Height : 1)
            : new Size(Width > 0 ? Width : 1, available.Height);
}
