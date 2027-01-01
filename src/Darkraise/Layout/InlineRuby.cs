using Darkraise.Css;

namespace Darkraise.Layout;

// Annotations beside the lines (CSS Ruby 1): their bases stand on the line as any text does, spread where the annotation is wider.
internal static partial class InlineLayout
{
    // The width of some of the events on one line, without the collapsible space at its end.
    internal static float WidthOf(InlineContent content, int start, int end, LayoutContext context)
    {
        float width = 0;
        float trailing = 0;
        for (int ev = start; ev <= end; ev++)
        {
            (int index, int c) = content.Events[ev];
            InlineItem item = content.Items[index];
            if (c < 0)
            {
                if (item.Kind is InlineItemKind.Open or InlineItemKind.Close)
                    width += EdgeOf(item);
                continue;
            }
            float advance =
                item.Kind == InlineItemKind.Atomic ? BlockLayout.Intrinsic(item.Box, context).Max : content.Advance[c];
            trailing = content.Flags[c] == CharFlags.CollapsibleSpace ? advance : 0;
            width += advance;
        }
        return width - trailing;
    }

    internal static void MoveLine(LineBox line, float dx, float dy)
    {
        line.Left += dx;
        line.Top += dy;
        line.Baseline += dy;
        for (int i = 0; i < line.Fragments.Count; i++)
        {
            LineFragment fragment = line.Fragments[i];
            if (fragment.Kind == LineFragmentKind.Atomic)
                (fragment.Box.X, fragment.Box.Y) = (fragment.Box.X + dx, fragment.Box.Y + dy);
            line.Fragments[i] = fragment with { Rect = fragment.Rect.Offset(dx, dy) };
        }
    }

    private sealed partial class Formatter
    {
        // A pair, or a part of one, on the line being placed.
        private struct PlacedPair
        {
            internal RubyPair Pair;
            internal int From;
            internal int To;

            // What the line has of the annotation, by its events.
            internal int FirstEvent;
            internal int LastEvent;
            internal float Annotation;
            internal RubyPair.Fit Fit;

            // Where the annotation stands: along the line, and its top and its bottom from the baseline.
            internal float X;
            internal float Width;
            internal float Top;
            internal float Bottom;

            // The lines it takes here, and the boxes that took a fragment on them, in the order they did.
            internal int Lines;
            internal List<LayoutBox>? Boxes;
        }

        // The advances without what the annotations add, and with that what is left free in front of each character, where a line has
        // room for all of them; null without an annotation.
        private float[]? _raw;
        private float[]? _lead;

        // The characters of the line whose annotation is wider than they are, which a justified line moves as one.
        private bool[]? _isSpread;
        private float[] _fullAdvance = [];
        private float[] _fullLead = [];

        // What an annotation lies over the text in front of its first character and behind its last one, which it cannot where a line
        // starts or ends there.
        private float[] _overBefore = [];
        private float[] _overBehind = [];
        private readonly List<PlacedPair> _pairs = [];

        // The pairs of the line by the first character they have there, and by the one behind the last.
        private readonly Dictionary<int, RubyPair.Fit> _fitsFrom = [];
        private readonly Dictionary<int, RubyPair.Fit> _fitsTo = [];

        // By the last event of a line: how far its letters and annotations are from the far edge of the line; below 0 beyond it.
        private readonly Dictionary<int, float> _spare = [];

        // The layout of each annotation, and the event it goes on with at a character of its base.
        private readonly Dictionary<RubyPair, (Formatter Lines, Dictionary<int, int> Starts, float BaseWidth)> _annotations = [];

        private float LeadOf(int c) => _lead is null ? 0 : _lead[c];

        // How far a box that starts or ends where the base it is in does goes beyond the pair, as the annotation does.
        private float OverBefore(int item, int c) =>
            _fitsFrom.TryGetValue(c, out var fit) && fit.HasItem(item) ? fit.OverBefore : 0;

        private float OverBehind(int item, int c) =>
            _fitsTo.TryGetValue(c, out var fit) && fit.HasItem(item) ? fit.OverBehind : 0;

        // Spreads every pair as if it stood in the middle of a line.
        private void SpreadPairs()
        {
            if (content.Pairs is not { } pairs)
                return;
            _raw = (float[])_advance.Clone();
            _lead = new float[_raw.Length];
            _overBefore = new float[_raw.Length];
            _overBehind = new float[_raw.Length];
            _rooms ??= new CharacterRooms[_raw.Length];
            _isSpread = new bool[_raw.Length];
            foreach (RubyPair pair in pairs)
            {
                RubyPair.Fit fit = pair.Spread(
                    content,
                    pair.Start,
                    pair.End,
                    pair.AnnotationWidth,
                    (true, true),
                    _advance,
                    _lead,
                    _rooms
                );
                _overBefore[pair.Start] += fit.OverBefore;
                _overBehind[pair.End - 1] += fit.OverBehind;
            }
            _fullAdvance = (float[])_advance.Clone();
            _fullLead = (float[])_lead.Clone();
        }

