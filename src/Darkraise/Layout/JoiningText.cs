using System.Runtime.InteropServices;
using Darkraise.Layout.Text;

namespace Darkraise.Layout;

/// <summary>
/// The text of a block container with embedding levels, for the contexts its runs are measured and painted in: letters join over
/// the border of an inline box, but not over that of one that isolates, as in Chrome. Scripts know no such border.
/// </summary>
internal sealed class JoiningText
{
    private readonly string _text;
    private readonly List<int> _borders = [];
    private ParagraphScripts? _scripts;

    internal JoiningText(string text, List<InlineItem> items)
    {
        _text = text;
        foreach (InlineItem item in items)
            if (
                item.Kind is InlineItemKind.Open or InlineItemKind.Close
                && InlineLevels.HasControls(item.Style, out bool isolates)
                && isolates
            )
                _borders.Add(item.Start);
    }

    internal TextRunContext? ContextOf(int start, int length, bool isRightToLeft)
    {
        (int from, int to) = (0, _text.Length);
        if (_borders.Count > 0)
        {
            int behind = LowerBound(start + length);
            to = behind < _borders.Count ? _borders[behind] : to;
            int before = LowerBound(start + 1) - 1;
            from = before >= 0 ? _borders[before] : from;
        }
        TextRunContext? context = TextRunContext.Of(_text.AsSpan(from, to - from), start - from, length, isRightToLeft);
        ReadOnlySpan<char> run = _text.AsSpan(start, length);
        return
            context is null or { Before: "" }
            && ParagraphScripts.IsOpen(run)
            && (_scripts ??= new ParagraphScripts(_text)).LetterFor(run, start) is { } letter
            ? (context ?? new TextRunContext()) with
            {
                Before = letter,
            }
            : context;
    }

    // The first border that is not in front of a place.
    private int LowerBound(int place)
    {
        ReadOnlySpan<int> borders = CollectionsMarshal.AsSpan(_borders);
        (int low, int high) = (0, borders.Length);
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (borders[middle] < place)
                low = middle + 1;
            else
                high = middle;
        }
        return low;
    }
}
