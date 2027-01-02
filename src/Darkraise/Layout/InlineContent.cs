using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Darkraise.Css;
using Darkraise.Layout.Text;
using Darkraise.Text.Html.Core;

namespace Darkraise.Layout;

internal enum InlineItemKind : byte
{
    Text,
    Open,
    Close,
    Atomic,
    ForcedBreak,
    BlockInInline,

    // An absolutely positioned box among the inline content: no character, only its static position.
    OutOfFlow,

    // A float among the inline content: no character, and the lines beside it make room for it.
    Float,
}

/// <summary>
/// One item of an inline formatting context: a text box's processed characters, the start or end of an inline box,
/// an atomic inline or a block inside an inline (each one U+FFFC), a forced break (a newline), or an out-of-flow box's
/// place (no character).
/// </summary>
internal readonly record struct InlineItem(InlineItemKind Kind, LayoutBox Box, ComputedStyle Style, int Start, int End);

[Flags]
internal enum CharFlags : byte
{
    None = 0,
    CollapsibleSpace = 1,
    PreservedSpace = 2,
    Tab = 4,
    SoftHyphen = 8,
    Object = 16,
    ForcedBreak = 32,

    // No line ends before it: it belongs to the character before it, or is drawn in one glyph with it.
    Joined = 64,

    // U+3000, which hangs at the end of a line whatever white-space says, but for break-spaces.
    IdeographicSpace = 128,
}

/// <summary>
/// The flattened contents of a block container's lines (CSS Text 3 §4.1.1, phase I): the text after white-space
/// processing and text-transform, each character's advance with letter and word spacing, and where lines may break
/// once the CSS line-breaking properties apply. Independent of the container's width.
/// </summary>
internal sealed class InlineContent
{
    private readonly Dictionary<int, ComputedStyle>? _behind;

    private InlineContent(
        string text,
        List<InlineItem> items,
        float[] advance,
        CharFlags[] flags,
        LineBreakKind[] breaks,
        int[] itemOf,
        int[] source,
        Dictionary<int, ComputedStyle>? behind
    )
    {
        _behind = behind;
        Text = text;
        Source = source;
        Items = items;
        Advance = RawAdvance = advance;
        Flags = flags;
        Breaks = breaks;
        ItemOf = itemOf;
        var events = new List<(int Item, int Char)>(text.Length + items.Count);
        for (int i = 0; i < items.Count; i++)
        {
            InlineItem item = items[i];
            if (item.Kind is InlineItemKind.Open or InlineItemKind.Close or InlineItemKind.OutOfFlow or InlineItemKind.Float)
                events.Add((i, -1));
            else
                for (int c = item.Start; c < item.End; c++)
                    events.Add((i, c));
        }
        Events = [.. events];
    }

    internal string Text { get; }

    internal List<InlineItem> Items { get; }

    // In CSS pixels; a tab's and an atomic inline's are set while lines are laid out. What annotations add to their bases is in
    // them, and not in the raw ones.
    internal float[] Advance { get; }

    internal float[] RawAdvance { get; private set; }

    // The annotations with their bases, each behind those in its base; null without one.
    internal List<RubyPair>? Pairs { get; private set; }

    // For each pair the one whose base it is in; -1 for none.
    internal int[] PairAround { get; private set; } = [];

    private void Annotate(List<RubyPair> pairs, LayoutContext context)
    {
        Pairs = pairs;
        PairAround = new int[pairs.Count];
        for (int i = pairs.Count - 1; i >= 0; i--)
        {
            int around = i + 1 < pairs.Count ? i + 1 : -1;
            while (around >= 0 && pairs[around].Start > pairs[i].Start)
                around = PairAround[around];
            PairAround[i] = around;
        }
        RawAdvance = (float[])Advance.Clone();
        int[] pairOf = new int[Text.Length];
        Array.Fill(pairOf, -1);
        for (int i = pairs.Count - 1; i >= 0; i--)
            pairOf.AsSpan(pairs[i].Start..pairs[i].End).Fill(i);
        float[] lead = new float[Text.Length];
        var rooms = new CharacterRooms[Text.Length];
        foreach (RubyPair pair in pairs)
        {
            context.Step(pair.End - pair.Start);
            pair.Measure(this, pairOf, context);
            pair.Spread(this, pair.Start, pair.End, pair.AnnotationWidth, (true, true), Advance, lead, rooms);
            if (pair.IsWhole)
                for (int c = pair.Start; c < pair.End - 1; c++)
                    if (Breaks[c] == LineBreakKind.Allowed)
                        Breaks[c] = LineBreakKind.None;
        }
        for (int c = 0; c < lead.Length; c++)
            Advance[c] += lead[c];
    }

