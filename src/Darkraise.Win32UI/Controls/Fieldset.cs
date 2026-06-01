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
    // Height of the legend row reserved at the top, above the children.
    private const int LegendStrip = 22;

    public Fieldset()
    {
        ShowBorder = true;
        CornerRadius = 8;
        // Extra top padding reserves a full row for the painted legend so the
        // first child never overlaps it.
        Padding = new Padding(16, 16 + LegendStrip, 16, 16);
        Layout = new StackLayout(Orientation.Vertical, 12);
    }

    public string Legend { get; set; } = "";

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        if (string.IsNullOrEmpty(Legend))
            return;
        // The children start LegendStrip pixels below contentArea.Y (reserved
        // via top padding). Paint the legend inside that reserved row so it
        // sits above the first child instead of overlapping it.
        float lx = contentArea.X;
        float ly = contentArea.Y - LegendStrip;
        ctx.DrawText(
            Legend,
            Tokens.FontFamily,
            Tokens.FontSizeSm,
            fontStyle: 1,
            Tokens.Foreground,
            lx,
            ly,
            contentArea.Width,
            18,
            hAlign: 0,
            vAlign: 1
        );
    }
}
