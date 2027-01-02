using System.Runtime.InteropServices;
using Darkraise.Css;
using Darkraise.Layout.Painting;
using Darkraise.Text.Unicode;

namespace Darkraise.Layout;

// The lines of content with embedding levels (UAX #9, CSS Writing Modes 4 §2): broken in the order of the text as any other, and
// placed here, in the order they are read in.
internal static partial class InlineLayout
{
    /// <summary>A line as broken and measured, before its content is put in order.</summary>
    private readonly record struct OrderedLine
    {
        internal int Start { get; init; }
        internal int End { get; init; }
        internal bool IsRightToLeft { get; init; }
        internal float Indent { get; init; }

        // Where the content starts at its left and how wide it is, without the white space that hangs beyond its end.
        internal float Left { get; init; }
        internal float Width { get; init; }
        internal float Hanging { get; init; }
        internal float Expansion { get; init; }
        internal int FirstSolid { get; init; }
        internal int LastContent { get; init; }

        // The soft hyphen that ends the line; -1 for none.
        internal int Hyphenated { get; init; }

        internal byte Level => IsRightToLeft ? (byte)1 : (byte)0;
    }

    /// <summary>One of the fragments that an inline box has on a line, whose pieces lie side by side.</summary>
    private readonly record struct BoxPiece(int Entry, float StartX, float EndX, BoxSides Sides);

    private enum PieceKind : byte
    {
        Text,
        Hyphen,
        Atomic,
        Break,

        // An inline box with nothing in it, which has a place all the same.
        Empty,

        // The control character that an inline box starts or ends with for its unicode-bidi. It takes no room, but what is before and
        // behind it is not put in order together where its level is another one.
        Border,

        // The static position of an out-of-flow box.
        OutOfFlow,

        // A float, which takes no room in its line but parts what is before and behind it.
        Float,
    }

    /// <summary>What keeps together when a line is put in order.</summary>
    private struct Piece
    {
        internal PieceKind Kind;
        internal byte Level;
        internal int Item;
        internal int Start;
        internal int End;

        // Whether the characters of a text stand upright on a vertical line.
        internal bool IsUpright;

        // The innermost inline box it is in, and the entry an atomic inline has itself.
        internal int Entry;
        internal int Own;
        internal float Width;

        // What the line leaves free in front of it.
        internal float Lead;

        // In a piece that is not placed yet, its place in the order of the text.
        internal float X;
    }

    // An inline box on a line, beside its entry.
    private struct BoxOnLine
    {
        internal int Depth;

        // Whether the box starts and ends on the line, the end by its item.
        internal bool Starts;
        internal int? EndItem;

        // The pieces in it, and those of them that have their places.
        internal int Pieces;
        internal int Placed;
        internal bool HasPiece;
    }

    private sealed partial class Formatter
    {
        // The fragments of inline boxes on the line placed last, where a box can have several.
        private int _splits;

        // For the level of an empty box that has none of its own.
        private const byte AsBehind = byte.MaxValue;

        private const CharFlags WhiteSpace =
            CharFlags.CollapsibleSpace | CharFlags.PreservedSpace | CharFlags.Tab | CharFlags.ForcedBreak;

        private readonly List<Piece> _pieces = [];
        private readonly List<BoxOnLine> _boxes = [];

        // The floats of the line placed last, from the left.
        private readonly List<LayoutBox> _floatsInOrder = [];

        // Where the content of a line starts at its left in the room it has; what is too long sticks out at the line's end.
        private static float LeftOf(ComputedStyle style, bool isRightToLeft, bool isJustified, float free, float indent)
        {
            string align = isJustified ? "left" : style.Keyword(BoxStyles.TextAlign);
            if (!isRightToLeft)
                return indent
                    + align switch
                    {
                        "center" or "-webkit-center" => Math.Max(0, style.Snap(free / 2)),
                        "right" or "end" or "-webkit-right" => Math.Max(0, free),
                        _ => 0,
                    };
            return align switch
            {
                "center" or "-webkit-center" when free > 0 => style.Snap(free / 2),
                "left" or "end" or "-webkit-left" => Math.Min(0, free),
                _ => free,
            };
        }

        // Where the room starts that a line clamp's ellipsis has on a line.
        private float RoomStart(LineBox line, float indent) =>
            line.IsRightToLeft ? line.Left + line.ContentWidth + indent - LineWidth : line.Left - indent;

