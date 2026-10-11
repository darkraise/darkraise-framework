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
    private int _hoverItem = -1; // segment index of the hovered chip, or -1 (-1 also means "none")

    /// <summary>
    /// Width kept clear at the right end of the bar, so Explorer's click-the-empty-tail gesture always
    /// has somewhere to land no matter how deep the path is. Subtracted exactly once — inside
    /// <see cref="ComputeItems"/> — so paint, hit-test and the test seams all read one reserved geometry.
    /// </summary>
    internal const float EditAffordanceWidth = 28f;

    public event Action<string>? SegmentClicked;

    /// <summary>Raised when a left click lands on free space (the reserved tail or a chevron gap)
    /// rather than on a chip — the gesture that swaps the bar for a path editor.</summary>
    public event Action? EditRequested;

    public BreadcrumbBar()
    {
        UsesBoxModel = true;
        Focusable = false;
    }

    // Field background only, no border: BorderWidth stays at its 0 default so
    // ComputeContentArea's inset (VisualTreeRenderer.ComputeContentArea) never fires and
    // OnPaintContent's raw it.X keeps matching HitItem's raw x — a border would require
    // both to read the SAME inset-aware origin (see NotificationCard.ContentArea) instead.
    protected override BoxStyle ComputeBoxStyle() =>
        new() { Background = Tokens.Surface1, Radius = new CornerRadius(Tokens.RadiusMd) };

    // Locks out BorderColor/BorderThickness/CornerRadius overrides structurally: ApplyBorderOverrides
    // synthesises BorderWidth = 1f the moment a consumer sets BorderColor, which would inset
    // ComputeContentArea and desync paint from hit — the no-border invariant above depends on this.
    protected override bool AllowsChromeOverrides => false;

    public void SetSegments(IReadOnlyList<(string Label, string Path)> segments)
    {
        _segments = segments.ToArray();
        _hoverItem = -1;
        Invalidate();
    }

    private readonly record struct Item(int SegIndex, float X, float Width); // SegIndex -1 = ellipsis

    private static float FontSize => Tokens.FontSizeSm;

    private float ChipWidth(int segIndex)
    {
        var label = _segments[segIndex].Label;
        float icon = segIndex == 0 ? IconSize + IconGap : 0f;
        return Pad + icon + ThemeRenderer.MeasureText(label, FontSize).Width + Pad;
    }

    private static float SeparatorWidth() => SepGap + ThemeRenderer.MeasureText("›", FontSize).Width + SepGap;

    private static float EllipsisWidth() => Pad + ThemeRenderer.MeasureText("…", FontSize).Width + Pad;

    // Positioned chips for the given bar width — the single source both paint and hit-test walk, and
    // the ONE place EditAffordanceWidth is ever subtracted.
    private List<Item> ComputeItems(float barWidth)
    {
        var items = new List<Item>();
        if (_segments.Length == 0)
            return items;

        float available = Math.Max(0f, barWidth - EditAffordanceWidth);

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

            // CollapseBreadcrumb's overflow branch ("root › … › current" when even that does not fit)
            // returns a layout WIDER than `available` by construction, so without this clamp a deep
            // path in a narrow bar lays its last chip straight through the reserved tail and swallows
            // the click that opens the path editor. Clamping here — not at a call site — is what makes
            // "no item ever ends past `available`" an invariant of the geometry itself.
            if (x >= available)
                break;
            items.Add(new Item(seg, x, Math.Min(w, available - x)));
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

            if (it.SegIndex == _hoverItem)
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
                    1.35f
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

    // The single hit-test authority: both OnMouseMove (hover) and OnMouseDown (click) funnel
    // through this so ComputeItems has exactly two consumers — paint (OnPaintContent) and hit
    // (here) — and can never drift into the three independent call sites a duplicated loop
    // in OnMouseDown used to create. It reports the ellipsis too (SegIndex -1): callers must be
    // able to tell "the … chip, which claims no gesture" from "free space, which opens the editor".
    private Item? HitItem(int x)
    {
        foreach (var it in ComputeItems(Width))
            if (x >= it.X && x < it.X + it.Width)
                return it;
        return null;
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        var hit = HitItem(x);
        Cursor = hit switch
        {
            { SegIndex: >= 0 } => CursorType.Hand,
            null => CursorType.IBeam, // free space: clicking here opens the path editor
            _ => CursorType.Arrow, // the "…" chip
        };
        int hoverSeg = hit?.SegIndex ?? -1;
        if (hoverSeg != _hoverItem)
        {
            _hoverItem = hoverSeg;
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
        switch (HitItem(x))
        {
            case { SegIndex: >= 0 } it:
                SegmentClicked?.Invoke(_segments[it.SegIndex].Path);
                break;
            case null:
                EditRequested?.Invoke();
                break;
            // The "…" chip is a collapsed-segments affordance, not free space: it claims neither
            // gesture, so a mis-aimed click there never silently swaps the bar for a text field.
        }
    }

    // ── Test seams (HWND-free) ──
    internal IReadOnlyList<int> VisibleItemsForTest(float width)
    {
        var items = ComputeItems(width);
        return items.Select(i => i.SegIndex).ToList();
    }

    // Exposes the same per-chip geometry OnPaintContent paints and HitItem hit-tests, so a
    // test can prove a click at a geometry-reported X lands on that same chip (paint/hit
    // origin agreement) without needing a live HWND or pixel rendering.
    internal IReadOnlyList<(int SegIndex, float X, float Width)> ItemGeometryForTest(float width) =>
        ComputeItems(width).Select(i => (i.SegIndex, i.X, i.Width)).ToList();
}