        private LineBox Place(int start, int end, float indent, bool isLast, bool forced, float y, out bool blank)
        {
            if (_raw is null)
                return PlaceContent(start, end, indent, isLast, forced, y, out blank);
            LineBox line = PlaceContent(start, end, indent, isLast, forced, y, out blank);
            _fullAdvance.CopyTo(_advance, 0);
            _fullLead.CopyTo(_lead!, 0);
            return line;
        }

        // Spreads the pairs anew that a line has, by what it has of each.
        private void FitPairs(int first, int last)
        {
            _pairs.Clear();
            _fitsFrom.Clear();
            _fitsTo.Clear();
            if (_raw is null || last < first)
                return;
            List<RubyPair> pairs = content.Pairs!;
            (int low, int high) = (0, pairs.Count);
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (pairs[middle].End <= first)
                    low = middle + 1;
                else
                    high = middle;
            }
            Array.Copy(_raw, first, _advance, first, last + 1 - first);
            Array.Clear(_lead!, first, last + 1 - first);
            Array.Clear(_isSpread!, first, last + 1 - first);
            for (; low < pairs.Count && (pairs[low].Start <= last || pairs[low].End <= last + 1); low++)
            {
                RubyPair pair = pairs[low];
                (int from, int to) = (Math.Max(pair.Start, first), Math.Min(pair.End, last + 1));
                if (to <= from)
                    continue;
                var placed = new PlacedPair
                {
                    Pair = pair,
                    From = from,
                    To = to,
                    LastEvent = -1,
                    Annotation = pair.AnnotationWidth,
                };
                if (pair.HasLines)
                    TakePart(ref placed);
                placed.Fit = pair.Spread(
                    content,
                    from,
                    to,
                    placed.Annotation,
                    (from == pair.Start && from > first, to == pair.End && to <= last),
                    _advance,
                    _lead!,
                    _rooms!
                );
                if (placed.Fit.IsSpread)
                    _isSpread.AsSpan(from..to).Fill(true);
                _pairs.Add(placed);
                _fitsFrom[from] = _fitsTo[to] = placed.Fit;
            }
        }

        private float RawWidth(int from, int to)
        {
            float sum = 0;
            foreach (float advance in _raw.AsSpan(from..to))
                sum += advance;
            return sum;
        }

        // What a line has of an annotation: all that is left where its base ends, and else as much as its part of the width.
        private void TakePart(ref PlacedPair placed)
        {
            RubyPair pair = placed.Pair;
            InlineContent own = ContentOf(pair.Annotation, context);
            if (!_annotations.TryGetValue(pair, out var lines))
            {
                lines = (new Formatter(pair.Annotation, own, width, null, context), [], RawWidth(pair.Start, pair.End));
                lines.Lines.LayoutItems();
                _annotations[pair] = lines;
            }
            if (placed.From == pair.Start)
            {
                lines.Starts.Clear();
                pair.Annotation.Lines = [];
            }
            placed.FirstEvent = lines.Starts.GetValueOrDefault(placed.From);
            placed.LastEvent = own.Events.Length - 1;
            if (placed.To < pair.End && placed.FirstEvent <= placed.LastEvent)
            {
                float limit = lines.BaseWidth > 0 ? pair.AnnotationWidth * RawWidth(placed.From, placed.To) / lines.BaseWidth : 0;
                int end = lines.Lines.FindEnd(placed.FirstEvent, limit, 0);
                placed.LastEvent = WidthOf(own, placed.FirstEvent, end, context) <= limit + Epsilon ? end : placed.FirstEvent - 1;
                lines.Starts[placed.To] = placed.LastEvent + 1;
            }
            if (placed.From > pair.Start || placed.To < pair.End)
                placed.Annotation = WidthOf(own, placed.FirstEvent, placed.LastEvent, context);
        }