        private LineBox PlaceOrdered(in OrderedLine ordered, float y, bool hasContent, out bool blank)
        {
            var line = new LineBox
            {
                Left = container.ContentLeft + _lineLeft + ordered.Left,
                ContentWidth = ordered.Width,
                Expansion = ordered.Expansion,
                StartEvent = ordered.Start,
                EndEvent = ordered.End,
                IsRightToLeft = ordered.IsRightToLeft,
            };
            int[] open = [.. _open];
            var outOfFlow = new List<(LayoutBox Box, float X, bool AtStart, bool IsRight)>();
            // Every letter can be a piece of its own, and split each box around it. Where that is more than the lines of a pass may
            // keep, the line stays in the order of its text.
            int most = context.Budget.LineRoom(2 * LayoutLimits.BytesPerFragment);
            List<BoxPiece>? boxes = null;
            if (
                !TakePieces(ordered, ordered.Level, most, isSplit: true, outOfFlow, out int block)
                || (boxes = Order(ordered, most)) is null
            )
            {
                context.Budget.CutLines();
                _open.Clear();
                _open.AddRange(open);
                outOfFlow.Clear();
                TakePieces(ordered, ordered.Level, int.MaxValue, isSplit: false, outOfFlow, out block);
                boxes = Order(ordered, int.MaxValue)!;
            }
            return block >= 0
                ? PlaceBlock(line, y, block, outOfFlow, out blank)
                : PlacePieces(line, ordered, y, hasContent, boxes, outOfFlow, out blank);
        }

        // A block inside an inline has the line to itself; the inline boxes that start or end on it are where they would be in an
        // empty line.
        private LineBox PlaceBlock(
            LineBox line,
            float y,
            int block,
            List<(LayoutBox Box, float X, bool AtStart, bool IsRight)> outOfFlow,
            out bool blank
        )
        {
            Piece piece = _pieces[block];
            for (int i = 1; line.IsRightToLeft && i < _entries.Count; i++)
                _entries[i] = _entries[i] with { StartX = width - _entries[i].StartX };
            for (int i = 0; line.IsRightToLeft && i < outOfFlow.Count; i++)
                outOfFlow[i] = outOfFlow[i] with { X = width - outOfFlow[i].X };
            _splits = 0;
            Finish(
                line,
                y,
                new PlacedLine([], [], outOfFlow, content.Items[piece.Item].Box, piece.Entry, -1, 0),
                hasContent: true,
                out blank
            );
            for (int i = 1; i < _entries.Count; i++)
                _entries[i]
                    .Box.FragmentSides!.Add(
                        (HasLeft(i) ? BoxSides.Left : BoxSides.None) | (HasRight(i) ? BoxSides.Right : BoxSides.None)
                    );
            return line;
        }

        private LineBox PlacePieces(
            LineBox line,
            in OrderedLine ordered,
            float y,
            bool hasContent,
            List<BoxPiece> boxes,
            List<(LayoutBox Box, float X, bool AtStart, bool IsRight)> outOfFlow,
            out bool blank
        )
        {
            var texts = new List<(int Item, int Start, int End, float X, float Width, int Entry)>();
            var levels = new List<byte>();
            List<bool>? upright = content.Upright is null ? null : [];
            var objects = new List<(int Entry, int Char, float X)>();
            float hyphenX = 0;
            int mark = 0;
            foreach (Piece piece in _pieces)
                switch (piece.Kind)
                {
                    case PieceKind.Text:
                        texts.Add((piece.Item, piece.Start, piece.End, piece.X, piece.Width, piece.Entry));
                        levels.Add(piece.Level);
                        upright?.Add(piece.IsUpright);
                        break;
                    case PieceKind.Hyphen:
                        hyphenX = piece.X;
                        break;
                    case PieceKind.Atomic:
                        objects.Add((piece.Own, piece.Start, piece.X));
                        break;
                    case PieceKind.Break:
                        objects.Add((piece.Entry, piece.Start, piece.X));
                        break;
                    case PieceKind.OutOfFlow:
                        outOfFlow[mark] = outOfFlow[mark] with { X = piece.X };
                        mark++;
                        break;
                }
            _splits = boxes.Count;
            context.Step(_pieces.Count + boxes.Count);
            return Finish(
                line,
                y,
                new PlacedLine(texts, objects, outOfFlow, null, 0, ordered.Hyphenated, hyphenX)
                {
                    Levels = levels,
                    Upright = upright,
                    Boxes = boxes,
                },
                hasContent,
                out blank
            );
        }

