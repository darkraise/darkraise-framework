using Darkraise.Css;

namespace Darkraise.Layout;

/// <summary>
/// Scrollable overflow (CSS Overflow 3 §2.2) as Chrome measures it, once the boxes are positioned: a scroll
/// container's area is its padding box, its in-flow children's margin boxes and its lines extended by its end padding,
/// and the border boxes and overflow of its descendants; an absolutely positioned box counts for its containing block
/// and the boxes above it, not for a scroll container between them, and a fixed box held by the viewport and the content of
/// a closed details element count for nothing. Sets each scroll container's <see cref="LayoutBox.ScrollWidth"/> and <see cref="LayoutBox.ScrollHeight"/>; coordinates are from the
/// viewport's top left, unscrolled.
/// </summary>
internal sealed class ScrollableOverflow
{
    // The overflow of absolutely positioned boxes, waiting for their containing block's measure.
    private readonly Dictionary<LayoutBox, LayoutRect> _pending = new(ReferenceEqualityComparer.Instance);
    private LayoutRect? _initial;

    // Whether settled boxes are measured again: their styles are others.
    private readonly bool _asksAll;

    private ScrollableOverflow(bool asksAll) => _asksAll = asksAll;

    // Measures every scroll container under the root and returns the document's scrollable area: the viewport, the
    // root's margin box and overflow, and the absolute boxes whose containing block is the initial one.
    internal static LayoutRect Measure(LayoutBox root, float viewportWidth, float viewportHeight, bool asksAll)
    {
        var measure = new ScrollableOverflow(asksAll);
        LayoutRect area = new LayoutRect(0, 0, viewportWidth, viewportHeight).Union(measure.Box(root, 0, 0));
        area = area.Union(
            new LayoutRect(
                root.X - root.Margin.Left,
                root.Y - root.Margin.Top,
                root.Width + root.Margin.Horizontal,
                root.Height + root.Margin.Vertical
            )
        );
        if (measure._initial is { } initial)
            area = area.Union(initial);
        return root.Flow.IsVertical
            ? area with
            {
                Width = root.Flow.StartsAtRight ? viewportWidth - area.X : area.Width,
                Height = root.Flow.StartsAtBottom ? viewportHeight - area.Y : area.Height,
            }
            : area;
    }

    // The scrollable size of one box that is no scroll container, as scrollWidth and scrollHeight read it.
    internal static (float Width, float Height) SizeOf(LayoutBox box)
    {
        var measure = new ScrollableOverflow(asksAll: false);
        LayoutRect? content = box.ChildrenInline ? measure.Inline(box.Children, 0, 0) : measure.Children(box.Children, 0, 0);
        if (measure._pending.Remove(box, out LayoutRect waiting))
            content = Join(content, waiting);
        SetScrollSize(box, 0, 0, content);
        return (box.ScrollWidth, box.ScrollHeight);
    }

    private static LayoutRect? Join(LayoutRect? a, LayoutRect b) => a is { } r ? r.Union(b) : b;

    // A block or atomic box whose flow container's border box is at (originX, originY): its border box, and its
    // content's overflow unless it clips it.
    private LayoutRect Box(LayoutBox box, float originX, float originY)
    {
        float x = originX + box.X;
        float y = originY + box.Y;
        if (!_asksAll && box is { IsSettled: true, Reached: { } known })
            return known.Offset(x, y);
        LayoutRect reached = Measured(box, x, y);
        box.Reached = box.IsSettled ? reached.Offset(-x, -y) : null;
        return reached;
    }

    private LayoutRect Measured(LayoutBox box, float x, float y)
    {
        var own = new LayoutRect(x, y, box.Width, box.Height);
        if (box.HidesContent)
            return own;
        LayoutRect? content = box.ChildrenInline ? Inline(box.Children, x, y) : Children(box.Children, x, y);
        if (_pending.Remove(box, out LayoutRect waiting))
            content = Join(content, waiting);
        if (box.IsScrollContainer)
        {
            SetScrollSize(box, x, y, content);
            return own;
        }
        if (content is not { } overflow)
            return own;
        LayoutRect joined = own.Union(overflow);
        // overflow: clip keeps the content inside the box on its axis.
        bool isContained = box.ContainsPaint();
        bool clipX = isContained || box.Style.Keyword(BoxStyles.OverflowX) == "clip";
        bool clipY = isContained || box.Style.Keyword(BoxStyles.OverflowY) == "clip";
        return new LayoutRect(
            clipX ? own.X : joined.X,
            clipY ? own.Y : joined.Y,
            clipX ? own.Width : joined.Width,
            clipY ? own.Height : joined.Height
        );
    }

    private LayoutRect? Children(List<LayoutBox> children, float x, float y)
    {
        LayoutRect? result = null;
        foreach (LayoutBox child in children)
        {
            LayoutRect overflow = Box(child, x, y);
            if (child.IsOutOfFlow)
                Route(child, overflow);
            else
                result = Join(result, overflow);
        }
        return result;
    }

