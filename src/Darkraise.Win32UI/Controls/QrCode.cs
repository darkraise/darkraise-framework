namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// QR code display — placeholder for the web template's
/// <c>&lt;QrCode&gt;</c>. Renders a simulated 21x21 module grid based on
/// the <see cref="Text"/> input's hash. NOT a valid scannable QR — a
/// real Reed-Solomon encoder hasn't been wired in.
/// </summary>
/// <remarks>
/// A real QR encoder (ZXing.Net or hand-rolled) is a substantial
/// addition that ships separately. The hash-pattern stub gives apps
/// the visual placeholder while real encoding is pending.
/// </remarks>
public class QrCode : Control
{
    public QrCode()
    {
        UsesBoxModel = true;
    }

    public string Text { get; set; } = "";
    public int ModuleSize { get; set; } = 6;
    public int GridSize { get; set; } = 21;

    protected override BoxStyle ComputeBoxStyle() => new() { Background = new Color(255, 255, 255) };

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        // Deterministic pseudo-random pattern from text hash — visually
        // distinct per input but not a real QR matrix.
        int seed = Text.GetHashCode();
        var rng = new System.Random(seed);
        for (int y = 0; y < GridSize; y++)
        {
            for (int x = 0; x < GridSize; x++)
            {
                if (rng.Next(2) == 0)
                    continue;
                ctx.FillRectangle(
                    contentArea.X + x * ModuleSize,
                    contentArea.Y + y * ModuleSize,
                    ModuleSize,
                    ModuleSize,
                    new Color(0, 0, 0)
                );
            }
        }
        // Three corner alignment markers — these are the hallmark of a QR
        // visual identity, so we draw them solidly to make the placeholder
        // legible as "this is meant to be a QR code".
        DrawFinder(ctx, contentArea.X, contentArea.Y);
        DrawFinder(ctx, contentArea.X + (GridSize - 7) * ModuleSize, contentArea.Y);
        DrawFinder(ctx, contentArea.X, contentArea.Y + (GridSize - 7) * ModuleSize);
    }

    private void DrawFinder(IDrawingContext ctx, float x, float y)
    {
        int ms = ModuleSize;
        ctx.FillRectangle(x, y, ms * 7, ms * 7, new Color(0, 0, 0));
        ctx.FillRectangle(x + ms, y + ms, ms * 5, ms * 5, new Color(255, 255, 255));
        ctx.FillRectangle(x + ms * 2, y + ms * 2, ms * 3, ms * 3, new Color(0, 0, 0));
    }

    public override Layout.Size MeasureOverride(Layout.Size available)
    {
        int side = GridSize * ModuleSize;
        return new Layout.Size(HasExplicitWidth ? Width : side, HasExplicitHeight ? Height : side);
    }

    public override void ArrangeOverride(Layout.Rectangle bounds)
    {
        // The module grid is a fixed side length on a solid white background, so a wider
        // box just paints blank quiet-zone. Cap to the natural (or explicit) size so a
        // stretching parent can't spread the code full-width.
        int side = GridSize * ModuleSize;
        int w = HasExplicitWidth ? Width : side;
        int h = HasExplicitHeight ? Height : side;
        base.ArrangeOverride(new Layout.Rectangle(bounds.X, bounds.Y, Math.Min(bounds.Width, w), Math.Min(bounds.Height, h)));
    }
}
