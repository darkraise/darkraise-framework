using System.Globalization;
using System.Text;
using Darkraise.Css;
using Darkraise.Layout.Text;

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
}

/// <summary>
/// The flattened contents of a block container's lines (CSS Text 3 §4.1.1, phase I): the text after white-space
/// processing and text-transform, each character's advance with letter and word spacing, and where lines may break
/// once the CSS line-breaking properties apply. Independent of the container's width.
/// </summary>
internal sealed class InlineContent
{
    private InlineContent(
        string text,
        List<InlineItem> items,
        float[] advance,
        CharFlags[] flags,
        LineBreakKind[] breaks,
        int[] itemOf,
        int[] source
    )
    {
        Text = text;
        Source = source;
        Items = items;
        Advance = advance;
        Flags = flags;
        Breaks = breaks;
        ItemOf = itemOf;
        var events = new List<(int Item, int Char)>(text.Length + items.Count);
        for (int i = 0; i < items.Count; i++)
        {
            InlineItem item = items[i];
            if (item.Kind is InlineItemKind.Open or InlineItemKind.Close or InlineItemKind.OutOfFlow)
                events.Add((i, -1));
            else
                for (int c = item.Start; c < item.End; c++)
                    events.Add((i, c));
        }
        Events = [.. events];
    }

    internal string Text { get; }

    internal List<InlineItem> Items { get; }

    // In CSS pixels; a tab's and an atomic inline's are set while lines are laid out.
    internal float[] Advance { get; }

    internal CharFlags[] Flags { get; }

    internal LineBreakKind[] Breaks { get; }

    internal int[] ItemOf { get; }

    // Each character's index in its text box's text (its DOM text node's data); -1 for an atomic inline, a block or a br.
    internal int[] Source { get; }

    // The items in order, a text item once per character: what line breaking walks.
    internal (int Item, int Char)[] Events { get; }

    internal static InlineContent Build(LayoutBox container, LayoutContext context)
    {
        var builder = new Builder(context);
        builder.Walk(container, container.Style);
        return builder.Finish();
    }

    private sealed class Builder(LayoutContext context)
    {
        // The characters a measurer is given at once.
        private const int MaxRun = 32 * 1024;

        private readonly StringBuilder _text = new();
        private readonly List<InlineItem> _items = [];
        private readonly List<CharFlags> _flags = [];
        private readonly List<float> _advance = [];
        private readonly List<int> _source = [];
        private int _at = -1;
        private bool _afterCollapsibleSpace = true;

        internal void Walk(LayoutBox box, ComputedStyle parentStyle)
        {
            foreach (LayoutBox child in box.Children)
            {
                if (child.IsOutOfFlow)
                {
                    _items.Add(new(InlineItemKind.OutOfFlow, child, child.Style, _text.Length, _text.Length));
                    continue;
                }
                switch (child.Kind)
                {
                    case BoxKind.Text:
                        AddText(child);
                        break;
                    case BoxKind.LineBreak:
                        AddObject(InlineItemKind.ForcedBreak, child, child.Style, '\n', CharFlags.ForcedBreak);
                        break;
                    case BoxKind.Inline:
                        _items.Add(new(InlineItemKind.Open, child, child.Style, _text.Length, _text.Length));
                        Walk(child, child.Style);
                        _items.Add(new(InlineItemKind.Close, child, child.Style, _text.Length, _text.Length));
                        break;
                    case BoxKind.Atomic:
                        AddObject(InlineItemKind.Atomic, child, parentStyle, '\uFFFC', CharFlags.Object);
                        break;
                    case BoxKind.Block:
                        AddObject(InlineItemKind.BlockInInline, child, parentStyle, '\uFFFC', CharFlags.Object);
                        break;
                }
            }
        }

        private void AddObject(InlineItemKind kind, LayoutBox box, ComputedStyle style, char c, CharFlags flags)
        {
            _items.Add(new(kind, box, style, _text.Length, _text.Length + 1));
            _text.Append(c);
            _flags.Add(flags);
            _advance.Add(0);
            _source.Add(-1);
            _afterCollapsibleSpace = kind != InlineItemKind.Atomic;
        }

        private void AddText(LayoutBox box)
        {
            ComputedStyle style = box.Style;
            string whiteSpace = style.Keyword(BoxStyles.WhiteSpace);
            bool collapse = whiteSpace is "normal" or "nowrap" or "pre-line";
            bool keepNewlines = whiteSpace is not ("normal" or "nowrap");
            context.Step(box.Text.Length);
            string source = Transform(box.Text, style.Keyword(BoxStyles.TextTransform));
            int start = _text.Length;
            bool skipSpaces = false;
            for (int index = 0; index < source.Length; index++)
            {
                _at = index;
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
                    if (skipSpaces || _afterCollapsibleSpace)
                        continue;
                    Append(' ', CharFlags.CollapsibleSpace);
                    _afterCollapsibleSpace = true;
                    continue;
                }
                Append(c, c == '\u00AD' ? CharFlags.SoftHyphen : CharFlags.None);
                _afterCollapsibleSpace = false;
                skipSpaces = false;
            }
            _at = -1;
            _items.Add(new(InlineItemKind.Text, box, style, start, _text.Length));
            Measure(style, start, _text.Length);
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

        private string Transform(string text, string transform) =>
            transform switch
            {
                "uppercase" => text.ToUpperInvariant(),
                "lowercase" => text.ToLowerInvariant(),
                "capitalize" => Capitalize(text),
                _ => text,
            };