        // Takes the pieces of a line in the order of the text, each with its width, and the entries of what is on it. Block: the
        // piece of the block inside an inline that has the line; -1 for none. False when there are more pieces than the most.
        private bool TakePieces(
            in OrderedLine line,
            byte lineLevel,
            int most,
            bool isSplit,
            List<(LayoutBox Box, float X, bool AtStart, bool IsRight)> outOfFlow,
            out int block
        )
        {
            byte[] levels = content.Levels!;
            (int firstSolid, int lastContent) = (line.FirstSolid, line.LastContent);
            block = -1;
            _pieces.Clear();
            _boxes.Clear();
            _entries.Clear();
            _openEntries.Clear();
            _floatsInOrder.Clear();
            _entries.Add(
                new Entry
                {
                    Item = -1,
                    Box = container,
                    Style = container.Style,
                    Parent = -1,
                    Group = -1,
                    Font = _rootFont,
                }
            );
            _boxes.Add(new BoxOnLine { HasPiece = true });
            float x = line.Indent;
            foreach (int open in _open)
            {
                AddOpen(open, starts: false, x);
                x += Cloned(content.Items[open].Style).Start;
            }
            bool hasContent = false;
            // The white space that ends the line is beyond its end whatever stands in front of it (rule L1).
            int trailing = content.Text.Length;
            for (int ev = line.End; ev >= line.Start; ev--)
                if (content.Events[ev].Char is >= 0 and int last)
                {
                    if ((content.Flags[last] & WhiteSpace) == 0)
                        break;
                    trailing = last;
                }
            // Whether the last piece is a text that goes on, and where its last character starts.
            bool goesOn = false;
            int lastBase = -1;
            for (int ev = line.Start; ev <= line.End; ev++)
            {
                if (_pieces.Count > most)
                    return false;
                (int index, int c) = content.Events[ev];
                InlineItem item = content.Items[index];
                switch (item.Kind)
                {
                    case InlineItemKind.Float:
                        Add(
                            new Piece
                            {
                                Kind = PieceKind.Float,
                                Level = isSplit ? content.ItemLevels[index] : lineLevel,
                                Item = index,
                            }
                        );
                        break;
                    case InlineItemKind.OutOfFlow:
                        // As in Chrome, its right edge stands at a place among text from right to left.
                        byte level = isSplit ? content.ItemLevels[index] : lineLevel;
                        outOfFlow.Add((item.Box, x, !hasContent, (level & 1) != 0));
                        Add(new Piece { Kind = PieceKind.OutOfFlow, Level = level });
                        break;
                    case InlineItemKind.Open:
                        // As in Chrome, those that only embed have a place at the end alone.
                        if (isSplit && InlineLevels.HasControls(item.Style, out bool isolates) && isolates)
                            AddBorder(index);
                        AddOpen(index, starts: true, x + StartMargin(item.Style));
                        _open.Add(index);
                        x += _startEdge[index];
                        goesOn = false;
                        break;
                    case InlineItemKind.Close:
                        int closed = _openEntries[^1];
                        if (!_boxes[closed].HasPiece)
                            AddEmpty();
                        CollectionsMarshal.AsSpan(_boxes)[closed].EndItem = index;
                        x += _endEdge[index];
                        _open.RemoveAt(_open.Count - 1);
                        _openEntries.RemoveAt(_openEntries.Count - 1);
                        if (isSplit && InlineLevels.HasControls(item.Style, out _))
                            AddBorder(index);
                        goesOn = false;
                        break;
                    default:
                        if (IsRemoved(c))
                        {
                            goesOn = false;
                            break;
                        }
                        AddCharacter(line, index, item, c);
                        hasContent = true;
                        if (item.Kind == InlineItemKind.BlockInInline)
                            block = _pieces.Count - 1;
                        break;
                }
            }
            if (_openEntries.Count > 0 && !_boxes[_openEntries[^1]].HasPiece)
                AddEmpty();
            for (int i = _entries.Count - 1; i > 0; i--)
                CollectionsMarshal.AsSpan(_boxes)[_entries[i].Parent].Pieces += _boxes[i].Pieces;
            return true;

            void AddBorder(int item) => Add(new Piece { Kind = PieceKind.Border, Level = content.ItemLevels[item] });

            void AddOpen(int item, bool starts, float at)
            {
                int parent = _openEntries.Count > 0 ? _openEntries[^1] : 0;
                _openEntries.Add(_entries.Count);
                _entries.Add(NewEntry(item, content.Items[item], parent, at));
                _boxes.Add(new BoxOnLine { Depth = _boxes[parent].Depth + 1, Starts = starts });
            }

            void AddCharacter(in OrderedLine line, int index, in InlineItem item, int c)
            {
                CharFlags flags = content.Flags[c];
                float advance = flags == CharFlags.Tab ? TabAdvance(c, x) : _advance[c];
                // The room before a character: behind the text it goes on, else in front of its own piece.
                float lead = LeadOf(c);
                SpreadOut(c, ref lead, ref advance);
                byte level = !isSplit || c >= trailing ? lineLevel : levels[c];
                switch (item.Kind)
                {
                    case InlineItemKind.Text:
                        _placed[c] = advance;
                        // Letters would join over a tab where a run is drawn with it in one.
                        bool isAlone = flags == CharFlags.Tab && (level & 1) != 0;
                        // A line that is not split is set as its first letters are. Upright letters that go up the page are
                        // pieces of their own, since a run of them always goes down.
                        bool isUpright = content.IsUpright(c);
                        Span<Piece> pieces = CollectionsMarshal.AsSpan(_pieces);
                        if (
                            goesOn
                            && pieces[^1].Item == index
                            && !isAlone
                            && (
                                flags == CharFlags.ForcedBreak
                                || pieces[^1].Level == level
                                    && (
                                        content.Upright is null
                                        || !isSplit
                                        || flags == CharFlags.Joined
                                        || pieces[^1].IsUpright == isUpright && !(isUpright && (level & 1) != 0)
                                    )
                            )
                        )
                        {
                            pieces[^1].End = c + 1;
                            pieces[^1].Width += advance + lead;
                            if (lead != 0)
                                _placed[lastBase] += lead;
                        }
                        else
                            Add(
                                new Piece
                                {
                                    Kind = PieceKind.Text,
                                    Level = level,
                                    IsUpright = isUpright,
                                    Item = index,
                                    Start = c,
                                    End = c + 1,
                                    Width = advance,
                                    Lead = lead,
                                }
                            );
                        if (flags != CharFlags.Joined)
                            lastBase = c;
                        goesOn = !isAlone;
                        if (c == line.Hyphenated)
                        {
                            float hyphen = Hyphen(c);
                            Add(
                                new Piece
                                {
                                    Kind = PieceKind.Hyphen,
                                    Level = level,
                                    Width = hyphen,
                                }
                            );
                            x += hyphen;
                        }
                        break;
                    case InlineItemKind.Atomic:
                        Add(
                            new Piece
                            {
                                Kind = PieceKind.Atomic,
                                Level = level,
                                Start = c,
                                Own = _entries.Count,
                                Width = advance,
                                Lead = lead,
                            }
                        );
                        _entries.Add(AtomicEntry(index, item, _pieces[^1].Entry));
                        _boxes.Add(default);
                        break;
                    default:
                        Add(
                            new Piece
                            {
                                Kind = PieceKind.Break,
                                Level = lineLevel,
                                Item = index,
                                Start = c,
                            }
                        );
                        break;
                }
                x += lead + advance;
            }

            void AddEmpty()
            {
                Entry box = _entries[_openEntries[^1]];
                bool isOwn = isSplit && InlineLevels.HasControls(box.Style, out _);
                Add(new Piece { Kind = PieceKind.Empty, Level = isOwn ? content.ItemLevels[box.Item] : AsBehind });
            }

            bool IsRemoved(int c) => content.Flags[c] == CharFlags.CollapsibleSpace && (c < firstSolid || c > lastContent);

            void Add(Piece piece)
            {
                goesOn = false;
                piece.X = x;
                piece.Entry = _openEntries.Count > 0 ? _openEntries[^1] : 0;
                _pieces.Add(piece);
                Span<BoxOnLine> boxes = CollectionsMarshal.AsSpan(_boxes);
                boxes[piece.Entry].Pieces++;
                for (int entry = piece.Entry; !boxes[entry].HasPiece; entry = _entries[entry].Parent)
                    boxes[entry].HasPiece = true;
            }
        }

