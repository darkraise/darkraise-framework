using System.Numerics;
using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Layout.Text;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web;

/// <summary>
/// The places of a text in a layout, in document order. It is looked for in the lines as they are shown, white space
/// collapsed and letters in capitals where the style asks, so a match goes over inline elements and line ends, and not from
/// one block into the next.
/// </summary>
internal sealed class TextFind(string text, bool matchCase)
{
    internal const int MaxText = 256;
    internal const int MaxMatches = 10_000;

    // How much of a block's text is searched between two looks at the clock.
    private const int Window = 64 * 1024;

    private static readonly DisplayColor Letters = new(0, 0, 0, 1);
    private static readonly DisplayColor Found = new(1, 1, 0, 1);
    private static readonly DisplayColor Chosen = new(1, 0.588f, 0.196f, 1);

    // The first part of a match: its text node, its place there and the units of the block's text it covers in a fragment.
    private readonly record struct Match(HtmlTextNode Node, int Offset, LayoutBox Block, LineFragment Line, int From, int To);

    // A part of a match in a text node's data.
    private readonly record struct Mark(int From, int To, int Match);

    private readonly List<Match> _matches = [];
    private readonly Dictionary<HtmlTextNode, List<Mark>> _marks = new(ReferenceEqualityComparer.Instance);
    private DocumentLayout? _layout;

    // Where the current match is in the document, for the layout after this one.
    private (HtmlTextNode Node, int Offset)? _place;

    internal string Text { get; } = text;

    internal bool MatchCase { get; } = matchCase;

    internal int Count => _matches.Count;

    // Whether the user is at a match of this page, and not at one of a page around it or in it.
    internal bool HasTurn { get; set; }

    // The index of the match the user is at; -1 for none.
    internal int Current { get; private set; } = -1;

    internal bool IsComplete { get; private set; } = true;

    // Whether the match the user was at, or one after it in the same text, was found again.
    internal bool KeptItsPlace { get; private set; }

    internal bool IsOf(DocumentLayout layout) => ReferenceEquals(_layout, layout);

    // The page shows another document.
    internal void Forget()
    {
        Clear();
        _layout = null;
        _place = null;
    }

    private void Clear()
    {
        _matches.Clear();
        _marks.Clear();
        Current = -1;
        IsComplete = true;
    }

    // Begins where another search is, as while the user types.
    internal void StartFrom(TextFind? other) => _place = other?._place;

    internal void Choose(int index)
    {
        Current = index;
        _place = index < 0 ? null : (_matches[index].Node, _matches[index].Offset);
    }

    internal void Search(DocumentLayout layout, Func<bool> isLate)
    {
        int before = Current;
        Clear();
        KeptItsPlace = false;
        _layout = layout;
        var pending = new Stack<LayoutBox>();
        for (int i = layout.TopLayer.Count - 1; i >= 0; i--)
            pending.Push(layout.TopLayer[i]);
        if (layout.Root is { } root)
            pending.Push(root);
        for (int boxes = 1; IsComplete && pending.TryPop(out LayoutBox? box); boxes++)
        {
            if (box.HidesContent)
                continue;
            if ((boxes & 1023) == 0 && isLate())
                IsComplete = false;
            if (box is { ChildrenInline: true, Inline: { } content, Lines: { } lines })
                SearchIn(box, content, lines, isLate);
            for (int i = box.Children.Count - 1; i >= 0; i--)
                pending.Push(box.Children[i]);
        }
        if (_matches.Count == 0)
            return;
        int kept = _place is var (node, offset)
            ? _matches.FindIndex(match => ReferenceEquals(match.Node, node) && match.Offset >= offset)
            : -1;
        KeptItsPlace = kept >= 0;
        Choose(kept >= 0 ? kept : Math.Clamp(before, 0, _matches.Count - 1));
    }

    private void SearchIn(LayoutBox block, InlineContent content, List<LineBox> lines, Func<bool> isLate)
    {
        string text = content.Text;
        if (text.Length < Text.Length)
            return;
        // A space that does not break is found as one that does.
        if (text.Contains('\u00A0'))
            text = text.Replace('\u00A0', ' ');
        StringComparison comparison = MatchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        var starts = new List<int>();
        for (int from = 0; from <= text.Length - Text.Length; )
        {
            if (_matches.Count + starts.Count >= MaxMatches)
            {
                IsComplete = false;
                break;
            }
            int length = Math.Min(text.Length - from, Window + Text.Length - 1);
            int found = text.AsSpan(from, length).IndexOf(Text, comparison);
            if (found >= 0)
            {
                starts.Add(from + found);
                from += found + Text.Length;
                continue;
            }
            from += length - Text.Length + 1;
            if (isLate())
            {
                IsComplete = false;
                break;
            }
        }
        if (starts.Count > 0)
            Place(block, content, lines, starts);
    }

