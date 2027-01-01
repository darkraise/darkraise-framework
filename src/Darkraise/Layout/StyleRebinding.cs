using Darkraise.Css;
using Darkraise.Text.Html.Core;

namespace Darkraise.Layout;

/// <summary>
/// Gives the boxes of a layout the styles their elements have now, where the restyle since asks for no layout
/// (<see cref="Css.Cascade.StyleImpact"/>): each box takes its style from where <see cref="BoxTreeBuilder"/> took it.
/// </summary>
internal sealed class StyleRebinding(StyleEngine styles, LayoutBudget budget)
{
    private readonly record struct Step(LayoutBox Box, ComputedStyle Parent, IReadOnlyList<ComputedStyle> Decorations);

    private readonly Stack<Step> _pending = [];

    // False when the new styles need a new layout after all: they raise other issues, which a layout collects, or the lines through
    // the texts take more than a layout may keep.
    internal bool Run(LayoutBox root, IReadOnlyList<LayoutBox> topLayer)
    {
        foreach (LayoutBox box in topLayer)
            _pending.Push(new Step(box, box.Style, []));
        _pending.Push(new Step(root, root.Style, []));
        while (_pending.TryPop(out Step step))
        {
            budget.Step(1);
            if (!Rebind(step))
                return false;
        }
        return !budget.IsContentCut;
    }

    private bool Rebind(in Step step)
    {
        LayoutBox box = step.Box;
        if (StyleOf(box, step.Parent) is not { } style)
            return false;
        if (!ReferenceEquals(style, box.Style) && box.Element is not null && !BoxTreeBuilder.ReportsAlike(style, box.Style))
            return false;
        box.Style = style;
        IReadOnlyList<ComputedStyle> decorations = step.Decorations;
        // The next layout takes the box over by them.
        if (box.Built is { } built && !built.HasDecorations(decorations))
            box.Built = built with { Decorations = decorations };
        if (box.Kind == BoxKind.Text)
        {
            if (box.Node is not null || box.Origin is not null)
                box.Decorations = decorations;
            return true;
        }
        if (!box.IsAnonymous && !box.IsMarker)
            decorations = BoxTreeBuilder.Propagate(decorations, style, box.Kind, budget);
        if (box.Marker is { } marker)
            _pending.Push(new Step(marker, style, []));
        foreach (LayoutBox child in box.Children)
            _pending.Push(new Step(child, style, decorations));
        if (box.Table is { } grid)
            foreach (TableColumnBox column in grid.ColumnBoxes)
                _pending.Push(new Step(column.Box, style, decorations));
        return true;
    }

    // Null for an element that has no style any more.
    private ComputedStyle? StyleOf(LayoutBox box, ComputedStyle parent)
    {
        // An anonymous table in an inline box takes what it inherits alone.
        if (
            box is { Picture: not null, IsMarker: false }
            || box is { IsAnonymous: true, Kind: BoxKind.Atomic, Part: TablePart.Table }
        )
            return styles.Inheriting(parent);
        if (box is { Pseudo: "::first-letter", StyledBy: { } first, Children: [var letter] })
            return styles.StyleOfFirstLetter(first, HolderOf(letter) is { } around ? styles.StyleOf(around) ?? parent : parent);
        if (box.StyledBy is { } owner)
            return box.Pseudo is { } pseudo ? styles.GetComputedStyle(owner, pseudo) : styles.StyleOf(owner);
        if (box.Element is { } element)
            return styles.StyleOf(element);
        return !box.IsInFirstLetter && HolderOf(box) is { } holder ? styles.StyleOf(holder) : parent;
    }

    private static HtmlElement? HolderOf(LayoutBox text) => text.Node is { } node ? FlatTree.Parent(node) : null;
}
