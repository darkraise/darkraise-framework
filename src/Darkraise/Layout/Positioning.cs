using Darkraise.Css;
using Darkraise.Css.Values;

namespace Darkraise.Layout;

/// <summary>
/// Positioning once the flow is laid out (CSS 2.1 §9.3, §9.4.3, §10.3.7, §10.6.4): relative offsets, then absolutely
/// positioned and fixed boxes, each laid out in its containing block from the static position the flow noted. Box
/// coordinates stay relative to the block container whose layout holds the box, as the flow left them.
/// </summary>
internal static class Positioning
{
    internal static void Run(LayoutBox root, LayoutContext context)
    {
        var viewport = new LayoutRect(0, 0, context.ViewportWidth, context.ViewportHeight);
        Walk(root, 0, 0, new Frame(viewport, null, viewport, null, -1, -1, root.Flow), 0, context);
    }

    // Places a box of the top layer: in the viewport, whatever its element is inside.
    internal static void RunTop(LayoutBox box, LayoutContext context)
    {
        var viewport = new LayoutRect(0, 0, context.ViewportWidth, context.ViewportHeight);
        var frame = new Frame(viewport, null, viewport, null, -1, -1, box.OuterFlow);
        Place(box, 0, 0, frame, context);
        Walk(box, 0, 0, frame, 0, context);
    }

    // The containing blocks of the out-of-flow boxes inside a box, from the viewport's top left, and their boxes (null
    // for the initial containing block and the viewport): the padding box of the nearest box that is positioned or holds
    // fixed boxes for absolute boxes, and of the nearest that holds them for fixed boxes. The levels are how deep those boxes
    // are, an inline one as deep as the box whose lines hold it. Page: the flow of the page.
    private readonly record struct Frame(
        LayoutRect Absolute,
        LayoutBox? AbsoluteBox,
        LayoutRect Fixed,
        LayoutBox? FixedBox,
        int AbsoluteLevel,
        int FixedLevel,
        StyleFlow Page
    )
    {
        internal int LevelOf(LayoutBox child) => child.Style.PositionScheme() == "fixed" ? FixedLevel : AbsoluteLevel;
    }

    // What the boxes in one depend on: how deep the outermost box is that one of them is placed in, and whether one was given
    // another height than the sheet's.
    private struct Reach()
    {
        internal int Level = int.MaxValue;
        internal bool HoldsGivenHeight;

        internal void Add(in Reach inner)
        {
            Level = Math.Min(Level, inner.Level);
            HoldsGivenHeight |= inner.HoldsGivenHeight;
        }
    }

    // Whether an out-of-flow box right inside this one is placed in it.
    internal static bool Contains(LayoutBox box, LayoutBox child) =>
        box.HoldsFixed || (IsPositioned(box) && child.Style.PositionScheme() != "fixed");

    internal static bool HoldsAbsolute(LayoutBox box) => box.HoldsFixed || IsPositioned(box);

    private static bool IsPositioned(LayoutBox box) =>
        box.Position is "relative" or "absolute" or "fixed" or "sticky"
        || !box.IsAnonymous && Containment.MayBePositioned(box.Style);

