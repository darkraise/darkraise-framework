using Darkraise.Layout;
using Darkraise.Layout.Text;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web;

/// <summary>Where parts of the document's texts are laid out.</summary>
internal static class TextBoxes
{
    // The boxes of parts of texts, a line's at a time, from the viewport's top left. An empty part has one without a width.
    internal static IEnumerable<LayoutRect> Of(DocumentLayout layout, Dictionary<HtmlTextNode, (int From, int To)> parts) =>
        ByText(layout, parts).Select(static part => part.Box);

    // Those of one text in the order of its lines, and the texts of one block in theirs.
    internal static IEnumerable<(HtmlTextNode Text, LayoutRect Box)> ByText(
        DocumentLayout layout,
        Dictionary<HtmlTextNode, (int From, int To)> parts
    )
    {
        var pending = new Stack<LayoutBox>();
        var seen = new HashSet<LayoutBox>(ReferenceEqualityComparer.Instance);
        foreach (HtmlTextNode text in parts.Keys)
        {
            for (HtmlElement? e = FlatTree.Parent(text); e is not null; e = FlatTree.Parent(e))
            {
                Heap.Step();
                if (layout.BoxOf(e) is not { Kind: BoxKind.Block or BoxKind.Atomic } holder)
                    continue;
                if (seen.Add(holder))
                    pending.Push(holder);
                break;
            }
        }
        while (pending.TryPop(out LayoutBox? container))
        {
            Heap.Step();
            int others = pending.Count;
            pending.Push(container);
            foreach (LayoutBox child in container.Children)
                if (!child.HidesContent && (child.IsAnonymous || MayHoldLetter(child)) && seen.Add(child))
                    pending.Push(child);
            // What floats stands before the lines beside it: the container's turn comes again.
            if (pending.Count > others + 1)
                continue;
            pending.Pop();
            if (!container.ChildrenInline || container.Inline is not { } content)
                continue;
            IReadOnlyList<float> advances = container.PlacedAdvances ?? content.Advance;
            foreach (LineBox line in container.Lines ?? [])
            foreach (LineFragment fragment in line.Fragments)
            {
                Heap.Step();
                if (
                    fragment is not { Kind: LineFragmentKind.Text, Box.Node: HtmlTextNode node }
                    || FlatTree.Parent(node) is not { } parent
                    || !parts.TryGetValue(node, out (int From, int To) part)
                    || Within(content, advances, fragment, part) is not var (left, width)
                )
                    continue;
                LayoutRect rect = fragment.Rect.Offset(fragment.Box.PaintX, fragment.Box.PaintY);
                float start = line.IsVertical ? rect.Y : rect.X;
                float from = start + left;
                if (fragment.IsRightToLeft)
                    from = RunPlaces.Of(fragment, start, advances).Across(from + width);
                yield return (node, layout.Placed(parent, PartOf(rect, line.IsVertical, from, width)));
            }
        }
    }

    // A first letter that floats has lines of its own, and may stand in an inline box.
    private static bool MayHoldLetter(LayoutBox box) =>
        box is { IsFloat: true, Pseudo: "::first-letter" } or { Kind: BoxKind.Inline, HoldsFloats: true };

    // The part of a fragment's rectangle between two places along its line.
    internal static LayoutRect PartOf(LayoutRect fragment, bool isVertical, float from, float length) =>
        isVertical ? fragment with { Y = from, Height = length } : fragment with { X = from, Width = length };

    // How far from its beginning a part of a text starts in one of its fragments, and how wide it is there; null when none of it is.
    private static (float Left, float Width)? Within(
        InlineContent content,
        IReadOnlyList<float> advances,
        LineFragment fragment,
        (int From, int To) part
    )
    {
        float left = 0;
        float width = 0;
        bool found = false;
        int after = -1;
        for (int i = fragment.Start; i < fragment.End; i++)
        {
            Heap.Pace(i);
            int at = content.Source[i];
            after = at + 1;
            if (at < part.From)
                left += advances[i];
            else if (at < part.To)
            {
                width += advances[i];
                found = true;
            }
            else
            {
                found |= part.From == part.To && at == part.To;
                break;
            }
        }
        return found || part.From == part.To && after == part.From ? (left, width) : null;
    }
}
