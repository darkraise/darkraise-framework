using System.Runtime.CompilerServices;
using Darkraise.Css;

namespace Darkraise.Layout;

// Lines beside floats (CSS 2.1 §9.5): the lines of a container whose block formatting context has floats, in it or before it.
internal static partial class InlineLayout
{
    // The floats beside a line that no wrap ends, as wide as they are together.
    private struct FloatWidths
    {
        private float _left;
        private float _right;
        private float _most;

        internal readonly float Sum => Math.Max(_most, _left + _right);

        internal void Add(LayoutBox box, float width)
        {
            Clear(box.ClearedSides);
            if (box.FloatSide == FloatSides.Left)
                _left += Math.Max(0, width);
            else
                _right += Math.Max(0, width);
        }

        // Floats that clear others are under them.
        private void Clear(FloatSides sides)
        {
            if (sides == FloatSides.None)
                return;
            _most = Sum;
            if ((sides & FloatSides.Left) != 0)
                _left = 0;
            if ((sides & FloatSides.Right) != 0)
                _right = 0;
        }

        // Those beside the line a forced break ends.
        internal float Take()
        {
            float sum = Sum;
            _left = _right = _most = 0;
            return sum;
        }
    }

    private sealed partial class Formatter
    {
        // The floats up to this event have their places, or wait for the end of the line.
        private int _floatsUpTo = -1;

        // The floats of the line being broken that it has no room for.
        private readonly List<LayoutBox> _below = [];

        // Where that line is in the formatting context, how high a room it needs, and the floats before it.
        private float _lineTop;
        private float _lineReach;

        // How far the content of the line found reaches where that is the line's own end, and the room there was.
        private float _used;
        private float _room;

        // The floats placed beside the line being broken: their events, and what was there before each.
        private readonly List<(int Event, FloatSpace.Mark Before)> _beside = [];

        private Dictionary<int, float>? _edgesAround;

        // The width that balances the lines, up to the first forced break.
        private float? _balanced;

        // What the last lines are given, by where each starts.
        private Dictionary<int, float>? _pretty;

        // The boxes that took a fragment on the line being placed, noted while it may have to be placed anew.
        private List<LayoutBox>? _onLine;

