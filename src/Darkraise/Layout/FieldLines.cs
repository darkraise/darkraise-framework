using System.Buffers;
using Darkraise.Css;

namespace Darkraise.Layout;

// The lines a text area's text wraps to: broken at its newlines and at the last space that fits its width, or mid-word when
// none does, without the spaces they wrap at. They are places in the text, whose characters are measured as the area's
// text-transform shows them, with its spacing. They are found as far as they are asked for, each paragraph measured once.
// The text is not kept alive: it is a script's, whose memory is measured where the field holds it.
internal sealed class FieldLines(LayoutContext context, LayoutBox area, ComputedStyle style, string text)
{
    // How far around a line text-transform looks for its characters' case.
    private const int CaseContext = 64;

    // Those of string.ReplaceLineEndings.
    private static readonly SearchValues<char> Breaks = SearchValues.Create("\r\n\f\u0085\u2028\u2029");

    private readonly WeakReference<string> _text = new(text);
    private readonly float _width = area.ContentWidth;
    private readonly List<(int Start, int Length)> _lines = [];

    // Where the next paragraph starts, or -1 past the last.
    private int _next;

    internal float LineHeight => context.FontOf(style).LineHeight;

    internal bool IsOf(string other, ComputedStyle its) =>
        ReferenceEquals(style, its) && _text.TryGetTarget(out string? text) && ReferenceEquals(text, other);

    internal bool IsComplete => _next < 0;

    internal int Count
    {
        get
        {
            while (Extend()) { }
            return _lines.Count;
        }
    }

    // A line's place in the text, or null past the last one.
    internal (int Start, int Length)? this[int index]
    {
        get
        {
            while (index >= _lines.Count && Extend()) { }
            return index < _lines.Count ? _lines[index] : null;
        }
    }

    // The line a place in the text stands on.
    internal int LineOf(int place)
    {
        while ((_lines.Count == 0 || _lines[^1].Start <= place) && Extend()) { }
        int low = 0;
        int high = _lines.Count - 1;
        while (low < high)
        {
            int middle = (low + high + 1) / 2;
            if (_lines[middle].Start <= place)
                low = middle;
            else
                high = middle - 1;
        }
        return low;
    }

    // A line as text-transform shows it, and the place in the text of each of its characters, null where all kept their own.
    internal (string Text, int[]? Places) Shown(string text, int start, int length)
    {
        int from = Math.Max(0, start - CaseContext);
        int to = Math.Min(text.Length, start + length + CaseContext);
        string shown = context.Transform(text[from..to], style, area.Element, '\0', out int[]? origins);
        if (origins is null)
            return (shown.Substring(start - from, length), null);
        int first = 0;
        while (first < origins.Length && from + origins[first] < start)
            first++;
        int last = first;
        while (last < origins.Length && from + origins[last] < start + length)
            last++;
        int[] places = origins[first..last];
        for (int i = 0; i < places.Length; i++)
            places[i] += from;
        return (shown[first..last], places);
    }

    private bool Extend()
    {
        if (_next < 0 || !_text.TryGetTarget(out string? text))
            return false;
        int from = _next;
        int length = text.AsSpan(from).IndexOfAny(Breaks);
        if (length < 0)
        {
            length = text.Length - from;
            _next = -1;
        }
        else
        {
            int end = from + length;
            _next = end + (text[end] == '\r' && end + 1 < text.Length && text[end + 1] == '\n' ? 2 : 1);
        }
        Break(text.Substring(from, length), from);
        return true;
    }

    private void Break(string paragraph, int offset)
    {
        if (paragraph.Length == 0)
        {
            _lines.Add((offset, 0));
            return;
        }
        FontInfo font = context.FontOf(style);
        string shown = context.Transform(paragraph, style, area.Element, '\0', out int[]? origins);
        float[] advances = context.SpacedAdvances(font, shown, TextSpacing.Of(style), out float[] carets);
        int start = 0;
        while (start < shown.Length)
        {
            float room = _width + InlineLayout.Epsilon - InlineLayout.Indent(style, _width, isFirst: _lines.Count == 0);
            int end = CharacterEnd(shown, carets, origins, start);
            room -= Width(start, end);
            while (end < shown.Length)
            {
                int next = CharacterEnd(shown, carets, origins, end);
                room -= Width(end, next);
                if (room < 0)
                    break;
                end = next;
            }
            // The spaces after the last word that fits hang past the edge.
            int fits = end;
            while (end < shown.Length && shown[end] == ' ')
                end++;
            if (end == fits && end < shown.Length && shown.AsSpan(start, end - start).LastIndexOf(' ') is > 0 and int space)
                end = start + space + 1;
            // Those at the end of the paragraph are a part of its last line, whose alignment counts them.
            int from = PlaceOf(start);
            ReadOnlySpan<char> line = paragraph.AsSpan(from, PlaceOf(end) - from);
            _lines.Add((offset + from, (end < shown.Length ? line.TrimEnd(' ') : line).Length));
            start = end;
        }

        float Width(int from, int to)
        {
            float width = 0;
            for (int i = from; i < to; i++)
                width += advances[i];
            return width;
        }

        int PlaceOf(int unit) => unit == shown.Length ? paragraph.Length : origins?[unit] ?? unit;
    }

    // The end of the character at a place, with those drawn in one glyph with it and the rest of what case mapping made of
    // one character: what a line holds whole or not at all.
    private static int CharacterEnd(ReadOnlySpan<char> text, ReadOnlySpan<float> carets, int[]? origins, int start)
    {
        int end = start + Characters.LengthAt(text, start);
        while (
            end < text.Length
            && (Characters.SharesGlyph(text, carets, start, end) || origins is not null && origins[end] == origins[end - 1])
        )
            end += Characters.LengthAt(text, end);
        return end;
    }
}
