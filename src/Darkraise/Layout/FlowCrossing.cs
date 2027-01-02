using Darkraise.Css;

namespace Darkraise.Layout;

/// <summary>
/// The border between a box and its container where they have different frames (<see cref="VerticalFlow"/>): the box is laid out
/// in its own, and its own numbers are then given to the container in the container's. Null on every other box.
/// </summary>
/// <param name="holder">The box's container; null for a box that is out of flow.</param>
/// <param name="isLimited">Whether the greatest height of the container is one for the lines of the box.</param>
/// <param name="outer">The frame the box's own numbers and style are in.</param>
/// <param name="inner">The frame of what the box holds.</param>
internal sealed class FlowCrossing(LayoutBox? holder, bool isLimited, FrameTop outer, FrameTop inner)
{
    // The line of a grid item whose rows have no height yet: longer than any text.
    private const float Endless = 1 << 24;

    private const int MaxMeasures = 4;

    private (float? Styled, float? Basis, int Pass, (float, float) Intrinsic) _kept;
    private Placement? _placement;

    // What its content makes of the box for the last rooms it was asked in.
    private readonly List<(
        (int Pass, float Line, float? Area, Placement?) Asked,
        (float Outer, float Content) Widths
    )> _measured = [];
    private (float Outer, float Content) _widths;
    private bool _isLaidOut;

    // Whether the box is being laid out in its own frame, where it is a box like any other.
    internal bool IsInside { get; private set; }

    // What percentages of the box's margins and paddings are of while it is inside: the width of its containing block.
    internal float EdgeBasis { get; private set; }

    // Whether the lines of the two lie across each other.
    internal bool IsOrthogonal => outer == FrameTop.Top != (inner == FrameTop.Top);

    // How far the content of an orthogonal box reaches in the direction its lines follow each other.
    internal float Extent { get; private set; }

    /// <summary>What an out-of-flow box has of its containing block, which no holder tells.</summary>
    /// <param name="Line">How long the containing block is along the box's lines.</param>
    /// <param name="Room">How much of it the box's insets leave.</param>
    /// <param name="Given">The content height the insets make, for a box whose lines run down the page.</param>
    /// <param name="EdgeBasis">What percentages of its margins and paddings are of.</param>
    /// <param name="IsOfContent">Whether its content makes the box as wide as it is, so that percentages in it are of nothing.</param>
    internal readonly record struct Placement(float Line, float Room, float? Given, float EdgeBasis, bool IsOfContent = false);

    internal void Place(Placement placement) => _placement = placement;

    /// <summary>How high the grid area of an item is, once that is known.</summary>
    internal float? AreaHeight { get; set; }

    /// <summary>The least and the most the content takes along the box's own lines.</summary>
    internal (float Min, float Max) AlongLines(LayoutBox box, LayoutContext context) =>
        Within(box, () => BlockLayout.ContentIntrinsic(box, context));

