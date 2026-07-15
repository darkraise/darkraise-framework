namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>The persistent thin rail on a <see cref="DockPane"/>'s inner edge: an icon, the title (rotated for a
/// right pane), and a state chevron. Always visible in peek mode; clicking it toggles the pane — the rail leads
/// the motion, pulling the content out / pushing it in behind it.</summary>
internal sealed class DockPaneTrigger : Control
{
    private readonly DockPane _owner;

    public DockPaneTrigger(DockPane owner)
    {
        _owner = owner;
        Focusable = true;
        UsesBoxModel = true;
        Cursor = CursorType.Hand;
    }

    // CL-33/§10: the rail was a silent tab stop — Enter/Space now toggle the pane through the
    // same OnClick the router fires for a mouse press+release.
    protected override bool ActivatesOnEnter => true;
    protected override bool ActivatesOnSpace => true;

    protected internal override void OnClick()
    {
        base.OnClick();
        _owner.IsOpen = !_owner.IsOpen;
    }

    protected override BoxStyle ComputeBoxStyle() =>
        new BoxStyle { FocusRing = IsFocusVisible ? FocusRing.Default(Tokens) : null };

    // Dock at the fixed rail size on the docked axis; fill the cross axis. Under an unbounded cross
    // constraint (e.g. an unclamped host) fall back to the same rail extent used on the fixed axis —
    // the trigger has no other content to hug.
    public override Size MeasureOverride(Size available) =>
        _owner.Edge == DockEdge.Right
            ? new Size(_owner.CollapsedExtent, available.Height < int.MaxValue / 2 ? available.Height : _owner.CollapsedExtent)
            : new Size(available.Width < int.MaxValue / 2 ? available.Width : _owner.CollapsedExtent, _owner.CollapsedExtent);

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

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle area)
    {
        // Host-relative state steps (§3.1/§6) instead of the old hardcoded Surface3 hover.
        if (IsPressed)
            ctx.FillRectangle(area.X, area.Y, area.Width, area.Height, Tokens.PressStepFor(HostSurface));
        else if (IsHovered)
            ctx.FillRectangle(area.X, area.Y, area.Width, area.Height, Tokens.HoverStepFor(HostSurface));

        var fg = Tokens.Foreground;
        var muted = Tokens.ForegroundMuted;
        const float iconSize = 16f;
        string? title = _owner.Title;

        if (_owner.Edge == DockEdge.Bottom)
        {
            // Content-facing (bottom) divider so the rail reads as separate from the content below it.
            ctx.DrawLine(
                area.X,
                area.Y + area.Height - 0.5f,
                area.X + area.Width,
                area.Y + area.Height - 0.5f,
                Tokens.Border,
                1f
            );

            float x = area.X + 10f;
            float cy = area.Y + area.Height / 2f;
            var chev = _owner.IsOpen ? IconKind.ChevronDown : IconKind.ChevronUp;
            IconPainter.Stroke(ctx, chev, x, cy - iconSize / 2f, iconSize, muted);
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
            // Content-facing (right) divider.
            ctx.DrawLine(area.X + area.Width - 0.5f, area.Y, area.X + area.Width - 0.5f, area.Y + area.Height, Tokens.Border, 1f);

            float cx = area.X + area.Width / 2f;
            float y = area.Y + 12f;
            var chev = _owner.IsOpen ? IconKind.ChevronRight : IconKind.ChevronLeft;
            IconPainter.Stroke(ctx, chev, cx - iconSize / 2f, y, iconSize, muted);
            y += iconSize + 12f;
            if (_owner.Icon is { } ic)
            {
                IconPainter.Stroke(ctx, ic, cx - iconSize / 2f, y, iconSize, fg);
                y += iconSize + 14f;
            }
            if (!string.IsNullOrEmpty(title))
            {
                // Rotate -90° about the title-region centre so a horizontal text box reads bottom-to-top.
                float regionH = System.Math.Max(area.Y + area.Height - y - 12f, 0f);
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
