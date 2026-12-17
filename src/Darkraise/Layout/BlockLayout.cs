using Darkraise.Css;

namespace Darkraise.Layout;

/// <summary>The positive and negative margins that collapse together (CSS 2.1 §8.3.1).</summary>
internal struct MarginSet
{
    private float _positive;
    private float _negative;

    internal static MarginSet Of(float margin)
    {
        var set = default(MarginSet);
        set.Add(margin);
        return set;
    }

    internal readonly float Value => _positive + _negative;

    internal void Add(float margin)
    {
        _positive = Math.Max(_positive, margin);
        _negative = Math.Min(_negative, margin);
    }

    internal void Add(MarginSet other)
    {
        _positive = Math.Max(_positive, other._positive);
        _negative = Math.Min(_negative, other._negative);
    }
}

/// <summary>
/// The margins a block-level box gives the box it is laid out in: its top margin collapsed with those of its first
/// children, its bottom margin with its last children's, and whether all of them collapse through it (an empty box).
/// </summary>
internal readonly record struct CollapsedMargins(MarginSet Top, MarginSet Bottom, bool Through);

/// <summary>Block layout (CSS 2.1 §10.3.3, §10.6.3, §8.3.1): widths, heights, and block-level children stacked with collapsing margins.</summary>
internal static class BlockLayout
{
    // Lays out a block-level box whose containing block is cbWidth wide (and cbHeight high, when definite). Its
    // position is left to the caller; the box's own margins are set.
    internal static CollapsedMargins Layout(
        LayoutBox box,
        float cbWidth,
        float? cbHeight,
        LayoutContext context,
        bool shrinkToFit = false,
        bool isRoot = false
    )
    {
        ComputedStyle style = box.Style;
        bool anonymous = box.IsAnonymous;
        BoxEdges border = anonymous ? default : style.BorderWidths();
        BoxEdges padding = anonymous ? default : style.PaddingEdges(cbWidth);
        float? marginLeft = anonymous ? 0 : style.Margin(3, cbWidth);
        float? marginRight = anonymous ? 0 : style.Margin(1, cbWidth);
        float marginTop = anonymous ? 0 : style.Margin(0, cbWidth) ?? 0;
        float marginBottom = anonymous ? 0 : style.Margin(2, cbWidth) ?? 0;
        float bpWidth = border.Horizontal + padding.Horizontal;
        float bpHeight = border.Vertical + padding.Vertical;
        bool borderBox = !anonymous && style.IsBorderBox();

        float? specified = anonymous ? null : style.LengthOrNull(BoxStyles.Width, cbWidth);
        if (specified is { } w && borderBox)
            specified = Math.Max(0, w - bpWidth);
        float width;
        if (specified is { } given)
            width = given;
        else if (shrinkToFit)
        {
            (float min, float max) = ContentIntrinsic(box, context);
            float available = cbWidth - (marginLeft ?? 0) - (marginRight ?? 0) - bpWidth;
            width = Math.Min(Math.Max(min, available), max);
        }
        else
            width = Math.Max(0, cbWidth - (marginLeft ?? 0) - (marginRight ?? 0) - bpWidth);
        float used = anonymous ? width : ClampWidth(style, width, cbWidth, bpWidth, borderBox);

        if (shrinkToFit)
        {
            marginLeft ??= 0;
            marginRight ??= 0;
        }
        else if (specified is not null || used != width)
        {
            float free = cbWidth - used - bpWidth;
            if (marginLeft is null && marginRight is null)
            {
                marginLeft = free >= 0 ? BoxStyles.Snap(free / 2) : 0;
                marginRight = free - marginLeft;
            }
            else if (marginLeft is null)
                marginLeft = free - marginRight!.Value;
            else
                marginRight = free - marginLeft.Value;
        }
        else
        {
            marginLeft ??= 0;
            marginRight = cbWidth - used - bpWidth - marginLeft.Value;
        }

        box.Border = border;
        box.Padding = padding;
        box.Margin = new BoxEdges(marginTop, marginRight.Value, marginBottom, marginLeft.Value);
        box.Width = used + bpWidth;

        // Heights: a percentage needs a definite containing block height.
        float? specifiedHeight = anonymous ? null : style.LengthOrNull(BoxStyles.Height, cbHeight);
        if (specifiedHeight is { } h && borderBox)
            specifiedHeight = Math.Max(0, h - bpHeight);
        double? ratio = anonymous ? null : style.Ratio();
        float? ratioHeight =
            specifiedHeight is null && ratio is { } r
                ? Math.Max(0, BoxStyles.Snap(borderBox ? (used + bpWidth) / r - bpHeight : used / r))
                : null;
        float minHeight = anonymous
            ? 0
            : Math.Max(0, Adjust(style.LengthOrNull(BoxStyles.MinHeight, cbHeight), borderBox, bpHeight) ?? 0);
        float maxHeight = anonymous
            ? float.PositiveInfinity
            : Adjust(style.LengthOrNull(BoxStyles.MaxHeight, cbHeight), borderBox, bpHeight) ?? float.PositiveInfinity;
        float? definite =
            specifiedHeight is { } sh ? Math.Max(minHeight, Math.Min(sh, maxHeight))
            : ratioHeight is { } rh ? Math.Max(minHeight, Math.Min(rh, maxHeight))
            : null;

        bool formattingRoot = isRoot || shrinkToFit || EstablishesFormattingContext(box);
        bool canCollapseTop = !formattingRoot && border.Top == 0 && padding.Top == 0;
        var top = MarginSet.Of(marginTop);
        var bottom = MarginSet.Of(marginBottom);
        float content;
        bool through;
        MarginSet pending = default;
        if (box.ChildrenInline)
        {
            content = InlineLayout.Layout(box, used, context);
            through = box.Lines is null || box.Lines.TrueForAll(line => line.Height == 0);
            if (through && box.Lines is { Count: > 0 })
                through = !box.Lines.Exists(line =>
                    line.Fragments.Count > 0 && line.Fragments.Exists(f => f.Kind == LineFragmentKind.Atomic)
                );
        }
        else
            content = LayoutChildren(box, used, definite, canCollapseTop, ref top, out through, out pending, context);

        float height = specifiedHeight ?? (ratioHeight is { } ratioH ? Math.Max(ratioH, content) : content);
        float clamped = Math.Max(minHeight, Math.Min(height, maxHeight));
        box.Height = clamped + bpHeight;

        bool autoHeight = specifiedHeight is null && ratioHeight is null && clamped == content;
        bool canCollapseBottom = !formattingRoot && border.Bottom == 0 && padding.Bottom == 0 && autoHeight;
        // Bottom margins of the last children collapse with the box's own, or stay inside it.
        if (canCollapseBottom)
            bottom.Add(pending);
        else if (autoHeight && pending.Value != 0)
        {
            clamped = Math.Max(minHeight, Math.Min(content + pending.Value, maxHeight));
            box.Height = clamped + bpHeight;
        }
        // An empty box with no height, border or padding: its margins collapse through it (CSS 2.1 §8.3.1).
        through &=
            !formattingRoot
            && bpHeight == 0
            && clamped == 0
            && minHeight == 0
            && specifiedHeight is null or 0
            && ratioHeight is null;
        return new CollapsedMargins(top, bottom, through);
    }