    /// <summary>
    /// How long its content makes the lines of an orthogonal box of an auto or keyword height in a room, its edges left out.
    /// </summary>
    internal float FitLines(LayoutBox box, float room, LayoutContext context)
    {
        (float min, float max) = AlongLines(box, context);
        return box.Style.Keyword(BoxStyles.Height) switch
        {
            "min-content" => min,
            "max-content" => max,
            _ => Math.Min(Math.Max(min, room), max),
        };
    }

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
        Enter(box, _placement?.EdgeBasis ?? cbWidth);
        _isLaidOut = true;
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
            if (heightUse == HeightUse.None && box.Replaced == ReplacedKind.None)
                contentHeight = ContentLength(box, LineLength(cbHeight, context), context);
            // A caption fills its table.
            if (box.Part == TablePart.Caption && box.Style.In(outer) is var own && own.IsAuto(BoxStyles.Width))
                contentWidth = Math.Max(
                    0,
                    cbWidth
                        - (own.Margin(1, cbWidth) ?? 0)
                        - (own.Margin(3, cbWidth) ?? 0)
                        - own.BorderWidths().Horizontal
                        - own.PaddingEdges(cbWidth).Horizontal
                );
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
        float width = Measure(box, context) ? _widths.Outer : 0;
        return (width, width);
    }

    /// <summary>The min-content and max-content widths of the box's content box.</summary>
    internal (float Min, float Max) ContentIntrinsic(LayoutBox box, LayoutContext context)
    {
        if (!IsOrthogonal)
            return AlongLines(box, context);
        float width = Measure(box, context) ? _widths.Content : 0;
        return (width, width);
    }

    /// <summary>
    /// The baseline the box has in its container, from its top there: null where their modes differ or it is a scroll container
    /// on a line, and it stands on that by its margin box.
    /// </summary>
    internal float? Baseline(LayoutBox box, bool isFirst, LayoutContext context)
    {
        if (box.Flow.Mode != box.OuterFlow.Mode || box.Kind == BoxKind.Atomic && box.IsScrollContainer)
            return null;
        IsInside = true;
        float? baseline = isFirst ? BlockLayout.FirstBaseline(box, context) : BlockLayout.LastBaseline(box, context);
        IsInside = false;
        // Two frames of one mode: that of the line box has the other side above.
        return box.Height - baseline;
    }

    // How wide its content makes the box, with its margins and its content alone. False past the pass's budget, where it is not
    // laid out to find out.
    private bool Measure(LayoutBox box, LayoutContext context)
    {
        float line = LineLength(AreaHeight ?? holder?.StyledHeight, context);
        (int, float, float?, Placement?) asked = (context.Pass, line, AreaHeight, _placement);
        foreach (((int, float, float?, Placement?) Asked, (float, float) Widths) known in _measured)
            if (known.Asked == asked)
            {
                _widths = known.Widths;
                return true;
            }
        if (context.OverBudget)
        {
            context.BudgetSpent = true;
            return false;
        }
        Enter(box, 0);
        LayoutAcross(box, line, AreaHeight, null, context, null, _placement?.Given);
        Leave(box);
        box.Margin = Margins(box, 0, 0, shrinkToFit: true);
        _widths = (box.Width + box.Margin.Horizontal, box.ContentWidth);
        if (_measured.Count == MaxMeasures)
            _measured.RemoveAt(0);
        _measured.Add((asked, _widths));
        if (_isLaidOut)
            context.Remeasured++;
        _isLaidOut = false;
        return true;
    }

    /// <summary>
    /// Gives a table cell the height of its rows, which makes its lines as long, and moves its content where its alignment puts
    /// it in the width of its columns.
    /// </summary>
    internal void FillRow(LayoutBox cell, float height, string align, LayoutContext context)
    {
        if (cell.Height != height && context.OverBudget)
            context.BudgetSpent = true;
        else if (cell.Height != height)
        {
            (float width, float across) = (cell.ContentWidth, cell.Width);
            float line = Math.Max(0, height - cell.Border.Vertical - cell.Padding.Vertical);
            Enter(cell, across);
            LayoutAcross(cell, height, height, across, context, width, line);
            Leave(cell);
        }
        float free = cell.ContentWidth - Extent;
        float offset = align switch
        {
            "middle" => cell.Style.Snap(free / 2),
            "bottom" => free,
            _ => 0,
        };
        if (offset > 0)
            TableLayout.ShiftContent(cell, offset);
    }

    // How long the lines of the box are if its own sizes do not count.
    private static float ContentLength(LayoutBox box, float line, LayoutContext context)
    {
        (float min, float max) = BlockLayout.ContentIntrinsic(box, context);
        ComputedStyle style = box.Style;
        float edges = style.BorderWidths().Horizontal + style.PaddingEdges(box.Crossing!.EdgeBasis).Horizontal;
        return Math.Min(Math.Max(min, line - edges), max);
    }

    // In the box's own frame, where the container's height is a width. A picture's percentages are of a given height alone.
    private void LayoutAcross(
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
            ComputedStyle style = box.Style;
            BoxEdges border = style.BorderWidths();
            BoxEdges padding = style.PaddingEdges(EdgeBasis);
            float across =
                border.Horizontal + padding.Horizontal + (style.Margin(1, EdgeBasis) ?? 0) + (style.Margin(3, EdgeBasis) ?? 0);
            float down =
                border.Vertical + padding.Vertical + (style.Margin(0, EdgeBasis) ?? 0) + (style.Margin(2, EdgeBasis) ?? 0);
            (float width, float height) = BlockLayout.ReplacedSize(
                box,
                givenLine,
                cbHeight,
                line - across,
                context,
                width: contentWidth,
                height: contentHeight,
                availableDown: !style.Flow.IsVertical ? null
                    : cbHeight is { } most ? most - down
                    : style.HasPercent(BoxStyles.Height) ? ReplacedLayout.DefaultHeight
                    : 0
            );
            (contentWidth, contentHeight) = (width, height);
        }
        else if (contentWidth is null && contentHeight is not null && box.Style.Ratio() is not null)
        {
            BoxEdges border = box.Style.BorderWidths();
            BoxEdges padding = box.Style.PaddingEdges(EdgeBasis);
            (float across, float down) = (border.Horizontal + padding.Horizontal, border.Vertical + padding.Vertical);
            contentWidth = BlockLayout.RatioWidth(box, contentHeight, cbHeight, across, down, context, line);
        }
        float basis = line;
        if (holder is { IsGridContainer: true } && (givenLine ?? AreaHeight) is null)
        {
            // Percentages of an item's height are of nothing until its rows have one (CSS Grid 1 §6.2).
            if (box.Style.HasPercent(BoxStyles.Width))
                contentWidth ??= ContentLength(box, line, context);
            if (!box.Style.HasPercent(BoxStyles.MaxWidth))
                basis = 0;
        }
        BlockLayout.Layout(
            box,
            basis,
            cbHeight,
            context,
            shrinkToFit: true,
            formattingRoot: true,
            contentWidth: contentWidth,
            contentHeight: contentHeight,
            heightUse: _placement is { IsOfContent: true } ? HeightUse.Indefinite : HeightUse.Definite,
            room: _placement?.Room ?? line
        );
    }

    // How long the lines of a box may be that lie across those of its container: as its height, or the most it may have, else as
    // the viewport (Chrome), which a percentage is of as well.
    private float LineLength(float? cbHeight, LayoutContext context)
    {
        if ((_placement?.Line ?? cbHeight ?? AreaHeight) is { } given)
            return given;
        if (holder is { IsGridContainer: true })
            return holder.StyledHeight ?? Endless;
        if (holder is { Part: TablePart.Cell, StyledHeight: { } least })
            return least;
        if (isLimited && holder!.Style.LengthOrNull(BoxStyles.MaxHeight, null) is { } most)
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
            Extent = box.ContentExtent;
            (box.Width, box.Height) = (box.Height, box.Width);
            box.ContentExtent = box.ContentHeight;
        }

        BoxEdges Out(BoxEdges edges) => VerticalFlow.FromPage(outer, VerticalFlow.ToPage(inner, edges));
    }
}
