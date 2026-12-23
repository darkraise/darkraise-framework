using System.Runtime.CompilerServices;
using Darkraise.Css;
using Darkraise.Css.Values;
using Darkraise.Layout.Text;

namespace Darkraise.Layout;

/// <summary>
/// Inline layout (CSS 2.1 §9.4.2, §10.8; CSS Text 3 §4-7): breaks a block container's inline content into lines,
/// places text, inline boxes and atomic inlines on them, aligns them vertically and horizontally.
/// </summary>
internal static class InlineLayout
{
    private const float Epsilon = 1f / 128;
    private const float TextRounding = 1f / 64;

    internal static InlineContent ContentOf(LayoutBox container, LayoutContext context)
    {
        if (container.Inline is null || container.InlinePass != context.Pass)
        {
            container.Inline = InlineContent.Build(container, context);
            container.InlinePass = context.Pass;
        }
        return container.Inline;
    }

    // Lays out the container's lines in a content box this wide, and this high when definite; returns the content height.
    // A block inside an inline collapses its margins as a block-level child does: with the blocks beside it, and out of
    // the container (into top where it may, and pending, what is left at the end).
    internal static float Layout(
        LayoutBox container,
        float width,
        float? height,
        bool canCollapseTop,
        ref MarginSet top,
        out bool allThrough,
        out MarginSet pending,
        LayoutContext context
    )
    {
        var formatter = new Formatter(container, ContentOf(container, context), width, height, context);
        formatter.LayoutItems();
        return formatter.LayoutLines(canCollapseTop, ref top, out allThrough, out pending);
    }

    internal static (float Min, float Max) Intrinsic(LayoutBox container, LayoutContext context)
    {
        InlineContent content = ContentOf(container, context);
        context.Step(content.Events.Length);
        ComputedStyle style = container.Style;
        float indent = Indent(style, null);
        float min = 0;
        float max = 0;
        float line = indent;
        float piece = indent;
        float trailing = 0;
        // The hanging white space at the end of the piece, which a break after it leaves out.
        float pieceTrailing = 0;
        bool lineStart = true;
        int textItem = -1;
        bool lineText = false;
        bool pieceText = false;
        foreach ((int itemIndex, int c) in content.Events)
        {
            InlineItem item = content.Items[itemIndex];
            if (item.Kind == InlineItemKind.OutOfFlow)
                continue;
            // FindEnd takes 1/64 px for each text fragment after a line's first, and the widths made of these sums are
            // truncated to layout units: rounded up here, a box at its max-content width keeps its line.
            if (c >= 0 && item.Kind == InlineItemKind.Text && itemIndex != textItem)
            {
                textItem = itemIndex;
                if (lineText)
                    line += TextRounding;
                if (pieceText)
                    piece += TextRounding;
                lineText = pieceText = true;
            }
            if (c < 0)
            {
                float edge = item.Kind == InlineItemKind.Open ? StartEdge(item.Style, null) : EndEdge(item.Style, null);
                line += edge;
                piece += edge;
                continue;
            }
            CharFlags flags = content.Flags[c];
            if (flags == CharFlags.CollapsibleSpace && lineStart)
                continue;
            float maxAdvance;
            float minAdvance;
            if (item.Kind is InlineItemKind.Atomic or InlineItemKind.BlockInInline)
                (minAdvance, maxAdvance) = BlockLayout.Intrinsic(item.Box, context);
            else if (flags == CharFlags.Tab)
                minAdvance = maxAdvance = TabStop(item.Style, context);
            else
                minAdvance = maxAdvance = content.Advance[c];
            bool hangs = Hangs(flags, item.Style);
            line += maxAdvance;
            piece += minAdvance;
            if (hangs)
            {
                trailing += maxAdvance;
                pieceTrailing += minAdvance;
            }
            else
            {
                trailing = 0;
                pieceTrailing = 0;
                lineStart = false;
            }
            if (!hangs && BreaksAnywhere(item.Style))
            {
                min = Math.Max(min, CeilToUnit(piece));
                piece = 0;
                pieceText = false;
            }
            LineBreakKind kind = content.Breaks[c];
            if (kind == LineBreakKind.Mandatory || item.Kind == InlineItemKind.BlockInInline)
            {
                max = Math.Max(max, CeilToUnit(line - trailing));
                min = Math.Max(min, CeilToUnit(piece - pieceTrailing));
                line = piece = trailing = pieceTrailing = 0;
                lineStart = true;
                lineText = pieceText = false;
                textItem = -1;
            }
            else if (kind == LineBreakKind.Allowed)
            {
                if (flags == CharFlags.SoftHyphen)
                    piece += context.AdvanceOf(context.FontOf(item.Style), "\u2010");
                min = Math.Max(min, CeilToUnit(piece - pieceTrailing));
                piece = pieceTrailing = 0;
                pieceText = false;
            }
        }
        max = Math.Max(max, CeilToUnit(line - trailing));
        min = Math.Max(min, CeilToUnit(piece - pieceTrailing));
        return (min, Math.Max(min, max));
    }