        // Finds where the annotations of a line stand, now that its letters have their places, and the room the line has to add for
        // them beyond what the line before it leaves. In vertical-lr the lines come from the side of the letters' bottoms.
        private void FindAnnotations(
            LineBox line,
            List<(int Item, int Start, int End, float X, float Width, int Entry)> texts,
            List<(int Entry, int Char, float X)> objects,
            List<byte>? levels,
            bool isMirrored,
            ref float baseline,
            ref float lineHeight
        )
        {
            float top = float.PositiveInfinity;
            float bottom = float.NegativeInfinity;
            var extents = new List<(int Start, int End, float X, float Width, float Top, float Bottom, bool IsToLeft)>();
            for (int i = 0; i < texts.Count; i++)
            {
                (int item, int s, int e, float x, float w, int entry) = texts[i];
                FontInfo font = FontOf(content.Items[item].Style);
                float off = _entries[entry].Off;
                extents.Add((s, e, x, w, off - font.Ascent, off + font.Descent, levels is not null && (levels[i] & 1) != 0));
            }
            foreach ((int index, int c, float x) in objects)
                if (_entries[index] is { Atomic: true } entry)
                    extents.Add((c, c + 1, x, _advance[c], entry.Off - entry.Above, entry.Off + entry.Below, false));
            foreach (var extent in extents)
                (top, bottom) = (Math.Min(top, extent.Top), Math.Max(bottom, extent.Bottom));
            extents.Sort((a, b) => a.Start.CompareTo(b.Start));
            context.Step(extents.Count);

            float lineTop = -baseline;
            float lineBottom = lineHeight - baseline;
            (float annotatedTop, float annotatedBottom) = (lineTop, lineBottom);
            for (int i = 0; i < _pairs.Count; i++)
            {
                PlacedPair placed = _pairs[i];
                FindAnnotation(ref placed, extents, line.Expansion, i);
                _pairs[i] = placed;
                (top, bottom) = (Math.Min(top, placed.Top), Math.Max(bottom, placed.Bottom));
                annotatedTop = Math.Min(annotatedTop, placed.Top);
                annotatedBottom = Math.Max(annotatedBottom, placed.Bottom);
            }
            (float near, float far) = isMirrored ? (lineBottom - bottom, top - lineTop) : (top - lineTop, lineBottom - bottom);
            bool isOver = isMirrored ? annotatedBottom > lineBottom : annotatedTop < lineTop;
            float before = _spare.GetValueOrDefault(line.StartEvent - 1);
            float added = isOver || before < 0 ? Math.Max(0, -near - before) : 0;
            _spare[line.EndEvent] = far;
            lineHeight += added;
            if (!isMirrored)
                baseline += added;
            if (far >= 0 || line.EndEvent < content.Events.Length - 1)
                return;
            lineHeight -= far;
            if (isMirrored)
                baseline -= far;
        }