    // Stacks block-level children; returns the content height.
    private static float LayoutChildren(
        LayoutBox box,
        float width,
        float? definiteHeight,
        bool canCollapseTop,
        ref MarginSet top,
        out bool allThrough,
        out MarginSet pending,
        LayoutContext context
    )
    {
        float contentTop = box.ContentTop;
        float cursor = contentTop;
        pending = default;
        bool atStart = true;
        allThrough = true;
        foreach (LayoutBox child in box.Children)
        {
            CollapsedMargins margins = Layout(child, width, definiteHeight, context);
            child.X = box.ContentLeft + child.Margin.Left;
            if (margins.Through)
            {
                MarginSet before = pending;
                before.Add(margins.Top);
                child.Y = atStart && canCollapseTop ? cursor : cursor + before.Value;
                pending.Add(margins.Top);
                pending.Add(margins.Bottom);
                continue;
            }
            allThrough = false;
            MarginSet combined = pending;
            combined.Add(margins.Top);
            if (atStart && canCollapseTop)
            {
                top.Add(combined);
                child.Y = cursor;
            }
            else
                child.Y = cursor + combined.Value;
            cursor = child.Y + child.Height;
            pending = margins.Bottom;
            atStart = false;
        }
        if (atStart && canCollapseTop)
        {
            top.Add(pending);
            pending = default;
        }
        return Math.Max(0, cursor - contentTop);
    }

    private static float? Adjust(float? value, bool borderBox, float bp) =>
        value is { } v && borderBox ? Math.Max(0, v - bp) : value;

