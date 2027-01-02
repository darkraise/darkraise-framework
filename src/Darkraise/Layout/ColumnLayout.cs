using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Darkraise.Css;
using Darkraise.Css.Values;
using Darkraise.Layout.Paging;

namespace Darkraise.Layout;

/// <summary>
/// Columns (CSS Multi-column Layout 1). The content between two boxes that span all columns is one flow
/// (<see cref="LayoutBox.IsColumnFlow"/>), laid out one column wide and cut into columns as a document is into pages; then every
/// box takes the place its column gives it. A box that goes on in the next column is the rectangle around its parts, and is
/// painted part by part (<see cref="LayoutBox.Slices"/>).
/// </summary>
/// <remarks>
/// Balanced columns start as high as their share of the content, and grow by the least that lets something more into one of them
/// until all of it fits, as Chrome does it. Only a child of the container spans its columns.
/// </remarks>
internal static class ColumnLayout
{
    // How often a flow is laid out again for higher columns; a flow in the columns of another one has fewer tries, since their
    // numbers multiply.
    private static readonly int[] Tries = [24, 4, 1];

    private static readonly CssProperty ColumnWidth = CssProperties.Find("column-width")!;
    private static readonly CssProperty ColumnCount = CssProperties.Find("column-count")!;
    private static readonly CssProperty ColumnFill = CssProperties.Find("column-fill")!;
    private static readonly CssProperty ColumnSpan = CssProperties.Find("column-span")!;

    // Where a box in the flow was before it was cut, and where the box is now.
    private readonly record struct Place(float OldX, float OldY, float X, float Y);

    // Start: where the first column is. From right to left that is the right end of the flow, and the pitch is negative.
    private readonly record struct Grid(float Height, float Pitch, float Start)
    {
        internal int At(float y) => Math.Max(0, (int)Math.Min(PageStack.MaxPages, (y + Paginator.Slack) / Height));
    }

    internal static bool AsksForColumns(ComputedStyle style) =>
        style.Get(ColumnCount) is not CssKeyword || style.Get(ColumnWidth) is not CssKeyword;

    internal static bool SpansColumns(LayoutBox box) =>
        box is { IsAnonymous: false, IsFloat: false, IsOutOfFlow: false } && box.Style.Keyword(ColumnSpan) == "all";

    // How many columns a width has room for, how wide they are, and what is between them.
    private static (int Count, float Width, float Gap) Used(ComputedStyle style, float room)
    {
        float gap = GapOf(style, room);
        float? asked = WidthOf(style);
        int count = CountOf(style) ?? int.MaxValue;
        if (asked is { } width)
            count = Math.Min(count, (int)Math.Clamp((room + gap) / Math.Max(1, width + gap), 1, PageStack.MaxPages));
        count = Math.Clamp(count, 1, PageStack.MaxPages);
        return (count, new LayoutUnits(style).Part(Math.Max(0, room - (count - 1) * gap), count), gap);
    }

    private static float GapOf(ComputedStyle style, float? room) =>
        style.Get(BoxStyles.ColumnGap) is CssKeyword
            ? (float)Math.Floor(style.FontSize + 0.5)
            : style.Gap(BoxStyles.ColumnGap, room);

    private static int? CountOf(ComputedStyle style) =>
        style.Get(ColumnCount) is CssKeyword ? null : (int)Math.Clamp(style.Number(ColumnCount), 1, PageStack.MaxPages);

    private static float? WidthOf(ComputedStyle style) => style.LengthOrNull(ColumnWidth, null);

    // The least and most widths of a flow, from those of its content.
    internal static (float Min, float Max) Intrinsic(ComputedStyle style, (float Min, float Max) content)
    {
        int count = CountOf(style) ?? 1;
        float gaps = (count - 1) * GapOf(style, null);
        return WidthOf(style) is { } width
            ? (Math.Min(content.Min, width), Math.Max(content.Max, width) * count + gaps)
            : (content.Min * count + gaps, content.Max * count + gaps);
    }

    // The heights the container leaves its columns.
    internal static void Limit(LayoutBox container, float? height, float most)
    {
        bool fills = height is not null && container.Style.Keyword(ColumnFill) == "auto";
        foreach (LayoutBox child in container.Children)
            if (child.IsColumnFlow)
                (child.ColumnLimit, child.FillsColumns) = (Math.Min(height ?? most, most), fills);
    }