        private float StartMargin(ComputedStyle style) => style.Margin(style.Flow.IsRightToLeft ? 1 : 3, width) ?? 0;

        private bool IsCloned(int entry) => _hasClones && _entries[entry].Style.ClonesDecorations();

        private bool HasLeft(int entry) => IsCloned(entry) || HasOwnEdge(entry, isLeft: true);

        private bool HasRight(int entry) => IsCloned(entry) || HasOwnEdge(entry, isLeft: false);

        // Whether the box starts or ends on the line at that side, with its margin.
        private bool HasOwnEdge(int entry, bool isLeft) =>
            _entries[entry].Style.Flow.IsRightToLeft == isLeft ? _boxes[entry].EndItem is not null : _boxes[entry].Starts;

        // The width of the left or the right edge of an inline box, which has it on this line.
        private float EdgeAt(int entry, bool isLeft)
        {
            bool isEnd = _entries[entry].Style.Flow.IsRightToLeft == isLeft;
            if (!HasOwnEdge(entry, isLeft))
                return isEnd ? Cloned(_entries[entry].Style).End : Cloned(_entries[entry].Style).Start;
            return isEnd ? _endEdge[_boxes[entry].EndItem!.Value] : _startEdge[_entries[entry].Item];
        }

        private float MarginAt(int entry, bool isLeft) =>
            HasOwnEdge(entry, isLeft) ? _entries[entry].Style.Margin(isLeft ? 3 : 1, width) ?? 0 : 0;

