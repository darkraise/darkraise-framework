namespace Darkraise.Win32UIShowcase.Shared;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

/// <summary>
/// Fixed 1×N vertical hairline for toolbar/selection-bar rows (shared doc §2.10).
/// Mandatory instead of a vertical <c>Divider</c>, whose unbounded height blanks
/// auto-height scroll rows.
/// </summary>
public static class ToolbarSeparator
{
    public static Control Build(int height) => new Hairline { Height = height };

    private sealed class Hairline : Control
    {
        public Hairline() => IsHitTestVisible = false;

        // Painted as content, not via ComputeBoxStyle: a raw Control's box style never
        // reaches the renderer (UsesBoxModel is off), which left this hairline invisible.
        protected override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
        {
            ctx.FillRectangle(0, 0, Width, Height, Tokens.BorderSubtle);
        }

        public override Size MeasureOverride(Size available) => new(1, Height);
    }
}