    // Origin: where the coordinates of the box's X and Y start.
    private static Reach Walk(LayoutBox box, float originX, float originY, Frame frame, int level, LayoutContext context)
    {
        var reach = new Reach();
        if (box.IsSettled)
        {
            context.IsUnsettled |= box.SettledSize != (box.Width, box.Height, box.DefiniteHeight);
            return reach;
        }
        float x = originX + box.X;
        float y = originY + box.Y;
        bool transformed = box.HoldsFixed;
        if (transformed || IsPositioned(box))
        {
            var padding = new LayoutRect(x + box.Border.Left, y + box.Border.Top, box.ClientWidth, box.ClientHeight);
            frame = transformed
                ? new Frame(padding, box, padding, box, level, level, frame.Page)
                : frame with
                {
                    Absolute = padding,
                    AbsoluteBox = box,
                    AbsoluteLevel = level,
                };
        }
        if (box.ChildrenInline)
        {
            var moved = new Dictionary<LayoutBox, (float Dx, float Dy)>(ReferenceEqualityComparer.Instance);
            WalkInline(box, box.Children, x, y, frame, moved, level, ref reach, context);
            ShiftLineFragments(box, moved);
        }
        else
            WalkChildren(box, x, y, frame, level, ref reach, context);
        reach.HoldsGivenHeight |= box.WasGivenHeight;
        box.HoldsGivenHeight = reach.HoldsGivenHeight;
        box.IsSettled =
            context.Keeps
            && reach.Level >= level
            && !reach.HoldsGivenHeight
            && box.LaidOutPass >= 0
            && box.Kind != BoxKind.Inline
            && box.Part is TablePart.None or TablePart.Table;
        box.SettledSize = (box.Width, box.Height, box.DefiniteHeight);
        return reach;
    }

    private static void WalkChildren(
        LayoutBox box,
        float x,
        float y,
        Frame frame,
        int level,
        ref Reach reach,
        LayoutContext context
    )
    {
        foreach (LayoutBox child in box.Children)
        {
            if (child.IsOutOfFlow)
            {
                Place(child, x, y, frame, context);
                reach.Level = Math.Min(reach.Level, frame.LevelOf(child));
            }
            else if (child.Position == "relative")
                Shift(child, Offset(child, box), null, context);
            reach.Add(Walk(child, x, y, frame, level + 1, context));
        }
    }

    // The inline-level boxes of a line container at (x, y).
    private static void WalkInline(
        LayoutBox container,
        List<LayoutBox> boxes,
        float x,
        float y,
        Frame frame,
        Dictionary<LayoutBox, (float Dx, float Dy)> moved,
        int level,
        ref Reach reach,
        LayoutContext context
    )
    {
        foreach (LayoutBox box in boxes)
        {
            if (box.IsOutOfFlow)
            {
                Place(box, x, y, frame, context);
                reach.Level = Math.Min(reach.Level, frame.LevelOf(box));
                reach.Add(Walk(box, x, y, frame, level + 1, context));
                continue;
            }
            if (box.Kind is BoxKind.Text or BoxKind.LineBreak)
                continue;
            if (box.Position == "relative")
                Shift(box, Offset(box, container), moved, context);
            if (box.Kind == BoxKind.Inline)
            {
                Frame inner = frame;
                bool holdsFixed = box.HoldsFixed;
                if ((holdsFixed || IsPositioned(box)) && InlinePaddingBox(box, x, y) is { } padding)
                    inner = holdsFixed
                        ? new Frame(padding, box, padding, box, level, level, frame.Page)
                        : frame with
                        {
                            Absolute = padding,
                            AbsoluteBox = box,
                            AbsoluteLevel = level,
                        };
                WalkInline(container, box.Children, x, y, inner, moved, level, ref reach, context);
            }
            else
                reach.Add(Walk(box, x, y, frame, level + 1, context));
        }
    }

    // A relatively positioned box's offset (CSS 2.1 §9.4.3): of two opposite insets the one wins where the containing block's
    // lines or blocks begin; percentages of the containing block, a grid item's being its area, and across its lines only when
    // its size there is definite.
    private static (float Dx, float Dy) Offset(LayoutBox box, LayoutBox container)
    {
        ComputedStyle style = box.Style;
        (float? width, float? height) = (container.ContentWidth, container.DefiniteHeight);
        // The lines of a vertical container have a length, which is its height; its width can be that of its content.
        if (container.Flow.IsVertical)
            (width, height) = (container.DefiniteHeight, container.ContentHeight);
        if (box.ItemArea is { } area)
            (width, height) = (area.Width, area.Height);
        float? right = style.Inset(1, width);
        float? bottom = style.Inset(2, height);
        float? left = style.Inset(3, width);
        float dx = box.OuterFlow.StartsAtRight && right is not null ? -right.Value : left ?? -(right ?? 0);
        float dy = box.OuterFlow.StartsAtBottom && bottom is not null ? -bottom.Value : style.Inset(0, height) ?? -(bottom ?? 0);
        box.Insets = new BoxEdges(dy, right ?? -dx, bottom ?? -dy, left ?? dx);
        return (dx, dy);
    }

