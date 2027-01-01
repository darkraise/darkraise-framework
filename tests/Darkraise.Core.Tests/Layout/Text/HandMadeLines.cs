using Darkraise.Layout;
using Darkraise.Layout.Text;
using Darkraise.Text.Html.Core;
using Darkraise.Text.Unicode;

namespace Darkraise.Tests.Layout.Text;

/// <summary>
/// Puts the texts of a laid-out line in the order of given levels, a digit for each character: one fragment for a text box and a
/// level, as the lines of a paragraph in both directions are, but without that layout made them.
/// </summary>
internal static class HandMadeLines
{
    internal static LayoutBox Reorder(DocumentLayout layout, HtmlElement element, string digits)
    {
        LayoutBox container = layout.BoxOf(element)!;
        LineBox line = Assert.Single(container.Lines!);
        byte[] levels = [.. digits.Select(digit => (byte)(digit - '0'))];
        InlineContent content = container.Inline!;
        Assert.Equal(content.Text.Length, levels.Length);
        content.Levels = levels;
        content.Joining = new JoiningText(content.Text, content.Items);

        var pieces = new List<LineFragment>();
        foreach (LineFragment fragment in line.Fragments.OrderBy(fragment => fragment.Start))
            for (int start = fragment.Start, end; start < fragment.End; start = end)
            {
                for (end = start + 1; end < fragment.End && levels[end] == levels[start]; end++) { }
                pieces.Add(fragment with { Start = start, End = end, Level = levels[start] });
            }
        line.Fragments.Clear();
        line.Fragments.AddRange(pieces);

        long steps = 0;
        float x = line.Left;
        byte[] order = [.. pieces.Select(piece => piece.Level)];
        foreach (BidiRun run in BidiReordering.Reorder(order, 0, ref steps))
            for (int i = 0; i < run.Length; i++)
            {
                int at = run.IsRightToLeft ? run.Start + run.Length - 1 - i : run.Start + i;
                LineFragment piece = pieces[at];
                float width =
                    piece.Kind == LineFragmentKind.Atomic
                        ? piece.Rect.Width
                        : content.Advance[piece.Start..piece.End].Sum() + 1 / 64f;
                line.Fragments[at] = piece with { Rect = piece.Rect with { X = x, Width = width } };
                if (piece.Kind == LineFragmentKind.Atomic)
                    (piece.Box.X, piece.Box.PaintX) = (x, container.PaintX + x);
                x += width;
            }
        return container;
    }
}