    // Inline-level boxes of a line container at (x, y): fragments, atomic inlines and blocks inside inlines.
    private LayoutRect? Inline(List<LayoutBox> boxes, float x, float y)
    {
        LayoutRect? result = null;
        foreach (LayoutBox box in boxes)
        {
            if (box.IsOutOfFlow)
            {
                Route(box, Box(box, x, y));
                continue;
            }
            switch (box.Kind)
            {
                case BoxKind.Text:
                case BoxKind.LineBreak:
                case BoxKind.Inline:
                    foreach (LayoutRect fragment in box.Fragments ?? [])
                        if (fragment.Width > 0 || fragment.Height > 0)
                            result = Join(result, fragment.Offset(x, y));
                    if (box.Kind == BoxKind.Inline)
                    {
                        if (Inline(box.Children, x, y) is { } inner)
                            result = Join(result, inner);
                        if (_pending.Remove(box, out LayoutRect waiting))
                            result = Join(result, waiting);
                    }
                    break;
                default:
                    result = Join(result, Box(box, x, y));
                    break;
            }
        }
        return result;
    }

    private void Route(LayoutBox box, LayoutRect overflow)
    {
        if (box.ContainingBlock is { } cb)
            _pending[cb] = _pending.TryGetValue(cb, out LayoutRect waiting) ? waiting.Union(overflow) : overflow;
        else if (box.Style.PositionScheme() != "fixed")
            _initial = Join(_initial, overflow);
    }

    private static void SetScrollSize(LayoutBox box, float x, float y, LayoutRect? content)
    {
        var padding = new LayoutRect(x + box.Border.Left, y + box.Border.Top, box.ClientWidth, box.ClientHeight);
        LayoutRect area = padding;
        if (InFlowBounds(box, x, y) is { } inflow)
            area = area.Union(
                new LayoutRect(inflow.X, inflow.Y, inflow.Width + box.Padding.Right, inflow.Height + box.Padding.Bottom)
            );
        if (content is { } overflow)
            area = area.Union(overflow);
        double ratio = box.Style.Lengths.DevicePixelRatio;
        box.ScrollWidth = Length(padding.Width, area.Right - padding.X, ratio);
        box.ScrollHeight = Length(padding.Height, area.Bottom - padding.Y, ratio);
        // What is past the edge its content begins at is not scrolled to, and no more is, yet, what is past a left or a top edge.
        if (box.Flow.IsVertical && box.Flow.StartsAtRight)
            box.ScrollWidth = padding.Width;
        if (box.Flow.StartsAtBottom)
            box.ScrollHeight = padding.Height;
    }

    // The scrollable length of a view whose content ends at an edge. Both are sums of floats: less than half of 1/64 device
    // pixel, the smallest length there is, is no overflow.
    internal static float Length(float view, float edge, double devicePixelRatio) =>
        (edge - view) * devicePixelRatio < 1 / 128.0 ? view : edge;

    // The in-flow children's margin boxes, or the lines, of a box at (x, y).
    private static LayoutRect? InFlowBounds(LayoutBox box, float x, float y)
    {
        LayoutRect? result = null;
        if (box.ChildrenInline)
        {
            foreach (LineBox line in box.Lines ?? [])
                if (line.IsVertical && (line.Height > 0 || line.ContentWidth > 0))
                    result = Join(result, new LayoutRect(x + line.Top, y + line.Left, line.Height, line.ContentWidth));
                else if (line.Height > 0 || line.ContentWidth > 0)
                    result = Join(result, new LayoutRect(x + line.Left, y + line.Top, line.ContentWidth, line.Height));
            if (box.Inline is { HasFloats: true } content)
                foreach (InlineItem item in content.Items)
                    if (item.Kind == InlineItemKind.Float)
                        result = Join(result, MarginBox(item.Box, item.Box.Margin, x, y));
            return result;
        }
        foreach (LayoutBox child in box.Children)
        {
            if (child.IsOutOfFlow)
                continue;
            // An over-constrained box's end margin counts as specified, not as the used value that fills the line.
            BoxEdges margin = box.Flow.IsVertical
                ? child.Margin with
                {
                    Bottom = child.IsAnonymous ? 0 : child.Style.Margin(2, box.ContentHeight) ?? child.Margin.Bottom,
                }
                : child.Margin with
                {
                    Right = child.IsAnonymous ? 0 : child.Style.Margin(1, box.ContentWidth) ?? child.Margin.Right,
                };
            result = Join(result, MarginBox(child, margin, x, y));
        }
        return result;
    }

    private static LayoutRect MarginBox(LayoutBox child, BoxEdges margin, float x, float y) =>
        new(
            x + child.X - margin.Left,
            y + child.Y - margin.Top,
            child.Width + margin.Left + margin.Right,
            child.Height + margin.Vertical
        );
}