    // Moves a box by an offset: a block or atomic box's position, an inline box's fragments with its content's. Moved
    // inline-level boxes sum their offsets in moved, so their line fragments move in one pass over the lines.
    private static void Shift(
        LayoutBox box,
        (float Dx, float Dy) offset,
        Dictionary<LayoutBox, (float Dx, float Dy)>? moved,
        LayoutContext context
    )
    {
        context.Step(1 + (box.Fragments?.Count ?? 0));
        (float dx, float dy) = offset;
        // What no layout ever placed, as in a row that holds no cell, may have been moved for the last one.
        if (box is { LaidOutPass: < 0, Kind: BoxKind.Block or BoxKind.Atomic, Part: TablePart.None or TablePart.Table })
            (box.X, box.Y) = (0, 0);
        if (dx == 0 && dy == 0)
            return;
        if (moved is not null)
            moved[box] = moved.TryGetValue(box, out (float Dx, float Dy) sum) ? (sum.Dx + dx, sum.Dy + dy) : offset;
        if (box.IsOutOfFlow)
        {
            box.StaticX += dx;
            box.StaticY += dy;
            return;
        }
        if (box.Kind is BoxKind.Block or BoxKind.Atomic)
        {
            float shift = box.ShiftY + dy;
            box.X += dx;
            box.Y += dy;
            box.ShiftY = shift;
            return;
        }
        if (box.Fragments is { } fragments)
            for (int i = 0; i < fragments.Count; i++)
                fragments[i] = fragments[i].Offset(dx, dy);
        if (box.Kind == BoxKind.Inline)
            foreach (LayoutBox child in box.Children)
                Shift(child, offset, moved, context);
    }

    private static void ShiftLineFragments(LayoutBox container, Dictionary<LayoutBox, (float Dx, float Dy)> moved)
    {
        if (moved.Count == 0 || container.Lines is null)
            return;
        foreach (LineBox line in container.Lines)
        {
            for (int i = 0; i < line.Fragments.Count; i++)
            {
                LineFragment fragment = line.Fragments[i];
                if (moved.TryGetValue(fragment.Box, out (float Dx, float Dy) offset))
                    line.Fragments[i] = fragment with { Rect = fragment.Rect.Offset(offset.Dx, offset.Dy) };
            }
        }
    }

    // A positioned inline box's padding boxes, joined, from the viewport's top left; null without fragments.
    private static LayoutRect? InlinePaddingBox(LayoutBox box, float x, float y)
    {
        if (box.Fragments is not { Count: > 0 } fragments)
            return null;
        BoxEdges border = box.Style.BorderWidths();
        LayoutRect union = fragments[0];
        foreach (LayoutRect fragment in fragments)
            union = union.Union(fragment);
        return new LayoutRect(
            x + union.X + border.Left,
            y + union.Y + border.Top,
            Math.Max(0, union.Width - border.Horizontal),
            Math.Max(0, union.Height - border.Vertical)
        );
    }

