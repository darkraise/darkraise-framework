using Darkraise.Css;
using Darkraise.Css.Values;

namespace Darkraise.Layout;

/// <summary>
/// The heights boxes have before they are laid out, for the least and most widths that are asked of them by then: where a ratio
/// ties a width to a height, an image as high as its fixed container is as wide as that makes it. The sheet gives the first ones,
/// and a container that finds an item's height gives it that. Only the boxes that hold such a width have them.
/// </summary>
internal static class StyledHeights
{
    // Marks the boxes that hold a width following a height, and gives them the heights the sheet makes.
    // False where a box taken over would have others than it was laid out with.
    internal static bool Assign(LayoutBox root, float? containerHeight, LayoutContext context)
    {
        List<(LayoutBox Box, int Holder)> boxes = [(root, 0)];
        for (int i = 0; i < boxes.Count; i++)
        {
            // What is in a box taken over has the sheet's heights still.
            if (boxes[i].Box.Built is { IsTaken: true })
                continue;
            List<LayoutBox> children = boxes[i].Box.Children;
            context.Step(children.Count);
            foreach (LayoutBox child in children)
                if (child.Kind is not (BoxKind.Text or BoxKind.LineBreak))
                    boxes.Add((child, i));
        }
        for (int i = boxes.Count - 1; i > 0; i--)
        {
            (LayoutBox box, LayoutBox holder) = (boxes[i].Box, boxes[boxes[i].Holder].Box);
            box.HoldsFollowingWidth |= FollowsHeight(box, holder);
            holder.HoldsFollowingWidth |= box.HoldsFollowingWidth && !box.IsOutOfFlow;
        }
        root.HoldsFollowingWidth |= FollowsHeight(root, null);
        if (root.HoldsFollowingWidth)
            Set(root, containerHeight, null);
        bool stand = true;
        for (int i = 1; i < boxes.Count; i++)
        {
            LayoutBox box = boxes[i].Box;
            bool isTaken = box.Built is { IsTaken: true };
            if (box.Built is { } built)
                built.IsTaken = false;
            if (!box.HoldsFollowingWidth)
                continue;
            LayoutBox holder = boxes[boxes[i].Holder].Box;
            int around = holder.GridsAround + (holder.IsGridContainer ? 1 : 0);
            bool isMoved = box.GridsAround != around;
            box.GridsAround = around;
            if (Set(box, holder) || isMoved)
                stand &= !isTaken;
        }
        return stand;
    }

    // The height a box is about to be measured or laid out at: what its container gives it, or its own in a container `basis`
    // high.
    internal static void Give(LayoutBox box, float? basis, float? height, LayoutContext context)
    {
        if (box.HoldsFollowingWidth && Set(box, basis, height))
            Spread(box, context);
    }

    // The heights a container's items have before it finds any.
    internal static void Restore(LayoutBox container, LayoutContext context)
    {
        if (!container.HoldsFollowingWidth)
            return;
        foreach (LayoutBox child in container.Children)
            if (child.HoldsFollowingWidth && !child.IsOutOfFlow && Set(child, container))
                Spread(child, context);
    }

    private static void Spread(LayoutBox root, LayoutContext context)
    {
        var open = new Stack<LayoutBox>([root]);
        while (open.TryPop(out LayoutBox? box))
        {
            box.WasGivenHeight = true;
            context.Step(box.Children.Count);
            foreach (LayoutBox child in box.Children)
                if (child.HoldsFollowingWidth && !child.IsOutOfFlow && Set(child, box))
                    open.Push(child);
        }
    }

    private static bool FollowsHeight(LayoutBox box, LayoutBox? holder)
    {
        // Its lines are as long as its container is high, and make it so wide.
        if (box.Crossing is { IsOrthogonal: true })
            return true;
        if (box.IsAnonymous || box.Kind == BoxKind.Inline)
            return false;
        ComputedStyle style = box.Style;
        // The lines of a wrapping column, and so its width, follow its height.
        if (box.IsFlexContainer && !IsRow(style) && style.Keyword(BoxStyles.FlexWrap) != "nowrap")
            return true;
        return (ReplacedLayout.IsMedia(box.Replaced) || style.Ratio() is not null)
            && style.Get(BoxStyles.Width) is not CssNumeric { HasPercent: false }
            && (style.HasPercentHeight() || holder is not null && (holder.IsGridContainer || IsSingleRow(holder)));
    }

    // A grid item's percentages are of its rows, and those of a table's parts of what the table makes of them.
    private static bool Set(LayoutBox box, LayoutBox holder)
    {
        bool given = !box.IsOutOfFlow && !holder.IsGridContainer && holder.Part == TablePart.None;
        float? basis = given ? holder.StyledHeight : null;
        bool stretches = basis is not null && IsSingleRow(holder) && (box.IsAnonymous || Stretches(box.Style, holder.Style));
        return Set(box, basis, stretches ? Stretched(box, basis!.Value) : null);
    }

    // False where the box had them already.
    private static bool Set(LayoutBox box, float? basis, float? height)
    {
        bool passes = box.IsAnonymous || box.Kind == BoxKind.Inline;
        height ??= passes ? basis : Clamp(box, box.Style.LengthOrNull(BoxStyles.Height, basis), basis);
        if (!passes && !box.Style.HasPercentHeight())
            basis = null;
        if (box.HeightBasis == basis && box.StyledHeight == height)
            return false;
        (box.HeightBasis, box.StyledHeight) = (basis, height);
        box.IntrinsicPass = -1;
        return true;
    }

    private static float Stretched(LayoutBox box, float basis)
    {
        if (box.IsAnonymous)
            return basis;
        ComputedStyle style = box.Style;
        float height = basis - style.Margin(0, null)!.Value - style.Margin(2, null)!.Value;
        return Clamp(box, style.IsBorderBox() ? height : height - Edges(style), basis)!.Value;
    }

    // The content height a box's own size makes within its limits.
    private static float? Clamp(LayoutBox box, float? size, float? basis)
    {
        if (size is null)
            return null;
        ComputedStyle style = box.Style;
        float edges = Edges(style);
        bool borderBox = style.IsBorderBox();
        float most = Content(style.LengthOrNull(BoxStyles.MaxHeight, basis)) ?? float.PositiveInfinity;
        float least = Content(style.LengthOrNull(BoxStyles.MinHeight, basis)) ?? 0;
        return Math.Max(0, Math.Max(Math.Min(Content(size)!.Value, most), least));

        float? Content(float? value) => value is { } given && borderBox ? given - edges : value;
    }

    private static float Edges(ComputedStyle style) => style.BorderWidths().Vertical + style.PaddingEdges(null).Vertical;

    private static bool IsRow(ComputedStyle style) => style.Keyword(BoxStyles.FlexDirection) is "row" or "row-reverse";

    private static bool IsSingleRow(LayoutBox box) =>
        box.IsFlexContainer && IsRow(box.Style) && box.Style.Keyword(BoxStyles.FlexWrap) == "nowrap";

    private static bool Stretches(ComputedStyle style, ComputedStyle row)
    {
        string align = style.Keyword(BoxStyles.AlignSelf);
        if (align is "auto" or "")
            align = row.Keyword(BoxStyles.AlignItems);
        return align is "normal" or "stretch"
            && style.Keyword(BoxStyles.Height) == "auto"
            && style.Margin(0, null) is not null
            && style.Margin(2, null) is not null;
    }
}
