using System.Runtime.InteropServices;
using Darkraise.Css;
using Darkraise.Css.Values;

namespace Darkraise.Layout.Paging;

/// <summary>
/// Parts a laid-out document into pages (CSS Fragmentation 3): lines, pictures and what else cannot be cut move down to the next
/// page where the end of one would go through them, with everything after them. The boxes stay in one sheet, whose strips are
/// the pages, so that a box that goes on over pages is painted in slices.
/// </summary>
/// <remarks>
/// Text is not broken into lines again: pages differ in height, not in width. A table's head is not repeated. The columns of
/// <see cref="ColumnLayout"/> are cut as pages of one height, before what is out of the flow is placed. A vertical document is
/// given in the frame it was laid out in (<see cref="VerticalFlow.ToFrame"/>), where its lines are horizontal.
/// </remarks>
internal sealed class Paginator
{
    // What rounding may leave over a page's end.
    internal const float Slack = 1 / 32f;

    private const float HiddenAt = 500;

    // Farther than any page is high.
    private const float OutOfSight = 20_000;

    private static readonly CssProperty BreakBefore = CssProperties.Find("break-before")!;
    private static readonly CssProperty BreakAfter = CssProperties.Find("break-after")!;
    private static readonly CssProperty BreakInside = CssProperties.Find("break-inside")!;
    private static readonly CssProperty Orphans = CssProperties.Find("orphans")!;
    private static readonly CssProperty Widows = CssProperties.Find("widows")!;

    private readonly PageStack _pages;
    private readonly LayoutContext _context;
    private readonly WritingMode _mode;
    private readonly float _height;

    // Style sheets hide things far beside the page too: at its left, and at its right where text runs from there.
    private readonly float _hiddenFrom;

    // Whether a box has been met that a column may start with, but for the first of all.
    private bool _isPastFirst;

    // How far down something has been put that a page would not be left empty without.
    private float _placed;

    // Whether the pages are the columns of a box.
    private bool _isColumns;

    /// <summary>The least that a page would have to be higher to take one more of what was moved to the next, or was cut.</summary>
    internal float Shortage { get; private set; } = float.PositiveInfinity;

    /// <summary>Whether something is cut, or parted, that should not be.</summary>
    internal bool IsForced { get; private set; }

    /// <summary>
    /// How high what stands between two breaks that are asked for is, with the margin below it; empty without such a break.
    /// </summary>
    internal List<float> Runs { get; } = [];

    /// <summary>How many pages have something on them.</summary>
    internal int Used { get; private set; } = 1;

    // A place far down is a rounder number.
    private float Give => Math.Max(Slack, _placed * 2.4e-7f);

    private Paginator(PageStack pages, LayoutContext context, LayoutBox root)
    {
        _hiddenFrom = root.Flow.IsRightToLeft ? root.Width + HiddenAt : float.PositiveInfinity;
        _pages = pages;
        _context = context;
        _mode = root.Flow.Mode;
        _height = root.Height;
    }

    private enum Break : byte
    {
        None,
        Avoid,
        Page,
        Left,
        Right,
    }

    /// <summary>Moves the boxes of a document; its size is measured again by the caller.</summary>
    internal static void Run(LayoutBox root, PageStack pages, LayoutContext context)
    {
        var paginator = new Paginator(pages, context, root);
        root.Height += paginator.Flow(root, root.Y);
        pages.Reach(Math.Max(paginator._placed, Slack));
    }

    /// <summary>Moves the boxes of a flow of columns, each below the one before it.</summary>
    internal static Paginator CutColumns(LayoutBox flow, PageStack pages, LayoutContext context)
    {
        var paginator = new Paginator(pages, context, flow) { _isColumns = true };
        float extra = paginator.FlowContent(flow, 0);
        if (paginator.Runs.Count > 0)
            paginator.Runs.Add(flow.Height + extra - pages.TopOf(pages.PageAt(Math.Max(0, paginator._placed - Slack))));
        paginator.Used = pages.PageAt(Math.Max(0, paginator._placed - 2 * Slack)) + 1;
        return paginator;
    }

