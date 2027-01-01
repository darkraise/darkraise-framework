using Darkraise.Css;

namespace Darkraise.Layout;

/// <summary>
/// The border between a box and its container where they have different frames (<see cref="VerticalFlow"/>): the box is laid out
/// in its own, and its own numbers are then given to the container in the container's. Null on every other box.
/// </summary>
/// <param name="holder">The nearest container with a style of its own; null for a box that is out of flow.</param>
/// <param name="outer">The frame the box's own numbers and style are in.</param>
/// <param name="inner">The frame of what the box holds.</param>
internal sealed class FlowCrossing(LayoutBox? holder, FrameTop outer, FrameTop inner)
{
    private (float? Styled, float? Basis, int Pass, (float, float) Intrinsic) _kept;

    // Whether the box is being laid out in its own frame, where it is a box like any other.
    internal bool IsInside { get; private set; }

    // What percentages of the box's margins and paddings are of while it is inside: the width of its containing block.
    internal float EdgeBasis { get; private set; }

    // Whether the lines of the two lie across each other.
    internal bool IsOrthogonal => outer == FrameTop.Top != (inner == FrameTop.Top);

    /// <summary>
    /// Lays the box out as <see cref="BlockLayout.Layout"/> does any other: what comes in and goes out is in the container's frame.
    /// </summary>
    internal CollapsedMargins Layout(
        LayoutBox box,
        float cbWidth,
        float? cbHeight,
        LayoutContext context,
        bool shrinkToFit,
        float? contentWidth,
        float? contentHeight,
        HeightUse heightUse,
        float? room
    )
    {
        Enter(box, cbWidth);
        if (!IsOrthogonal)
        {
            BlockLayout.Layout(
                box,
                cbWidth,
                cbHeight,
                context,
                shrinkToFit,
                formattingRoot: true,
                contentWidth,
                contentHeight,
                heightUse,
                room
            );
            Leave(box);
        }
        else
        {
            LayoutAcross(box, LineLength(cbHeight, context), cbHeight, cbWidth, context, contentWidth, contentHeight);
            Leave(box);
            box.Margin = Margins(box, cbWidth, room ?? cbWidth, shrinkToFit);
        }
        return new CollapsedMargins(MarginSet.Of(box.Margin.Top), MarginSet.Of(box.Margin.Bottom), false);
    }

    /// <summary>The box's min-content and max-content contributions, its margins among them.</summary>
    internal (float Min, float Max) Intrinsic(LayoutBox box, LayoutContext context)
    {
        if (!IsOrthogonal)
            return Within(box, () => BlockLayout.Intrinsic(box, context));
        float width = Measure(box, context) ? box.Width + box.Margin.Horizontal : 0;
        return (width, width);
    }

    /// <summary>The min-content and max-content widths of the box's content box.</summary>
    internal (float Min, float Max) ContentIntrinsic(LayoutBox box, LayoutContext context)
    {
        if (!IsOrthogonal)
            return Within(box, () => BlockLayout.ContentIntrinsic(box, context));
        float width = Measure(box, context) ? box.ContentWidth : 0;
        return (width, width);
    }

    /// <summary>
    /// The baseline the box has in its container, from its top there: null where their modes differ, and it stands on a line by
    /// its margin box.
    /// </summary>
    internal float? Baseline(LayoutBox box, bool isFirst, LayoutContext context)
    {
        if (box.Flow.Mode != box.OuterFlow.Mode)
            return null;
        IsInside = true;
        float? baseline = isFirst ? BlockLayout.FirstBaseline(box, context) : BlockLayout.LastBaseline(box, context);
        IsInside = false;
        // Two frames of one mode: that of the line box has the other side above.
        return box.Height - baseline;
    }

    // How wide its content makes the box. False past the pass's budget, where it is not laid out to find out.
    private bool Measure(LayoutBox box, LayoutContext context)
    {
        if (context.OverBudget)
        {
            context.BudgetSpent = true;
            return false;
        }
        Enter(box, 0);
        LayoutAcross(box, LineLength(holder?.StyledHeight, context), null, null, context, null, null);
        Leave(box);
        box.Margin = Margins(box, 0, 0, shrinkToFit: true);
        // A flex or grid item that is laid out again is not what it remembers.
        box.Item = null;
        return true;
    }

