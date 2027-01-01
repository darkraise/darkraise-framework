using Darkraise.Css;
using Darkraise.Text.Html.Core;

namespace Darkraise.Layout;

/// <summary>
/// Gives the boxes of a finished tree their flows (CSS Writing Modes 4 §2.1 and §8): run only for a page one of whose styles has
/// another flow than from left to right, since the boxes begin with that one. The root has its own already.
/// </summary>
internal sealed class BoxFlows(LayoutBudget budget)
{
    private readonly Stack<Step> _pending = [];

    // A box, and what the flow of it comes from: the box it is a child of, or itself, and its container's flow.
    private readonly record struct Step(LayoutBox Box, LayoutBox Parent, StyleFlow Outer);

    internal void Assign(LayoutBox root, IReadOnlyList<LayoutBox> topLayer)
    {
        root.OuterFlow = root.Flow;
        foreach (LayoutBox box in topLayer)
            _pending.Push(new Step(box, box, root.Flow));
        PushChildren(root);
        while (_pending.TryPop(out Step step))
        {
            budget.Step(1);
            LayoutBox box = step.Box;
            // An anonymous box and a text take the style of what is around them, whose flow may be the body's.
            bool isPart = box.Element is null && box != step.Parent && ReferenceEquals(box.Style, step.Parent.Style);
            box.Flow = isPart ? step.Parent.Flow : box.Style.Flow;
            box.OuterFlow = step.Outer;
            PushChildren(box);
        }
    }

    private void PushChildren(LayoutBox box)
    {
        // What an inline box or a row holds is in the block or the table around it.
        bool isContainer = box.Kind != BoxKind.Inline && box.Part is not (TablePart.RowGroup or TablePart.Row);
        StyleFlow outer = isContainer ? box.Flow : box.OuterFlow;
        if (box.Marker is { } marker)
            _pending.Push(new Step(marker, box, outer));
        foreach (LayoutBox child in box.Children)
            _pending.Push(new Step(child, box, outer));
    }

    // The root and the page have the flow of the body, whose computed style is not theirs, but for a body without a box and for
    // containment of either (CSS Containment 2 §2).
    internal static StyleFlow OfPage(StyleEngine styles, HtmlElement root, ComputedStyle rootStyle) =>
        root.OwnerDocument is { Body: HtmlElement body }
        && ReferenceEquals(body.ParentNode, root)
        && styles.StyleOf(body) is { } style
        && style.Keyword(BoxStyles.Display) is not ("none" or "contents")
        && !Containment.ContainsStyle(style)
        && !Containment.ContainsStyle(rootStyle)
            ? style.Flow
            : rootStyle.Flow;
}