    // Lays out an absolutely positioned or fixed box whose flow container's border box is at (flowX, flowY).
    private static void Place(LayoutBox box, float flowX, float flowY, Frame frame, LayoutContext context)
    {
        ComputedStyle style = box.Style;
        bool isFixed = style.PositionScheme() == "fixed";
        box.ContainingBlock = isFixed ? frame.FixedBox : frame.AbsoluteBox;
        StyleFlow around = box.ContainingBlock?.Flow ?? frame.Page;
        LayoutRect rect = isFixed ? frame.Fixed : frame.Absolute;
        if (box.AreaInContainer is { } area)
            rect = area.Offset(rect.X, rect.Y);
        float cbWidth = rect.Width;
        float cbHeight = rect.Height;
        float staticX = flowX + box.StaticX - rect.X;
        float staticY = flowY + box.StaticY - rect.Y;

        BoxEdges border = TableLayout.BorderOf(box);
        float edgeBasis = around.IsVertical ? cbHeight : cbWidth;
        BoxEdges padding = TableLayout.PaddingOf(box, edgeBasis);
        float bpWidth = border.Horizontal + padding.Horizontal;
        float bpHeight = border.Vertical + padding.Vertical;
        bool borderBox = style.IsBorderBox();
        var units = new LayoutUnits(style);
        float? left = style.Inset(3, cbWidth);
        float? right = style.Inset(1, cbWidth);
        float? top = style.Inset(0, cbHeight);
        float? bottom = style.Inset(2, cbHeight);
        float? marginLeft = style.Margin(3, edgeBasis);
        float? marginRight = style.Margin(1, edgeBasis);
        float? marginTop = style.Margin(0, edgeBasis);
        float? marginBottom = style.Margin(2, edgeBasis);
        SelfAlignment? alignX = left is null || right is null ? null : Alignment(box, around, isAcross: true);
        SelfAlignment? alignY = top is null || bottom is null ? null : Alignment(box, around, isAcross: false);

        // stretch fills what the insets leave.
        float widthBasis = style.IsStretch(BoxStyles.Width) ? cbWidth - (left ?? 0) - (right ?? 0) : cbWidth;
        float? width = ContentSize(style, BoxStyles.Width, widthBasis, borderBox, bpWidth);
        float? height = ContentSize(style, BoxStyles.Height, cbHeight, borderBox, bpHeight);
        bool stretches = style.IsStretch(BoxStyles.Height);
        if (stretches)
            height = null;
        // A field stretches between its insets as any box does; media keep their size.
        bool replaced = box.Replaced != ReplacedKind.None && !ReplacedLayout.StretchesAsBox(box.Replaced);
        if (replaced)
        {
            float available = cbWidth - (left ?? 0) - (right ?? 0) - (marginLeft ?? 0) - (marginRight ?? 0) - bpWidth;
            float? down = style.Flow.IsVertical
                ? cbHeight - (top ?? 0) - (bottom ?? 0) - (marginTop ?? 0) - (marginBottom ?? 0) - bpHeight
                : null;
            (float w, float h) = BlockLayout.ReplacedSize(box, cbWidth, cbHeight, available, context, availableDown: down);
            (width, height) = (w, h);
        }

        // With top and bottom given and the height auto, the box stretches between them (§10.6.4). A sizing keyword is the
        // content height, which nothing stretches and auto margins centre, and so is a table's auto size.
        bool isTable = box.Part == TablePart.Table;
        float? stretched =
            height is null
            && !isTable
            && !style.IsSizingKeyword(BoxStyles.Height)
            && (stretches || top is not null && bottom is not null && alignY is null)
                ? Math.Max(0, cbHeight - (top ?? 0) - (bottom ?? 0) - (marginTop ?? 0) - (marginBottom ?? 0) - bpHeight)
                : null;
        StyledHeights.Give(box, cbHeight, stretched, context);
        PlaceCrossing(stretched);
        // An aspect ratio gives an auto width from the height, or an auto height from the width, rather than stretching.
        bool keywordWidth = style.IsSizingKeyword(BoxStyles.Width);
        (float least, float most) = (0, float.PositiveInfinity);
        float? length = null;
        if (!replaced && style.Ratio() is not null)
        {
            // The ratio of a box with vertical lines gives its width by the length of the lines, which its content makes.
            var crossing = box.Crossing is { IsOrthogonal: true } own ? own : null;
            bool isOfContent = left is null || right is null || alignX is not null;
            if (crossing is not null && width is null && height is null && stretched is null && isOfContent)
            {
                float roomDown = RoomDown() - (marginTop ?? 0) - (marginBottom ?? 0) - bpHeight;
                (float shortest, float longest) = BlockLayout.RatioLineLimits(box, cbWidth, bpWidth, bpHeight);
                float fitting = Math.Max(shortest, Math.Min(crossing.FitLines(box, roomDown, context), longest));
                length = BlockLayout.ClampHeight(style, fitting, cbHeight, bpHeight);
                PlaceCrossing(length);
            }
            if (
                width is null
                && (height ?? length ?? (crossing is not null || isOfContent || keywordWidth ? stretched : null)) is { } known
            )
                width = BlockLayout.RatioWidth(box, known, cbHeight, bpWidth, bpHeight, context, cbWidth);
            else
            {
                stretched = null;
                if (width is null)
                    (least, most) = BlockLayout.RatioLimits(box, cbHeight, bpWidth, bpHeight);
            }
        }

        PlaceCrossing(stretched ?? length);

        // Horizontally (§10.3.7): no inset given puts the box at its static position, in the room it has there.
        bool staysX = left is null && right is null;
        float room = staysX ? RoomAt(staticX, box.StaticEdgeX, cbWidth) : cbWidth - (left ?? 0) - (right ?? 0);
        room -= (marginLeft ?? 0) + (marginRight ?? 0) + bpWidth;
        if (keywordWidth)
            width ??= BlockLayout.ContentWidth(box, BoxStyles.Width, cbWidth, room, bpWidth, borderBox, context) is { } keyword
                ? Math.Max(least, Math.Min(keyword, most))
                : null;
        float usedWidth;
        bool fills = false;
        if (width is null)
        {
            float auto;
            if (left is not null && right is not null && !isTable && alignX is null)
                auto = Math.Max(0, room);
            else
            {
                (float min, float max) = BlockLayout.ContentIntrinsic(box, context);
                auto = Math.Min(Math.Max(min, room), max);
                PlaceCrossing(stretched, isOfContent: true);
            }
            float limited = Math.Max(least, Math.Min(auto, most));
            usedWidth = BlockLayout.ClampWidth(box, limited, cbWidth, room, bpWidth, borderBox, context);
            fills = usedWidth == auto && !isTable && alignX is null;
        }
        else
            usedWidth = replaced
                ? width.Value
                : BlockLayout.ClampWidth(box, width.Value, cbWidth, room, bpWidth, borderBox, context);
        if (isTable)
            usedWidth = Math.Max(usedWidth, BlockLayout.ContentIntrinsic(box, context).Min);
        bool hasAutoX = marginLeft is null || marginRight is null;
        bool hasAutoY = marginTop is null || marginBottom is null;
        // A max or min size that replaces an auto one leaves space to auto margins as a given size does (§10.4).
        if (!fills && left is not null && right is not null && (marginLeft is null || marginRight is null))
        {
            float free = cbWidth - left.Value - right.Value - usedWidth - bpWidth;
            if (marginLeft is null && marginRight is null)
            {
                marginLeft = free > 0 || around.IsVertical ? units.Part(free, 2) : 0;
                marginRight = free - marginLeft.Value;
                if (around.StartsAtRight)
                    (marginLeft, marginRight) = (marginRight, marginLeft);
            }
            else if (marginLeft is null)
                marginLeft = free - marginRight!.Value;
            else
                marginRight = free - marginLeft.Value;
        }
        marginLeft ??= 0;
        marginRight ??= 0;
        float outerWidth = marginLeft.Value + bpWidth + usedWidth + marginRight.Value;
        left ??= staysX ? StartAt(staticX, box.StaticEdgeX, cbWidth, outerWidth, units) : cbWidth - right!.Value - outerWidth;
        // Of two insets that leave the box no choice the one at the containing block's end gives way.
        float x = around.StartsAtRight && right is not null ? cbWidth - right.Value - outerWidth : left.Value;

        BlockLayout.Layout(
            box,
            cbWidth,
            cbHeight,
            context,
            shrinkToFit: true,
            contentWidth: usedWidth,
            contentHeight: replaced ? height : stretched ?? length
        );
        float outerHeight = box.Height;
        bool fillsHeight = stretched is { } full && outerHeight == full + bpHeight;
        if (!fillsHeight && top is not null && bottom is not null && (marginTop is null || marginBottom is null))
        {
            float free = cbHeight - top.Value - bottom.Value - outerHeight;
            if (marginTop is null && marginBottom is null)
            {
                marginTop = free > 0 || !around.IsVertical ? units.Part(free, 2) : 0;
                marginBottom = free - marginTop.Value;
            }
            else if (marginTop is null)
                marginTop = free - marginBottom!.Value;
            else
                marginBottom = free - marginTop.Value;
        }
        marginTop ??= 0;
        marginBottom ??= 0;
        float marginBox = marginTop.Value + outerHeight + marginBottom.Value;
        if (top is null && bottom is null)
            top = StartAt(staticY, box.StaticEdgeY, cbHeight, marginBox, units);
        float? over = top;
        if (top is null || around.StartsAtBottom && bottom is not null)
            top = cbHeight - bottom!.Value - marginBox;

        box.Margin = new BoxEdges(marginTop.Value, marginRight.Value, marginBottom.Value, marginLeft.Value);
        box.Insets = new BoxEdges(
            top.Value,
            right ?? cbWidth - left.Value - marginLeft.Value - box.Width - marginRight.Value,
            bottom ?? cbHeight - top.Value - marginTop.Value - outerHeight - marginBottom.Value,
            left.Value
        );
        box.X = rect.X + x + marginLeft.Value - flowX;
        box.Y = rect.Y + top.Value + marginTop.Value - flowY;
        // Auto margins have taken what an alignment would share.
        if (alignX is { } sharedX && !hasAutoX)
            box.X =
                rect.X
                + left.Value
                + sharedX.Shift(left.Value, right!.Value, outerWidth, cbWidth, units)
                + marginLeft.Value
                - flowX;
        if (alignY is { } sharedY && !hasAutoY)
            box.Y =
                rect.Y
                + over!.Value
                + sharedY.Shift(over.Value, bottom!.Value, marginBox, cbHeight, units)
                + marginTop.Value
                - flowY;
        if (context.IsVertical)
            VerticalFlow.TurnContent(box, context);

        // Percentages of its edges are of the length of the lines around it, and its own may run down the page.
        void PlaceCrossing(float? given, bool isOfContent = false)
        {
            if (around.IsVertical)
                box.Crossing ??= new FlowCrossing(null, isLimited: false, FrameTop.Top, FrameTop.Top);
            if (box.Crossing is not { } crossing)
                return;
            crossing.Place(new FlowCrossing.Placement(cbHeight, RoomDown(), given, edgeBasis, isOfContent));
        }

        float RoomDown() =>
            top is null && bottom is null ? RoomAt(staticY, box.StaticEdgeY, cbHeight) : cbHeight - (top ?? 0) - (bottom ?? 0);
    }