    // Up to the next layout unit, a float sum's last bits of error left out.
    private static float CeilToUnit(float width) => (float)(Math.Ceiling(width * 64.0 - 1e-3) / 64);

    private static bool Hangs(CharFlags flags, ComputedStyle style) =>
        flags == CharFlags.CollapsibleSpace
        || flags == CharFlags.PreservedSpace && style.Keyword(BoxStyles.WhiteSpace) == "pre-wrap";

    private static bool BreaksAnywhere(ComputedStyle style) => style.Keyword(BoxStyles.OverflowWrap) == "anywhere";

    private static bool BreaksWhenNeeded(ComputedStyle style) =>
        style.Keyword(BoxStyles.OverflowWrap) is "anywhere" or "break-word" || style.Keyword(BoxStyles.WordBreak) == "break-word";

    private static float Indent(ComputedStyle style, float? basis)
    {
        CssValue value = style.Get(BoxStyles.TextIndent);
        if (value is CssValueList { Items: [CssNumeric first, ..] })
            value = first;
        return value is CssNumeric numeric && (basis is not null || !numeric.HasPercent)
            ? BoxStyles.Snap(numeric.Resolve(style.Lengths, basis ?? 0))
            : 0;
    }

    private static bool IndentsEachLine(ComputedStyle style) =>
        style.Get(BoxStyles.TextIndent) is CssValueList list && list.Items.Any(i => i is CssKeyword { Name: "each-line" });

    private static float StartEdge(ComputedStyle style, float? basis) =>
        (style.Margin(3, basis) ?? 0) + style.BorderWidths().Left + style.PaddingEdges(basis).Left;

    private static float EndEdge(ComputedStyle style, float? basis) =>
        (style.Margin(1, basis) ?? 0) + style.BorderWidths().Right + style.PaddingEdges(basis).Right;

    private static float TabStop(ComputedStyle style, LayoutContext context)
    {
        FontInfo font = context.FontOf(style);
        return style.Get(BoxStyles.TabSize) switch
        {
            CssNumericLiteral { Unit: CssUnit.None } count => (float)count.Value
                * (context.SpaceAdvance(font) + LetterSpacing(style) + WordSpacing(style, context.SpaceAdvance(font))),
            CssNumeric length => BoxStyles.Snap(length.Resolve(style.Lengths, 0)),
            _ => 8 * context.SpaceAdvance(font),
        };
    }

    private static float LetterSpacing(ComputedStyle style) =>
        style.Get(BoxStyles.LetterSpacing) is CssNumeric ? style.Length(BoxStyles.LetterSpacing, 0) : 0;

    private static float WordSpacing(ComputedStyle style, float space) =>
        style.Get(BoxStyles.WordSpacing) is CssNumeric ? style.Length(BoxStyles.WordSpacing, space) : 0;

    // An inline box or atomic inline on one line, with what vertical alignment needs.
    private struct Entry
    {
        internal int Item;
        internal LayoutBox Box;
        internal ComputedStyle Style;
        internal int Parent;
        internal bool Atomic;
        internal float StartX;
        internal float EndX;
        internal float Above;
        internal float Below;
        internal float Off;
        internal int Group;
        internal FontInfo Font;
    }

    private sealed class Formatter(LayoutBox container, InlineContent content, float width, float? height, LayoutContext context)
    {
        private readonly float[] _advance = (float[])content.Advance.Clone();

        // Each character's advance as placed (tabs, letter and word spacing, justification), for painting.
        private readonly float[] _placed = new float[content.Text.Length];
        private readonly float[] _startEdge = new float[content.Items.Count];
        private readonly float[] _endEdge = new float[content.Items.Count];

        // The inline boxes open at the current event, outermost first: their items, and their entries on this line.
        private readonly List<int> _open = [];
        private readonly List<int> _openEntries = [];
        private readonly List<Entry> _entries = [];
        private readonly FontInfo _rootFont = context.FontOf(container.Style);

