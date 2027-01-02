using System.Runtime.CompilerServices;
using Darkraise.Css;

namespace Darkraise.Layout;

/// <summary>Block layout in a formatting context that has floats (CSS 2.1 §9.5): the flow of <see cref="BlockLayout"/> beside and below them.</summary>
internal static class FloatLayout
{
    // Starts a box in the floats around it, or with ones of its own; null where no float concerns it.
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static FloatSpace.Level? Enter(LayoutBox box, float cbWidth, in BlockLayout.Sizing sizing, LayoutContext context)
    {
        if (!sizing.FormattingRoot && context.Floats is { Current: { } parent } space)
        {
            float shift = box.Justify is null ? 0 : BlockLayout.JustifyOffset(box, cbWidth);
            return space.Open(box, parent.ContentX + box.Margin.Left + shift, sizing.CanCollapseTop);
        }
        context.Floats = null;
        if (!box.HoldsFloats || box.HasItems || box.Part == TablePart.Table || box.Replaced != ReplacedKind.None)
            return null;
        context.Floats = new FloatSpace(context);
        return context.Floats.OpenRoot(box);
    }

    // The root of a formatting context is as high as its floats at least (CSS 2.1 §10.6.7).
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void EndRoot(FloatSpace.Level root, ref float content, ref MarginSet pending)
    {
        root.Space.Finish();
        float floats = root.Space.Bottom(FloatSides.Both) - root.Box.ContentTop;
        if (floats > content + pending.ValueAtEndOf(root.Box))
            (content, pending) = (floats, default);
    }