    private static float ClampWidth(ComputedStyle style, float width, float cbWidth, float bp, bool borderBox)
    {
        float max = Adjust(style.LengthOrNull(BoxStyles.MaxWidth, cbWidth), borderBox, bp) ?? float.PositiveInfinity;
        float min = Adjust(style.LengthOrNull(BoxStyles.MinWidth, cbWidth), borderBox, bp) ?? 0;
        return Math.Max(min, Math.Min(width, max));
    }

    // A block formatting context root: margins do not collapse through its edges.
    internal static bool EstablishesFormattingContext(LayoutBox box)
    {
        if (box.IsAnonymous)
            return false;
        ComputedStyle style = box.Style;
        return style.IsScrollContainer()
            || style.Keyword(BoxStyles.Display)
                is "flow-root"
                    or "flex"
                    or "grid"
                    or "table"
                    or "table-cell"
                    or "table-caption"
                    or "-webkit-box"
                    or "inline-block"
                    or "inline-flex"
                    or "inline-grid"
                    or "inline-table"
                    or "-webkit-inline-box"
            || style.Keyword(BoxStyles.Position) is "absolute" or "fixed";
    }

    // An atomic inline: shrink-to-fit width, its own formatting context, and its baseline.
    internal static void LayoutAtomic(LayoutBox box, float cbWidth, LayoutContext context)
    {
        Layout(box, cbWidth, null, context, shrinkToFit: true);
        box.Baseline = box.Style.IsScrollContainer() ? null : LastBaseline(box);
    }

    // The baseline of a box's last line box, from its border-box top; null without one.
    internal static float? LastBaseline(LayoutBox box)
    {
        if (box.ChildrenInline)
        {
            if (box.Lines is null)
                return null;
            for (int i = box.Lines.Count - 1; i >= 0; i--)
                if (box.Lines[i].Height > 0 || box.Lines[i].Fragments.Count > 0)
                    return box.Lines[i].Baseline;
            return null;
        }
        for (int i = box.Children.Count - 1; i >= 0; i--)
        {
            LayoutBox child = box.Children[i];
            if (child.Kind == BoxKind.Block && LastBaseline(child) is { } baseline)
                return child.Y + baseline;
        }
        return null;
    }

    // A box's min-content and max-content contributions: its margin box at those content sizes (CSS Sizing 3 §5).
    internal static (float Min, float Max) Intrinsic(LayoutBox box, LayoutContext context)
    {
        if (box.IntrinsicPass == context.Pass)
            return box.Intrinsic;
        ComputedStyle style = box.Style;
        bool anonymous = box.IsAnonymous;
        float edges = 0;
        float? fixedWidth = null;
        bool borderBox = false;
        float bp = 0;
        if (!anonymous)
        {
            BoxEdges border = style.BorderWidths();
            BoxEdges padding = style.PaddingEdges(null);
            bp = border.Horizontal + padding.Horizontal;
            edges = bp + (style.Margin(3, null) ?? 0) + (style.Margin(1, null) ?? 0);
            borderBox = style.IsBorderBox();
            fixedWidth = Adjust(style.LengthOrNull(BoxStyles.Width, null), borderBox, bp);
        }
        (float min, float max) = fixedWidth is { } fw ? (fw, fw) : ContentIntrinsic(box, context);
        if (!anonymous)
        {
            float maxWidth = Adjust(style.LengthOrNull(BoxStyles.MaxWidth, null), borderBox, bp) ?? float.PositiveInfinity;
            float minWidth = Adjust(style.LengthOrNull(BoxStyles.MinWidth, null), borderBox, bp) ?? 0;
            min = Math.Max(minWidth, Math.Min(min, maxWidth));
            max = Math.Max(minWidth, Math.Min(max, maxWidth));
        }
        box.Intrinsic = (min + edges, max + edges);
        box.IntrinsicPass = context.Pass;
        return box.Intrinsic;
    }

    // The min-content and max-content widths of a box's content box.
    private static (float Min, float Max) ContentIntrinsic(LayoutBox box, LayoutContext context)
    {
        if (box.ChildrenInline)
            return InlineLayout.Intrinsic(box, context);
        float min = 0;
        float max = 0;
        foreach (LayoutBox child in box.Children)
        {
            (float childMin, float childMax) = Intrinsic(child, context);
            min = Math.Max(min, childMin);
            max = Math.Max(max, childMax);
        }
        return (min, max);
    }
}