    // Something that ends there does not fit the page it starts on.
    private void Miss(float end, float bottom, bool isForced = false)
    {
        if (end - bottom <= Slack)
            return;
        Shortage = Math.Min(Shortage, end - bottom);
        IsForced |= isForced;
    }

    // What nothing can cut, on the page where it is now.
    private void PlaceWhole(float top, float height)
    {
        if (_isColumns)
            Miss(top + height, _pages.TopOf(_pages.PageAt(top + Slack) + 1), isForced: true);
        Place(top + height);
    }

    // Parts the content of a box whose top is there, and gives how much taller that makes the box.
    private float Flow(LayoutBox box, float top)
    {
        _context.Step(1);
        if (_pages.IsFull || IsWhole(box))
        {
            PlaceWhole(top, box.Height);
            return 0;
        }

        float extra = FlowContent(box, top);
        // The padding and the border below its content are on a page too.
        if (_isColumns && box.Border.Bottom + box.Padding.Bottom > 0)
        {
            float bottom = top + box.Height + extra;
            Miss(bottom, _pages.TopOf(_pages.PageAt(Math.Max(0, _placed - Slack)) + 1));
            Place(bottom);
        }
        return extra;
    }

    private float FlowContent(LayoutBox box, float top)
    {
        if (box.ChildrenInline && box.Lines is { Count: > 0 })
            return FlowLines(box, top);
        float before = _placed;
        List<LayoutBox> children = box.ChildrenInline ? [.. FloatsIn(box).OrderBy(one => one.Y)] : InFlow(box);
        float[]? rowTops = box.Table is null ? null : [.. box.Table.Rows.Select(TopOfRow)];
        float[]? rowBottoms = box.Table is null ? null : [.. box.Table.Rows.Select(row => TopOfRow(row) + row.Box.Height)];
        float extra = 0;
        var shifts = new List<(float From, float Shift)>();
        for (int i = 0; i < children.Count; )
        {
            int next = EndOfBand(children, i);
            float start = children[i].Y,
                y = top + start + extra,
                to = StartOf(children, i, next, y, y - start);
            extra += to - y;
            shifts.Add((start, extra));
            if (next == i + 1)
            {
                LayoutBox child = children[i];
                child.Y += extra;
                float growth = Flow(child, top + child.Y);
                child.Height += growth;
                extra += growth;
            }
            else
                extra += FlowBand(children[i..next], top, extra);
            i = next;
        }

        List<LayoutBox> aside = Aside(box);
        foreach (LayoutBox child in aside)
        {
            _context.Step(1);
            if (_isColumns)
                child.StaticY += ShiftAt(child.StaticY);
            else
                child.Y += ShiftAt(child.Y);
        }

        if (!_isColumns)
            FlowAside(aside, top, before);
        if (children.Count == 0 && box.Height > 0 && (_isColumns || box.Border != default))
        {
            // An empty box goes on over the page's end.
            if (_isColumns)
                Miss(top + box.Height, _pages.TopOf(_pages.PageAt(Math.Max(0, top - Slack)) + 1));
            Place(top + box.Height);
        }
        if (rowTops is not null)
            MoveGrid(box, rowTops, rowBottoms!, extra);
        return extra;

        float ShiftAt(float y)
        {
            int low = 0,
                high = shifts.Count;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (shifts[middle].From <= y)
                    low = middle + 1;
                else
                    high = middle;
            }

            return low == 0 ? 0 : shifts[low - 1].Shift;
        }