        // The first letter of each word upper-cased; a word may start in an earlier text box.
        private string Capitalize(string text)
        {
            var result = new StringBuilder(text.Length);
            bool wordStart = _text.Length == 0 || !char.IsLetterOrDigit(_text[^1]);
            foreach (char c in text)
            {
                result.Append(wordStart && char.IsLetter(c) ? char.ToUpper(c, CultureInfo.InvariantCulture) : c);
                wordStart = !char.IsLetterOrDigit(c) && c is not ('\'' or '\u2019');
            }
            return result.ToString();
        }

        private void Measure(ComputedStyle style, int start, int end)
        {
            if (end == start)
                return;
            FontInfo font = context.FontOf(style);
            for (int from = start; from < end; )
            {
                int to = PieceEnd(from, end);
                Measure(style, font, from, to);
                from = to;
            }
        }

        // The end of the text measured at once: all of it, or in a longer one the last space of a piece, so that the clock is
        // read between two pieces.
        private int PieceEnd(int from, int end)
        {
            if (end - from <= MaxRun)
                return end;
            for (int i = from + MaxRun; i > from + MaxRun / 2; i--)
                if (_text[i - 1] == ' ')
                    return i;
            return char.IsHighSurrogate(_text[from + MaxRun - 1]) ? from + MaxRun - 1 : from + MaxRun;
        }

        private void Measure(ComputedStyle style, FontInfo font, int start, int end)
        {
            context.Step(end - start);
            string run = _text.ToString(start, end - start);
            float[] carets = new float[run.Length + 1];
            context.Measurer.MeasureRun(font.Handle, run, carets, out _);
            float letterSpacing =
                style.Get(BoxStyles.LetterSpacing) is Css.Values.CssNumeric ? style.Length(BoxStyles.LetterSpacing, 0) : 0;
            float spaceAdvance = context.SpaceAdvance(font);
            float wordSpacing =
                style.Get(BoxStyles.WordSpacing) is Css.Values.CssNumeric ? style.Length(BoxStyles.WordSpacing, spaceAdvance) : 0;
            for (int i = 0; i < run.Length; i++)
            {
                float advance = carets[i + 1] - carets[i];
                char c = run[i];
                CharFlags flags = _flags[start + i];
                if ((flags & (CharFlags.ForcedBreak | CharFlags.SoftHyphen)) != 0 || c == '\u200B')
                {
                    _advance[start + i] = 0;
                    continue;
                }
                // Letter spacing follows each character, a surrogate pair once.
                if (!char.IsHighSurrogate(c))
                    advance += letterSpacing;
                if (c is ' ' or '\u00A0')
                    advance += wordSpacing;
                _advance[start + i] = advance;
            }
        }

        internal InlineContent Finish()
        {
            string text = _text.ToString();
            context.Step(text.Length);
            var breaks = new LineBreakKind[text.Length];
            context.Breaker.FindBreaks(text, breaks);
            var itemOf = new int[text.Length];
            for (int i = 0; i < _items.Count; i++)
            for (int c = _items[i].Start; c < _items[i].End; c++)
                itemOf[c] = i;
            ApplyCss(text, breaks, itemOf);
            return new InlineContent(text, _items, [.. _advance], [.. _flags], breaks, itemOf, [.. _source]);
        }

        // CSS Text 3 §5: white-space, word-break, hyphens and blocks inside inlines adjust the breaker's opportunities.
        private void ApplyCss(string text, LineBreakKind[] breaks, int[] itemOf)
        {
            // A break after spaces follows the white-space of the character before them, as Chrome does.
            int governing = 0;
            for (int i = 0; i < text.Length; i++)
            {
                if (!IsSpaceOrBreak(_flags[i]) || _flags[i] == CharFlags.ForcedBreak)
                    governing = i;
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
                if (breaks[i] == LineBreakKind.Mandatory)
                    continue;
                ComputedStyle style = item.Style;
                string whiteSpace = _items[itemOf[governing]].Style.Keyword(BoxStyles.WhiteSpace);
                if (whiteSpace is "nowrap" or "pre")
                {
                    breaks[i] = LineBreakKind.None;
                    continue;
                }
                bool nextIsBreak = i + 1 < text.Length && _flags[i + 1] == CharFlags.ForcedBreak;
                if (whiteSpace == "break-spaces" && _flags[i] == CharFlags.PreservedSpace && !nextIsBreak)
                    breaks[i] = LineBreakKind.Allowed;
                if (_flags[i] == CharFlags.SoftHyphen && style.Keyword(BoxStyles.Hyphens) == "none")
                    breaks[i] = LineBreakKind.None;
                if (i + 1 >= text.Length || IsSpaceOrBreak(_flags[i]) || IsSpaceOrBreak(_flags[i + 1]))
                    continue;
                switch (style.Keyword(BoxStyles.WordBreak))
                {
                    case "break-all"
                        when !char.IsHighSurrogate(text[i]) && _flags[i] != CharFlags.Object && _flags[i + 1] != CharFlags.Object:
                        breaks[i] = LineBreakKind.Allowed;
                        break;
                    case "keep-all" when breaks[i] == LineBreakKind.Allowed && IsLetter(text, i) && IsLetter(text, i + 1):
                        breaks[i] = LineBreakKind.None;
                        break;
                }
            }
        }

        private static bool IsSpaceOrBreak(CharFlags flags) =>
            (flags & (CharFlags.CollapsibleSpace | CharFlags.PreservedSpace | CharFlags.Tab | CharFlags.ForcedBreak)) != 0;

        private static bool IsLetter(string text, int i) =>
            char.IsLetterOrDigit(text[i]) || char.IsSurrogate(text[i]) || SimpleLineBreaker.IsIdeographic(text[i]);
    }
}