    internal CharFlags[] Flags { get; }

    internal LineBreakKind[] Breaks { get; }

    internal int[] ItemOf { get; }

    // Each character's index in its text box's text (its DOM text node's data); -1 for an atomic inline, a block or a br.
    internal int[] Source { get; }

    // Each character's embedding level (UAX #9); null where the text runs from left to right throughout.
    internal byte[]? Levels { get; set; }

    // Whether each character stands upright on a vertical line; null where none does. There are levels then too.
    internal bool[]? Upright { get; private init; }

    internal bool IsUpright(int c) => Upright is not null && Upright[c];

    // With levels: what the runs are measured and painted with.
    internal JoiningText? Joining { get; set; }

    // With levels, by item: those of the floats, the out-of-flow boxes, the starts of the inline boxes, and the ends of those that
    // InlineLevels gives control characters.
    internal byte[] ItemLevels { get; private init; } = [];

    // With levels: whether the paragraphs run from right to left, and where each one ends and its level if each has its own.
    private bool IsRightToLeft { get; init; }

    private List<(int End, byte Level)>? OwnLevels { get; init; }

    internal bool HasFloats { get; private init; }

    // The items in order, a text item once per character: what line breaking walks.
    internal (int Item, int Char)[] Events { get; }

    // Whether the lines of the paragraph that a character is in, or an event without one stands in front of, begin at the right.
    internal bool IsRightToLeftAt(int ev)
    {
        if (OwnLevels is not { Count: > 0 } own)
            return IsRightToLeft;
        (int item, int c) = Events[ev];
        if (c < 0)
            c = Items[item].Start;
        (int low, int high) = (0, own.Count - 1);
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (own[middle].End > c)
                high = middle;
            else
                low = middle + 1;
        }
        return (own[low].Level & 1) != 0;
    }

    // Whether what a line may show of the text is at more than one level.
    internal bool HasLevelsApart(byte[] levels)
    {
        int first = -1;
        for (int c = 0; c < levels.Length; c++)
        {
            if (first >= 0 && levels[c] == levels[first] || IsGone(c))
                continue;
            if (first >= 0)
                return true;
            first = c;
        }
        return false;
    }

    // A collapsible space that takes no room on any line: at the content's end, or in front of a forced break or a block.
    internal bool IsGone(int c)
    {
        if (Flags[c] != CharFlags.CollapsibleSpace)
            return false;
        if (c + 1 == Flags.Length)
            return true;
        InlineItem next = Items[ItemOf[c + 1]];
        return next.Kind == InlineItemKind.BlockInInline || Flags[c + 1] == CharFlags.ForcedBreak && next.Style.CollapsesSpaces();
    }

    // Whether nothing but a space that is gone follows a character.
    internal bool IsLast(int c) => c + 1 == Flags.Length || c + 2 == Flags.Length && IsGone(c + 1);

    // The style that says whether a word may break behind a text's last character: that of the box around one that does not
    // wrap.
    internal ComputedStyle StyleBehind(int c) =>
        _behind is not null && _behind.TryGetValue(c, out ComputedStyle? style) ? style : Items[ItemOf[c]].Style;

    // Whether a line may end behind the end of an inline box because a space follows: Chrome asks there whatever the box ends
    // with, unless another box opens in between.
    internal bool ClosesBeforeSpace(int index)
    {
        InlineItem close = Items[index];
        return close.Start > 0
            && close.Start < Flags.Length
            && (
                Flags[close.Start] == CharFlags.CollapsibleSpace
                || Flags[close.Start] is CharFlags.PreservedSpace or CharFlags.Tab
                    && !InlineLayout.Wraps(Items[ItemOf[close.Start]].Style)
            )
            && Items[index + 1].Kind != InlineItemKind.Open
            && !IsGone(close.Start)
            && InlineLayout.Wraps(close.Style);
    }

    // The last event of a line that breaks behind an event: the boxes that end there and those without content stay on it. A
    // line too long for its room (spills) keeps the start of the box that goes on, and a forced break.
    internal int LineEnd(int ev, bool spills)
    {
        int end = ev;
        int depth = 0;
        for (int i = ev + 1; i < Events.Length; i++)
        {
            (int index, int c) = Events[i];
            InlineItemKind kind = Items[index].Kind;
            if (c >= 0 && spills && Flags[c] == CharFlags.ForcedBreak)
                return OverCloses(i);
            if (c >= 0 ? !IsGone(c) && !IsLoneSpace(c) : kind == InlineItemKind.OutOfFlow)
                break;
            if (kind == InlineItemKind.Open)
            {
                depth++;
                continue;
            }
            if (kind == InlineItemKind.Close)
                depth = Math.Max(0, depth - 1);
            if (depth == 0 || spills)
                end = i;
        }
        return end;
    }

    // The last of the box ends right behind an event, or the event.
    internal int OverCloses(int ev)
    {
        while (ev + 1 < Events.Length && Items[Events[ev + 1].Item].Kind == InlineItemKind.Close)
            ev++;
        return ev;
    }

    // The last of the box ends right behind an event that ends its line whatever follows; in front of a block inside an inline,
    // the inline boxes that start there are on the line too, but behind a br an out-of-flow box is on the next.
    internal int ForcedEnd(int ev)
    {
        int c = Events[ev].Char;
        ev = OverCloses(ev);
        if (c + 1 < Flags.Length && IsBlock(c + 1))
            while (Events[ev + 1] is (var item, < 0) && (Text[c] != '\n' || Items[item].Kind != InlineItemKind.OutOfFlow))
                ev++;
        return ev;
    }

    internal bool IsBlock(int c) => Items[ItemOf[c]].Kind == InlineItemKind.BlockInInline;

    // A collapsible space that is all its text has.
    private bool IsLoneSpace(int c)
    {
        InlineItem item = Items[ItemOf[c]];
        return Flags[c] == CharFlags.CollapsibleSpace && item.End - item.Start == 1 && InlineLayout.Wraps(item.Style);
    }

    internal static InlineContent Build(LayoutBox container, LayoutContext context)
    {
        var builder = new Builder(container, context);
        builder.Walk(container, container.Style, container.Element);
        return builder.Finish();
    }

    private sealed class Builder(LayoutBox container, LayoutContext context)
    {
        // The characters a measurer is given at once.
        private const int MaxRun = 32 * 1024;

        // How many runs of one level a piece of a text may be measured in; one with more is measured as a whole, in which only the
        // brackets of a font that mirrors them to another width and the letters that join are not as they are drawn.
        private const int MostRuns = 64;
        private const int CharactersPerRun = 16;

        private readonly StringBuilder _text = new();
        private readonly List<InlineItem> _items = [];
        private readonly List<CharFlags> _flags = [];
        private readonly List<float> _advance = [];
        private readonly List<int> _source = [];

        // The text items that hold characters, with the element whose language each one has.
        private readonly List<(int Item, HtmlElement? Element)> _texts = [];
        private int _at = -1;
        private bool _afterCollapsibleSpace = true;
        private bool _hasFloats;
        private bool _hasRightToLeftBox;

        // Whether the text gets levels.
        private bool _isOrdered;

        private bool[]? _upright;

        // With levels, what of the text takes no letter spacing, once that is asked for.
        private bool[]? _kept;
        private bool _hasKept;

        // The last item that is not the end of a box.
        private int _lastItem = -1;

        // Whether the last collapsible space stands in a text that does not wrap.
        private bool _isSpaceUnwrapped;

        // The characters of texts that do not wrap behind which a line may end all the same.
        private HashSet<int>? _breakable;
        private Dictionary<int, ComputedStyle>? _behind;
        private List<RubyPair>? _pairs;

        // Where a base with an annotation starts or ends, over which no text is shaped.
        private HashSet<int>? _baseEdges;

        // Element is the nearest one around the box, whose language its generated text has.
        internal void Walk(LayoutBox box, ComputedStyle parentStyle, HtmlElement? element)
        {
            bool isRuby = box.Children.Exists(child => child.IsAnnotation);
            (int firstItem, int start) = (_items.Count, _text.Length);
            foreach (LayoutBox child in box.Children)
            {
                if (child.IsAnnotation)
                {
                    EndBase(start);
                    // A base that shows nothing at its end has a place there for the annotation all the same.
                    if (!HasPlace(start))
                        AddText(new LayoutBox(BoxKind.Text, box.Style, null) { Text = "\u200B" }, element);
                    (_pairs ??= []).Add(new RubyPair(child, box.Style, firstItem, _items.Count, start, _text.Length));
                    _baseEdges ??= [];
                    _baseEdges.Add(start);
                    _baseEdges.Add(_text.Length);
                    (firstItem, start) = (_items.Count, _text.Length);
                    _afterCollapsibleSpace = true;
                    continue;
                }
                if (child.IsOutOfFlow)
                {
                    AddMark(InlineItemKind.OutOfFlow, child);
                    continue;
                }
                if (child.IsFloat)
                {
                    _hasFloats = true;
                    AddMark(InlineItemKind.Float, child);
                    continue;
                }
                switch (child.Kind)
                {
                    case BoxKind.Text:
                        AddText(child, (child.Node is { } text ? FlatTree.Parent(text) : null) ?? child.Origin ?? element);
                        break;
                    case BoxKind.LineBreak:
                        AddObject(InlineItemKind.ForcedBreak, child, child.Style, '\n', CharFlags.ForcedBreak);
                        break;
                    case BoxKind.Inline:
                        _hasRightToLeftBox |= child.Flow.IsRightToLeft;
                        AddMark(InlineItemKind.Open, child);
                        Walk(child, child.Style, child.Element ?? element);
                        AddClose(child, parentStyle);
                        break;
                    case BoxKind.Atomic:
                        AddObject(InlineItemKind.Atomic, child, parentStyle, '\uFFFC', CharFlags.Object);
                        break;
                    case BoxKind.Block:
                        AddObject(InlineItemKind.BlockInInline, child, parentStyle, '\uFFFC', CharFlags.Object);
                        break;
                }
            }
            if (isRuby && _text.Length == start)
                _afterCollapsibleSpace = false;
        }

        // White space between a base and its annotation goes away (CSS Ruby 1 §3.2).
        private void EndBase(int start)
        {
            if (_flags.Count <= start || _flags[^1] != CharFlags.CollapsibleSpace)
                return;
            int end = _text.Length;
            RemoveLast();
            for (int i = _items.Count - 1; i >= 0 && _items[i].End == end; i--)
                _items[i] = _items[i] with { Start = Math.Min(_items[i].Start, end - 1), End = end - 1 };
        }

        // Whether a line can end a base with something it shows: a block has a line of its own.
        private bool HasPlace(int start)
        {
            int item = _items.Count - 1;
            for (int c = _flags.Count - 1; c >= start; c--)
            {
                context.Step(1);
                while (_items[item].Start > c || _items[item].End <= c)
                    item--;
                if (_items[item].Kind == InlineItemKind.BlockInInline)
                    return false;
                if (
                    _flags[c] == CharFlags.IdeographicSpace
                    || _flags[c] != CharFlags.ForcedBreak && !InlineLayout.Hangs(_flags[c], _items[item].Style)
                )
                    return true;
            }
            return false;
        }

        // An item without a character.
        private void AddMark(InlineItemKind kind, LayoutBox box)
        {
            _lastItem = _items.Count;
            _items.Add(new(kind, box, box.Style, _text.Length, _text.Length));
        }

        // Behind the last word of a box that does not wrap, the box around it says whether a line may end; behind its last
        // space, the space does.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void AddClose(LayoutBox box, ComputedStyle parentStyle)
        {
            InlineItem last = _items[_lastItem];
            if (
                last.End > last.Start
                && !IsSpaceOrBreak(_flags[^1])
                && !InlineLayout.Wraps(last.Style)
                && InlineLayout.Wraps(parentStyle)
            )
            {
                (_breakable ??= []).Add(_text.Length - 1);
                (_behind ??= []).TryAdd(_text.Length - 1, parentStyle);
            }
            _items.Add(new(InlineItemKind.Close, box, box.Style, _text.Length, _text.Length));
        }

        private void AddObject(InlineItemKind kind, LayoutBox box, ComputedStyle style, char c, CharFlags flags)
        {
            _lastItem = _items.Count;
            _items.Add(new(kind, box, style, _text.Length, _text.Length + 1));
            _text.Append(c);
            _flags.Add(flags);
            _advance.Add(0);
            _source.Add(-1);
            // White space after a marker inside its list item is that at the start of a line.
            _afterCollapsibleSpace = kind != InlineItemKind.Atomic || box.IsMarker;
        }

        private void AddText(LayoutBox box, HtmlElement? element)
        {
            ComputedStyle style = box.Style;
            bool collapse = style.CollapsesSpaces();
            bool keepNewlines = style.KeepsNewlines();
            context.Step(box.Text.Length);
            string source = context.Transform(box.Text, style, element, Before, out int[]? origins);
            int start = _text.Length;
            bool skipSpaces = false;
            for (int index = 0; index < source.Length; index++)
            {
                _at = box.NodeStart + (origins?[index] ?? index);
                char raw = source[index];
                // A CRLF pair is one line break: the parser keeps both characters, which HTML reads as a single LF.
                if (raw == '\r' && index + 1 < source.Length && source[index + 1] == '\n')
                    continue;
                char c = raw == '\r' ? '\n' : raw;
                if (c == '\n' && keepNewlines)
                {
                    if (collapse)
                        while (_text.Length > start && _flags[^1] == CharFlags.CollapsibleSpace)
                            RemoveLast();
                    Append('\n', CharFlags.ForcedBreak);
                    _afterCollapsibleSpace = collapse;
                    skipSpaces = collapse;
                    continue;
                }
                if (c is ' ' or '\t' or '\n' or '\f')
                {
                    if (!collapse)
                    {
                        Append(c == '\t' ? '\t' : ' ', c == '\t' ? CharFlags.Tab : CharFlags.PreservedSpace);
                        _afterCollapsibleSpace = false;
                        continue;
                    }
                    if (skipSpaces)
                        continue;
                    if (_afterCollapsibleSpace)
                    {
                        // The space that stays breaks as the one that goes away would.
                        if (
                            _isSpaceUnwrapped
                            && style.WrapsText()
                            && _flags.Count > 0
                            && _flags[^1] == CharFlags.CollapsibleSpace
                        )
                            (_breakable ??= []).Add(_flags.Count - 1);
                        continue;
                    }
                    Append(' ', CharFlags.CollapsibleSpace);
                    _afterCollapsibleSpace = true;
                    _isSpaceUnwrapped = !style.WrapsText();
                    continue;
                }
                CharFlags flags =
                    c == '\u00AD' ? CharFlags.SoftHyphen
                    : c == '\u3000' && style.Keyword(BoxStyles.WhiteSpaceCollapse) != "break-spaces" ? CharFlags.IdeographicSpace
                    : CharFlags.None;
                Append(c, flags);
                _afterCollapsibleSpace = false;
                skipSpaces = false;
            }
            _at = -1;
            _lastItem = _items.Count;
            _items.Add(new(InlineItemKind.Text, box, style, start, _text.Length));
            if (_text.Length > start)
                _texts.Add((_lastItem, element));
        }

        private void Append(char c, CharFlags flags)
        {
            _text.Append(c);
            _flags.Add(flags);
            _advance.Add(0);
            _source.Add(_at);
        }

        private void RemoveLast()
        {
            _text.Length--;
            _flags.RemoveAt(_flags.Count - 1);
            _advance.RemoveAt(_advance.Count - 1);
            _source.RemoveAt(_source.Count - 1);
        }

        // The character in front of the next text. A wbr, one zero-width space, does not end the word it stands in.
        private char Before =>
            _text.Length == 0 ? '\0'
            : _text.Length > 1 && _text[^1] == '\u200B' ? _text[^2]
            : _text[^1];

        // Behind the walk, since what is around a text can change how it is set.
        private void MeasureTexts(string text, byte[]? levels, JoiningText? joining)
        {
            foreach ((int index, HtmlElement? element) in _texts)
            {
                InlineItem item = _items[index];
                FontInfo font = context.FontOf(item.Style);
                for (int from = item.Start; from < item.End; )
                {
                    int to = PieceEnd(text, from, item.End);
                    if (levels is null || RunsIn(levels, from, to) > Math.Max(MostRuns, (to - from) / CharactersPerRun))
                    {
                        // Each orientation once, with spaces for the characters of the other.
                        Measure(text, item.Style, element, font, from, to, null, null, isPart: _upright is not null);
                        if (_upright is not null)
                            Measure(text, item.Style, element, font, from, to, TextRunContext.Upright, null, isPart: true);
                    }
                    else
                        for (int start = from; start < to; )
                        {
                            int end = RunEnd(levels, start, to);
                            TextRunContext? around =
                                _upright?[start] == true
                                    ? TextRunContext.Upright
                                    : joining!.ContextOf(start, end - start, (levels[start] & 1) != 0);
                            Measure(text, item.Style, element, font, start, end, around, joining);
                            start = end;
                        }
                    from = to;
                }
                KernWithTextBefore(text, index, font, levels, joining);
            }
            return;

            int RunsIn(byte[] levels, int start, int end)
            {
                int runs = 0;
                for (; start < end; start = RunEnd(levels, start, end))
                    runs++;
                return runs;
            }
        }

        // The end of the characters of one level and one orientation from a place on. A tab or a line end is a run of its own, since letters would join
        // across it.
        private int RunEnd(byte[] levels, int start, int end)
        {
            int at = start + 1;
            if (!IsControl(start))
                while (
                    at < end
                    && levels[at] == levels[start]
                    && !IsControl(at)
                    && (_upright is null || _upright[at] == _upright[start])
                )
                    at++;
            return at;

            bool IsControl(int c) => _flags[c] is CharFlags.Tab or CharFlags.ForcedBreak;
        }

        // The end of the text measured at once: all of it, or in a longer one the last space of a piece, so that the clock is
        // read between two pieces.
        private static int PieceEnd(string text, int from, int end)
        {
            if (end - from <= MaxRun)
                return end;
            for (int i = from + MaxRun; i > from + MaxRun / 2; i--)
                if (text[i - 1] == ' ')
                    return i;
            return char.IsHighSurrogate(text[from + MaxRun - 1]) ? from + MaxRun - 1 : from + MaxRun;
        }

        private void Measure(
            string text,
            ComputedStyle style,
            HtmlElement? element,
            FontInfo font,
            int start,
            int end,
            TextRunContext? around,
            JoiningText? joining,
            bool isPart = false
        )
        {
            context.Step(end - start);
            string run = text[start..end];
            bool isUpright = around is { IsUpright: true };
            if (isPart)
                run = string.Create(
                    run.Length,
                    (run, _upright, start, isUpright),
                    static (span, of) =>
                    {
                        for (int i = 0; i < span.Length; i++)
                            span[i] = of._upright![of.start + i] == of.isUpright ? of.run[i] : ' ';
                    }
                );
            float[] carets = new float[run.Length + 1];
            if (SmallCaps.Has(style, out bool all))
                SmallCaps.Measure(
                    run,
                    all,
                    font.Handle,
                    context.SmallFontOf(style),
                    element,
                    carets,
                    context,
                    around,
                    joining,
                    start
                );
            else if (around is null)
                context.Measurer.MeasureRun(font.Handle, run, carets, out _);
            else
                context.Measurer.MeasureRun(font.Handle, run, around, carets, out _);
            TextSpacing spacing = TextSpacing.Of(style);
            // Digits and signs go with the letters around them, which may stand in another run.
            bool[]? kept = _isOrdered ? KeptIn(text, spacing) : spacing.KeptTogether(run);
            int keptAt = _isOrdered ? start : 0;
            int character = 0;
            int next = 0;
            for (int i = 0; i < run.Length; i++)
            {
                if (isPart && _upright![start + i] != isUpright)
                {
                    character = i;
                    next = i + 1;
                    continue;
                }
                if (i == next)
                {
                    if (i > 0 && _flags[start + i] == CharFlags.None && Characters.SharesGlyph(run, carets, character, i))
                        _flags[start + i] = CharFlags.Joined;
                    character = i;
                    next = i + Characters.LengthAt(run, i);
                }
                char c = run[i];
                CharFlags flags = _flags[start + i];
                _advance[start + i] =
                    (flags & (CharFlags.ForcedBreak | CharFlags.SoftHyphen)) != 0 || c == '\u200B'
                        ? 0
                        : carets[i + 1]
                            - carets[i]
                            + spacing.After(c, takesLetter: i + 1 == next && kept?[keptAt + i] is not true);
            }
        }

        // Chrome shapes the text of several boxes together where nothing stands between them, so the last character of one is
        // kerned with the first of the next. Only a page's own font (a negative handle) is known to kern.
        private void KernWithTextBefore(string text, int index, FontInfo font, byte[]? levels, JoiningText? joining)
        {
            ComputedStyle style = _items[index].Style;
            int start = _items[index].Start;
            if (font.Handle.Value >= 0 || start == 0 || _baseEdges?.Contains(start) == true || SmallCaps.Has(style, out _))
                return;
            if (_flags[start - 1] is not (CharFlags.None or CharFlags.CollapsibleSpace))
                return;
            if (levels is not null && levels[start - 1] != levels[start])
                return;
            bool isUpright = _upright is not null && _upright[start];
            if (_upright is not null && _upright[start - 1] != isUpright)
                return;
            for (int i = index - 1; i >= 0; i--)
            {
                InlineItem item = _items[i];
                if (item.Kind == InlineItemKind.Text && item.End > item.Start)
                {
                    if (
                        context.FontOf(item.Style).Handle != font.Handle
                        || SmallCaps.Has(item.Style, out _)
                        || TextSpacing.Of(item.Style) != TextSpacing.Of(style)
                    )
                        return;
                    break;
                }
                if (item.Kind != InlineItemKind.Text && !IsOpenToShaping(item))
                    return;
            }
            ReadOnlySpan<char> pair = text.AsSpan(start - 1, 2);
            if (char.IsSurrogate(pair[0]) || char.IsSurrogate(pair[1]))
                return;
            Span<float> carets = stackalloc float[3];
            MeasureInPlace(start - 1, 2, carets);
            if (Characters.SharesGlyph(pair, carets, 0, 1))
                return;
            float together = carets[2];
            MeasureInPlace(start - 1, 1, carets);
            float apart = carets[1];
            MeasureInPlace(start, 1, carets);
            _advance[start - 1] += together - apart - carets[1];

            void MeasureInPlace(int from, int length, Span<float> carets)
            {
                TextRunContext? around =
                    isUpright ? TextRunContext.Upright
                    : levels is null ? null
                    : joining!.ContextOf(from, length, (levels[from] & 1) != 0);
                ReadOnlySpan<char> run = text.AsSpan(from, length);
                if (around is null)
                    context.Measurer.MeasureRun(font.Handle, run, carets, out _);
                else
                    context.Measurer.MeasureRun(font.Handle, run, around, carets, out _);
            }
        }

        // Whether the text on both sides of an inline box's start or end is shaped as one.
        private static bool IsOpenToShaping(InlineItem item)
        {
            if (item.Kind is not (InlineItemKind.Open or InlineItemKind.Close))
                return false;
            ComputedStyle style = item.Style;
            bool isLeft = item.Kind == InlineItemKind.Open != item.Box.Flow.IsRightToLeft;
            (BoxEdges border, BoxEdges padding) = (style.BorderWidths(), style.PaddingEdges(null));
            return (style.Margin(isLeft ? 3 : 1, null) ?? 0) == 0
                && (isLeft ? border.Left : border.Right) == 0
                && (isLeft ? padding.Left : padding.Right) == 0
                && style.Keyword(BoxStyles.VerticalAlign) == "baseline"
                && style.Keyword(BoxStyles.UnicodeBidi) == "normal"
                && item.Box.Element?.GetAttributeValue("lang") is null or "";
        }

        private bool[]? KeptIn(string text, TextSpacing spacing)
        {
            if (spacing.Letter == 0)
                return null;
            if (!_hasKept)
                (_kept, _hasKept) = (Characters.KeptTogether(text), true);
            return _kept;
        }

        internal InlineContent Finish()
        {
            string text = _text.ToString();
            if (Characters.MayJoin(text))
                JoinCharacters(text);
            _isOrdered = InlineLevels.AreNeeded(container, _hasRightToLeftBox, text);
            if (container.Flow.IsVertical)
                _upright = InlineOrientations.Resolve(text, _items, _flags, context);
            List<(int End, byte Level)>? own = null;
            byte[] itemLevels = [];
            byte[]? levels = null;
            if (_isOrdered)
                levels = InlineLevels.Resolve(container, text, _items, _flags, context, out itemLevels, out own);
            else if (_upright is not null)
                (levels, itemLevels, _isOrdered) = (new byte[text.Length], new byte[_items.Count], true);
            JoiningText? joining = levels is null ? null : new JoiningText(text, _items);
            MeasureTexts(text, levels, joining);
            context.Step(text.Length);
            var breaks = new LineBreakKind[text.Length];
            context.Breaker.FindBreaks(text, breaks);
            var itemOf = new int[text.Length];
            for (int i = 0; i < _items.Count; i++)
            for (int c = _items[i].Start; c < _items[i].End; c++)
                itemOf[c] = i;
            ApplyCss(text, breaks, itemOf);
            KeepIsolates(breaks);
            var content = new InlineContent(text, _items, [.. _advance], [.. _flags], breaks, itemOf, [.. _source], _behind)
            {
                HasFloats = _hasFloats,
                Levels = levels,
                Upright = _upright,
                Joining = joining,
                ItemLevels = itemLevels,
                IsRightToLeft = container.Flow.IsRightToLeft,
                OwnLevels = own,
            };
            if (_pairs is not null)
                content.Annotate(_pairs, context);
            return content;
        }

        // Over the whole text, since a letter's marks may stand in another box. Marks on a space or an object do not hold on
        // to it: a line may end after either.
        private void JoinCharacters(string text)
        {
            for (int i = 0; i < text.Length; )
            {
                int end = i + Characters.LengthAt(text, i);
                for (int unit = i + 1; unit < end; unit++)
                    if (_flags[unit] == CharFlags.None && _flags[unit - 1] is CharFlags.None or CharFlags.Joined)
                        _flags[unit] = CharFlags.Joined;
                i = end;
            }
        }

        // CSS Text 3 §5: white-space, word-break, hyphens and blocks inside inlines adjust the breaker's opportunities.
        private void ApplyCss(string text, LineBreakKind[] breaks, int[] itemOf)
        {
            for (int i = 0; i < text.Length; i++)
            {
                InlineItem item = _items[itemOf[i]];
                if (item.Kind == InlineItemKind.BlockInInline)
                {
                    if (i > 0)
                        breaks[i - 1] = LineBreakKind.Mandatory;
                    breaks[i] = LineBreakKind.Mandatory;
                    continue;
                }
                if (_flags[i] == CharFlags.ForcedBreak)
                {
                    breaks[i] = LineBreakKind.Mandatory;
                    continue;
                }
                // U+2028 and its like let a line end and do not end it (Chrome).
                if (breaks[i] == LineBreakKind.Mandatory)
                    breaks[i] = LineBreakKind.Allowed;
                ComputedStyle style = item.Style;
                if (
                    !InlineLayout.Wraps(style) && _breakable?.Contains(i) != true
                    || i + 1 < text.Length
                        && (_flags[i + 1] == CharFlags.Joined || _flags[i] == CharFlags.SoftHyphen && _flags[i + 1] == _flags[i])
                )
                {
                    breaks[i] = LineBreakKind.None;
                    continue;
                }
                // Chrome breaks behind an atomic inline whatever follows, a space too.
                if (item.Kind == InlineItemKind.Atomic || IsSpaceBeforeUnwrappedSpace(i, itemOf))
                    breaks[i] = LineBreakKind.Allowed;
                bool nextIsBreak = i + 1 < text.Length && _flags[i + 1] == CharFlags.ForcedBreak;
                if (
                    _flags[i] == CharFlags.PreservedSpace
                    && !nextIsBreak
                    && style.Keyword(BoxStyles.WhiteSpaceCollapse) == "break-spaces"
                )
                    breaks[i] = LineBreakKind.Allowed;
                if (_flags[i] == CharFlags.SoftHyphen && style.Keyword(BoxStyles.Hyphens) == "none")
                    breaks[i] = LineBreakKind.None;
                if (i + 1 >= text.Length || IsSpaceOrBreak(_flags[i]) || IsSpaceOrBreak(_flags[i + 1]))
                    continue;
                switch (style.Keyword(BoxStyles.WordBreak))
                {
                    case "break-all" when _flags[i] != CharFlags.Object && _flags[i + 1] != CharFlags.Object:
                        breaks[i] = LineBreakKind.Allowed;
                        break;
                    case "keep-all"
                        when breaks[i] == LineBreakKind.Allowed
                            && IsLetter(i > 0 && IsMark(text[i]) ? text[i - 1] : text[i])
                            && IsLetter(text[i + 1]):
                        breaks[i] = LineBreakKind.None;
                        break;
                }
            }
        }

        // Chrome writes a control character in front of a box with a direction of its own, and no line ends there but behind a space.
        private void KeepIsolates(LineBreakKind[] breaks)
        {
            foreach (InlineItem item in _items)
                if (
                    item.Kind == InlineItemKind.Open
                    && item.Start > 0
                    && item.Start < breaks.Length
                    && breaks[item.Start - 1] == LineBreakKind.Allowed
                    && _flags[item.Start - 1] is CharFlags.None or CharFlags.Joined
                    && item.Style.Keyword(BoxStyles.UnicodeBidi) != "normal"
                )
                    breaks[item.Start - 1] = LineBreakKind.None;
        }

        // No line ends behind a space that does not wrap, so one ends in front of it, behind a space that does.
        private bool IsSpaceBeforeUnwrappedSpace(int i, int[] itemOf) =>
            i + 1 < _flags.Count
            && IsSpaceOrBreak(_flags[i])
            && IsSpaceOrBreak(_flags[i + 1])
            && _flags[i + 1] != CharFlags.ForcedBreak
            && !InlineLayout.Wraps(_items[itemOf[i + 1]].Style);

        private static bool IsSpaceOrBreak(CharFlags flags) =>
            (flags & (CharFlags.CollapsibleSpace | CharFlags.PreservedSpace | CharFlags.Tab | CharFlags.ForcedBreak)) != 0;

        // What word-break: keep-all keeps together; as in Chrome, neither an emoji nor a letter of two UTF-16 units.
        private static bool IsLetter(char c) => char.IsLetter(c) || char.IsNumber(c);

        private static bool IsMark(char c) =>
            char.GetUnicodeCategory(c)
                is UnicodeCategory.NonSpacingMark
                    or UnicodeCategory.SpacingCombiningMark
                    or UnicodeCategory.EnclosingMark;
    }
}
