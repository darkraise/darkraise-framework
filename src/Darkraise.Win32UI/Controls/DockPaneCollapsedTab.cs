namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>The thin clickable strip shown on a collapsed <see cref="DockPane"/>: an icon, the title
/// (rotated for a right pane), and a chevron. Clicking it re-opens the pane.</summary>
internal sealed class DockPaneCollapsedTab : Control
{
    private readonly DockPane _owner;

    public DockPaneCollapsedTab(DockPane owner)
    {
        _owner = owner;
        Focusable = true;
        UsesBoxModel = true;
        Cursor = CursorType.Hand;
    }

    protected override BoxStyle ComputeBoxStyle() => BoxStyle.Default;

    // Fill whatever strip we're arranged into (we are the Fill child).
    public override Size MeasureOverride(Size available) => available;

    protected internal override void OnMouseEnter()
    {
        base.OnMouseEnter();
        Invalidate();
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        Invalidate();
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        if (button == MouseButton.Left)
            _owner.IsOpen = true;
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle area)
    {
        if (IsHovered)
            ctx.FillRectangle(area.X, area.Y, area.Width, area.Height, Tokens.Surface3);

        var fg = Tokens.Foreground;
        var muted = Tokens.ForegroundMuted;
        const float iconSize = 16f;
        string? title = _owner.Title;

        if (_owner.Edge == DockEdge.Bottom)
        {
            float x = area.X + 10f;
            float cy = area.Y + area.Height / 2f;
            IconPainter.Stroke(ctx, IconKind.ChevronUp, x, cy - iconSize / 2f, iconSize, muted);
            x += iconSize + 8f;
            if (_owner.Icon is { } ic)
            {
                IconPainter.Stroke(ctx, ic, x, cy - iconSize / 2f, iconSize, fg);
                x += iconSize + 8f;
            }
            if (!string.IsNullOrEmpty(title))
                ctx.DrawText(
                    title,
                    Tokens.FontFamily,
                    Tokens.FontSizeSm,
                    0,
                    fg,
                    x,
                    area.Y,
                    area.Width - (x - area.X),
                    area.Height,
                    hAlign: 0,
                    vAlign: 1
                );
        }
        else
        {
            float cx = area.X + area.Width / 2f;
            float y = area.Y + 12f;
            IconPainter.Stroke(ctx, IconKind.ChevronLeft, cx - iconSize / 2f, y, iconSize, muted);
            y += iconSize + 12f;
            if (_owner.Icon is { } ic)
            {
                IconPainter.Stroke(ctx, ic, cx - iconSize / 2f, y, iconSize, fg);
                y += iconSize + 14f;
            }
            if (!string.IsNullOrEmpty(title))
            {
                // Rotate -90° about the title-region centre so a horizontal text box reads bottom-to-top.
                float regionH = System.Math.Max(area.Bottom - y - 12f, 0f);
                float pcx = cx;
                float pcy = y + regionH / 2f;
                var st = ctx.SaveState();
                var (wx, wy) = ctx.TransformPoint(pcx, pcy);
                ctx.Translate(-wx, -wy);
                ctx.Rotate(-90f);
                ctx.Translate(wx, wy);
                ctx.DrawText(
                    title,
                    Tokens.FontFamily,
                    Tokens.FontSizeSm,
                    0,
                    fg,
                    pcx - regionH / 2f,
                    pcy - area.Width / 2f,
                    regionH,
                    area.Width,
                    hAlign: 1,
                    vAlign: 1
                );
                ctx.RestoreState(st);
            }
        }
    }
}