    // Where the matches of a block are shown, by its lines; one that shows only generated text is none.
    private void Place(LayoutBox block, InlineContent content, List<LineBox> lines, List<int> starts)
    {
        var firsts = new Match?[starts.Count];
        var marks = new List<(HtmlTextNode Node, int From, int To, int Start)>();
        foreach (LineBox line in lines)
        foreach (LineFragment fragment in line.Fragments)
        {
            if (
                fragment is not { Kind: LineFragmentKind.Text, Box.Node: HtmlTextNode node }
                || fragment.End <= fragment.Start
                || !fragment.Box.Style.IsVisible()
            )
                continue;
            int at = starts.BinarySearch(fragment.Start - Text.Length + 1);
            for (at = at < 0 ? ~at : at; at < starts.Count && starts[at] < fragment.End; at++)
            {
                int from = Math.Max(starts[at], fragment.Start);
                int to = Math.Min(starts[at] + Text.Length, fragment.End);
                int offset = content.Source[from];
                if (offset < 0)
                    continue;
                marks.Add((node, offset, content.Source[to - 1] + 1, at));
                if (firsts[at] is not { } first || first.From > from)
                    firsts[at] = new Match(node, offset, block, fragment, from, to);
            }
        }
        var indexes = new int[starts.Count];
        for (int i = 0; i < firsts.Length; i++)
            if (firsts[i] is { } match)
            {
                indexes[i] = _matches.Count;
                _matches.Add(match);
            }
        foreach ((HtmlTextNode node, int from, int to, int start) in marks)
        {
            if (!_marks.TryGetValue(node, out List<Mark>? own))
                _marks.Add(node, own = []);
            own.Add(new Mark(from, to, indexes[start]));
        }
    }

    // The element a match stands in, and its box in the viewport.
    internal HtmlElement? HolderOf(int index) => FlatTree.Parent(_matches[index].Node);

    internal LayoutRect? BoxOf(int index)
    {
        Match match = _matches[index];
        float[] advances = match.Block.PlacedAdvances ?? match.Block.Inline!.Advance;
        bool isVertical = match.Block.Flow.IsVertical;
        float start = isVertical ? match.Line.Rect.Y : match.Line.Rect.X;
        float left = start;
        for (int i = match.Line.Start; i < match.From; i++)
            left += advances[i];
        float width = 0;
        for (int i = match.From; i < match.To; i++)
            width += advances[i];
        if (match.Line.IsRightToLeft)
            left = RunPlaces.Of(match.Line, start, advances).Across(left + width);
        return Shown(index, TextBoxes.PartOf(match.Line.Rect, isVertical, left, width));
    }

    // The part of the line a match begins in that shows its text node: found without a walk over the line.
    internal LayoutRect? LineOf(int index) => Shown(index, _matches[index].Line.Rect);

    private LayoutRect? Shown(int index, LayoutRect box)
    {
        if (_layout is not { } layout || HolderOf(index) is not { } holder)
            return null;
        LayoutBox text = _matches[index].Line.Box;
        box = box.Offset(text.PaintX, text.PaintY);
        Matrix3x2 matrix = TextPlaces.MatrixOf(layout, holder);
        if (matrix.IsIdentity)
            return box;
        Vector2 low = new(float.MaxValue);
        Vector2 high = new(float.MinValue);
        foreach (
            Vector2 corner in (ReadOnlySpan<Vector2>)
                [new(box.X, box.Y), new(box.Right, box.Y), new(box.X, box.Bottom), new(box.Right, box.Bottom)]
        )
        {
            Vector2 at = Vector2.Transform(corner, matrix);
            low = Vector2.Min(low, at);
            high = Vector2.Max(high, at);
        }
        return new LayoutRect(low.X, low.Y, high.X - low.X, high.Y - low.Y);
    }

    internal DisplayList Paint(DisplayList frame)
    {
        if (_marks.Count == 0)
            return frame;
        var parts = new List<HighlightPart>();
        return frame.Rewrite(item =>
        {
            if (
                item is not TextRunItem { Node: { } node, Offsets: { } offsets, Element: { } element } run
                || !_marks.TryGetValue(node, out List<Mark>? marks)
                || offsets.Length == 0
            )
                return null;
            parts.Clear();
            int low = 0;
            int high = marks.Count;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (marks[middle].To <= offsets[0])
                    low = middle + 1;
                else
                    high = middle;
            }
            int unit = 0;
            for (; low < marks.Count && unit < offsets.Length; low++)
            {
                while (unit < offsets.Length && offsets[unit] < marks[low].From)
                    unit++;
                int from = unit;
                while (unit < offsets.Length && offsets[unit] < marks[low].To)
                    unit++;
                if (unit > from)
                    parts.Add(new HighlightPart(from, unit, HasTurn && marks[low].Match == Current ? Chosen : Found, Letters));
            }
            return parts.Count == 0 ? null : TextHighlight.Draw(run, element, parts);
        });
    }
}
