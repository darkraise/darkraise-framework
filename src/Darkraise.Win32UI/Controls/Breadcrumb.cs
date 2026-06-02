namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Navigation trail — mirrors the web template's <c>&lt;Breadcrumb&gt;</c>.
/// Renders an ordered list of items separated by a chevron (›). The
/// final item is the current page and renders un-clickable; earlier
/// items raise <see cref="ItemClicked"/> when clicked.
/// </summary>
public class Breadcrumb : Control
{
    public Breadcrumb()
    {
        UsesBoxModel = true;
    }

    // Chevron separator: a 14px glyph centred in an 18px slot. Shared by paint,
    // measure, and hit-test so the three stay in lock-step.
    private const float SepIcon = 14f;
    private const float SepWidth = 18f;

    public string[] Items { get; set; } = [];

    /// <summary>Fired with the index of the clicked item. The last item (current page) doesn't fire.</summary>
    public event System.Action<int>? ItemClicked;

    protected override BoxStyle ComputeBoxStyle() => BoxStyle.Default;

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        if (Items.Length == 0)
            return;
        float x = contentArea.X;
        float y = contentArea.Y;
        var fs = Tokens.FontSizeSm;
        for (int i = 0; i < Items.Length; i++)
        {
            bool isLast = i == Items.Length - 1;
            var color = isLast ? Tokens.Foreground : Tokens.ForegroundMuted;
            var (tw, _) = Renderer.MeasureText(Items[i], fs);
            ctx.DrawText(
                Items[i],
                Tokens.FontFamily,
                fs,
                fontStyle: isLast ? 1 : 0,
                color,
                x,
                y,
                (int)tw + 4,
                contentArea.Height,
                hAlign: 0,
                vAlign: 1
            );
            x += tw + 4;

            if (!isLast)
            {
                float iy = y + (contentArea.Height - SepIcon) / 2f;
                IconPainter.Stroke(
                    ctx,
                    IconKind.ChevronRight,
                    x + (SepWidth - SepIcon) / 2f,
                    iy,
                    SepIcon,
                    Tokens.ForegroundSubtle
                );
                x += SepWidth;
            }
        }
    }

    public override Layout.Size MeasureOverride(Layout.Size available)
    {
        float totalW = 0;
        var fs = Tokens.FontSizeSm;
        for (int i = 0; i < Items.Length; i++)
        {
            var (tw, _) = Renderer.MeasureText(Items[i], fs);
            totalW += tw + 4;
            if (i < Items.Length - 1)
                totalW += SepWidth;
        }
        return new Layout.Size(HasExplicitWidth ? Width : (int)System.MathF.Ceiling(totalW), HasExplicitHeight ? Height : 20);
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        if (Items.Length == 0)
        {
            Cursor = CursorType.Arrow;
            return;
        }
        // Re-measure items left-to-right to map x → item index (matches OnMouseDown).
        float cursor = 0;
        var fs = Tokens.FontSizeSm;
        var hit = CursorType.Arrow;
        for (int i = 0; i < Items.Length; i++)
        {
            var (tw, _) = Renderer.MeasureText(Items[i], fs);
            if (x >= cursor && x < cursor + tw + 4)
            {
                hit = i < Items.Length - 1 ? CursorType.Hand : CursorType.Arrow;
                break;
            }
            cursor += tw + 4;
            if (i < Items.Length - 1)
                cursor += SepWidth;
        }
        Cursor = hit;
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button != MouseButton.Left || Items.Length == 0)
            return;
        // Re-measure items left-to-right to map x → item index.
        float cursor = 0;
        var fs = Tokens.FontSizeSm;
        for (int i = 0; i < Items.Length; i++)
        {
            var (tw, _) = Renderer.MeasureText(Items[i], fs);
            if (x >= cursor && x < cursor + tw + 4)
            {
                if (i < Items.Length - 1)
                    ItemClicked?.Invoke(i);
                return;
            }
            cursor += tw + 4;
            if (i < Items.Length - 1)
                cursor += SepWidth;
        }
    }
}