    // In the box's own frame, where the container's height is a width. A picture's percentages are of a given height alone.
    private static void LayoutAcross(
        LayoutBox box,
        float line,
        float? givenLine,
        float? cbHeight,
        LayoutContext context,
        float? contentHeight,
        float? contentWidth
    )
    {
        if (box.Replaced != ReplacedKind.None)
        {
            (float width, float height) = BlockLayout.ReplacedSize(
                box,
                givenLine,
                cbHeight,
                line,
                context,
                width: contentWidth,
                height: contentHeight
            );
            (contentWidth, contentHeight) = (width, height);
        }
        BlockLayout.Layout(
            box,
            line,
            cbHeight,
            context,
            shrinkToFit: true,
            formattingRoot: true,
            contentWidth: contentWidth,
            contentHeight: contentHeight
        );
    }

    // How long the lines of a box may be that lie across those of its container: as its height, or the most it may have, else as
    // the viewport (Chrome), which a percentage is of as well.
    private float LineLength(float? cbHeight, LayoutContext context)
    {
        if (cbHeight is { } given)
            return given;
        if (holder is not null && holder.Style.LengthOrNull(BoxStyles.MaxHeight, null) is { } most)
        {
            ComputedStyle style = holder.Style;
            float edges = style.IsBorderBox() ? style.BorderWidths().Vertical + style.PaddingEdges(null).Vertical : 0;
            return Math.Max(0, most - edges);
        }
        return inner == FrameTop.Top ? context.ViewportWidth : context.ViewportHeight;
    }

    // The margins of a box whose width its content made: auto ones take what is left, as around one of a given width.
    private static BoxEdges Margins(LayoutBox box, float cbWidth, float room, bool shrinkToFit)
    {
        if (box.IsAnonymous || box.Part is TablePart.Cell or TablePart.Row or TablePart.RowGroup)
            return default;
        ComputedStyle style = box.Style;
        float top = style.Margin(0, cbWidth) ?? 0;
        float bottom = style.Margin(2, cbWidth) ?? 0;
        float? left = style.Margin(3, cbWidth);
        float? right = style.Margin(1, cbWidth);
        if (shrinkToFit)
            return new BoxEdges(top, right ?? 0, bottom, left ?? 0);
        bool isRightToLeft = box.OuterFlow.IsRightToLeft;
        (float? start, float? end) = isRightToLeft ? (right, left) : (left, right);
        float free = room - box.Width;
        start ??= end is null ? Math.Max(0, style.Snap(free / 2)) : Math.Max(0, free - end.Value);
        end = free - start.Value;
        return isRightToLeft
            ? new BoxEdges(top, start.Value, bottom, end.Value)
            : new BoxEdges(top, end.Value, bottom, start.Value);
    }

    private (float Min, float Max) Within(LayoutBox box, Func<(float Min, float Max)> measure)
    {
        Enter(box, 0);
        (float, float) widths = measure();
        Leave(box, hasLayout: false);
        return widths;
    }

    private void Enter(LayoutBox box, float edgeBasis)
    {
        _kept = (box.StyledHeight, box.HeightBasis, box.IntrinsicPass, box.Intrinsic);
        box.IntrinsicPass = -1;
        (IsInside, EdgeBasis) = (true, edgeBasis);
        box.Style = box.Style.In(inner);
        if (box.CollapsedBorder is { } border)
            box.CollapsedBorder = VerticalFlow.FromPage(inner, VerticalFlow.ToPage(outer, border));
    }

    private void Leave(LayoutBox box, bool hasLayout = true)
    {
        IsInside = false;
        box.Style = box.Style.In(outer);
        (box.StyledHeight, box.HeightBasis, box.IntrinsicPass, box.Intrinsic) = _kept;
        if (box.CollapsedBorder is { } collapsed)
            box.CollapsedBorder = Out(collapsed);
        if (!hasLayout)
            return;
        (box.Margin, box.Border, box.Padding) = (Out(box.Margin), Out(box.Border), Out(box.Padding));
        if (IsOrthogonal)
        {
            (box.Width, box.Height) = (box.Height, box.Width);
            box.ContentExtent = box.ContentHeight;
        }

        BoxEdges Out(BoxEdges edges) => VerticalFlow.FromPage(outer, VerticalFlow.ToPage(inner, edges));
    }
}
