namespace Darkraise.Win32UI.Dialogs;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Address-bar breadcrumb for the file browser — a row of clickable segment chips separated by "›"
/// chevrons, with the "This PC" root carrying a leading monitor icon. When the full path is wider
/// than the control, the middle collapses to a single "…" chip (selection by
/// <see cref="FileBrowserLogic.CollapseBreadcrumb"/>), always keeping the root and the current
/// folder. Custom-painted like <see cref="NavItem"/>; clips strictly to its own bounds.
/// </summary>
internal sealed class BreadcrumbBar : Control
{
    private const float Pad = 8f; // horizontal padding inside a chip
    private const float IconSize = 14f;
    private const float IconGap = 6f;
    private const float SepGap = 4f; // gap on each side of a chevron

    private (string Label, string Path)[] _segments = [];
    private int _hoverItem = -1; // index into the laid-out items, not the segment index

    public event Action<string>? SegmentClicked;

    public BreadcrumbBar()
    {
        UsesBoxModel = true;
        Focusable = false;
    }

    public void SetSegments(IReadOnlyList<(string Label, string Path)> segments)
    {
        _segments = segments.ToArray();
        _hoverItem = -1;
        Invalidate();
    }

    private readonly record struct Item(int SegIndex, float X, float Width); // SegIndex -1 = ellipsis

    private float FontSize => Tokens.FontSizeSm;

    private float ChipWidth(int segIndex)
    {
        var label = _segments[segIndex].Label;
        float icon = segIndex == 0 ? IconSize + IconGap : 0f;
        return Pad + icon + Renderer.MeasureText(label, FontSize).Width + Pad;
    }

    private float SeparatorWidth() => SepGap + Renderer.MeasureText("›", FontSize).Width + SepGap;

    private float EllipsisWidth() => Pad + Renderer.MeasureText("…", FontSize).Width + Pad;

    // Positioned chips for the current Width — the single source both paint and hit-test walk.
    private List<Item> ComputeItems(float available)
    {
        var items = new List<Item>();
        if (_segments.Length == 0)
            return items;

        var widths = new float[_segments.Length];
        for (int i = 0; i < _segments.Length; i++)
            widths[i] = ChipWidth(i);
        float sep = SeparatorWidth();
        float ell = EllipsisWidth();

        var order = FileBrowserLogic.CollapseBreadcrumb(widths, sep, ell, available);
        float x = 0f;
        for (int k = 0; k < order.Count; k++)
        {
            if (k > 0)
                x += sep;
            int seg = order[k];
            float w = seg < 0 ? ell : widths[seg];
            items.Add(new Item(seg, x, w));
            x += w;
        }
        return items;
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle area)
    {
        var t = Tokens;
        uint clip = ctx.SaveState();
        ctx.SetClip(area.X, area.Y, area.Width, area.Height);

        // Lay out and paint in node-local space (the control has no padding/border, so area.X == 0
        // and area.Width == Width). HitItem uses the same ComputeItems(Width) / it.X convention, so paint
        // and hit-test share one origin and cannot drift if the box model is ever touched.
        var items = ComputeItems(Width);
        for (int k = 0; k < items.Count; k++)
        {
            var it = items[k];
            float chipX = it.X;

            // Chevron before every item except the first.
            if (k > 0)
                ctx.DrawText(
                    "›",
                    t.FontFamily,
                    FontSize,
                    0,
                    t.ForegroundMuted,
                    chipX - SeparatorWidth() + SepGap,
                    area.Y,
                    SeparatorWidth(),
                    area.Height,
                    0,
                    1
                );

            if (it.SegIndex < 0)
            {
                ctx.DrawText(
                    "…",
                    t.FontFamily,
                    FontSize,
                    0,
                    t.ForegroundMuted,
                    chipX + Pad,
                    area.Y,
                    it.Width - Pad * 2,
                    area.Height,
                    0,
                    1
                );
                continue;
            }

            if (k == _hoverItem)
                ctx.FillRoundedRect(chipX, area.Y + 2, it.Width, area.Height - 4, t.RadiusMd, t.Surface2);

            float textX = chipX + Pad;
            if (it.SegIndex == 0)
            {
                IconPainter.Stroke(
                    ctx,
                    IconKind.Monitor,
                    textX,
                    area.Y + (area.Height - IconSize) / 2f,
                    IconSize,
                    t.Foreground,
                    1.8f
                );
                textX += IconSize + IconGap;
            }
            ctx.DrawText(
                _segments[it.SegIndex].Label,
                t.FontFamily,
                FontSize,
                0,
                t.Foreground,
                textX,
                area.Y,
                chipX + it.Width - Pad - textX,
                area.Height,
                0,
                1
            );
        }

        ctx.RestoreState(clip);
    }

    private int HitItem(int x)
    {
        var items = ComputeItems(Width);
        for (int k = 0; k < items.Count; k++)
        {
            var it = items[k];
            if (it.SegIndex >= 0 && x >= it.X && x < it.X + it.Width)
                return k;
        }
        return -1;
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        int hit = HitItem(x);
        Cursor = hit >= 0 ? CursorType.Hand : CursorType.Arrow;
        if (hit != _hoverItem)
        {
            _hoverItem = hit;
            Invalidate();
        }
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        if (_hoverItem != -1)
        {
            _hoverItem = -1;
            Invalidate();
        }
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button != MouseButton.Left)
            return;
        var items = ComputeItems(Width);
        foreach (var it in items)
            if (it.SegIndex >= 0 && x >= it.X && x < it.X + it.Width)
            {
                SegmentClicked?.Invoke(_segments[it.SegIndex].Path);
                return;
            }
    }

    // ── Test seams (HWND-free) ──
    internal IReadOnlyList<int> VisibleItemsForTest(float width)
    {
        var items = ComputeItems(width);
        return items.Select(i => i.SegIndex).ToList();
    }

    internal void RaiseClickAtFirstSegmentForTest()
    {
        var items = ComputeItems(Width);
        if (items.Count > 0 && items[0].SegIndex >= 0)
            SegmentClicked?.Invoke(_segments[items[0].SegIndex].Path);
    }
}