        float TopOfRow(TableRow row) => row.Box.Y + (ReferenceEquals(row.Section, box) ? 0 : row.Section.Y);
    }

    // The lines of a table that its borders are drawn along go with its rows.
    private static void MoveGrid(LayoutBox table, float[] tops, float[] bottoms, float growth)
    {
        TableGrid grid = table.Table!;
        for (int row = 0; row < tops.Length; row++)
        {
            LayoutBox box = grid.Rows[row].Box,
                section = grid.Rows[row].Section;
            float now = box.Y + (ReferenceEquals(section, table) ? 0 : section.Y);
            if (row < grid.RowTops.Length)
                grid.RowTops[row] += now - tops[row];
            if (row + 1 < grid.RowLines.Length)
                grid.RowLines[row + 1] += now + box.Height - bottoms[row];
        }

        table.GridArea = table.GridArea with { Height = table.GridArea.Height + growth };
    }

    // Boxes beside each other, which do not fit a page together or lie on one: each goes on for itself below those above it.
    private float FlowBand(List<LayoutBox> band, float top, float extra)
    {
        float before = _placed,
            most = _placed,
            growth = 0;
        var done = new List<(float Bottom, float Shift)>(band.Count);
        foreach (LayoutBox child in band)
        {
            float shift = 0;
            _context.Step(1 + done.Count);
            foreach ((float bottom, float by) in done)
                if (bottom <= child.Y + Slack)
                    shift = Math.Max(shift, by);
            float end = child.Y + child.Height;
            child.Y += extra + shift;
            _placed = shift > 0 ? Math.Max(before, top + child.Y) : before;
            float grown = Flow(child, top + child.Y);
            child.Height += grown;
            done.Add((end, shift + grown));
            growth = Math.Max(growth, shift + grown);
            most = Math.Max(most, _placed);
        }

        _placed = most;
        return growth;
    }

    // Where a band starts: where it is, or at the top of a later page.
    private float StartOf(List<LayoutBox> children, int from, int next, float y, float origin)
    {
        int page = _pages.PageAt(y);
        // Nothing breaks before the first of the content: its column has to hold the margin above it.
        _isPastFirst |= from > 0;
        if (_isColumns && !_isPastFirst)
            Miss(y + NeededBy(children, from, next, page), _pages.TopOf(1), isForced: true);
        Break before = from == 0 ? Break.None : Between(children, from);
        if (before >= Break.Page)
        {
            if (_placed <= Give)
                return y;
            int target = _pages.PageAt(Math.Max(0, _placed - Give)) + 1;
            if (_isColumns)
                Runs.Add(_placed - _pages.TopOf(target - 1) + Math.Max(0, children[from - 1].Margin.Bottom));
            if (before != Break.Page && _pages.IsLeft(target) != (before == Break.Left))
                target++;
            // What was put on pages from elsewhere, as beside this, may reach further.
            return _pages.TopOf(target) + Math.Max(0, children[from].Margin.Top);
        }

        float top = _pages.TopOf(page);
        if (_placed <= top + Give)
        {
            // Margins at a break take no room.
            float margin =
                from == 0 ? 0
                : children[from].Part is TablePart.Row or TablePart.RowGroup
                    ? children[from].Y - children[from - 1].Y - children[from - 1].Height
                : Math.Max(children[from - 1].Margin.Bottom, children[from].Margin.Top);
            return page == 0 || y <= top || margin <= 0 ? y : Math.Max(top, y - margin);
        }

        float needed = NeededBy(children, from, next, page),
            chain = needed;
        // Headings stay with what follows them where all of it fits a page. A box that has to stay with the one before it is
        // too late to move for that.
        for (int last = next; before != Break.Avoid && last < children.Count && Between(children, last) == Break.Avoid; )
        {
            int end = EndOfBand(children, last);
            chain = Math.Max(chain, children[last].Y - children[from].Y + NeededBy(children, last, end, page));
            if (chain > _pages.HeightOf(page + 1))
                break;
            last = end;
        }

        if (chain <= _pages.HeightOf(page + 1) + Give)
            needed = chain;
        else
            Miss(chain, _pages.HeightOf(page + 1), isForced: true);

        float bottom = _pages.TopOf(page + 1);
        Miss(y + needed, bottom);
        return y + needed > bottom + Give && needed <= _pages.HeightOf(page + 1) + Give ? bottom : y;
    }

    private float NeededBy(List<LayoutBox> children, int from, int next, int page)
    {
        float room = _pages.HeightOf(page + 1),
            needed = 0,
            all = 0;
        for (int i = from; i < next; i++)
        {
            all = Math.Max(all, BottomOf(children[i]) - children[from].Y);
            needed = Math.Max(needed, children[i].Y - children[from].Y + NeededBy(children[i], room));
        }

        // What lies beside each other stays together where it can.
        return next > from + 1 && all <= room ? all : needed;
    }

    // How much of a box has to be on the page it starts on.
    private float NeededBy(LayoutBox box, float room)
    {
        _context.Step(1);
        if (IsWhole(box))
            return Math.Min(box.Height, room);
        if (
            !box.IsAnonymous
            && box.Style.Keyword(BreakInside) is var inside
            && (inside == "avoid" || inside == (_isColumns ? "avoid-column" : "avoid-page"))
        )
        {
            if (box.Height <= room)
                return box.Height;
            Miss(box.Height, room, isForced: true);
        }
        if (box.Part == TablePart.Row && box.Height <= room)
            return BottomOf(box) - box.Y;
        if (box.ChildrenInline)
        {
            if (box.Lines is not { Count: > 0 } lines)
                return 0;
            if (lines[0].Block is { } block)
                return lines[0].Top + NeededBy(block, room);
            int least = Lines(box, Orphans);
            // As Chrome does it, a column takes the first lines of a box that has too few for both.
            if (lines.Count < least + (_isColumns ? 0 : Lines(box, Widows)))
                least = lines.Count;
            float all = lines[least - 1].Top + lines[least - 1].Height;
            return all <= room ? all : lines[0].Top + lines[0].Height;
        }

        List<LayoutBox> children = InFlow(box);
        if (children.Count == 0)
            return 0;
        int end = EndOfBand(children, 0);
        float needed = 0,
            band = 0;
        for (int i = 0; i < end; i++)
        {
            band = Math.Max(band, BottomOf(children[i]));
            needed = Math.Max(needed, children[i].Y + NeededBy(children[i], room));
        }

        return end > 1 && band <= room ? band : needed;
    }

    private static int Lines(LayoutBox box, CssProperty property) => (int)Math.Clamp(box.Style.Number(property), 1, 1000);

    private float FlowLines(LayoutBox box, float top)
    {
        List<LineBox> lines = box.Lines!;
        float before = _placed;
        _context.Step(lines.Count);
        float[] shifts = new float[lines.Count],
            ends = [.. lines.Select(line => line.Top + line.Height)];
        LayoutBox[] floats = [.. FloatsIn(box).OrderBy(one => one.Y)];
        int widows = Lines(box, Widows),
            orphans = Lines(box, Orphans),
            // The first line of the page, and the first float not met.
            first = 0,
            nextFloat = 0;
        float extra = 0;
        for (int i = 0; i < lines.Count; i++)
        {
            LineBox line = lines[i];
            float y = top + line.Top + extra;
            int page = _pages.PageAt(y);
            float room = _pages.HeightOf(page + 1),
                needed = line.Block is { } inner
                    ? Math.Min(line.Height, NeededBy(inner, room))
                    : ShownHeight(line) + line.Beyond.Behind;
            for (; nextFloat < floats.Length && (i + 1 == lines.Count || floats[nextFloat].Y < lines[i + 1].Top); nextFloat++)
                if (floats[nextFloat].Y + floats[nextFloat].Height - line.Top is var beside && beside <= room)
                    needed = Math.Max(needed, beside);
            float overflow = y + needed - _pages.TopOf(page + 1);
            bool isCut = overflow > Give && _placed > _pages.TopOf(page) + Give;
            if (overflow > Give)
                Miss(overflow, 0, isForced: !isCut);
            // A line that comes to lie at the top of a page has nothing cut, but may leave too few there.
            bool isAtTop = !isCut && i > first && page > 0 && _placed <= _pages.TopOf(page) + Give;
            if (isCut || isAtTop)
            {
                int at = i;
                if (line.Block is null && lines.Count - i < widows && lines.Count - widows - first >= orphans)
                    at = lines.Count - widows;
                if (line.Block is null && first == 0 && at < orphans && at > 0)
                {
                    IsForced = true;
                    if (isAtTop)
                        Miss(needed, 0);
                }
                float by = Math.Max(
                    0,
                    _pages.TopOf(isCut ? page + 1 : page)
                        + lines[at].Beyond.Before
                        - (top + lines[at].Top + (at == i ? extra : shifts[at]))
                );
                for (int moved = at; moved < i; moved++)
                    shifts[moved] += by;
                extra = at == i ? extra + by : shifts[at];
                first = at;
                y = top + line.Top + extra;
            }

            shifts[i] = extra;
            if (line.Block is { } block)
            {
                float growth = Flow(block, y + block.Y - line.Top);
                block.Height += growth;
                line.Height += growth;
                extra += growth;
            }
            else if (line.Height > 0)
                Place(y + ShownHeight(line));
        }

        if (extra != 0 || shifts.AsSpan().ContainsAnyExcept(0f))
            MoveLines(box, lines, shifts, ends);
        foreach (LayoutBox one in floats)
        {
            float bottom = one.Y + one.Height;
            FlowAside([one], top, before);
            // The box may hold its floats, and then grows with them.
            if (bottom <= box.Height + extra + Give)
                extra = Math.Max(extra, one.Y + one.Height - box.Height);
        }

        if (!_isColumns)
            FlowAside(Aside(box), top, before);
        return extra;
    }

    // Parts boxes that lie beside the text or over it, each for itself.
    private void FlowAside(List<LayoutBox> boxes, float top, float before)
    {
        float most = _placed;
        foreach (LayoutBox box in boxes)
        {
            _context.Step(1);
            if (_mode != WritingMode.Horizontal && IsHidden(box, top))
            {
                (box.X, box.Y) = (-OutOfSight - box.Width, 0);
                continue;
            }

            // Style sheets hide things far to the left or above the page.
            if (top + box.Y + box.Height <= 0 || box.X + box.Width < -HiddenAt || box.X > _hiddenFrom)
                continue;
            int page = _pages.PageAt(top + box.Y);
            float end = _pages.TopOf(page + 1),
                room = _pages.HeightOf(page + 1),
                needed = NeededBy(box, room);
            Miss(top + box.Y + needed, end, isForced: needed > room + Give);
            if (top + box.Y + needed > end + Give && needed <= room + Give && box.Height > 0)
                box.Y = end - top;
            _placed = Math.Max(before, top + box.Y);
            box.Height += Flow(box, top + box.Y);
            most = Math.Max(most, _placed);
        }

        _placed = most;
    }

    // The left and the right, where style sheets hide things, are the ends of the sheet in a vertical document: there they would
    // make pages, or lie over the text of others.
    private bool IsHidden(LayoutBox box, float top) =>
        box.Style.Inset(0, 0) < -HiddenAt
        || box.Style.Inset(2, 0) < -HiddenAt
        || top + box.Y + box.Height < -HiddenAt
        || top + box.Y > Math.Max(_height, _placed) + HiddenAt;

    private static List<LayoutBox> Aside(LayoutBox box)
    {
        var found = new List<LayoutBox>();
        Find(box);
        return found;

        void Find(LayoutBox around)
        {
            foreach (LayoutBox child in around.Children)
                if (child.IsOutOfFlow)
                {
                    if (child.Style.PositionScheme() != "fixed")
                        found.Add(child);
                }
                else if (child.Kind == BoxKind.Inline)
                    Find(child);
        }
    }

    // A line of pictures alone has room below them for letters that go under the baseline. A picture as high as the page would
    // have an empty page after it for that.
    private float ShownHeight(LineBox line)
    {
        if (_isColumns)
            return line.Height;
        float bottom = line.Top;
        foreach (LineFragment fragment in line.Fragments)
        {
            if (fragment.Kind == LineFragmentKind.Text)
                return line.Height;
            if (fragment.Kind == LineFragmentKind.Atomic)
                bottom = Math.Max(bottom, fragment.Rect.Bottom);
        }

        return bottom > line.Top ? Math.Min(line.Height, bottom - line.Top) : line.Height;
    }

    private void MoveLines(LayoutBox box, List<LineBox> lines, float[] shifts, float[] ends)
    {
        for (int i = 0; i < lines.Count; i++)
        {
            LineBox line = lines[i];
            line.Top += shifts[i];
            line.Baseline += shifts[i];
            foreach (ref LineFragment fragment in CollectionsMarshal.AsSpan(line.Fragments))
                fragment = fragment with { Rect = fragment.Rect.Offset(0, shifts[i]) };
        }

        Move(box.Children);

        void Move(List<LayoutBox> boxes)
        {
            foreach (LayoutBox child in boxes)
            {
                if (child.Kind is BoxKind.Text or BoxKind.Inline or BoxKind.LineBreak && !child.IsOutOfFlow && !child.IsFloat)
                {
                    if (child.Fragments is { } fragments)
                        foreach (ref LayoutRect rect in CollectionsMarshal.AsSpan(fragments))
                            rect = rect.Offset(0, ShiftAt(rect.Y + rect.Height / 2));
                    Move(child.Children);
                }
                else if (child.IsAnnotation)
                    MoveAnnotation(child, y => (0, ShiftAt(y)), default, Give);
                else if (!child.IsOutOfFlow)
                    child.Y += ShiftAt(child.IsFloat ? child.Y : child.Y + Math.Min(child.Height, 1) / 2);
                else if (_isColumns)
                    child.StaticY += ShiftAt(child.StaticY);
                else if (child.Style.PositionScheme() != "fixed")
                    child.Y += ShiftAt(child.Y);
            }
        }

        // Of the line that a place was in.
        float ShiftAt(float y)
        {
            int at = Array.BinarySearch(ends, y);
            at = at >= 0 ? at + 1 : ~at;
            return shifts[Math.Min(at, shifts.Length - 1)];
        }
    }

    // With the line of its base, which it can stand above; its other parts with theirs. Around is how far the box it is in moves.
    internal static void MoveAnnotation(
        LayoutBox box,
        Func<float, (float X, float Y)> shiftAt,
        (float X, float Y) around,
        float give
    )
    {
        bool isAbove = box.AnnotationAnchor > 0;
        float top = box.Y;
        (float X, float Y) shift = shiftAt(top + (isAbove ? box.Height : 0));
        box.X += shift.X - around.X;
        box.Y += shift.Y - around.Y;
        if (box.Fragments is not { } parts)
            return;
        float[] bottoms = [.. parts.Select(part => part.Bottom - top)];
        (float X, float Y)[] moves = [.. parts.Select(part => shiftAt(isAbove ? part.Bottom : part.Y))];
        foreach (LineBox line in box.Lines!)
        {
            (float x, float y) = ShiftWithin(line.Top + line.Height);
            InlineLayout.MoveLine(line, x - shift.X, y - shift.Y);
        }
        MoveParts(box.Children);
        for (int i = 0; i < parts.Count; i++)
            parts[i] = parts[i].Offset(moves[i].X - around.X, moves[i].Y - around.Y);

        (float X, float Y) ShiftWithin(float y)
        {
            int at = Array.BinarySearch(bottoms, y - give);
            return moves[Math.Min(at >= 0 ? at : ~at, moves.Length - 1)];
        }

        void MoveParts(List<LayoutBox> children)
        {
            foreach (LayoutBox child in children)
            {
                if (child.IsAnnotation)
                {
                    MoveAnnotation(child, ShiftWithin, shift, give);
                    continue;
                }
                foreach (ref LayoutRect rect in CollectionsMarshal.AsSpan(child.Fragments))
                {
                    (float x, float y) = ShiftWithin(rect.Y + rect.Height / 2);
                    rect = rect.Offset(x - shift.X, y - shift.Y);
                }
                MoveParts(child.Children);
            }
        }
    }

    private static IEnumerable<LayoutBox> FloatsIn(LayoutBox box) =>
        box.HoldsFloats
            ? box.Children.SelectMany(child =>
                child.IsFloat ? [child]
                : child.Kind == BoxKind.Inline ? FloatsIn(child)
                : []
            )
            : [];

    private void Place(float bottom) => _placed = Math.Max(_placed, bottom);

    // What no page ends in: what is not made of boxes, scrolls, is turned, or has its lines across those of the document.
    private bool IsWhole(LayoutBox box) => IsWhole(box, _mode);

    internal static bool IsWhole(LayoutBox box, WritingMode mode) =>
        box.IsColumnFlow
        || box.Replaced != ReplacedKind.None
        || Scrolls(box)
        || box.HidesContent
        || box.IsTransformed
        || box.IsButton
        || box.Flow.Mode != mode;

    // One that is as high as its content has nothing to scroll: that is how style sheets hold floats.
    private static bool Scrolls(LayoutBox box) =>
        box.IsScrollContainer
        && !(box.Style.IsAuto(BoxStyles.Height) && box.Style.Get(BoxStyles.MaxHeight) is CssKeyword { Name: "none" });

    private static List<LayoutBox> InFlow(LayoutBox box)
    {
        var children = new List<LayoutBox>(box.Children.Count);
        bool isSorted = true;
        foreach (LayoutBox child in box.Children)
        {
            if (child.IsOutOfFlow || child.Part is TablePart.Column or TablePart.ColumnGroup)
                continue;
            isSorted &= children.Count == 0 || children[^1].Y <= child.Y;
            children.Add(child);
        }

        return isSorted ? children : [.. children.OrderBy(child => child.Y)];
    }

    // The first child from there on that starts below all before it.
    private static int EndOfBand(List<LayoutBox> children, int from)
    {
        float bottom = BottomOf(children[from]);
        int next = from + 1;
        for (; next < children.Count && children[next].Y + Slack < bottom; next++)
            bottom = Math.Max(bottom, BottomOf(children[next]));
        return next;
    }

    // A row reaches as far as the cells that span the rows after it.
    private static float BottomOf(LayoutBox box)
    {
        float height = box.Height;
        if (box.Part == TablePart.Row)
            foreach (LayoutBox cell in box.Children)
                if (!cell.IsOutOfFlow)
                    height = Math.Max(height, cell.Y + cell.Height);
        return box.Y + height;
    }

    private Break Between(List<LayoutBox> children, int at)
    {
        Break after = EdgeOf(children[at - 1], isStart: false),
            before = EdgeOf(children[at], isStart: true);
        return after > before ? after : before;
    }

    // What the edge of a box asks for, by itself or by the first or last box in it.
    private Break EdgeOf(LayoutBox box, bool isStart)
    {
        var found = Break.None;
        for (LayoutBox? at = box; at is not null; )
        {
            if (!at.IsAnonymous)
            {
                Break asked = at.Style.Keyword(isStart ? BreakBefore : BreakAfter) switch
                {
                    "avoid" => Break.Avoid,
                    "avoid-column" => _isColumns ? Break.Avoid : Break.None,
                    "always" or "all" or "column" when _isColumns => Break.Page,
                    _ when _isColumns => Break.None,
                    "avoid-page" => Break.Avoid,
                    "always" or "all" or "page" => Break.Page,
                    "left" => Break.Left,
                    "right" => Break.Right,
                    "recto" => _pages.IsRightToLeft ? Break.Left : Break.Right,
                    "verso" => _pages.IsRightToLeft ? Break.Right : Break.Left,
                    _ => Break.None,
                };
                if (asked > found)
                    found = asked;
            }

            if (at.ChildrenInline || IsWhole(at) || at.HasItems)
                break;
            at = isStart
                ? at.Children.Find(child => !child.IsOutOfFlow && !child.IsFloat)
                : at.Children.FindLast(child => !child.IsOutOfFlow && !child.IsFloat);
        }

        return found;
    }
}