    internal static CollapsedMargins Layout(LayoutBox flow, float room, float? height, LayoutContext context)
    {
        (int count, float width, float gap) = Used(flow.Style, room);
        int tries = Tries[Math.Min(context.ColumnDepth, Tries.Length - 1)];
        Paginator cut;
        float tall = 0;
        context.ColumnDepth++;
        for (int i = 0; ; i++)
        {
            BlockLayout.Layout(flow, room, height, context, formattingRoot: true, contentWidth: width);
            if (i == 0)
            {
                float share = new LayoutUnits(flow.Style).Whole(flow.Height / count);
                tall = Math.Max(1, Math.Min(flow.ColumnLimit, flow.FillsColumns ? float.PositiveInfinity : share));
            }
            cut = Cut(flow, tall, context);
            if (i == 0 && !flow.FillsColumns && cut.Runs.Count > 0)
            {
                BlockLayout.Layout(flow, room, height, context, formattingRoot: true, contentWidth: width);
                tall = Math.Max(1, Math.Min(flow.ColumnLimit, HighestShare(flow, count, context)));
                BlockLayout.Layout(flow, room, height, context, formattingRoot: true, contentWidth: width);
                cut = Cut(flow, tall, context);
            }
            bool fits = cut.Used <= count && !cut.IsForced;
            if (
                fits
                || i + 1 >= tries
                || tall >= flow.ColumnLimit
                || float.IsPositiveInfinity(cut.Shortage)
                || context.BudgetSpent
            )
                break;
            if (context.OverBudget)
            {
                context.BudgetSpent = true;
                break;
            }
            // With few tries left, the columns grow faster than by what is missing.
            float grown = i < 12 ? cut.Shortage : Math.Max(cut.Shortage, tall / 4);
            tall = Math.Min(flow.ColumnLimit, tall + grown);
        }
        context.ColumnDepth--;

        var grid = flow.Flow.IsRightToLeft ? new Grid(tall, -(width + gap), room - width) : new Grid(tall, width + gap, 0);
        MoveChildren(flow, new Place(0, 0, 0, 0), 0, grid, context);
        flow.Width = room;
        // One from right to left took what its one column leaves for its left margin.
        flow.Margin = flow.Margin with
        {
            Left = 0,
        };
        flow.Height = tall;
        flow.FlowColumns = (cut.Used, width, gap);
        return default;
    }

    private static Paginator Cut(LayoutBox flow, float height, LayoutContext context)
    {
        var cut = Paginator.CutColumns(flow, new PageStack(_ => height), context);
        context.HasCut();
        return cut;
    }

    // Between two breaks that the page asks for, the content has columns of its own: they are as high as the highest share of
    // those runs, when the columns that are left go one by one to the run with the highest.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static float HighestShare(LayoutBox flow, int count, LayoutContext context)
    {
        float whole = flow.Height * 2 + 1;
        List<float> runs = Cut(flow, whole, context).Runs;
        // The content may have moved so that none of the breaks met before is one still.
        if (runs.Count == 0)
            runs.Add(flow.Height);
        var shares = new PriorityQueue<(float Run, int Parts), float>(runs.Count);
        foreach (float run in runs)
            shares.Enqueue((run, 1), -run);
        context.Step(Math.Max(runs.Count, count));
        for (int left = count - runs.Count; left > 0; left--)
        {
            (float run, int parts) = shares.Dequeue();
            shares.Enqueue((run, parts + 1), -run / (parts + 1));
        }
        shares.TryPeek(out _, out float highest);
        return new LayoutUnits(flow.Style).Whole(-highest);
    }

    internal static long BytesOf(int slices) => 64 + (long)slices * Unsafe.SizeOf<ColumnSlice>();