        private void AddFragment(LayoutBox box, LayoutRect rect)
        {
            box.Fragments!.Add(rect);
            _onLine?.Add(box);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal float LayoutLinesBesideFloats(FloatSpace.Level level, out bool through, out MarginSet pending)
        {
            FloatSpace space = level.Space;
            ComputedStyle style = container.Style;
            float indent = Indent(style, width, isFirst: !container.FollowsBlock);
            float indentAfterBreak = Indent(style, width, isFirst: false, isAfterBreak: true);
            float indentWithin = Indent(style, width, isFirst: false);
            int clamp = style.IsLineClamped(out int clampLines) ? clampLines : 0;
            context.Step(content.Events.Length);
            context.Budget.TakeLines(-container.LineBytes);
            container.LineBytes = 0;
            container.Lines = [];
            container.PlacedAdvances = _placed;
            float? clampHeight = null;
            int ev = 0;
            if (_blockMargins is null && IsShown(0))
                space.Resolve();
            if (clamp == 0 && !content.HasFloats && space.IsClearFrom(space.Edge) && _blockMargins is null)
            {
                string wrap = style.Keyword(BoxStyles.TextWrapStyle);
                _balanced = wrap == "balance" ? BalancedWidth(indent, indentWithin) : null;
                _pretty = wrap == "pretty" ? PrettyRooms(indent, indentAfterBreak, indentWithin) : null;
            }
            while (ev < content.Events.Length)
            {
                bool isBlock = false;
                LineBox line =
                    BlockOf(ev) is { } block ? PlaceBlock(ev, block, level, indent, out isBlock)
                    : IsShown(ev) ? PlaceLine(ev, level, indent)
                    : PlaceBlank(ev, level, indent);
                container.Lines.Add(line);
                CountLine(line);
                bool forced = !isBlock && EndsWithForcedBreak(line.EndEvent);
                ev = line.EndEvent + 1;
                if (clamp > 0 && container.Lines.Count == clamp && ev < content.Events.Length)
                {
                    clampHeight = space.Edge - (level.Top ?? space.Edge) - container.ContentTop;
                    SetEllipsis(line, RoomStart(line, indent));
                }
                else if (
                    style.Keyword(BoxStyles.TextOverflow) == "ellipsis"
                    && style.IsScrollContainer()
                    && (
                        line.IsRightToLeft
                            ? container.ContentLeft + _lineLeft - line.Left > Epsilon
                            : line.Left - container.ContentLeft - _lineLeft + line.ContentWidth > LineWidth + Epsilon
                    )
                )
                    SetEllipsis(line, container.ContentLeft + _lineLeft);
                indent = forced || isBlock ? indentAfterBreak : indentWithin;
                if (forced)
                    _balanced = null;
            }
            float height = FloatLayout.Extent(level, out through, out pending);
            if (clampHeight is null)
                return height;
            pending = default;
            return clampHeight.Value;
        }

        private float RoomOf(int start, float room) =>
            _pretty is not null && _pretty.TryGetValue(start, out float given) ? Math.Min(room, given) : room;

        // The item of the block inside an inline that a line starting at an event is; null for any other line.
        private int? BlockOf(int ev)
        {
            if (_blockMargins is null || EdgesBeforeBlock(ev) is not null)
                return null;
            for (; ev < content.Events.Length; ev++)
                if (content.Events[ev] is (var item, >= 0 and var c))
                {
                    if (IsBlock(c))
                        return item;
                    if (!content.IsGone(c))
                        return null;
                }
            return null;
        }

        // Whether anything but white space and floats comes from an event on, up to a block.
        private bool IsShown(int ev)
        {
            for (; ev < content.Events.Length; ev++)
            {
                (int item, int c) = content.Events[ev];
                if (c >= 0 ? IsBlock(c) : _startEdge[item] != 0 || _endEdge[item] != 0)
                    return c < 0;
                if (c >= 0 && content.Flags[c] != CharFlags.CollapsibleSpace)
                    return true;
            }
            return false;
        }

        // Takes in the floats of a range of events where the flow is.
        private void AddFloats(int ev, int end, FloatSpace.Level level)
        {
            if (!content.HasFloats)
                return;
            for (ev = Math.Max(ev, _floatsUpTo + 1); ev <= end; ev++)
                if (content.Items[content.Events[ev].Item] is { Kind: InlineItemKind.Float } item)
                    level.Space.Add(item.Box, level);
            _floatsUpTo = Math.Max(_floatsUpTo, end);
        }

        // From the top of the container's content box to where the flow is; 0 while the box's own top is open.
        private float Down(FloatSpace.Level level, float y) => level.Top is { } top ? y - top - container.ContentTop : 0;

        private LineBox PlaceBlank(int ev, FloatSpace.Level level, float indent)
        {
            (_lineLeft, _lineCut) = (0, 0);
            int upTo = _floatsUpTo;
            _floatsUpTo = content.Events.Length;
            int end = FindEnd(ev, width - indent, indent);
            _floatsUpTo = upTo;
            AddFloats(ev, end, level);
            // An empty line takes no place, but what is positioned from it starts beside the floats there.
            if (HoldsBoxes(ev, end))
                (_lineLeft, _lineCut) = FloatLayout.TakenBeside(level, width);
            return Place(
                ev,
                end,
                indent,
                isLast: end == content.Events.Length - 1,
                forced: false,
                Down(level, level.Space.Edge + level.Space.Strut.Value),
                out _
            );
        }

        // Whether a line has anything but text and floats.
        private bool HoldsBoxes(int ev, int end)
        {
            for (; ev <= end; ev++)
                if (content.Items[content.Events[ev].Item].Kind is not (InlineItemKind.Text or InlineItemKind.Float))
                    return true;
            return false;
        }

        private LineBox PlaceBlock(int ev, int index, FloatSpace.Level level, float indent, out bool isBlock)
        {
            isBlock = true;
            (_lineLeft, _lineCut) = (0, 0);
            LayoutBox block = content.Items[index].Box;
            int at = ev;
            while (content.Events[at].Item != index)
                at++;
            AddFloats(ev, at, level);
            FloatLayout.LayoutChild(block, level, width, height, context);
            (float x, float y) = (block.X, block.Y);
            int upTo = _floatsUpTo;
            _floatsUpTo = content.Events.Length;
            int end = FindEnd(ev, width - indent, indent);
            _floatsUpTo = upTo;
            LineBox line = Place(
                ev,
                end,
                indent,
                isLast: end == content.Events.Length - 1,
                forced: false,
                y - container.ContentTop,
                out _
            );
            block.X = x;
            // A scroller reaches the margin of its last block, as it does among block-level children.
            line.Height += Math.Max(0, level.Space.Strut.Value);
            AddFloats(at, end, level);
            return line;
        }

        // The last event looked at for the line's end, which may be behind that end.
        private int _walkedTo;

        // A line goes to the first place from the flow's on that is wide enough for its first word and as high as it is.
        private LineBox PlaceLine(int ev, FloatSpace.Level level, float indent)
        {
            FloatSpace space = level.Space;
            float left = level.ContentX;
            float right = left + width;
            _lineTop = space.Resolve();
            _lineReach = 0;
            int last = LeadingFloats(ev);
            AddFloats(ev, last, level);
            int first = Math.Max(ev, last + 1);
            int upTo = _floatsUpTo;
            FloatSpace.Mark before = space.Save();
            int open = _open.Count;
            int[]? opened = null;
            while (true)
            {
                _below.Clear();
                _beside.Clear();
                _floatsInOrder.Clear();
                _floatsUpTo = upTo;
                (float from, float to) = space.Band(_lineTop, _lineReach, left, right);
                int end = FindEnd(first, RoomOf(first, Math.Min(to - from, _balanced ?? width) - indent), indent);
                DropFloatsBehind(end, space);
                if ((_overflows || to < from) && Wraps(container.Style) && width > 0 && (from > left || to < right))
                {
                    space.Restore(before);
                    float next = space.NextBottom(_lineTop)!.Value;
                    context.Step(Math.Max(end, _walkedTo) + 1 - first);
                    (_lineTop, _lineReach) = (next, 0);
                    continue;
                }
                (from, to) = space.Band(_lineTop, _lineReach, left, right);
                (_lineLeft, _lineCut) = (from - left, width - (to - from));
                bool isTrial = space.LastTop > _lineTop && _lineReach == 0;
                if (isTrial)
                {
                    opened = [.. _open];
                    _onLine = [];
                }
                bool forced = EndsWithForcedBreak(end);
                LineBox line = Place(
                    ev,
                    end,
                    indent,
                    isLast: end == content.Events.Length - 1,
                    forced,
                    Down(level, _lineTop),
                    out _
                );
                if (isTrial && line.Height > 0 && space.Band(_lineTop, line.Height, left, right) != (from, to))
                {
                    foreach (LayoutBox box in _onLine!)
                    {
                        box.Fragments!.RemoveAt(box.Fragments.Count - 1);
                        box.FragmentSides?.RemoveAt(box.FragmentSides.Count - 1);
                    }
                    DropAnnotations();
                    _onLine = null;
                    _open.Clear();
                    _open.AddRange(opened!);
                    space.Restore(before);
                    context.Step(Math.Max(end, _walkedTo) + 1 - ev);
                    _lineReach = line.Height;
                    continue;
                }
                _onLine = null;
                space.Edge = _lineTop + line.Height;
                PlaceBelow(space, level);
                _floatsUpTo = Math.Max(_floatsUpTo, end);
                if (forced && BreakAtEnd(line) is { } lineBreak)
                    space.Edge = Math.Max(space.Edge, space.Bottom(lineBreak.Box.ClearedSides));
                return line;
            }
        }

        // Places the floats that the line had no room for: as in Chrome in the order they are seen in, from the left.
        private void PlaceBelow(FloatSpace space, FloatSpace.Level level)
        {
            if (_below.Count > 1 && _floatsInOrder.Count > 0)
            {
                var below = new HashSet<LayoutBox>(_below);
                _below.Clear();
                _below.AddRange(_floatsInOrder.Where(below.Contains));
            }
            foreach (LayoutBox box in _below)
                space.Place(box, level, space.Edge);
        }

        // The last event before the first thing a line shows.
        private int LeadingFloats(int ev)
        {
            int last = -1;
            for (; content.HasFloats && ev < content.Events.Length; ev++)
            {
                (int item, int c) = content.Events[ev];
                if (c >= 0 ? content.Flags[c] != CharFlags.CollapsibleSpace : _startEdge[item] != 0 || _endEdge[item] != 0)
                    break;
                last = ev;
            }
            return last;
        }

        // Places a float met a way into the line being broken beside it, where it has the room, and gives how much of the line's
        // room that takes; one that has none, or may not be so high, waits for the end of the line, and so do those after it.
        private float PlaceInLine(int ev, in InlineItem item, float used, float limit)
        {
            _floatsUpTo = ev;
            FloatSpace.Level level = Level!;
            FloatSpace space = level.Space;
            LayoutBox box = item.Box;
            float needed = box.Width + box.Margin.Horizontal;
            needed += EndEdgesAround(ev);
            if (
                _below.Count > 0
                || used + needed > limit
                || space.LastTop > _lineTop
                || space.Bottom(box.ClearedSides) > _lineTop
            )
            {
                _below.Add(box);
                _beside.Add((ev, space.Save()));
                return 0;
            }
            float left = level.ContentX;
            (float from, float to) = space.Band(_lineTop, _lineReach, left, left + width);
            _beside.Add((ev, space.Save()));
            space.Place(box, level, _lineTop);
            (float newFrom, float newTo) = space.Band(_lineTop, _lineReach, left, left + width);
            return to - from - (newTo - newFrom);
        }

        // The end edges of the inline boxes a float is in, which have to fit beside it as well.
        private float EndEdgesAround(int ev)
        {
            if (_edgesAround is null)
            {
                _edgesAround = [];
                var closes = new Stack<float>();
                float sum = 0;
                context.Step(content.Items.Count);
                for (int i = content.Items.Count - 1; i >= 0; i--)
                    switch (content.Items[i].Kind)
                    {
                        case InlineItemKind.Close:
                            closes.Push(_endEdge[i]);
                            sum += _endEdge[i];
                            break;
                        case InlineItemKind.Open:
                            sum -= closes.Pop();
                            break;
                        case InlineItemKind.Float:
                            _edgesAround[i] = sum;
                            break;
                    }
            }
            return _edgesAround[content.Events[ev].Item];
        }

        // The floats behind the end that the line got go on to the next one.
        private void DropFloatsBehind(int end, FloatSpace space)
        {
            // Those behind the last word of the line, which it did not look at; one that is too long has no room for them.
            for (int ev = _floatsUpTo + 1; ev <= end; ev++)
                if (content.Items[content.Events[ev].Item] is { Kind: InlineItemKind.Float } item)
                    PlaceInLine(ev, item, _used, _room);
            int first = _beside.FindIndex(placed => placed.Event > end);
            if (first < 0)
                return;
            space.Restore(_beside[first].Before);
            _floatsUpTo = _beside[first].Event - 1;
            for (int i = _beside.Count - 1; i >= first; i--)
            {
                LayoutBox box = content.Items[content.Events[_beside[i].Event].Item].Box;
                if (_below.Count > 0 && ReferenceEquals(_below[^1], box))
                    _below.RemoveAt(_below.Count - 1);
            }
            _beside.RemoveRange(first, _beside.Count - first);
        }
    }
}