    // Where justify-self or align-self puts a box between its insets (CSS Positioned Layout 3 §4.1): out of them where it is
    // too large, and then inside its containing block, but for the word safe or unsafe. The edge is one of the page, and so is
    // the one the containing block starts at, the right one or the bottom where IsFromEnd is set.
    private readonly record struct SelfAlignment(StaticEdge Edge, string Overflow, bool IsFromEnd = false)
    {
        internal float Shift(float start, float end, float size, float whole, LayoutUnits units)
        {
            float free = whole - start - end - size;
            if (free < 0 && Overflow == "safe")
                return IsFromEnd ? free : 0;
            float shift = Edge switch
            {
                StaticEdge.Center => units.Part(free, 2),
                StaticEdge.End => free,
                _ => 0,
            };
            if (free >= 0 || Overflow == "unsafe")
                return shift;
            float place = start + shift;
            float most = whole - size;
            return (IsFromEnd ? Math.Min(most, Math.Max(0, place)) : Math.Max(0, Math.Min(place, most))) - start;
        }
    }

    // How a box stands across the page or down it: justify-self is along the lines of its containing block.
    private static SelfAlignment? Alignment(LayoutBox box, StyleFlow around, bool isAcross)
    {
        bool isAlongLines = isAcross != around.IsVertical;
        if (
            Alignment(box.Style, isAlongLines ? BoxStyles.JustifySelf : BoxStyles.AlignSelf, out EdgeBasis basis) is not { } align
        )
            return null;
        bool isFromEnd = isAcross ? around.StartsAtRight : around.StartsAtBottom;
        bool isTurned = basis switch
        {
            EdgeBasis.Own => isAcross ? box.Flow.StartsAtRight : box.Flow.StartsAtBottom,
            EdgeBasis.Physical => false,
            _ => isFromEnd,
        };
        return new SelfAlignment(isTurned ? align.Edge.Opposite() : align.Edge, align.Overflow, isFromEnd);
    }

