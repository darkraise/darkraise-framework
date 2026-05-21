namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Grouped form section with a border + caption. Mirrors the web
/// template's <c>&lt;Fieldset&gt;</c>. Renders a card-like box with the
/// Legend text rendered above the border at the top-left corner.
/// </summary>
public class Fieldset : Panel
{
    public Fieldset()
    {
        ShowBorder = true;
        CornerRadius = 8;
        Padding = new Padding(16);
        Layout = new StackLayout(Orientation.Vertical, 12);
    }

    public string Legend { get; set; } = "";

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        if (string.IsNullOrEmpty(Legend)) return;
        // Paint a small caption above the body. Doesn't break the border ring
        // (the border stays continuous); the legend is rendered with the
        // surface background filled behind it to fake the "cut-out" look.
        var (lw, _) = Renderer.MeasureText(Legend, Tokens.FontSizeSm, fontWeight: 600);
        float lx = contentArea.X + 4;
        float ly = contentArea.Y - 10;
        // Background tile so the border line behind the text reads as cut.
        ctx.FillRectangle(lx - 4, ly, (int)System.MathF.Ceiling(lw) + 8, 14, Tokens.SurfaceBase);
        ctx.DrawText(Legend, Tokens.FontFamily, Tokens.FontSizeSm, fontStyle: 1, Tokens.Foreground,
            lx, ly, (int)System.MathF.Ceiling(lw) + 4, 14, hAlign: 0, vAlign: 1);
    }
}