        private void FindAnnotation(
            ref PlacedPair placed,
            List<(int Start, int End, float X, float Width, float Top, float Bottom, bool IsToLeft)> extents,
            float expansion,
            int index
        )
        {
            (int from, int to) = (placed.From, placed.To);
            float top = float.PositiveInfinity;
            float bottom = float.NegativeInfinity;
            float? first = null;
            (int low, int high) = (0, extents.Count);
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (extents[middle].End <= from)
                    low = middle + 1;
                else
                    high = middle;
            }
            RubyPair.Fit fit = placed.Fit;
            for (; low < extents.Count && extents[low].Start < to; low++)
            {
                var extent = extents[low];
                (top, bottom) = (Math.Min(top, extent.Top), Math.Max(bottom, extent.Bottom));
                context.Step(1 + Math.Max(0, from - extent.Start) / 16);
                if (extent.IsToLeft)
                {
                    float left = extent.X + extent.Width;
                    for (int c = extent.Start; c < Math.Min(to, extent.End); c++)
                        left -= _placed[c];
                    first = Math.Min(first ?? float.PositiveInfinity, left - fit.OverBehind);
                }
                else if (first is null)
                {
                    float x = extent.X - fit.Before;
                    for (int c = extent.Start; c < from; c++)
                        x += _placed[c];
                    first = x - (from == placed.Pair.Start ? placed.Pair.EdgesBefore(content) : 0);
                }
            }
            if (top > bottom)
                (top, bottom) = (-_rootFont.Ascent, _rootFont.Descent);
            // Those of the pairs in the base lie between it and this one.
            for (int i = index - 1; i >= 0 && _pairs[i].From >= from && _pairs[i].To <= to; i--)
                (top, bottom) = (Math.Min(top, _pairs[i].Top), Math.Max(bottom, _pairs[i].Bottom));
            placed.X = first ?? 0;
            placed.Width = Math.Max(placed.Annotation, fit.Base);
            if (expansion > 0)
                for (int c = from; c < to; c++)
                    placed.Width +=
                        (c > from && _rooms![c].HasFlag(CharacterRooms.Before) ? expansion : 0)
                        + (_rooms![c].HasFlag(CharacterRooms.Behind) && HasBaseBehind(c, to) ? expansion : 0);
            float height = LayoutAnnotation(ref placed);
            (placed.Top, placed.Bottom) = placed.Pair.IsUnder ? (bottom, bottom + height) : (top - height, top);
        }

        private bool HasBaseBehind(int c, int to)
        {
            while (++c < to)
                if (content.Flags[c] != CharFlags.Joined)
                    return true;
            return false;
        }

        // Lays out what a line has of an annotation in the width it got; returns its height.
        private float LayoutAnnotation(ref PlacedPair placed)
        {
            LayoutBox box = placed.Pair.Annotation;
            if (!placed.Pair.HasLines)
            {
                BlockLayout.LayoutAtomic(box, placed.Annotation, null, context);
                placed.X += (placed.Width - placed.Annotation) / 2;
                return box.Height + box.Margin.Vertical;
            }
            bool isFirst = placed.From == placed.Pair.Start;
            Formatter lines = _annotations[placed.Pair].Lines;
            ComputedStyle style = box.Style;
            (box.Border, box.Padding) = (style.BorderWidths(), style.PaddingEdges(width));
            box.Margin = new BoxEdges(
                style.Margin(0, width) ?? 0,
                style.Margin(1, width) ?? 0,
                style.Margin(2, width) ?? 0,
                style.Margin(3, width) ?? 0
            );
            float room = Math.Max(0, placed.Width - box.Margin.Horizontal - box.Border.Horizontal - box.Padding.Horizontal);
            lines._lineCut = width - room;
            List<LineBox> all = box.Lines ??= [];
            float y = 0;
            lines._onLine = placed.Boxes = [];
            for (int ev = placed.FirstEvent; ev <= placed.LastEvent; )
            {
                int end = Math.Min(placed.LastEvent, lines.FindEnd(ev, float.PositiveInfinity, 0));
                LineBox line = lines.Place(ev, end, 0, isLast: true, lines.EndsWithForcedBreak(end), y, out _);
                lines.CountLine(line);
                all.Add(line);
                y += line.Height;
                ev = end + 1;
                placed.Lines++;
            }
            box.PlacedAdvances = lines._placed;
            float height = y + box.Border.Vertical + box.Padding.Vertical;
            if (isFirst)
                (box.Width, box.Height, box.Fragments) = (room + box.Border.Horizontal + box.Padding.Horizontal, height, null);
            return height + box.Margin.Vertical;
        }

        // Puts the annotations of a line beside it, whose baseline is where the letters stand before they are mirrored.
        private void PlaceAnnotations(float left, float baseline, float? mirror)
        {
            foreach (PlacedPair placed in _pairs)
            {
                LayoutBox box = placed.Pair.Annotation;
                float x = left + placed.X + box.Margin.Left;
                float height = placed.Bottom - placed.Top;
                float y = baseline + placed.Top;
                // The edge of the annotation that touches its base.
                bool isBaseBelow = !placed.Pair.IsUnder;
                if (mirror is { } at)
                    (y, isBaseBelow) = (at - y - height, !isBaseBelow);
                y += box.Margin.Top;
                if (placed.From == placed.Pair.Start || !placed.Pair.HasLines)
                {
                    (box.X, box.Y) = (x, y);
                    box.AnnotationAnchor = isBaseBelow ? box.Height : 0;
                    continue;
                }
                // The box is where the annotation begins, and holds the lines of its other parts too.
                var part = new LayoutRect(x, y, placed.Width - box.Margin.Horizontal, height - box.Margin.Vertical);
                (box.Fragments ??= [new LayoutRect(box.X, box.Y, box.Width, box.Height)]).Add(part);
                (float dx, float dy) = (x - box.X, y - box.Y);
                for (int i = box.Lines!.Count - placed.Lines; i < box.Lines.Count; i++)
                    MoveLine(box.Lines[i], dx, dy);
                ForFragments(placed.Boxes!, (rects, at) => rects[at] = rects[at].Offset(dx, dy));
            }
        }

        // Takes back the annotations of a line that is placed anew.
        private void DropAnnotations()
        {
            foreach (PlacedPair placed in _pairs)
            {
                if (!placed.Pair.HasLines)
                    continue;
                List<LineBox> lines = placed.Pair.Annotation.Lines!;
                lines.RemoveRange(lines.Count - placed.Lines, placed.Lines);
                if (placed.From > placed.Pair.Start)
                    placed.Pair.Annotation.Fragments?.RemoveAt(placed.Pair.Annotation.Fragments.Count - 1);
                foreach (LayoutBox box in placed.Boxes!)
                {
                    box.Fragments!.RemoveAt(box.Fragments.Count - 1);
                    if (box.FragmentSides is { Count: > 0 } sides)
                        sides.RemoveAt(sides.Count - 1);
                }
            }
        }

        // Visits the last fragments of some boxes, as many of each as it is named times.
        private static void ForFragments(List<LayoutBox> boxes, Action<List<LayoutRect>, int> visit)
        {
            var seen = new Dictionary<LayoutBox, int>(ReferenceEqualityComparer.Instance);
            foreach (LayoutBox box in boxes)
            {
                int behind = seen[box] = seen.GetValueOrDefault(box) + 1;
                visit(box.Fragments!, box.Fragments!.Count - behind);
            }
        }
    }
}