        // The margins of the blocks inside inlines, by item; null without one.
        private Dictionary<int, CollapsedMargins>? _blockMargins;

        // The items' own layout: atomic inlines and blocks in inlines recurse into BlockLayout. Apart from the lines, so
        // that a deep tree's levels hold only this frame while the recursion runs.
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal void LayoutItems()
        {
            for (int i = 0; i < content.Items.Count; i++)
            {
                InlineItem item = content.Items[i];
                switch (item.Kind)
                {
                    case InlineItemKind.Open:
                        item.Box.Fragments = [];
                        _startEdge[i] = StartEdge(item.Style, width);
                        break;
                    case InlineItemKind.Close:
                        _endEdge[i] = EndEdge(item.Style, width);
                        break;
                    case InlineItemKind.Text:
                    case InlineItemKind.ForcedBreak:
                        item.Box.Fragments = [];
                        break;
                    case InlineItemKind.Atomic:
                        BlockLayout.LayoutAtomic(item.Box, width, height, context);
                        _advance[item.Start] = item.Box.Width + item.Box.Margin.Horizontal;
                        break;
                    case InlineItemKind.BlockInInline:
                        (_blockMargins ??= [])[i] = BlockLayout.Layout(item.Box, width, height, context);
                        _advance[item.Start] = width;
                        break;
                }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal float LayoutLines(bool canCollapseTop, ref MarginSet top, out bool allThrough, out MarginSet pending)
        {
            var events = content.Events;
            ComputedStyle style = container.Style;
            float indent = Indent(style, width);
            bool eachLine = IndentsEachLine(style);
            int clamp = style.IsLineClamped(out int clampLines) ? clampLines : 0;
            var lines = new List<LineBox>();
            context.Step(events.Length);
            context.Budget.TakeLines(-container.LineBytes);
            container.LineBytes = 0;
            float y = 0;
            float? clampHeight = null;
            bool indentNext = true;
            // While set, the margins met still leave the container through its top.
            bool leavesTop = canCollapseTop;
            allThrough = true;
            pending = default;
            int ev = 0;
            while (ev < events.Length)
            {
                float lineIndent = indentNext ? indent : 0;
                int end = FindEnd(ev, width - lineIndent);
                bool forced = EndsWithForcedBreak(end);
                CollapsedMargins? block = BlockMargins(ev, end);
                MarginSet before = pending;
                if (block is { } blockTop)
                    before.Add(blockTop.Top);
                float at = leavesTop ? y : y + before.Value;
                LineBox line = Place(ev, end, lineIndent, isLast: end == events.Length - 1, forced, at, out bool blank);
                lines.Add(line);
                CountLine(line);
                if (block is { Through: true } through)
                {
                    pending = before;
                    pending.Add(through.Bottom);
                }
                else if (!blank)
                {
                    if (leavesTop)
                        top.Add(before);
                    leavesTop = false;
                    pending = block?.Bottom ?? default;
                    y = at + line.Height;
                    allThrough &=
                        block is null && line.Height == 0 && !line.Fragments.Exists(f => f.Kind == LineFragmentKind.Atomic);
                    // A scroller reaches the margin of its last block, as it does among block-level children.
                    line.Height += Math.Max(0, pending.Value);
                }
                ev = end + 1;
                indentNext = eachLine && forced;
                if (clamp > 0 && lines.Count == clamp && ev < events.Length && clampHeight is null)
                {
                    clampHeight = y;
                    SetEllipsis(line, force: true);
                }
            }
            container.Lines = lines;
            container.PlacedAdvances = _placed;
            if (style.Keyword(BoxStyles.TextOverflow) == "ellipsis" && style.IsScrollContainer())
                foreach (LineBox line in lines)
                    if (line.EllipsisAt < 0 && line.Left + line.ContentWidth > width + Epsilon)
                        SetEllipsis(line, force: false);
            if (leavesTop)
            {
                top.Add(pending);
                pending = default;
            }
            if (clampHeight is not null)
                pending = default;
            return clampHeight ?? Math.Max(0, y);
        }

        // What a line keeps: itself, its fragments, and one of each inline box and text on it.
        private void CountLine(LineBox line)
        {
            int parts = _entries.Count + line.Fragments.Count;
            context.Step(parts);
            long bytes = LayoutLimits.BytesPerLine + (long)parts * LayoutLimits.BytesPerFragment;
            context.Budget.TakeLines(bytes);
            container.LineBytes += bytes;
        }

        // The margins of the block inside an inline a line holds; null for a line of text.
        private CollapsedMargins? BlockMargins(int start, int end)
        {
            if (_blockMargins is null)
                return null;
            for (int e = end; e >= start; e--)
                if (content.Events[e].Char >= 0)
                    return _blockMargins.TryGetValue(content.Events[e].Item, out CollapsedMargins margins) ? margins : null;
            return null;
        }

        private bool EndsWithForcedBreak(int end)
        {
            for (int e = end; e >= 0; e--)
            {
                (_, int c) = content.Events[e];
                if (c >= 0)
                    return content.Breaks[c] == LineBreakKind.Mandatory && content.Flags[c] == CharFlags.ForcedBreak;
            }
            return false;
        }

        private ComputedStyle StyleAt(int c) => content.Items[content.ItemOf[c]].Style;

        private float TabAdvance(int c, float x)
        {
            float stop = TabStop(StyleAt(c), context);
            if (stop <= 0)
                return 0;
            return (MathF.Floor((x + Epsilon) / stop) + 1) * stop - x;
        }

        // The last event of the line that starts at an event: greedy, at the last break opportunity that fits.
        private int FindEnd(int start, float available)
        {
            var events = content.Events;
            if (context.Budget.AreLinesCut)
                return FindBlock(start);
            float w = 0;
            bool solid = false;
            bool overflowing = false;
            int lastBreak = -1;
            // Chrome rounds each text fragment's width up by 1/64 px: the fragments before the last one take it.
            int textItem = -1;
            float rounding = -TextRounding;
            for (int ev = start; ev < events.Length; ev++)
            {
                (int itemIndex, int c) = events[ev];
                InlineItem item = content.Items[itemIndex];
                if (c >= 0 && item.Kind == InlineItemKind.Text && itemIndex != textItem)
                {
                    textItem = itemIndex;
                    rounding += TextRounding;
                }
                if (c < 0)
                {
                    float edge = item.Kind == InlineItemKind.Open ? _startEdge[itemIndex] : _endEdge[itemIndex];
                    if (edge > 0 && w + edge > available + Epsilon && solid && lastBreak >= 0 && !overflowing)
                        return ExtendOverCloses(lastBreak);
                    w += edge;
                    continue;
                }
                CharFlags flags = content.Flags[c];
                if (flags == CharFlags.CollapsibleSpace && !solid)
                    continue;
                float advance = flags == CharFlags.Tab ? TabAdvance(c, w) : _advance[c];
                bool hangs = Hangs(flags, item.Style);
                if (!hangs && advance > 0 && w + rounding + advance > available + Epsilon && solid)
                {
                    if (lastBreak >= 0 && !overflowing)
                        return ExtendOverCloses(lastBreak);
                    if (BreaksWhenNeeded(item.Style) && !char.IsLowSurrogate(content.Text[c]) && ev > start)
                        return ExtendOverCloses(ev - 1);
                    overflowing = true;
                }
                w += advance;
                if (!hangs && flags != CharFlags.CollapsibleSpace)
                    solid = true;
                LineBreakKind kind = content.Breaks[c];
                if (kind == LineBreakKind.Mandatory)
                    return ExtendOverCloses(ev);
                if (kind == LineBreakKind.Allowed)
                {
                    if (overflowing)
                        return ExtendOverCloses(ev);
                    if (flags != CharFlags.SoftHyphen || w + Hyphen(c) <= available + Epsilon)
                        lastBreak = ev;
                }
            }
            return events.Length - 1;
        }

        // The last event of a line that breaks nowhere but around a block inside an inline, which stands on its own.
        private int FindBlock(int start)
        {
            var events = content.Events;
            for (int ev = start; ev < events.Length; ev++)
                if (events[ev].Char is >= 0 and int c && (IsBlock(c) || c + 1 < content.Text.Length && IsBlock(c + 1)))
                    return ExtendOverCloses(ev);
            return events.Length - 1;
        }

        private bool IsBlock(int c) => content.Items[content.ItemOf[c]].Kind == InlineItemKind.BlockInInline;

        private int ExtendOverCloses(int ev)
        {
            var events = content.Events;
            while (
                ev + 1 < events.Length
                && events[ev + 1].Char < 0
                && content.Items[events[ev + 1].Item].Kind == InlineItemKind.Close
            )
                ev++;
            return ev;
        }

        private float Hyphen(int c) => context.AdvanceOf(context.FontOf(StyleAt(c)), "\u2010");

        // Places a line's content at a distance from the content box's top; blank when it holds none, or white space alone.
        private LineBox Place(int start, int end, float indent, bool isLast, bool forced, float y, out bool blank)
        {
            var events = content.Events;
            // Collapsible spaces at the line's start and end go away; preserved ones at its end hang.
            int firstSolid = int.MaxValue;
            int lastContent = -1;
            int lastChar = -1;
            bool hasContent = false;
            for (int ev = start; ev <= end; ev++)
            {
                (int itemIndex, int c) = events[ev];
                InlineItem item = content.Items[itemIndex];
                if (c < 0)
                {
                    if (_startEdge[itemIndex] != 0 || _endEdge[itemIndex] != 0)
                        hasContent = true;
                    continue;
                }
                lastChar = c;
                CharFlags flags = content.Flags[c];
                if (flags == CharFlags.CollapsibleSpace)
                    continue;
                firstSolid = Math.Min(firstSolid, c);
                hasContent = true;
                if (!Hangs(flags, item.Style))
                    lastContent = c;
            }
            bool hyphenate = lastChar >= 0 && content.Flags[lastChar] == CharFlags.SoftHyphen && end < events.Length - 1;

            bool Removed(int c) => content.Flags[c] == CharFlags.CollapsibleSpace && (c < firstSolid || c > lastContent);
            bool Hanging(int c) => c > lastContent && Hangs(content.Flags[c], StyleAt(c));
            static bool Expands(char ch) => ch is ' ' or '\u00A0';

            // The natural width and the justification opportunities.
            float x = indent;
            float contentRight = indent;
            int opportunities = 0;
            bool hung = false;
            for (int ev = start; ev <= end; ev++)
            {
                (int itemIndex, int c) = events[ev];
                if (c < 0)
                {
                    x += content.Items[itemIndex].Kind == InlineItemKind.Open ? _startEdge[itemIndex] : _endEdge[itemIndex];
                    if (!hung)
                        contentRight = x;
                    continue;
                }
                if (Removed(c))
                    continue;
                x += content.Flags[c] == CharFlags.Tab ? TabAdvance(c, x - indent) : _advance[c];
                if (Hanging(c))
                    hung = true;
                else
                    contentRight = x;
                if (c > firstSolid && c < lastContent && Expands(content.Text[c]))
                    opportunities++;
            }
            if (hyphenate)
                contentRight += Hyphen(lastChar);

            float free = width - contentRight;
            float offset = 0;
            float expansion = 0;
            string align = container.Style.Keyword(BoxStyles.TextAlign);
            if (align == "justify" && !isLast && !forced && opportunities > 0 && free > 0)
                expansion = free / opportunities;
            else if (align is "center" or "-webkit-center")
                offset = Math.Max(0, BoxStyles.Snap(free / 2));
            else if (align is "right" or "end" or "-webkit-right")
                offset = Math.Max(0, free);

            var line = new LineBox
            {
                Left = container.ContentLeft + indent + offset,
                ContentWidth = contentRight - indent + expansion * opportunities,
                Expansion = expansion,
                StartEvent = start,
                EndEvent = end,
            };

            // Placement: the inline boxes still open from the last line continue on this one.
            _entries.Clear();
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
            _openEntries.Clear();
            foreach (int open in _open)
            {
                _entries.Add(NewEntry(open, content.Items[open], _entries.Count - 1, indent + offset));
                _openEntries.Add(_entries.Count - 1);
            }
            x = indent + offset;
            float lineStart = x;
            var texts = new List<(int Item, int Start, int End, float X, float Width, int Entry)>();
            var objects = new List<(int Entry, int Char, float X)>();
            var outOfFlow = new List<(LayoutBox Box, float X, bool AtStart)>();
            LayoutBox? blockInInline = null;
            int textItem = -1;
            int textStart = 0;
            float textX = 0;
            int textEntry = 0;

            void Flush(int upTo)
            {
                if (textItem >= 0 && upTo > textStart)
                    texts.Add((textItem, textStart, upTo, textX, x - textX, textEntry));
                textItem = -1;
            }

            for (int ev = start; ev <= end; ev++)
            {
                (int itemIndex, int c) = events[ev];
                InlineItem item = content.Items[itemIndex];
                int current = _openEntries.Count > 0 ? _openEntries[^1] : 0;
                if (item.Kind == InlineItemKind.OutOfFlow)
                {
                    outOfFlow.Add((item.Box, x, AtStart: textItem < 0 && texts.Count == 0 && objects.Count == 0));
                    continue;
                }
                if (c < 0)
                {
                    Flush(item.Start);
                    if (item.Kind == InlineItemKind.Open)
                    {
                        float marginLeft = item.Style.Margin(3, width) ?? 0;
                        x += marginLeft;
                        Entry entry = NewEntry(itemIndex, item, current, x);
                        _openEntries.Add(_entries.Count);
                        _entries.Add(entry);
                        _open.Add(itemIndex);
                        x += _startEdge[itemIndex] - marginLeft;
                    }
                    else
                    {
                        float marginRight = item.Style.Margin(1, width) ?? 0;
                        x += _endEdge[itemIndex] - marginRight;
                        Entry entry = _entries[current];
                        entry.EndX = x;
                        _entries[current] = entry;
                        x += marginRight;
                        _open.RemoveAt(_open.Count - 1);
                        _openEntries.RemoveAt(_openEntries.Count - 1);
                    }
                    continue;
                }
                if (Removed(c))
                {
                    Flush(c);
                    continue;
                }
                float advance = content.Flags[c] == CharFlags.Tab ? TabAdvance(c, x - lineStart) : _advance[c];
                if (expansion > 0 && c > firstSolid && c < lastContent && Expands(content.Text[c]))
                    advance += expansion;
                switch (item.Kind)
                {
                    case InlineItemKind.Text:
                        if (textItem != itemIndex)
                        {
                            Flush(c);
                            (textItem, textStart, textX, textEntry) = (itemIndex, c, x, current);
                        }
                        _placed[c] = advance;
                        x += advance;
                        break;
                    case InlineItemKind.Atomic:
                        Flush(c);
                        objects.Add((_entries.Count, c, x));
                        _entries.Add(AtomicEntry(itemIndex, item, current));
                        x += advance;
                        break;
                    case InlineItemKind.BlockInInline:
                        Flush(c);
                        blockInInline = item.Box;
                        x += advance;
                        break;
                    case InlineItemKind.ForcedBreak:
                        Flush(c);
                        objects.Add((current, c, x));
                        break;
                }
            }
            Flush(lastChar + 1);
            float hyphenX = x;
            if (hyphenate)
                x += Hyphen(lastChar);
            foreach (int open in _openEntries)
            {
                Entry entry = _entries[open];
                entry.EndX = x;
                _entries[open] = entry;
            }

            bool empty = !hasContent && objects.Count == 0 && blockInInline is null;
            blank = empty;
            float lineTop = container.ContentTop + y;
            if (blockInInline is not null)
            {
                SetStaticPositions(outOfFlow, lineTop, blockInInline.Height);
                blockInInline.X = container.ContentLeft + blockInInline.Margin.Left;
                blockInInline.Y = lineTop;
                line.Top = lineTop;
                line.Height = blockInInline.Height;
                line.Baseline = lineTop + blockInInline.Height;
                for (int i = 1; i < _entries.Count; i++)
                    _entries[i].Box.Fragments!.Add(new LayoutRect(container.ContentLeft, lineTop, width, blockInInline.Height));
                return line;
            }

            float lineHeight = 0;
            float baseline = empty ? 0 : AlignVertically(out lineHeight);
            line.Top = lineTop;
            line.Height = empty ? 0 : lineHeight;
            line.Baseline = lineTop + baseline;

            float left = container.ContentLeft;
            SetStaticPositions(outOfFlow, lineTop, line.Height);
            for (int i = 1; i < _entries.Count; i++)
            {
                Entry entry = _entries[i];
                if (entry.Atomic)
                    continue;
                float top = empty ? lineTop : lineTop + baseline + entry.Off - entry.Font.Ascent;
                float contentHeight = empty ? 0 : entry.Font.Ascent + entry.Font.Descent;
                BoxEdges border = entry.Style.BorderWidths();
                BoxEdges padding = entry.Style.PaddingEdges(width);
                float upper = empty ? 0 : border.Top + padding.Top;
                float lower = empty ? 0 : border.Bottom + padding.Bottom;
                entry.Box.Fragments!.Add(
                    new LayoutRect(
                        left + entry.StartX,
                        top - upper,
                        Math.Max(0, entry.EndX - entry.StartX),
                        contentHeight + upper + lower
                    )
                );
            }
            foreach ((int itemIndex, int s, int e, float tx, float tw, int entryIndex) in texts)
            {
                InlineItem item = content.Items[itemIndex];
                FontInfo font = context.FontOf(item.Style);
                Entry entry = _entries[entryIndex];
                float top = empty ? lineTop : lineTop + baseline + entry.Off - font.Ascent;
                var rect = new LayoutRect(left + tx, top, tw, empty ? 0 : font.Ascent + font.Descent);
                item.Box.Fragments!.Add(rect);
                line.Fragments.Add(new LineFragment(LineFragmentKind.Text, item.Box, s, e, rect));
            }
            foreach ((int entryIndex, int c, float ox) in objects)
            {
                InlineItem item = content.Items[content.ItemOf[c]];
                if (item.Kind == InlineItemKind.Atomic)
                {
                    Entry entry = _entries[entryIndex];
                    LayoutBox box = item.Box;
                    box.X = left + ox + box.Margin.Left;
                    box.Y = lineTop + baseline + entry.Off - entry.Above + box.Margin.Top;
                    line.Fragments.Add(
                        new LineFragment(
                            LineFragmentKind.Atomic,
                            box,
                            c,
                            c + 1,
                            new LayoutRect(box.X, box.Y, box.Width, box.Height)
                        )
                    );
                }
                else
                {
                    FontInfo font = context.FontOf(item.Style);
                    Entry parent = _entries[entryIndex];
                    float top = empty ? lineTop : lineTop + baseline + parent.Off - font.Ascent;
                    item.Box.Fragments!.Add(new LayoutRect(left + ox, top, 0, empty ? 0 : font.Ascent + font.Descent));
                }
            }
            if (hyphenate && texts.Count > 0)
            {
                (int itemIndex, _, _, _, _, int entryIndex) = texts[^1];
                FontInfo font = context.FontOf(content.Items[itemIndex].Style);
                float top = lineTop + baseline + _entries[entryIndex].Off - font.Ascent;
                line.Fragments.Add(
                    new LineFragment(
                        LineFragmentKind.Hyphen,
                        content.Items[itemIndex].Box,
                        lastChar,
                        lastChar + 1,
                        new LayoutRect(left + hyphenX, top, Hyphen(lastChar), font.Ascent + font.Descent)
                    )
                );
            }
            return line;
        }

        // An out-of-flow box that was inline-level stays where it is on the line; a block-level one goes to the start of
        // the line when it is the first thing there, else of the next line, as Chrome places them.
        private void SetStaticPositions(List<(LayoutBox Box, float X, bool AtStart)> boxes, float lineTop, float lineHeight)
        {
            foreach ((LayoutBox box, float x, bool atStart) in boxes)
            {
                bool inline = box.Style.OriginallyInline;
                box.StaticX = inline ? container.ContentLeft + x : container.ContentLeft;
                box.StaticY = inline || atStart ? lineTop : lineTop + lineHeight;
            }
        }

        private Entry NewEntry(int itemIndex, InlineItem item, int parent, float startX) =>
            new()
            {
                Item = itemIndex,
                Box = item.Box,
                Style = item.Style,
                Parent = parent,
                StartX = startX,
                EndX = startX,
                Font = context.FontOf(item.Style),
            };

        private Entry AtomicEntry(int itemIndex, InlineItem item, int parent)
        {
            LayoutBox box = item.Box;
            float marginHeight = box.Height + box.Margin.Vertical;
            float above = box.Baseline is { } b ? box.Margin.Top + b : marginHeight;
            return new Entry
            {
                Item = itemIndex,
                Box = box,
                Style = box.Style,
                Parent = parent,
                Atomic = true,
                Above = above,
                Below = marginHeight - above,
                Font = context.FontOf(box.Style),
            };
        }

        // Places every inline box and atomic inline of the line around the root's baseline (CSS 2.1 §10.8.1); returns
        // the baseline's distance from the line's top.
        private float AlignVertically(out float lineHeight)
        {
            (float rootAbove, float rootBelow) = Leading(_rootFont);
            Entry root = _entries[0];
            root.Above = rootAbove;
            root.Below = rootBelow;
            _entries[0] = root;
            bool grouped = false;
            for (int i = 1; i < _entries.Count; i++)
            {
                Entry entry = _entries[i];
                if (!entry.Atomic)
                    (entry.Above, entry.Below) = Leading(entry.Font);
                Entry parent = _entries[entry.Parent];
                CssValue align = entry.Style.Get(BoxStyles.VerticalAlign);
                if (align is CssKeyword { Name: "top" or "bottom" })
                {
                    grouped = true;
                    entry.Group = i;
                    entry.Off = 0;
                }
                else
                {
                    entry.Group = parent.Group;
                    entry.Off = parent.Off + Shift(align, parent, entry);
                }
                _entries[i] = entry;
            }
            float maxAbove = rootAbove;
            float maxBelow = rootBelow;
            foreach (Entry entry in _entries)
            {
                if (entry.Group != -1 || entry.Item < 0)
                    continue;
                maxAbove = Math.Max(maxAbove, entry.Above - entry.Off);
                maxBelow = Math.Max(maxBelow, entry.Below + entry.Off);
            }
            lineHeight = maxAbove + maxBelow;
            if (!grouped)
                return maxAbove;

            // By the entry that heads the group; a line can hold as many groups as entries.
            var extents = new (float Above, float Below)[_entries.Count];
            foreach (Entry entry in _entries)
            {
                if (entry.Group < 1)
                    continue;
                ref (float Above, float Below) extent = ref extents[entry.Group];
                extent.Above = Math.Max(extent.Above, entry.Above - entry.Off);
                extent.Below = Math.Max(extent.Below, entry.Below + entry.Off);
            }
            for (int g = 1; g < _entries.Count; g++)
            {
                if (_entries[g].Group != g)
                    continue;
                (float above, float below) = extents[g];
                if (above + below > lineHeight)
                {
                    if (IsTop(g))
                        maxBelow += above + below - lineHeight;
                    else
                        maxAbove += above + below - lineHeight;
                    lineHeight = above + below;
                }
            }
            for (int i = 1; i < _entries.Count; i++)
            {
                Entry entry = _entries[i];
                if (entry.Group < 1)
                    continue;
                (float above, float below) = extents[entry.Group];
                entry.Off += IsTop(entry.Group) ? above - maxAbove : lineHeight - below - maxAbove;
                _entries[i] = entry;
            }
            return maxAbove;
        }

        private bool IsTop(int g) => _entries[g].Style.Get(BoxStyles.VerticalAlign) is CssKeyword { Name: "top" };

        // Half the leading, floored to whole pixels as Chrome does, above the ascent; the rest below the descent.
        private static (float Above, float Below) Leading(FontInfo font)
        {
            float leading = font.LineHeight - (font.Ascent + font.Descent);
            float above = font.Ascent + MathF.Floor(leading / 2);
            return (above, font.LineHeight - above);
        }

        // How far below its parent's baseline vertical-align puts a box's baseline.
        private static float Shift(CssValue align, Entry parent, Entry entry)
        {
            float lineHeight = entry.Atomic ? entry.Above + entry.Below : entry.Font.LineHeight;
            return align switch
            {
                CssKeyword { Name: "sub" } => BoxStyles.Snap(parent.Font.Size / 5 + 1),
                CssKeyword { Name: "super" } => -BoxStyles.Snap(parent.Font.Size / 3 + 1),
                CssKeyword { Name: "text-top" } => -parent.Font.Ascent + entry.Above,
                CssKeyword { Name: "text-bottom" } => parent.Font.Descent - entry.Below,
                CssKeyword { Name: "middle" } => BoxStyles.Snap(
                    -parent.Font.Metrics.XHeight / 2 + (entry.Above - entry.Below) / 2
                ),
                CssNumeric numeric => -BoxStyles.Snap(numeric.Resolve(entry.Style.Lengths, lineHeight)),
                _ => 0,
            };
        }

        // text-overflow: ellipsis, or the last line a line clamp shows: the first character that does not fit before
        // an ellipsis, and where the ellipsis starts.
        private void SetEllipsis(LineBox line, bool force)
        {
            float ellipsis = context.AdvanceOf(_rootFont, "\u2026");
            float limit = container.ContentLeft + width - ellipsis;
            foreach (LineFragment fragment in line.Fragments)
            {
                if (fragment.Kind != LineFragmentKind.Text)
                    continue;
                float x = fragment.Rect.X;
                for (int c = fragment.Start; c < fragment.End; c++)
                {
                    float next =
                        x + _advance[c] + (line.Expansion > 0 && content.Text[c] is ' ' or '\u00A0' ? line.Expansion : 0);
                    if (next > limit + Epsilon)
                    {
                        line.EllipsisAt = c;
                        line.EllipsisX = x;
                        return;
                    }
                    x = next;
                }
            }
            if (force && line.Fragments.Count > 0)
            {
                LineFragment last = line.Fragments[^1];
                line.EllipsisAt = last.End;
                line.EllipsisX = last.Rect.Right;
            }
        }
    }
}