    // Stacks block-level children; returns the content height.
    internal static float LayoutChildren(
        FloatSpace.Level level,
        float width,
        float? height,
        out bool through,
        out MarginSet pending,
        LayoutContext context
    )
    {
        LayoutBox box = level.Box;
        foreach (LayoutBox child in box.Children)
        {
            if (ReferenceEquals(child, box.Legend))
                continue;
            if (child.IsOutOfFlow)
                NotePlace(child, level, width);
            else if (child.IsFloat)
            {
                BlockLayout.Layout(child, width, height, context, shrinkToFit: true);
                level.Space.Add(child, level);
            }
            else
                LayoutChild(child, level, width, height, context);
        }
        return Extent(level, out through, out pending);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void NotePlace(LayoutBox child, FloatSpace.Level level, float width)
    {
        LayoutBox box = level.Box;
        (float left, float right) = (box.ContentLeft, box.ContentLeft + width);
        if (child.Style.OriginallyInline)
        {
            (float taken, float cut) = TakenBeside(level, width);
            // Floats that leave nothing have a line from right to left begin at their left end, as they have a box (RoomOf).
            float free = box.Flow.IsRightToLeft ? Math.Max(0, width - cut) : width - cut;
            left = right = left + (taken + InlineLayout.EmptyLineStart(box.Style, free));
        }
        float y = level.Top is { } top ? level.Space.Edge + level.Space.Strut.Value - top : box.ContentTop;
        Positioning.NoteStatic(child, left, right, y, box.Flow.IsRightToLeft);
    }

    // How much of a container's width floats take at its left, and in all, where the flow is.
    internal static (float Left, float Both) TakenBeside(FloatSpace.Level level, float width)
    {
        FloatSpace space = level.Space;
        if (space.IsEmpty)
            return default;
        float left = level.ContentX;
        FloatSpace.Attempt before = space.Try(0);
        (float from, float to) = space.Band(space.Edge, 0, left, left + width);
        space.TakeBack(before);
        return (from - left, width - (to - from));
    }

    // The height a container's content came to, whether nothing in it fixed its top, and the margins at its end.
    internal static float Extent(FloatSpace.Level level, out bool through, out MarginSet pending)
    {
        through = level.Top is null;
        pending = through ? default : level.Space.Strut;
        return level.Top is { } top ? Math.Max(0, level.Space.Edge - top - level.Box.ContentTop) : 0;
    }

    // Lays out a block-level child in flow and gives it its place in the container.
    internal static void LayoutChild(LayoutBox child, FloatSpace.Level level, float width, float? height, LayoutContext context)
    {
        FloatSpace space = level.Space;
        FloatSides sides = child.IsAnonymous ? FloatSides.None : child.ClearedSides;
        bool isParted = space.Part(sides);
        if (StandsBeside(child))
        {
            LayoutBeside(child, level, width, height, isParted, context);
            return;
        }
        if (!isParted)
            space.Clear(sides);
        BlockLayout.Layout(child, width, height, context);
        Settle(child, level, width);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Settle(LayoutBox child, FloatSpace.Level level, float width)
    {
        child.X = level.Box.ContentLeft + child.Margin.Left;
        if (child.Justify is not null)
            child.X += BlockLayout.JustifyOffset(child, width);
        child.Y = level.Top is { } top && level.Space.ClosedTop is { } own ? own - top : level.Box.ContentTop;
    }

    // A box that no float outside it reaches into: it is put beside them or below.
    private static bool StandsBeside(LayoutBox box) =>
        BlockLayout.EstablishesFormattingContext(box)
        || box.Replaced != ReplacedKind.None
        || box.Part != TablePart.None
        || box.HasItems;

    // A formatting context root goes beside the floats where it has the room, else below them. Its margins overlap the
    // floats, and where it is moved down they part from those before it, as with clearance.
    private static void LayoutBeside(
        LayoutBox child,
        FloatSpace.Level level,
        float width,
        float? height,
        bool isParted,
        LayoutContext context
    )
    {
        FloatSpace space = level.Space;
        float margin = child.IsAnonymous || isParted ? 0 : child.Style.Margin(0, width) ?? 0;
        // The container keeps its own place where only its child goes below floats.
        float cleared = child.IsAnonymous ? float.NegativeInfinity : space.Bottom(child.ClearedSides);
        float y;
        float? laidOut = null;
        if (space.HasUnresolved)
        {
            FloatSpace.Attempt before = space.Try(margin);
            y = space.Edge;
            if (cleared <= y && Fit(child, level, width, height, ref y, ref laidOut, onlyHere: true, context))
            {
                Take(child, level, y);
                return;
            }
            space.TakeBack(before);
        }
        else
            space.Strut.Add(margin, child.HasQuirkyTop);
        y = Math.Max(space.Resolve(), cleared);
        Fit(child, level, width, height, ref y, ref laidOut, onlyHere: false, context);
        Take(child, level, y);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Take(LayoutBox child, FloatSpace.Level level, float y)
    {
        child.Y = y - level.Top!.Value;
        child.X -= level.X;
        level.Space.Edge = y + child.Height;
        level.Space.Strut = MarginSet.Below(child);
    }

    // Lays the box out in the first place from y on that is wide and high enough; false when that is not at y itself and has
    // to be. Its X is in the formatting context then. The width it was last laid out for goes from one try to the next: a
    // layout made anew by each doubles with every level of nesting.
    private static bool Fit(
        LayoutBox child,
        FloatSpace.Level level,
        float width,
        float? height,
        ref float y,
        ref float? laidOut,
        bool onlyHere,
        LayoutContext context
    )
    {
        FloatSpace space = level.Space;
        float left = level.ContentX;
        float right = left + width;
        float reach = 0;
        while (true)
        {
            (float from, float to) = space.Band(y, reach, left, right);
            bool isWhole = from <= left && to >= right;
            Room room = RoomOf(child, width, left, right, from, to);
            if (!isWhole)
            {
                BoxEdges margin = child.Margin;
                float taken = BlockLayout.WidthIn(child, width, height, room.Width, context);
                // Its left margin is what this room leaves it, which is not that of the layout it may keep.
                if (child.OuterFlow.IsRightToLeft)
                    child.Margin = margin;
                // In a container without a width only floats at its left have it go below them, whatever its direction (Chrome).
                if (taken > room.Free + InlineLayout.Epsilon && (width > 0 || from > left) && space.NextBottom(y) is { } next)
                {
                    if (onlyHere)
                        return false;
                    (y, reach) = (next, 0);
                    continue;
                }
            }
            if (laidOut is not null && laidOut != room.Width && context.OverBudget)
                context.BudgetSpent = true;
            else if (laidOut != room.Width)
            {
                BlockLayout.Layout(child, width, height, context, formattingRoot: true, room: isWhole ? null : room.Width);
                laidOut = room.Width;
            }
            Seat(child, isWhole, room, left, width);
            if (reach >= child.Height || space.LastTop <= y || space.Band(y, child.Height, left, right) == (from, to))
                return true;
            reach = child.Height;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Seat(LayoutBox child, bool isWhole, Room room, float left, float width)
    {
        if (isWhole)
            child.X = left + child.Margin.Left + (child.Justify is null ? 0 : BlockLayout.JustifyOffset(child, width));
        else if (child.OuterFlow.IsRightToLeft)
            child.X =
                room.End
                - child.Width
                - (!child.IsAnonymous && child.Style.Margin(1, width) is null ? child.Margin.Right : 0)
                + (child.Justify is null ? 0 : BlockLayout.JustifyOffset(child, room.Width));
        else
            child.X =
                room.Start
                + (!child.IsAnonymous && child.Style.Margin(3, width) is null ? child.Margin.Left : 0)
                + (child.Justify is null ? 0 : BlockLayout.JustifyOffset(child, room.Width));
    }

    // Where a box starts beside floats and ends at most, how wide it may be, and that with its margins, which it takes them
    // from again.
    private readonly record struct Room(float Start, float End, float Free, float Width);

    // Margins count from the container's edges, not from the floats, which lie on them.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Room RoomOf(LayoutBox child, float width, float left, float right, float from, float to)
    {
        ComputedStyle style = child.Style;
        float before = child.IsAnonymous ? 0 : style.Margin(3, width) ?? 0;
        float behind = child.IsAnonymous ? 0 : style.Margin(1, width) ?? 0;
        float start = Math.Max(from, left + Math.Max(0, before));
        // Floats that leave nothing leave it at their left, from right to left too.
        float end = Math.Min(child.OuterFlow.IsRightToLeft ? Math.Max(from, to) : to, right - Math.Max(0, behind));
        float free = child.OuterFlow.IsRightToLeft ? end - from : Math.Max(from, to) - start;
        return new Room(start, end, free, Math.Max(0, Math.Max(0, end - start) + before + behind));
    }

    // The min-content and max-content widths of block-level children among floats: floats and what stands beside them add up
    // where nothing wraps.
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static (float Min, float Max) Intrinsic(LayoutBox box, LayoutContext context)
    {
        float min = 0;
        float max = 0;
        float left = 0;
        float right = 0;
        foreach (LayoutBox child in box.Children)
        {
            if (child.IsOutOfFlow || child.HidesContent)
                continue;
            FloatSides cleared = child.IsAnonymous ? FloatSides.None : child.ClearedSides;
            if (cleared != FloatSides.None)
            {
                max = Math.Max(max, left + right);
                if ((cleared & FloatSides.Left) != 0)
                    left = 0;
                if ((cleared & FloatSides.Right) != 0)
                    right = 0;
            }
            (float childMin, float childMax) = BlockLayout.Intrinsic(child, context);
            min = Math.Max(min, childMin);
            if (child.IsFloat)
            {
                if (child.FloatSide == FloatSides.Left)
                    left += Math.Max(0, childMax);
                else
                    right += Math.Max(0, childMax);
                continue;
            }
            max = Math.Max(max, left + right);
            if (StandsBeside(child))
            {
                float before = child.IsAnonymous ? 0 : child.Style.Margin(3, null) ?? 0;
                float behind = child.IsAnonymous ? 0 : child.Style.Margin(1, null) ?? 0;
                max = Math.Max(
                    max,
                    childMax
                        - before
                        - behind
                        + (left > 0 ? Math.Max(left, before) : before)
                        + (right > 0 ? Math.Max(right, behind) : behind)
                );
            }
            else
                max = Math.Max(max, child.IsAnonymous && child.ChildrenInline ? childMax + left + right : childMax);
            left = right = 0;
        }
        return (min, Math.Max(max, left + right));
    }
}