    // Null where the box stretches, or fills what its insets leave.
    private static SelfAlignment? Alignment(ComputedStyle style, CssProperty property, out EdgeBasis basis)
    {
        string[] words = style.Keyword(property).Split(' ');
        basis = BoxTreeBuilder.BasisOf(words[^1]);
        if (words[^1] is "" or "auto" or "normal" or "stretch")
            return null;
        return new SelfAlignment(BoxTreeBuilder.EdgeOf(words[^1]), words.Length > 1 ? words[0] : "");
    }

    // Where an out-of-flow box would stand in a block container: its own alignment places it on the line that it would have for
    // itself, which is as wide as the container, or at its point of a line with others.
    internal static void NoteStatic(
        LayoutBox child,
        float left,
        float right,
        float y,
        bool isRightToLeft,
        bool isAmongOthers = false
    )
    {
        StaticEdge edgeX = StaticEdge.Start;
        EdgeBasis basis = EdgeBasis.Container;
        if (isAmongOthers)
            edgeX = Alignment(child.Style, BoxStyles.JustifySelf, out basis)?.Edge ?? StaticEdge.Start;
        else if (!child.Style.OriginallyInline && child.Justify is { FitsContent: true } justify)
            (edgeX, basis) = (justify.Edge, justify.Basis);
        if (basis == EdgeBasis.Physical && isRightToLeft || basis == EdgeBasis.Own && child.Flow.IsRightToLeft != isRightToLeft)
            edgeX = edgeX.Opposite();
        StaticEdge edgeY = Alignment(child.Style, BoxStyles.AlignSelf, out _)?.Edge ?? StaticEdge.Start;
        child.SetStaticPosition(new LayoutRect(left, y, right - left, 0), edgeX, edgeY, isRightToLeft);
    }

    // The length a box at a static position can take without leaving its containing block: from the point to the end, to both
    // sides of the point alike, or from the start to the point.
    private static float RoomAt(float point, StaticEdge edge, float size) =>
        edge switch
        {
            StaticEdge.Center => 2 * Math.Max(0, Math.Min(point, size - point)),
            StaticEdge.End => point,
            _ => size - point,
        };

    private static float StartAt(float point, StaticEdge edge, float size, float marginBox, LayoutUnits units)
    {
        if (edge == StaticEdge.Start)
            return point;
        float room = RoomAt(point, edge, size);
        return edge == StaticEdge.End ? point - marginBox : point - room / 2 + units.Part(room - marginBox, 2);
    }

    private static float? ContentSize(ComputedStyle style, CssProperty property, float basis, bool borderBox, float bp) =>
        style.LengthOrNull(property, basis) is { } value ? Math.Max(0, borderBox ? value - bp : value) : null;
}