    // A box as a whole goes where its top is; one in several columns is cut. Boxes that are not placed yet keep to where they
    // would be in the flow.
    private static void Move(LayoutBox box, in Place parent, in Grid grid, LayoutContext context)
    {
        context.Step(1);
        if (box.IsOutOfFlow)
        {
            float place = parent.OldY + box.StaticY;
            int at = grid.At(place);
            box.StaticX += parent.OldX + grid.Start - parent.X + at * grid.Pitch;
            box.StaticY = place - at * grid.Height - parent.Y;
            return;
        }
        float x = parent.OldX + box.X,
            y = parent.OldY + box.Y,
            bottom = y + box.Height;
        int first = grid.At(y);
        // The space below a table's last row takes no column of its own.
        float spacing = box.Table is { } table ? table.SpacingY : 0;
        int last = Paginator.IsWhole(box, WritingMode.Horizontal)
            ? first
            : Math.Max(first, grid.At(bottom - spacing - 2 * Paginator.Slack));
        if (last > first)
        {
            context.Step(last - first);
            context.Budget.TakeLines(BytesOf(last - first + 1));
            // Past what a layout may keep, a box goes on below its first column.
            if (context.Budget.AreLinesCut)
            {
                context.Budget.TakeLines(-BytesOf(last - first + 1));
                last = first;
            }
        }
        // The leftmost column that the box is in.
        int leftmost = grid.Pitch < 0 ? last : first;
        float left = x + grid.Start + leftmost * grid.Pitch;
        box.X = left - parent.X;
        if (first == last)
        {
            box.Y = y - first * grid.Height - parent.Y;
            return;
        }
        box.Y = -parent.Y;
        var slices = new List<ColumnSlice>(last - first + 1);
        for (int i = first; i <= last; i++)
        {
            float top = y - i * grid.Height;
            float from = Math.Max(0, top);
            slices.Add(
                new ColumnSlice(
                    new LayoutRect((i - leftmost) * grid.Pitch, from, box.Width, Math.Min(grid.Height, top + box.Height) - from),
                    top,
                    new LayoutRect(0, 0, box.Width, box.Height)
                )
            );
        }
        box.Slices = slices;
        box.Width += (last - first) * Math.Abs(grid.Pitch);
        box.Height = grid.Height;
        MoveChildren(box, new Place(x, y, left, 0), first, grid, context);
    }

    // The children of a box that starts in the first of its columns.
    private static void MoveChildren(LayoutBox box, in Place place, int first, in Grid grid, LayoutContext context)
    {
        if (box.Marker is { } marker)
        {
            marker.X += place.OldX + grid.Start + first * grid.Pitch - place.X;
            marker.Y += place.OldY - first * grid.Height - place.Y;
        }
        if (box.ChildrenInline && box.Lines is { Count: > 0 } lines)
        {
            MoveLines(box, lines, place, grid, context);
            return;
        }
        foreach (LayoutBox child in box.Children)
            Move(child, place, grid, context);
    }

    private static void MoveLines(LayoutBox box, List<LineBox> lines, Place place, Grid grid, LayoutContext context)
    {
        context.Step(lines.Count);
        float[] ends = [.. lines.Select(line => line.Top + line.Height)];
        var shifts = new (float X, float Y)[lines.Count];
        for (int i = 0; i < lines.Count; i++)
        {
            LineBox line = lines[i];
            int at = grid.At(place.OldY + line.Top);
            (float dx, float dy) = shifts[i] = (
                place.OldX + grid.Start + at * grid.Pitch - place.X,
                place.OldY - at * grid.Height - place.Y
            );
            line.Top += dy;
            line.Baseline += dy;
            line.Left += dx;
            foreach (ref LineFragment fragment in CollectionsMarshal.AsSpan(line.Fragments))
                fragment = fragment with { Rect = fragment.Rect.Offset(dx, dy) };
        }
        MoveInline(box.Children);

        void MoveInline(List<LayoutBox> boxes)
        {
            foreach (LayoutBox child in boxes)
            {
                context.Step(1);
                if (child.IsFloat || child.IsOutOfFlow || child.Kind == BoxKind.Block)
                    Move(child, place, grid, context);
                else if (child.IsAnnotation)
                    Paginator.MoveAnnotation(child, ShiftAt, default, Paginator.Slack);
                else if (child.Kind == BoxKind.Atomic)
                {
                    (float dx, float dy) = ShiftAt(child.Y + child.Height / 2);
                    child.X += dx;
                    child.Y += dy;
                }
                else
                {
                    if (child.Fragments is { } fragments)
                        foreach (ref LayoutRect rect in CollectionsMarshal.AsSpan(fragments))
                        {
                            (float dx, float dy) = ShiftAt(rect.Y + rect.Height / 2);
                            rect = rect.Offset(dx, dy);
                        }
                    MoveInline(child.Children);
                }
            }
        }

        // Of the line that a place is in.
        (float X, float Y) ShiftAt(float y)
        {
            int at = Array.BinarySearch(ends, y);
            at = at >= 0 ? at + 1 : ~at;
            return shifts[Math.Min(at, shifts.Length - 1)];
        }
    }
}

/// <summary>
/// The part of a box in one column: the rectangle that shows, how far down from the top of the box's own rectangle the whole of
/// the uncut box starts, and that box.
/// </summary>
internal readonly record struct ColumnSlice(LayoutRect Shown, float WholeTop, LayoutRect Whole);
