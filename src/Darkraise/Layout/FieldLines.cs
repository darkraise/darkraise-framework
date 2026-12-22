using System.Buffers;
using Darkraise.Layout.Text;

namespace Darkraise.Layout;

// The lines a text area's text wraps to: broken at its newlines and at the last space that fits its width, or mid-word when
// none does, without the spaces that end them. They are found as far as they are asked for, each paragraph measured once.
// The text is not kept alive: it is a script's, whose memory is measured where the field holds it.
internal sealed class FieldLines(LayoutContext context, FontInfo font, string text, float width)
{
    // Those of string.ReplaceLineEndings.
    private static readonly SearchValues<char> Breaks = SearchValues.Create("\r\n\f\u0085\u2028\u2029");

    private readonly WeakReference<string> _text = new(text);
    private readonly List<(int Start, int Length)> _lines = [];

    // Where the next paragraph starts, or -1 past the last.
    private int _next;

    internal float LineHeight => font.LineHeight;

    internal bool IsOf(string other) => _text.TryGetTarget(out string? text) && ReferenceEquals(text, other);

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
        Break(text.AsSpan(from, length), from);
        return true;
    }

    private void Break(ReadOnlySpan<char> paragraph, int offset)
    {
        if (paragraph.IsEmpty)
        {
            _lines.Add((offset, 0));
            return;
        }
        float[] carets = new float[paragraph.Length + 1];
        context.Measurer.MeasureRun(font.Handle, paragraph, carets, out _);
        int start = 0;
        while (start < paragraph.Length)
        {
            int end = start + 1;
            while (end < paragraph.Length && carets[end + 1] - carets[start] <= width)
                end++;
            // The spaces after the last word that fits hang past the edge.
            int fits = end;
            while (end < paragraph.Length && paragraph[end] == ' ')
                end++;
            if (end == fits && end < paragraph.Length && paragraph[start..end].LastIndexOf(' ') is > 0 and int space)
                end = start + space + 1;
            _lines.Add((offset + start, paragraph[start..end].TrimEnd(' ').Length));
            start = end;
        }
    }
}