        // What a box in a base goes beyond the pair at its left or its right, as its annotation does.
        private float OverAt(int entry, bool isLeft)
        {
            if (_raw is null || !HasOwnEdge(entry, isLeft))
                return 0;
            bool isStart = _entries[entry].Style.Flow.IsRightToLeft != isLeft;
            int item = isStart ? _entries[entry].Item : _boxes[entry].EndItem!.Value;
            return isStart ? OverBefore(item, content.Items[item].Start) : OverBehind(item, content.Items[item].Start);
        }

        // Puts the pieces in the order they are read in (rule L2) and gives them their places from the left on; gives the
        // fragments of the inline boxes around them, each as wide as the pieces of the box that lie side by side, or null when there
        // are more than the most.
        private List<BoxPiece>? Order(in OrderedLine line, int most)
        {
            var fragments = new List<BoxPiece>();
            Span<Piece> pieces = CollectionsMarshal.AsSpan(_pieces);
            if (pieces.IsEmpty)
                return fragments;
            byte[] levels = new byte[pieces.Length];
            // As in Chrome, a box with nothing in it goes with what is behind it, and beyond the end of the line without that.
            byte behind = line.Level;
            for (int i = pieces.Length - 1; i >= 0; i--)
            {
                if (pieces[i].Level == AsBehind)
                    pieces[i].Level = behind;
                levels[i] = behind = pieces[i].Level;
            }
            long steps = 0;
            BidiRun[] runs = BidiReordering.Reorder(levels, 0, ref steps);
            context.Step((int)Math.Min(int.MaxValue, steps));
            Span<BoxOnLine> boxes = CollectionsMarshal.AsSpan(_boxes);
            // The boxes around the place reached, outermost first, with where each one's fragment starts and the pieces it has.
            var around = new List<(int Entry, float StartX, int Pieces, BoxSides Sides)>();
            var entered = new Stack<int>();
            float x = line.IsRightToLeft ? line.Left - line.Hanging : line.Left;
            foreach (BidiRun run in runs)
                for (int i = 0; i < run.Length; i++)
                {
                    ref Piece piece = ref pieces[(run.Level & 1) != 0 ? run.Start + run.Length - 1 - i : run.Start + i];
                    int entry = piece.Entry;
                    while (boxes[entry].Depth > around.Count || entry != 0 && around[boxes[entry].Depth - 1].Entry != entry)
                    {
                        entered.Push(entry);
                        entry = _entries[entry].Parent;
                    }
                    Leave(boxes[entry].Depth, boxes);
                    while (entered.TryPop(out int box))
                        Enter(box, boxes);
                    if (fragments.Count > most)
                        return null;
                    if (around.Count > 0)
                        around[^1] = around[^1] with { Pieces = around[^1].Pieces + 1 };
                    // What is in front of a text from right to left is at its right.
                    piece.X = x + ((piece.Level & 1) == 0 ? piece.Lead : 0);
                    x += piece.Lead + piece.Width;
                    if (piece.Kind == PieceKind.Float)
                        _floatsInOrder.Add(content.Items[piece.Item].Box);
                }
            Leave(0, boxes);
            return fragments;

            void Enter(int entry, Span<BoxOnLine> boxes)
            {
                BoxSides sides = BoxSides.None;
                float startX = x;
                if (boxes[entry].Placed == 0 && HasLeft(entry))
                {
                    sides = BoxSides.Left;
                    startX += MarginAt(entry, isLeft: true) - OverAt(entry, isLeft: true);
                    x += EdgeAt(entry, isLeft: true);
                }
                around.Add((entry, startX, 0, sides));
            }

            void Leave(int depth, Span<BoxOnLine> boxes)
            {
                while (around.Count > depth)
                {
                    (int entry, float startX, int count, BoxSides sides) = around[^1];
                    around.RemoveAt(around.Count - 1);
                    boxes[entry].Placed += count;
                    float endX = x;
                    if (boxes[entry].Placed == boxes[entry].Pieces && HasRight(entry))
                    {
                        sides |= BoxSides.Right;
                        x += EdgeAt(entry, isLeft: false);
                        endX = x - MarginAt(entry, isLeft: false) + OverAt(entry, isLeft: false);
                    }
                    fragments.Add(new BoxPiece(entry, startX, endX, sides));
                    if (around.Count > 0)
                        around[^1] = around[^1] with { Pieces = around[^1].Pieces + count };
                }
            }
        }

