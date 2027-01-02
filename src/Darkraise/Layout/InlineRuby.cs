using Darkraise.Css;
using Darkraise.Layout.Text;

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
        // What the lines placed so far have of an annotation.
        private sealed class Progress(RubyPair pair, Formatter? lines, float baseWidth)
        {
            internal RubyPair Pair => pair;

            // Null for an annotation with blocks in it, which stands beside the first line of its base.
            internal Formatter? Lines => lines;

            // The lines to come: the next event of the annotation, and the widths of what is left of it and of its base.
            internal (int Event, float Annotation, float Base) Next { get; set; } = (0, pair.AnnotationWidth, baseWidth);

            internal int Parts { get; set; }

            internal bool IsDone => Parts > 0 && (lines is null || Next.Event >= lines.FinalEvent + 1);
        }

        // A pair, or a part of one, on the line being placed.
        private sealed class PlacedPair(Progress progress, int from, int to)
        {
            internal Progress Progress => progress;
            internal RubyPair Pair => progress.Pair;
            internal int From => from;
            internal int To => to;

            // Which part of the pair it is, and where that began: to go back there where the line is placed anew.
            internal int Index { get; } = progress.Parts;
            internal (int Event, float Annotation, float Base) Before { get; } = progress.Next;
            internal int[] OpenBefore { get; } = progress.Lines is { _open.Count: > 0 } lines ? [.. lines._open] : [];
            internal bool IsFirst => Index == 0;

            // What the line has of the annotation, by its events.
            internal int LastEvent { get; set; } = -1;
            internal float Annotation { get; set; } = progress.Pair.AnnotationWidth;
            internal RubyPair.Fit Fit { get; set; }

            // Where the annotation stands: along the line, and its top and its bottom from the baseline.
            internal float X { get; set; }
            internal float Width { get; set; }
            internal float Top { get; set; }
            internal float Bottom { get; set; }

            // The lines it takes here and their cost, the boxes that took a fragment on them, in the order they did, and the
            // annotations beside them.
            internal int Lines { get; set; }
            internal long Bytes { get; set; }
            internal List<LayoutBox> Boxes { get; } = [];
            internal List<PlacedPair> Within { get; } = [];
        }

        private int FinalEvent => content.Events.Length - 1;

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

        private readonly Dictionary<RubyPair, Progress> _progress = [];

        // The characters whose advances FitPairs changed.
        private Range _fitted;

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
            _fullAdvance.AsSpan(_fitted).CopyTo(_advance.AsSpan(_fitted));
            _fullLead.AsSpan(_fitted).CopyTo(_lead.AsSpan(_fitted));
            return line;
        }

        // Spreads the pairs anew that a line has, by what it has of each.
        private void FitPairs(int first, int last)
        {
            _pairs.Clear();
            _fitsFrom.Clear();
            _fitsTo.Clear();
            _fitted = default;
            if (_raw is null || last < first || content.IsBlock(first))
                return;
            _fitted = first..(last + 1);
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
            while (low >= 0 && low < pairs.Count)
            {
                RubyPair pair = pairs[low];
                // Those beside it start behind the line too, but the one around it may not.
                if (pair.Start > last)
                {
                    low = content.PairAround[low];
                    continue;
                }
                low++;
                (int from, int to) = (Math.Max(pair.Start, first), Math.Min(pair.End, last + 1));
                if (to <= from)
                    continue;
                Progress progress = ProgressOf(pair);
                if (progress.IsDone)
                    continue;
                var placed = new PlacedPair(progress, from, to);
                TakePart(placed);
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

        private Progress ProgressOf(RubyPair pair)
        {
            if (_progress.TryGetValue(pair, out Progress? progress))
                return progress;
            LayoutBox box = pair.Annotation;
            box.Fragments = null;
            if (!pair.HasLines)
                return _progress[pair] = new Progress(pair, null, 0);
            var lines = new Formatter(box, ContentOf(box, context), width, null, context);
            lines.LayoutItems();
            context.Budget.TakeLines(-box.LineBytes);
            box.LineBytes = 0;
            box.Lines = [];
            return _progress[pair] = new Progress(pair, lines, RawWidth(pair.Start, pair.End));
        }

        // What a line has of an annotation: all that is left where its base ends, and else as much of that as it has of the rest of
        // the base, but something in any case.
        private void TakePart(PlacedPair placed)
        {
            Progress progress = placed.Progress;
            progress.Parts++;
            if (progress.Lines is not { } lines)
                return;
            placed.LastEvent = lines.FinalEvent;
            bool isLast = placed.To >= placed.Pair.ShownEnd;
            (int first, float annotation, float rest) = placed.Before;
            if (isLast && placed.IsFirst)
            {
                progress.Next = (placed.LastEvent + 1, 0, 0);
                return;
            }
            float part = RawWidth(placed.From, placed.To);
            context.Step(placed.To - placed.From);
            if (!isLast && first <= placed.LastEvent)
            {
                placed.LastEvent = lines.FindEnd(first, rest > 0 ? annotation * part / rest : 0, 0);
                context.Step(lines._walkedTo + 1 - first);
            }
            placed.Annotation = WidthOf(ContentOf(placed.Pair.Annotation, context), first, placed.LastEvent, context);
            progress.Next = (placed.LastEvent + 1, annotation - placed.Annotation, rest - part);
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
                FindAnnotation(placed, extents, line.Expansion, i);
                (top, bottom) = (Math.Min(top, placed.Top), Math.Max(bottom, placed.Bottom));
                annotatedTop = Math.Min(annotatedTop, placed.Top);
                annotatedBottom = Math.Max(annotatedBottom, placed.Bottom);
            }
            (float near, float far) = isMirrored ? (lineBottom - bottom, top - lineTop) : (top - lineTop, lineBottom - bottom);
            bool isOver = isMirrored ? annotatedBottom > lineBottom : annotatedTop < lineTop;
            float before = _spare.GetValueOrDefault(line.StartEvent - 1);
            float added = isOver || before < 0 ? Math.Max(0, -near - before) : 0;
            _spare[line.EndEvent] = far;
            line.Beyond = (Math.Max(0, -near - added), line.EndEvent < content.Events.Length - 1 ? Math.Max(0, -far) : 0);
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
            PlacedPair placed,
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
                    first = x - (placed.IsFirst ? placed.Pair.EdgesBefore(content) : 0);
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
            float height = LayoutAnnotation(placed);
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
        private float LayoutAnnotation(PlacedPair placed)
        {
            LayoutBox box = placed.Pair.Annotation;
            if (placed.Progress.Lines is not { } lines)
            {
                BlockLayout.LayoutAtomic(box, placed.Annotation, null, context);
                placed.X += (placed.Width - placed.Annotation) / 2;
                return box.Height + box.Margin.Vertical;
            }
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
            List<LineBox> all = box.Lines!;
            float y = 0;
            lines._onLine = placed.Boxes;
            placed.Bytes = -box.LineBytes;
            for (int ev = placed.Before.Event; ev <= placed.LastEvent; )
            {
                int end = lines.ForcedEndWithin(ev, placed.LastEvent);
                LineBox line = lines.Place(ev, end, 0, isLast: true, lines.EndsWithForcedBreak(end), y, out _);
                lines.CountLine(line);
                placed.Within.AddRange(lines._pairs);
                all.Add(line);
                y += line.Height;
                ev = end + 1;
                placed.Lines++;
            }
            placed.Bytes += box.LineBytes;
            box.PlacedAdvances = lines._placed;
            float height = y + box.Border.Vertical + box.Padding.Vertical;
            if (placed.IsFirst)
                (box.Width, box.Height, box.Fragments) = (room + box.Border.Horizontal + box.Padding.Horizontal, height, null);
            return height + box.Margin.Vertical;
        }

        // The end of a line of an annotation that takes all there is up to an event, unless a forced break ends it before.
        private int ForcedEndWithin(int start, int end)
        {
            for (int ev = start; ev < end; ev++)
                if (content.Events[ev].Char is >= 0 and int c && content.Breaks[c] == LineBreakKind.Mandatory)
                    return Math.Min(end, content.ForcedEnd(ev));
            return end;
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
                if (placed.IsFirst)
                {
                    (box.X, box.Y) = (x, y);
                    box.AnnotationAnchor = isBaseBelow ? box.Height : 0;
                    continue;
                }
                // The box is where the annotation begins, and holds the lines of its other parts too.
                var part = new LayoutRect(x, y, placed.Width - box.Margin.Horizontal, height - box.Margin.Vertical);
                (box.Fragments ??= [new LayoutRect(box.X, box.Y, box.Width, box.Height)]).Add(part);
                MovePart(placed, x - box.X, y - box.Y);
            }
        }

        // Moves what a part of an annotation that is not its first one has within the annotation's box.
        private static void MovePart(PlacedPair placed, float dx, float dy)
        {
            List<LineBox> lines = placed.Pair.Annotation.Lines!;
            for (int i = lines.Count - placed.Lines; i < lines.Count; i++)
                MoveLine(lines[i], dx, dy);
            ForFragments(placed.Boxes, (rects, at) => rects[at] = rects[at].Offset(dx, dy));
            // The lines of an annotation are placed in its box, which moves where its first part does.
            HashSet<LayoutBox>? moved = null;
            foreach (PlacedPair inner in placed.Within)
            {
                LayoutBox box = inner.Pair.Annotation;
                if (box.Fragments is { } parts && inner.Index < parts.Count)
                    parts[inner.Index] = parts[inner.Index].Offset(dx, dy);
                if (inner.IsFirst)
                {
                    (box.X, box.Y) = (box.X + dx, box.Y + dy);
                    (moved ??= new(ReferenceEqualityComparer.Instance)).Add(box);
                }
                else if (moved?.Contains(box) != true)
                    MovePart(inner, dx, dy);
            }
        }

        // Takes back the annotations of a line that is placed anew.
        private void DropAnnotations() => Drop(_pairs);

        private void Drop(List<PlacedPair> pairs)
        {
            for (int i = pairs.Count - 1; i >= 0; i--)
            {
                PlacedPair placed = pairs[i];
                LayoutBox annotation = placed.Pair.Annotation;
                Drop(placed.Within);
                (placed.Progress.Next, placed.Progress.Parts) = (placed.Before, placed.Index);
                if (annotation.Fragments is { } parts && placed.Index < parts.Count)
                    parts.RemoveAt(placed.Index);
                if (placed.Progress.Lines is not { } own)
                    continue;
                own._open.Clear();
                own._open.AddRange(placed.OpenBefore);
                List<LineBox> lines = annotation.Lines!;
                lines.RemoveRange(lines.Count - placed.Lines, placed.Lines);
                context.Budget.TakeLines(-placed.Bytes);
                annotation.LineBytes -= placed.Bytes;
                foreach (LayoutBox box in placed.Boxes)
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