        // The ellipsis of a line in order: as Chrome puts it, what is seen last, towards the end of the line, makes room for it,
        // whatever its place in the text.
        private void SetOrderedEllipsis(LineBox line, float start)
        {
            bool isRightToLeft = line.IsRightToLeft;
            float ellipsis = EllipsisAdvance + TextRounding;
            float limit = LineWidth - ellipsis + Epsilon;
            float end = start + LineWidth;
            line.Shown = [.. line.Fragments.Select(fragment => (fragment.Start, fragment.Start))];
            foreach (
                int index in Enumerable
                    .Range(0, line.Fragments.Count)
                    .OrderBy(i => isRightToLeft ? -line.Fragments[i].Rect.Right : line.Fragments[i].Rect.X)
            )
            {
                LineFragment fragment = line.Fragments[index];
                bool isFirst = line.EllipsisAt < 0;
                bool isAtomic = fragment.Kind == LineFragmentKind.Atomic;
                // How far the fragment begins and ends from the start of the line; Chrome counts the left margin of an atomic
                // inline twice.
                float near = isRightToLeft ? end - fragment.Rect.Right : fragment.Rect.X - start;
                float far = near + fragment.Rect.Width + (isAtomic && !isRightToLeft ? fragment.Box.Margin.Horizontal : 0);
                bool fits = far <= limit;
                (int from, int to, int at) = (fragment.Start, fragment.End, fragment.End);
                if (!fits && fragment.Kind == LineFragmentKind.Text)
                    (from, to, at, far) = ShownWithin(
                        fragment,
                        near,
                        limit,
                        isFirst,
                        isBackwards: fragment.IsRightToLeft != isRightToLeft
                    );
                else if (!fits && !isFirst)
                    return;
                line.Shown[index] = (from, to);
                if (to > from)
                    (line.EllipsisAt, line.EllipsisX) = (at, XOf(far));
                if (!fits)
                    return;
            }
            if (BreakAtEnd(line) is not { } lineBreak)
                return;
            float x = lineBreak.Box.Fragments![^1].X;
            float distance = isRightToLeft ? end - x : x - start;
            if (distance <= limit || line.EllipsisAt < 0)
                (line.EllipsisAt, line.EllipsisX) = (lineBreak.End, XOf(distance));

            float XOf(float distance) => isRightToLeft ? end - distance - ellipsis : start + distance;
        }

        // The characters of a text that are seen first and end within a limit, the end of the one seen last, and how far that
        // reaches; at least one character of a line's first text. Backwards: the last ones of the text are seen first.
        private (int From, int To, int At, float Far) ShownWithin(
            in LineFragment text,
            float near,
            float limit,
            bool isFirst,
            bool isBackwards
        )
        {
            (int from, int to) = (text.Start, text.End);
            (int shown, int at, float far) = (isBackwards ? to : from, isBackwards ? to : from, near);
            float x = near;
            for (int i = from; i < to; )
            {
                int first = isBackwards ? to - 1 - (i - from) : i;
                (int start, int stop) = (first, first + 1);
                if (isBackwards)
                    while (start > from && content.Flags[start] == CharFlags.Joined)
                        start--;
                else
                    while (stop < to && content.Flags[stop] == CharFlags.Joined)
                        stop++;
                for (int c = start; c < stop; c++)
                    x += _placed[c];
                if (x > limit && !(isFirst && far == near))
                    break;
                (shown, at, far) = (isBackwards ? start : stop, stop, x);
                i += stop - start;
            }
            return isBackwards ? (shown, to, at, far) : (from, shown, at, far);
        }
    }
}
