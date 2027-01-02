using System.Runtime.CompilerServices;
using Darkraise.Css;
using Darkraise.Css.Values;

namespace Darkraise.Layout;

/// <summary>The positive and negative margins that collapse together (CSS 2.1 §8.3.1).</summary>
internal struct MarginSet
{
    private float _positive;
    private float _negative;

    // The highest margin of the user agent's that quirks mode drops at the edges of the body and of a table cell.
    private float _quirky;
    private bool _dropsQuirky;

    internal static MarginSet Above(LayoutBox box)
    {
        var set = default(MarginSet);
        set.Add(box.Margin.Top, box.HasQuirkyTop);
        return set;
    }

    internal static MarginSet Below(LayoutBox box)
    {
        var set = default(MarginSet);
        set.Add(box.Margin.Bottom, box.HasQuirkyBottom);
        return set;
    }

    internal readonly float Value => Math.Max(_positive, _quirky) + _negative;

    // At the end of the content of a box: without the margins it drops there.
    internal readonly float ValueAtEndOf(LayoutBox box) => box.DropsQuirkyMargins ? _positive + _negative : Value;

    // From here to the first thing that ends the set, quirky margins count nothing.
    internal MarginSet AtStartOf(LayoutBox box) => this with { _dropsQuirky = _dropsQuirky || box.DropsQuirkyMargins };

    internal void Add(float margin, bool isQuirky = false)
    {
        if (isQuirky && margin > 0)
        {
            if (!_dropsQuirky)
                _quirky = Math.Max(_quirky, margin);
            return;
        }
        _positive = Math.Max(_positive, margin);
        _negative = Math.Min(_negative, margin);
    }

    internal void Add(MarginSet other)
    {
        _positive = Math.Max(_positive, other._positive);
        _negative = Math.Min(_negative, other._negative);
        if (!_dropsQuirky)
            _quirky = Math.Max(_quirky, other._quirky);
    }
}

/// <summary>
/// The margins a block-level box gives the box it is laid out in: its top margin collapsed with those of its first
/// children, its bottom margin with its last children's, and whether all of them collapse through it (an empty box).
/// </summary>
internal readonly record struct CollapsedMargins(MarginSet Top, MarginSet Bottom, bool Through);

/// <summary>
/// The height a box is laid out at: the one given it, else its own, which percentages in it are of unless it is indefinite for
/// them; or none, so that its content alone makes it.
/// </summary>
internal enum HeightUse : byte
{
    Definite,
    Indefinite,
    None,
}

/// <summary>Block layout (CSS 2.1 §10.3.3, §10.6.3, §8.3.1): widths, heights, and block-level children stacked with collapsing margins.</summary>
internal static class BlockLayout
{
    // A box laid out, or measured for its intrinsic widths, counts as this many steps of the meter.
    private const int StepsPerLayout = 8;

    // What Layout works out before a box's content and keeps while the content is laid out. The steps around the
    // recursion are separate methods so that each level of a deep tree holds only this on the stack (D6: 256 levels
    // in 512 KiB in Debug).
    internal struct Sizing
    {
        internal float Used;
        internal float? Definite;

        // The height that percentages of the content are of.
        internal float? Basis;

        // What the box is as high as at least, with its margins (FillsViewport).
        internal float FilledHeight;
        internal float? SpecifiedHeight;

        // Whether the box has a height, also a table, whose height is only the least it has.
        internal bool AsksForHeight;
        internal float? RatioHeight;
        internal float MinHeight;
        internal float MaxHeight;
        internal float BpHeight;
        internal bool FormattingRoot;
        internal bool CanCollapseTop;
        internal bool CanCollapseBottom;

        // The min and max heights a flex or grid container's items see: a fieldset keeps its own from them, since Chrome
        // lays them out in an anonymous box inside it.
        internal bool KeepsHeights;

        // Whether content that is higher than the height makes it so: what an aspect ratio gives, or a height above a keyword's
        // min-height.
        internal bool HoldsContent;

        internal readonly (float Min, float Max) ItemHeights =>
            KeepsHeights ? (0, float.PositiveInfinity) : (MinHeight, MaxHeight);
    }

    // Lays out a block-level box whose containing block is cbWidth wide (and cbHeight high, when definite). Its
    // position is left to the caller; the box's own margins are set. A content width or height given by the caller
    // (an absolutely positioned box's) replaces the box's own; room is what floats leave of the width for the box.
    internal static CollapsedMargins Layout(
        LayoutBox box,
        float cbWidth,
        float? cbHeight,
        LayoutContext context,
        bool shrinkToFit = false,
        bool formattingRoot = false,
        float? contentWidth = null,
        float? contentHeight = null,
        HeightUse heightUse = HeightUse.Definite,
        float? room = null
    )
    {
        if (box.Crossing is { IsInside: false } crossing)
            return crossing.Layout(box, cbWidth, cbHeight, context, shrinkToFit, contentWidth, contentHeight, heightUse, room);
        if (
            context.Keeps
            && KeptLayout.TryGive(
                box,
                cbWidth,
                cbHeight,
                context,
                shrinkToFit,
                formattingRoot,
                contentWidth,
                contentHeight,
                heightUse,
                room,
                out CollapsedMargins margins
            )
        )
            return margins;
        (box.IsSettled, box.IsPlaced, box.Reached, box.LaidOutPass) = (false, false, null, context.Pass);
        if (box.IsColumnFlow && contentWidth is null)
            return ColumnLayout.Layout(box, cbWidth, cbHeight, context);
        box.DropSlices(context);
        context.BoxLayouts++;
        context.Step(StepsPerLayout);
        FloatSpace? around = context.Floats;
        FloatSpace.Level? level = Begin(
            box,
            cbWidth,
            cbHeight,
            context,
            shrinkToFit,
            formattingRoot,
            contentWidth,
            contentHeight,
            heightUse,
            room,
            out Sizing sizing,
            out MarginSet top,
            out MarginSet pending
        );
        float content;
        bool through;
        if (box.ChildrenInline)
        {
            content = InlineLayout.Layout(
                box,
                sizing.Used,
                sizing.Basis ?? (box.IsAnonymous ? cbHeight : null),
                sizing.CanCollapseTop,
                ref top,
                out through,
                out pending,
                level,
                context
            );
            if (!box.IsAnonymous && box.Style.Keyword(BoxStyles.TextBoxTrim) != "none")
                content = TrimText(box, content, context);
        }
        else if (box.Part == TablePart.Table && box.Table is not null)
        {
            content = TableLayout.Layout(
                box,
                sizing.Used,
                sizing.SpecifiedHeight,
                sizing.AsksForHeight,
                Math.Max(sizing.MinHeight, sizing.RatioHeight ?? 0),
                context
            );
            through = false;
        }
        else if (box.IsFlexContainer)
        {
            (float least, float most) = sizing.ItemHeights;
            content = FlexLayout.Layout(box, sizing.Used, sizing.Definite, least, most, sizing.HoldsContent, context);
            through = false;
        }
        else if (box.IsGridContainer)
        {
            (float least, float most) = sizing.ItemHeights;
            content = GridLayout.Layout(box, sizing.Used, sizing.Definite, least, most, context);
            through = false;
        }
        else if (level is not null)
            content = FloatLayout.LayoutChildren(level, sizing.Used, sizing.Basis, out through, out pending, context);
        else
            content = LayoutChildren(
                box,
                sizing.Used,
                sizing.Basis,
                sizing.CanCollapseTop,
                ref top,
                out through,
                out pending,
                context
            );
        End(box, ref sizing, content, through, in top, pending, level, context, out margins);
        context.Floats = around;
        if (context.Keeps)
            KeptLayout.Keep(
                box,
                cbWidth,
                cbHeight,
                context,
                shrinkToFit,
                formattingRoot,
                contentWidth,
                contentHeight,
                heightUse,
                room,
                in margins
            );
        return margins;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static FloatSpace.Level? Begin(
        LayoutBox box,
        float cbWidth,
        float? cbHeight,
        LayoutContext context,
        bool shrinkToFit,
        bool formattingRoot,
        float? contentWidth,
        float? contentHeight,
        HeightUse heightUse,
        float? room,
        out Sizing sizing,
        out MarginSet top,
        out MarginSet pending
    )
    {
        sizing = Size(box, cbWidth, cbHeight, context, shrinkToFit, formattingRoot, contentWidth, contentHeight, heightUse, room);
        top = MarginSet.Above(box).AtStartOf(box);
        pending = default;
        if (box.Legend is { } legend)
            PlaceLegend(box, legend, ref sizing, context);
        if (box.HasColumns)
            ColumnLayout.Limit(box, sizing.SpecifiedHeight, sizing.MaxHeight);
        return context.Floats is null && !box.HoldsFloats ? null : FloatLayout.Enter(box, cbWidth, in sizing, context);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void End(
        LayoutBox box,
        ref Sizing sizing,
        float content,
        bool through,
        in MarginSet top,
        MarginSet pending,
        FloatSpace.Level? level,
        LayoutContext context,
        out CollapsedMargins margins
    )
    {
        if (level is { IsRoot: true })
            FloatLayout.EndRoot(level, ref content, ref pending);
        if (sizing.FilledHeight > 0)
            Fill(ref sizing, box, top, pending, level);
        margins = Finish(box, in sizing, content, through, top, pending, context);
        if (level is { IsRoot: false })
            level.Space.Close(level, margins);
    }

    // text-box-trim (CSS Inline 3 §5.1): the box starts and ends at an edge of the letters in its first and last line instead of
    // at those of the lines. Of a box that holds blocks nothing is trimmed.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static float TrimText(LayoutBox box, float content, LayoutContext context)
    {
        if (box.Lines is not { Count: > 0 } lines || lines[0].Block is not null || lines[^1].Block is not null)
            return content;
        ComputedStyle style = box.Style;
        FontInfo font = context.FontOf(style);
        string trim = style.Keyword(BoxStyles.TextBoxTrim);
        (string over, string under) = style.Get(BoxStyles.TextBoxEdge) is CssValueList { Items: [CssKeyword a, CssKeyword b] }
            ? (a.Name, b.Name)
            : ("text", "text");
        // As in Chrome a central baseline is here exactly in the middle of the letters, also where the line's is rounded.
        float ascent = InlineOrientations.HasCentralBaseline(box) ? (font.Ascent + font.Descent) / 2 : font.Ascent;
        // The lines of vertical-lr follow each other from the side under their letters.
        bool isMirrored = box.Flow.Mode == WritingMode.VerticalLr;
        float above = trim == "trim-end" ? 0 : RoomOf(lines[0], isOver: !isMirrored);
        float below = trim == "trim-start" ? 0 : RoomOf(lines[^1], isOver: isMirrored);
        if (above != 0)
            TableLayout.ShiftContent(box, -above);
        return Math.Max(0, content - above - below);

        float RoomOf(LineBox line, bool isOver)
        {
            float baseline = isMirrored ? line.Top + line.Height - line.Baseline : line.Baseline - line.Top;
            float top = baseline - ascent;
            if (!isOver)
                return line.Height - top - font.Ascent - (under == "text" ? font.Descent : 0);
            return top
                + font.Ascent
                - over switch
                {
                    "cap" => style.Snap(font.Metrics.CapHeight),
                    "ex" => style.Snap(font.Metrics.XHeight),
                    _ => font.Ascent,
                };
        }
    }

    // The border-box width a formatting context root takes in the room beside floats.
    internal static float WidthIn(LayoutBox box, float cbWidth, float? cbHeight, float room, LayoutContext context)
    {
        if (box.Crossing is { IsInside: false })
        {
            Layout(box, cbWidth, cbHeight, context, room: room);
            return box.Width;
        }
        Size(box, cbWidth, cbHeight, context, false, true, null, null, HeightUse.Definite, room);
        return box.Width;
    }

    // Widths and margins (set on the box), and what the heights need.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Sizing Size(
        LayoutBox box,
        float cbWidth,
        float? cbHeight,
        LayoutContext context,
        bool shrinkToFit,
        bool formattingRoot,
        float? contentWidth,
        float? contentHeight,
        HeightUse heightUse,
        float? room
    )
    {
        ComputedStyle style = box.Style;
        bool anonymous = box.IsAnonymous;
        bool ofContent = heightUse == HeightUse.None;
        StyledHeights.Give(box, cbHeight, heightUse == HeightUse.Definite ? contentHeight : null, context);
        float edgeBasis = box.Crossing?.EdgeBasis ?? cbWidth;
        BoxEdges border = TableLayout.BorderOf(box);
        BoxEdges padding = TableLayout.PaddingOf(box, edgeBasis);
        // Table-internal boxes have no margins.
        bool noMargins = anonymous || box.Part is TablePart.Cell or TablePart.Row or TablePart.RowGroup;
        float? marginLeft = noMargins ? 0 : style.Margin(3, edgeBasis);
        float? marginRight = noMargins ? 0 : style.Margin(1, edgeBasis);
        float marginTop = noMargins ? 0 : style.Margin(0, edgeBasis) ?? 0;
        float marginBottom = noMargins ? 0 : style.Margin(2, edgeBasis) ?? 0;
        float bpWidth = border.Horizontal + padding.Horizontal;
        float bpHeight = border.Vertical + padding.Vertical;
        bool borderBox = !anonymous && style.IsBorderBox();
        double? ratio = anonymous || box.Replaced != ReplacedKind.None ? null : style.Ratio();

        float available = (room ?? cbWidth) - (marginLeft ?? 0) - (marginRight ?? 0) - bpWidth;
        bool followsHeight = contentWidth is null && ratio is not null && box.Justify is not { Stretches: true };
        float? ratioWidth = followsHeight ? RatioWidth(box, null, cbHeight, bpWidth, bpHeight, context, cbWidth) : null;
        float? specified =
            contentWidth
            ?? ratioWidth
            ?? (anonymous ? null : ContentWidth(box, BoxStyles.Width, cbWidth, available, bpWidth, borderBox, context));
        float? replacedHeight = null;
        // A replaced box given a width (a flex item's) takes the height its ratio gives that width.
        if (box.Replaced != ReplacedKind.None)
        {
            (float replacedW, float replacedH) = ReplacedSize(box, cbWidth, cbHeight, available, context, contentWidth);
            (specified, replacedHeight) = (contentWidth ?? replacedW, replacedH);
        }
        float width;
        if (box.Part == TablePart.Table)
        {
            width = TableLayout.ContentWidth(box, specified, available, cbWidth, bpWidth, context);
            if (followsHeight && specified is null && style.IsAuto(BoxStyles.Width))
            {
                (float narrowest, float widest) = RatioLimits(box, cbHeight, bpWidth, bpHeight);
                float limited = Math.Max(narrowest, Math.Min(width, widest));
                if (limited != width)
                    width = TableLayout.ContentWidth(box, limited, available, cbWidth, bpWidth, context);
            }
            specified = width;
        }
        else if (specified is { } given)
            width = given;
        else if (shrinkToFit || box.FitsContent || box.Justify is { FitsContent: true })
        {
            (float min, float max) = ContentIntrinsic(box, context);
            width = Math.Min(Math.Max(min, available), max);
            if (!shrinkToFit)
                specified = width;
        }
        else
            width = Math.Max(0, available);
        if (followsHeight && ratioWidth is null && box.Part == TablePart.None && style.IsAuto(BoxStyles.Width))
        {
            (float narrowest, float widest) = RatioLimits(box, cbHeight, bpWidth, bpHeight);
            float limited = Math.Max(narrowest, Math.Min(width, widest));
            if (limited != width)
                specified = width = limited;
        }
        // A table's width and a cell's (its columns') are final.
        float used =
            anonymous || box.Part is TablePart.Table or TablePart.Cell
                ? width
                : ClampWidth(box, width, cbWidth, available, bpWidth, borderBox, context);

        bool isRightToLeft = box.OuterFlow.IsRightToLeft;
        (float? marginStart, float? marginEnd) = isRightToLeft ? (marginRight, marginLeft) : (marginLeft, marginRight);
        if (shrinkToFit)
        {
            marginStart ??= 0;
            marginEnd ??= 0;
        }
        else if (specified is not null || used != width)
        {
            float free = (room ?? cbWidth) - used - bpWidth;
            if (marginStart is null && marginEnd is null)
            {
                marginStart = free >= 0 ? style.Snap(free / 2) : 0;
                marginEnd = free - marginStart;
            }
            else if (marginStart is null)
            {
                marginStart = Math.Max(0, free - marginEnd!.Value);
                // The place of a box is told from its left margin, which here has to take what sticks out.
                if (isRightToLeft)
                    marginEnd = free - marginStart;
            }
            else
                marginEnd = free - marginStart.Value;
        }
        else
        {
            marginStart ??= 0;
            marginEnd = (room ?? cbWidth) - used - bpWidth - marginStart.Value;
        }

        box.Border = border;
        box.Padding = padding;
        box.Margin = isRightToLeft
            ? new BoxEdges(marginTop, marginStart.Value, marginBottom, marginEnd.Value)
            : new BoxEdges(marginTop, marginEnd.Value, marginBottom, marginStart.Value);
        box.Width = used + bpWidth;

        // Heights: a percentage needs a definite containing block height.
        float? specifiedHeight =
            anonymous ? (box.HidesContent ? 0 : null)
            : ofContent ? null
            : style.LengthOrNull(BoxStyles.Height, cbHeight);
        // A cell's height in quirks mode is that of its border box.
        if (specifiedHeight is { } h && (borderBox || context.IsQuirky && box.Part == TablePart.Cell))
            specifiedHeight = Math.Max(0, h - bpHeight);
        specifiedHeight = contentHeight ?? replacedHeight ?? specifiedHeight;
        float? ratioHeight =
            specifiedHeight is null && !ofContent && ratio is { } r
                // As in Chrome a table's ratio is that of its width without its edges.
                ? style.Transfer(box.Part == TablePart.Table ? Math.Max(0, used - bpWidth) : used, 1 / r, bpHeight, bpWidth)
                : null;
        // The auto rows of a grid stretch into its min-height, which makes that part of its content's height. A cell has no
        // least or most height in Chrome.
        float minHeight =
            anonymous || box.Part == TablePart.Cell || ofContent && !box.IsGridContainer
                ? 0
                : Math.Max(0, Adjust(style.LengthOrNull(BoxStyles.MinHeight, cbHeight), borderBox, bpHeight) ?? 0);
        float maxHeight =
            anonymous || box.Part == TablePart.Cell || ofContent
                ? float.PositiveInfinity
                : Adjust(style.LengthOrNull(BoxStyles.MaxHeight, cbHeight), borderBox, bpHeight) ?? float.PositiveInfinity;
        if (specifiedHeight is null && box.ContainsHeight())
        {
            float empty = box.IsGridContainer ? GridLayout.EmptyHeight(box, used, context) : 0;
            // A height from a ratio grows with such an empty grid alone.
            if (ratioHeight is null)
                specifiedHeight = empty;
            else if (HoldsContent(box))
                ratioHeight = Math.Max(ratioHeight.Value, empty);
        }
        bool asksForHeight = specifiedHeight is not null;
        // A table's and a cell's height is a minimum (CSS 2.1 §17.5.3).
        if (box.Part is TablePart.Table or TablePart.Cell && contentHeight is null && specifiedHeight is { } least)
        {
            minHeight = Math.Max(minHeight, box.Part == TablePart.Table ? Math.Min(least, maxHeight) : least);
            specifiedHeight = null;
        }
        if (box.Part == TablePart.Table)
        {
            ratioHeight = ratioHeight is { } tall ? Math.Min(tall, maxHeight) : null;
            maxHeight = float.PositiveInfinity;
        }
        // A flex or grid container still fills a height that is indefinite for its content.
        bool indefiniteHeight = heightUse == HeightUse.Indefinite;
        if (indefiniteHeight && specifiedHeight is { } fixedHeight)
            minHeight = maxHeight = fixedHeight;
        float? definite =
            indefiniteHeight ? null
            : specifiedHeight is { } sh ? Math.Max(minHeight, Math.Min(sh, maxHeight))
            : ratioHeight is { } rh ? Math.Max(minHeight, Math.Min(rh, maxHeight))
            : null;
        box.DefiniteHeight = anonymous && contentHeight is null ? cbHeight : definite;
        // What a replaced box is laid out at follows its width, and is no height to make that from.
        if (box.Replaced == ReplacedKind.None)
            StyledHeights.Give(box, cbHeight, box.DefiniteHeight, context);
        bool root = formattingRoot || shrinkToFit || EstablishesFormattingContext(box);
        return new Sizing
        {
            Used = used,
            Definite = definite,
            Basis = definite ?? (context.IsQuirky ? QuirkyBasis(box, cbHeight, bpHeight, context) : null),
            FilledHeight =
                context.IsQuirky && specifiedHeight is null && !ofContent && FillsViewport(box)
                    ? FilledBy(box, cbHeight, context) - bpHeight
                    : 0,
            SpecifiedHeight = specifiedHeight,
            AsksForHeight = asksForHeight,
            RatioHeight = ratioHeight,
            MinHeight = minHeight,
            MaxHeight = maxHeight,
            BpHeight = bpHeight,
            FormattingRoot = root,
            KeepsHeights = IsFieldset(box) && !indefiniteHeight,
            HoldsContent =
                ratioHeight is not null && HoldsContent(box) || !anonymous && style.IsSizingKeyword(BoxStyles.MinHeight),
            CanCollapseTop = !root && border.Top == 0 && padding.Top == 0,
            CanCollapseBottom = !root && border.Bottom == 0 && padding.Bottom == 0,
        };
    }

    // In quirks mode the html and the body element are as high as the viewport at least, less the margins around them.
    private static bool FillsViewport(LayoutBox box) =>
        box is { Element.LocalName: "html" or "body", IsOutOfFlow: false, IsFloat: false } && !box.Style.OriginallyInline;

    private static float FilledBy(LayoutBox box, float? cbHeight, LayoutContext context) =>
        box.Element!.LocalName == "body" && cbHeight is { } room ? room : context.ViewportHeight;

    // Its margins are those that its first and last children gave it as well.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Fill(ref Sizing sizing, LayoutBox box, MarginSet top, MarginSet pending, FloatSpace.Level? level)
    {
        MarginSet bottom = MarginSet.Below(box);
        if (sizing.CanCollapseBottom)
            bottom.Add(pending);
        float above = level is { Top: { } own, Parent: { } parent } ? own - parent.Box.ContentTop : top.Value;
        sizing.MinHeight = Math.Max(sizing.MinHeight, sizing.FilledHeight - above - bottom.Value);
    }

    // And a percentage height is one of the first box around it that has a height, an automatic one passed over; no cell is.
    private static float? QuirkyBasis(LayoutBox box, float? cbHeight, float bpHeight, LayoutContext context)
    {
        if (
            box.IsAnonymous
            || box.IsOutOfFlow
            || box.HasItems
            || box.Part != TablePart.None
            || !box.Style.IsAuto(BoxStyles.Height)
        )
            return null;
        if (!FillsViewport(box))
            return cbHeight;
        return Math.Max(
            0,
            FilledBy(box, cbHeight, context)
                - box.Style.Margin(0, 0).GetValueOrDefault()
                - box.Style.Margin(2, 0).GetValueOrDefault()
                - bpHeight
        );
    }

    // The content width an aspect ratio gives an auto or keyword width from a definite height, the given one or the style's;
    // null without either. Under an auto minimum it is a box's min-content width at least (CSS Sizing 4 §4.2), not a field's.
    // A percentage is auto while the containing block has no width.
    internal static float? RatioWidth(
        LayoutBox box,
        float? contentHeight,
        float? cbHeight,
        float bpWidth,
        float bpHeight,
        LayoutContext context,
        float? cbWidth
    )
    {
        ComputedStyle style = box.Style;
        contentHeight ??= Adjust(style.LengthOrNull(BoxStyles.Height, cbHeight), style.IsBorderBox(), bpHeight);
        bool auto =
            style.LengthOrNull(BoxStyles.Width, cbWidth) is null && style.IsAuto(BoxStyles.Width)
            || (cbWidth is null && style.HasPercent(BoxStyles.Width));
        if (style.Ratio() is not { } ratio || !auto || contentHeight is not { } height)
            return null;
        float width = style.Transfer(ClampHeight(style, height, cbHeight, bpHeight), ratio, bpWidth, bpHeight);
        return box.Replaced == ReplacedKind.None ? AtLeastContent(box, width, context) : width;
    }

    // A width from an aspect ratio has the content's least width as its automatic minimum (CSS Sizing 4 §5.1.1).
    internal static float AtLeastContent(LayoutBox box, float ratioWidth, LayoutContext context) =>
        box.Style.IsAuto(BoxStyles.MinWidth) && !box.IsScrollContainer
            ? Math.Max(ratioWidth, ContentIntrinsic(box, context).Min)
            : ratioWidth;

    // What an aspect ratio makes of the min and max heights: limits of a width that follows no height.
    internal static (float Min, float Max) RatioLimits(LayoutBox box, float? cbHeight, float bpWidth, float bpHeight)
    {
        ComputedStyle style = box.Style;
        if (style.Ratio() is not { } ratio)
            return (0, float.PositiveInfinity);
        float? Limit(CssProperty property) =>
            Adjust(style.LengthOrNull(property, cbHeight), style.IsBorderBox(), bpHeight) is { } height
                ? style.Transfer(height, ratio, bpWidth, bpHeight)
                : null;
        // A border box is as high as its padding and borders at least.
        float least = Limit(BoxStyles.MinHeight) ?? style.Transfer(0, ratio, bpWidth, bpHeight);
        return (least, Limit(BoxStyles.MaxHeight) ?? float.PositiveInfinity);
    }

    // The same for the lines of a vertical box, whose length is its height: what the min and max widths make of it.
    internal static (float Min, float Max) RatioLineLimits(LayoutBox box, float cbWidth, float bpWidth, float bpHeight)
    {
        ComputedStyle style = box.Style;
        double ratio = 1 / style.Ratio()!.Value;
        float? Limit(CssProperty property) =>
            Adjust(style.LengthOrNull(property, cbWidth), style.IsBorderBox(), bpWidth) is { } width
                ? style.Transfer(width, ratio, bpHeight, bpWidth)
                : null;
        float least = Limit(BoxStyles.MinWidth) ?? style.Transfer(0, ratio, bpHeight, bpWidth);
        return (least, Limit(BoxStyles.MaxWidth) ?? float.PositiveInfinity);
    }

    internal static float ClampHeight(ComputedStyle style, float height, float? cbHeight, float bpHeight)
    {
        bool borderBox = style.IsBorderBox();
        height = Math.Min(height, Adjust(style.LengthOrNull(BoxStyles.MaxHeight, cbHeight), borderBox, bpHeight) ?? height);
        return Math.Max(height, Adjust(style.LengthOrNull(BoxStyles.MinHeight, cbHeight), borderBox, bpHeight) ?? 0);
    }

    // A fieldset's rendered legend: shrink-to-fit at the content box's inline start, in the block-start border, which is
    // centred on it when it is taller (the space past the border is added to the padding) and centres it otherwise.
    // That space comes out of every height the fieldset is given. Chrome drops the legend's top margin.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void PlaceLegend(LayoutBox box, LayoutBox legend, ref Sizing sizing, LayoutContext context)
    {
        Layout(legend, sizing.Used, null, context, shrinkToFit: true, formattingRoot: true);
        // Auto margins take the free width as a block's do.
        ComputedStyle style = legend.Style;
        (int start, int end) = box.Flow.IsRightToLeft ? (1, 3) : (3, 1);
        bool autoStart = style.Margin(start, sizing.Used) is null;
        float share = autoStart && style.Margin(end, sizing.Used) is null ? 0.5f : 1;
        float free = autoStart ? Math.Max(0, sizing.Used - legend.Width - legend.Margin.Horizontal) * share : 0;
        legend.X = box.Flow.IsRightToLeft
            ? box.ContentLeft + sizing.Used - free - legend.Margin.Right - legend.Width
            : box.ContentLeft + legend.Margin.Left + free;
        float border = box.Border.Top;
        legend.Y = Math.Max(0, box.Style.Snap((border - legend.Height) / 2));
        float space = legend.Y + legend.Height + legend.Margin.Bottom;
        if (space <= border)
        {
            box.DecorationShift = 0;
            box.LegendSpace = 0;
            return;
        }
        float extra = space - border;
        box.LegendSpace = extra;
        box.DecorationShift = Math.Max(0, box.Style.Snap((legend.Height - border) / 2));
        box.Padding = box.Padding with { Top = box.Padding.Top + extra };
        sizing.BpHeight += extra;
        sizing.SpecifiedHeight = box.LessLegend(sizing.SpecifiedHeight);
        sizing.RatioHeight = box.LessLegend(sizing.RatioHeight);
        sizing.MinHeight = Math.Max(0, sizing.MinHeight - extra);
        sizing.MaxHeight = Math.Max(0, sizing.MaxHeight - extra);
        box.DefiniteHeight = sizing.Definite = box.LessLegend(sizing.Definite);
        sizing.Basis = sizing.Definite ?? sizing.Basis;
        sizing.CanCollapseTop = false;
    }

    // The height, the bottom margins and whether the margins collapse through the box, once its content is laid out.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static CollapsedMargins Finish(
        LayoutBox box,
        in Sizing sizing,
        float content,
        bool through,
        MarginSet top,
        MarginSet pending,
        LayoutContext context
    )
    {
        if (box.Marker is not null)
            through &= !ListMarkers.MakeRoom(box, ref content, context);
        float after = pending.ValueAtEndOf(box);
        float extent = content + after;
        if (box.ContainsHeight())
            (content, after, pending) = (
                box.IsGridContainer ? GridLayout.EmptyHeight(box, box.ContentWidth, context) : 0,
                0,
                default
            );
        through &= box.Replaced == ReplacedKind.None;
        float inner = sizing.CanCollapseBottom ? content : content + after;
        box.ContentExtent = inner;
        float? specifiedHeight = sizing.SpecifiedHeight;
        float height =
            specifiedHeight
            ?? (
                sizing.RatioHeight is not { } ratioH ? content
                : HoldsContent(box) ? Math.Max(ratioH, inner)
                : ratioH
            );
        // As in Chrome, a table is never lower than its rows, whatever gives it its height.
        if (box.Part == TablePart.Table)
            height = Math.Max(height, content);
        (float least, float most) = (sizing.MinHeight, sizing.MaxHeight);
        // A sizing keyword (CSS Sizing 3 §5.2) as a limit is the content's height, or the one that a ratio gives the width.
        if (
            !box.IsAnonymous && (box.Style.IsSizingKeyword(BoxStyles.MaxHeight) || box.Style.IsSizingKeyword(BoxStyles.MinHeight))
        )
        {
            float natural =
                box.Replaced == ReplacedKind.None && box.Part != TablePart.Table && box.Style.Ratio() is { } ratio
                    ? box.Style.Transfer(
                        box.Width - box.Border.Horizontal - box.Padding.Horizontal,
                        1 / ratio,
                        sizing.BpHeight,
                        box.Border.Horizontal + box.Padding.Horizontal
                    )
                    : inner;
            if (box.Style.IsSizingKeyword(BoxStyles.MaxHeight))
                most = Math.Min(most, natural);
            if (box.Style.IsSizingKeyword(BoxStyles.MinHeight))
                least = Math.Max(least, natural);
        }
        float clamped = Math.Max(least, Math.Min(height, most));
        box.Height = clamped + sizing.BpHeight;

        MarginSet bottom = MarginSet.Below(box);
        bool autoHeight = specifiedHeight is null && sizing.RatioHeight is null && clamped == content;
        // Bottom margins of the last children collapse with the box's own, or stay inside it.
        if (sizing.CanCollapseBottom && autoHeight)
            bottom.Add(pending);
        else if (autoHeight && after != 0)
        {
            clamped = Math.Max(sizing.MinHeight, Math.Min(inner, sizing.MaxHeight));
            box.Height = clamped + sizing.BpHeight;
        }
        if (ContentShift(box, box.ContainsHeight() ? extent : inner) is not 0 and var shift)
            TableLayout.ShiftContent(box, shift);
        ListMarkers.PlaceOutside(box, context);
        // An empty box with no height, border or padding: its margins collapse through it (CSS 2.1 §8.3.1).
        through &=
            !sizing.FormattingRoot
            && sizing.BpHeight == 0
            && clamped == 0
            && sizing.MinHeight == 0
            && specifiedHeight is null or 0
            && sizing.RatioHeight is null;
        return new CollapsedMargins(top, bottom, through);
    }

    // How far a block container's content moves down in a height that is not its own: to the middle of a button, else where
    // align-content puts it, by its start where it is too high unless that is called unsafe.
    private static float ContentShift(LayoutBox box, float extent)
    {
        bool cell = box.Part is TablePart.Table or TablePart.RowGroup or TablePart.Row or TablePart.Cell;
        if (box.IsAnonymous || box.HasItems || box.Replaced != ReplacedKind.None || cell)
            return 0;
        float room = box.ContentHeight - extent;
        string? align = box.IsButton ? "middle" : box.Style.BlockAlignment();
        if (
            room < 0
            && (box.IsButton || !box.Style.Keyword(BoxStyles.AlignContent).StartsWith("unsafe ", StringComparison.Ordinal))
        )
            return 0;
        return align switch
        {
            "middle" => new LayoutUnits(box.Style).Part(room, 2),
            "bottom" => room,
            _ => 0,
        };
    }

    // Whether an automatic minimum height keeps the height an aspect ratio gives a box from cutting its content.
    private static bool HoldsContent(LayoutBox box) =>
        !box.IsScrollContainer && box.Style.IsAuto(BoxStyles.MinHeight) && box.Style.IsAuto(BoxStyles.Height);

    // Stacks block-level children; returns the content height.
    private static float LayoutChildren(
        LayoutBox box,
        float width,
        float? definiteHeight,
        bool canCollapseTop,
        ref MarginSet top,
        out bool allThrough,
        out MarginSet pending,
        LayoutContext context
    )
    {
        float contentTop = box.ContentTop;
        float cursor = contentTop;
        pending = default(MarginSet).AtStartOf(box);
        bool atStart = true;
        allThrough = true;
        foreach (LayoutBox child in box.Children)
        {
            if (ReferenceEquals(child, box.Legend))
                continue;
            // An out-of-flow box only notes where it would have started; Positioning lays it out.
            if (child.IsOutOfFlow)
            {
                (float left, float right) = (box.ContentLeft, box.ContentLeft + width);
                if (child.Style.OriginallyInline)
                    left = right = left + InlineLayout.EmptyLineStart(box.Style, width);
                Positioning.NoteStatic(
                    child,
                    left,
                    right,
                    atStart && canCollapseTop ? cursor : cursor + pending.Value,
                    box.Flow.IsRightToLeft
                );
                continue;
            }
            CollapsedMargins margins = Layout(child, width, definiteHeight, context);
            child.X = box.ContentLeft + child.Margin.Left;
            if (child.Justify is not null)
                child.X += JustifyOffset(child, width);
            if (margins.Through)
            {
                MarginSet before = pending;
                before.Add(margins.Top);
                child.Y = atStart && canCollapseTop ? cursor : cursor + before.Value;
                pending.Add(margins.Top);
                pending.Add(margins.Bottom);
                continue;
            }
            allThrough = false;
            MarginSet combined = pending;
            combined.Add(margins.Top);
            if (atStart && canCollapseTop)
            {
                top.Add(combined);
                child.Y = cursor;
            }
            else
                child.Y = cursor + combined.Value;
            cursor = child.Y + child.Height;
            pending = margins.Bottom;
            atStart = false;
        }
        if (atStart && canCollapseTop)
        {
            top.Add(pending);
            pending = default;
        }
        return Math.Max(0, cursor - contentTop);
    }

    // How far justify-self moves a box from where its margins put it. The margin at the container's end holds what is left of
    // the width, so it is counted from the start: to the right, or to the left. An auto margin has taken what is left.
    internal static float JustifyOffset(LayoutBox child, float width)
    {
        (StaticEdge edge, bool isSafe, _, _, EdgeBasis basis) = child.Justify!.Value;
        ComputedStyle style = child.Style;
        if (style.Margin(3, width) is not { } left || style.Margin(1, width) is not { } right)
            return 0;
        float free = width - left - child.Width - right;
        if (isSafe)
            free = Math.Max(0, free);
        bool isRightToLeft = child.OuterFlow.IsRightToLeft;
        if (basis == EdgeBasis.Physical && isRightToLeft || basis == EdgeBasis.Own && child.Flow != child.OuterFlow)
            edge = edge.Opposite();
        float offset = edge switch
        {
            StaticEdge.Center => new LayoutUnits(style).Part(free, 2),
            StaticEdge.End => free,
            _ => 0,
        };
        return isRightToLeft ? -offset : offset;
    }

    // A calc() can come to less than nothing, which a length alone cannot.
    private static float? Adjust(float? value, bool borderBox, float bp) =>
        value is { } v ? Math.Max(0, borderBox ? v - bp : v) : null;

    internal static float ClampWidth(
        LayoutBox box,
        float width,
        float cbWidth,
        float available,
        float bp,
        bool borderBox,
        LayoutContext context
    )
    {
        float max = ContentWidth(box, BoxStyles.MaxWidth, cbWidth, available, bp, borderBox, context) ?? float.PositiveInfinity;
        float min = ContentWidth(box, BoxStyles.MinWidth, cbWidth, available, bp, borderBox, context) ?? 0;
        return Math.Max(min, Math.Min(width, max));
    }

    // The content width that width, flex-basis, min-width or max-width gives a box: a length or percentage, or a sizing
    // keyword, where fit-content takes the available content width; null for auto and none.
    internal static float? ContentWidth(
        LayoutBox box,
        CssProperty property,
        float? cbWidth,
        float available,
        float bp,
        bool borderBox,
        LayoutContext context
    ) =>
        KeywordWidths(box, property, context) is var (min, max)
            ? Math.Min(Math.Max(min, available), max)
            : Adjust(box.Style.LengthOrNull(property, cbWidth), borderBox, bp);

    // What a sizing keyword (CSS Sizing 3 §3.1) is under a min-content and a max-content constraint; null for any other
    // value.
    private static (float Min, float Max)? KeywordWidths(LayoutBox box, CssProperty property, LayoutContext context)
    {
        if (!box.Style.IsSizingKeyword(property))
            return null;
        // In Chrome a table whose width is max-content takes no account of its percentage columns.
        bool isPlain =
            box.Style.Keyword(BoxStyles.Width) == "max-content"
            || property == BoxStyles.FlexBasis && box.Style.Keyword(property) == "max-content";
        (float min, float max) =
            isPlain && box.Table is not null
                ? TableLayout.Intrinsic(box, context, countsPercents: false)
                : OwnIntrinsic(box, context);
        return box.Style.Keyword(property) switch
        {
            "min-content" => (min, min),
            "max-content" => (max, max),
            _ => (min, max),
        };
    }

    private static bool IsFieldset(LayoutBox box) => box.Element is { LocalName: "fieldset" };

    // A block formatting context root: margins do not collapse through its edges.
    internal static bool EstablishesFormattingContext(LayoutBox box)
    {
        if (box.Crossing is not null)
            return true;
        if (box.IsAnonymous)
            return box.HidesContent || box.IsColumnFlow;
        ComputedStyle style = box.Style;
        return box.IsScrollContainer
            || box.HasColumns
            || box.FitsContent
            || IsFieldset(box)
            || style.BlockAlignment() is not null
            || box.IsQueryContainer()
            || box.ContainsLayoutOrPaint()
            || style.Keyword(BoxStyles.Display)
                is "flow-root"
                    or "flex"
                    or "grid"
                    or "table"
                    or "table-cell"
                    or "table-caption"
                    or "-webkit-box"
                    or "inline-block"
                    or "inline-flex"
                    or "inline-grid"
                    or "inline-table"
                    or "-webkit-inline-box"
            || style.Keyword(BoxStyles.Position) is "absolute" or "fixed";
    }

    // Whether a percentage of the box's height, which a definite height changes, sizes or moves something in it: the height, min-height
    // or max-height of a box it is the containing block of (a child, or one inside its inline boxes and anonymous blocks), a
    // column item's flex basis, a grid's row, the gap between rows or what the columns of a flow take. A column's height makes
    // those of its items definite too.
    internal static bool HoldsPercentHeight(LayoutBox box)
    {
        bool column = box.IsFlexContainer && box.Style.Keyword(BoxStyles.FlexDirection) is "column" or "column-reverse";
        bool hasRowGaps =
            column || box.IsGridContainer || box.IsFlexContainer && box.Style.Keyword(BoxStyles.FlexWrap) != "nowrap";
        if (hasRowGaps && box.Style.HasPercent(BoxStyles.RowGap))
            return true;
        if (box.IsGridContainer && box.Style.HasPercentRow())
            return true;
        foreach (LayoutBox child in box.Children)
        {
            if (child.IsColumnFlow)
                return true;
            if (child is { IsAnonymous: false, IsOutOfFlow: false, Element: not null } && child.Style.HasPercentShift())
                return true;
            if (
                child.Kind is BoxKind.Block or BoxKind.Atomic
                && !child.IsAnonymous
                && (child.Style.HasPercentHeight() || (column && child.Style.IsPartOfHeight(BoxStyles.FlexBasis)))
            )
                return true;
            if (
                (child.IsAnonymous || child.Kind == BoxKind.Inline || (column && !child.IsOutOfFlow)) && HoldsPercentHeight(child)
            )
                return true;
        }
        return false;
    }

    // An atomic inline: shrink-to-fit width, its own formatting context, and its baseline.
    internal static void LayoutAtomic(LayoutBox box, float cbWidth, float? cbHeight, LayoutContext context)
    {
        Layout(box, cbWidth, cbHeight, context, shrinkToFit: true);
        SetBaseline(box, context);
    }

    // Apart from the layout, which nests as boxes do.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void SetBaseline(LayoutBox box, LayoutContext context)
    {
        if (box.Crossing is { } crossing)
        {
            box.Baseline = crossing.Baseline(box, isFirst: false, context);
            return;
        }
        if (ListMarkers.HasMargins(box))
            box.Margin = ListMarkers.InsideSymbolMargins(box);
        // A button with no line of text sits on its content box's bottom edge.
        box.Baseline =
            box.Replaced != ReplacedKind.None ? ReplacedLayout.Baseline(box, context)
            // A scroll container's baseline is its bottom margin edge for a block container alone (CSS 2.1 §10.8.1);
            // a flex or grid container keeps its items'.
            : box.IsButton ? LastBaseline(box, context) ?? box.Height - box.Border.Bottom - box.Padding.Bottom
            : box.HasContainerBaseline ? FirstBaseline(box, context)
            : box.IsScrollContainer ? null
            : LastBaseline(box, context);
    }

    // A replaced box's used content size, its specified and min and max sizes made content sizes; those of an axis whose size is
    // left out are read as auto.
    internal static (float Width, float Height) ReplacedSize(
        LayoutBox box,
        float? cbWidth,
        float? cbHeight,
        float available,
        LayoutContext context,
        float? width = null,
        CssProperty? leftOut = null,
        float? height = null,
        float? availableDown = null
    )
    {
        ComputedStyle style = box.Style;
        BoxEdges border = style.BorderWidths();
        BoxEdges padding = style.PaddingEdges(box.Crossing?.EdgeBasis ?? cbWidth);
        float bpWidth = border.Horizontal + padding.Horizontal;
        float bpHeight = border.Vertical + padding.Vertical;
        bool borderBox = style.IsBorderBox();
        float? Across(CssProperty property) =>
            leftOut != BoxStyles.Width && Adjust(style.LengthOrNull(property, cbWidth), borderBox, bpWidth) is { } v
                ? Math.Max(0, v)
                : null;
        float? Down(CssProperty property) =>
            leftOut != BoxStyles.Height && Adjust(style.LengthOrNull(property, cbHeight), borderBox, bpHeight) is { } v
                ? Math.Max(0, v)
                : null;
        return ReplacedLayout.Size(
            box,
            context,
            width ?? Across(BoxStyles.Width),
            height ?? Down(BoxStyles.Height),
            available,
            (Across(BoxStyles.MinWidth) ?? 0, Across(BoxStyles.MaxWidth) ?? float.PositiveInfinity),
            (Down(BoxStyles.MinHeight) ?? 0, Down(BoxStyles.MaxHeight) ?? float.PositiveInfinity),
            (bpWidth, bpHeight),
            availableDown
        );
    }

    // The baseline of a box's first line, from its border-box top, through its first block children; null without one. That of a
    // scroll container lies within it, wherever the line is.
    internal static float? FirstBaseline(LayoutBox box, LayoutContext context)
    {
        if (box.IsStale)
            return box.Item!.MeasuredBaseline;
        if (box.Crossing is { IsInside: false } crossing)
            return crossing.Baseline(box, isFirst: true, context);
        if (box.Replaced != ReplacedKind.None)
            return ReplacedLayout.BlockBaseline(box, first: true, context);
        if (box.HidesBaseline())
            return null;
        float? baseline = box.HasContainerBaseline ? box.ContainerBaseline : FirstLineBaseline(box, context);
        return box.IsScrollContainer && baseline is { } inside ? Math.Max(0, Math.Min(inside, box.Height)) : baseline;
    }

    internal static float? FirstLineBaseline(LayoutBox box, LayoutContext context)
    {
        if (box.ChildrenInline)
        {
            foreach (LineBox line in box.Lines ?? [])
                if (line.Block is { } block)
                {
                    if (FirstBaseline(block, context) is { } inside)
                        return LayoutBox.FlowY(block) + inside;
                }
                else if (line.Height > 0)
                    return line.Baseline;
            return null;
        }
        foreach (LayoutBox child in box.Children)
            if (child.IsBlockLevel && !ReferenceEquals(child, box.Legend) && FirstBaseline(child, context) is { } baseline)
                return LayoutBox.FlowY(child) + baseline;
        return null;
    }

    // The baseline an inline-block has from its content (CSS 2.1 §10.8.1), from the box's border-box top: that of its last line
    // box, or null without one. As in Chrome a flex or grid container in it gives its first, a scroll container its bottom margin
    // edge, and a table none.
    internal static float? LastBaseline(LayoutBox box, LayoutContext context)
    {
        if (box.Crossing is { IsInside: false } crossing)
            return crossing.Baseline(box, isFirst: false, context);
        if (box.Replaced != ReplacedKind.None)
            return ReplacedLayout.BlockBaseline(box, first: false, context);
        if (box.HidesBaseline())
            return null;
        if (box.HasContainerBaseline)
            return FirstBaseline(box, context);
        if (box.ChildrenInline)
        {
            if (box.Lines is null)
                return null;
            for (int i = box.Lines.Count - 1; i >= 0; i--)
                if (box.Lines[i].Block is { } block)
                {
                    if (LastBaselineOf(block, context) is { } inside)
                        return inside;
                }
                else if (box.Lines[i].Height > 0 || box.Lines[i].Fragments.Count > 0)
                    return box.Lines[i].Baseline;
            return null;
        }
        for (int i = box.Children.Count - 1; i >= 0; i--)
        {
            LayoutBox child = box.Children[i];
            if (child.IsBlockLevel && LastBaselineOf(child, context) is { } baseline)
                return baseline;
        }
        return null;
    }

    // What a block in the box gives it.
    private static float? LastBaselineOf(LayoutBox block, LayoutContext context) =>
        block.Part == TablePart.Table || block.HidesContent ? null
        : block.IsScrollContainer && !block.HasItems ? LayoutBox.FlowY(block) + block.Height + block.Margin.Bottom
        : LastBaseline(block, context) is { } baseline ? LayoutBox.FlowY(block) + baseline
        : null;

    // The content width a box has at its max-content contribution.
    internal static float MaxContribution(LayoutBox box, LayoutContext context)
    {
        float width = Intrinsic(box, context).Max;
        if (box.IsAnonymous)
            return width - (box.CollapsedBorder?.Horizontal ?? 0);
        float edges = TableLayout.BorderOf(box).Horizontal + TableLayout.PaddingOf(box, null).Horizontal;
        return Math.Max(0, width - edges - (box.Style.Margin(1, null) ?? 0) - (box.Style.Margin(3, null) ?? 0));
    }

    // A box's min-content and max-content contributions: its margin box at those content sizes (CSS Sizing 3 §5).
    internal static (float Min, float Max) Intrinsic(LayoutBox box, LayoutContext context)
    {
        if (box.IntrinsicPass >= context.Since)
            return box.Intrinsic;
        if (box.Crossing is { IsInside: false } crossing)
        {
            box.Intrinsic = crossing.Intrinsic(box, context);
            box.IntrinsicPass = context.Pass;
            return box.Intrinsic;
        }
        context.Step(StepsPerLayout);
        OwnWidths own = OwnWidthsOf(box, context);
        (float min, float max) = Unclamped(box, in own, context);
        Keep(box, min, max, in own, context);
        return box.Intrinsic;
    }

    // What a box's style says of its contributions; apart from the recursion, as Sizing is.
    private readonly record struct OwnWidths(float? Fixed, (float Min, float Max)? Keyword, float Bp, float Edges);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static OwnWidths OwnWidthsOf(LayoutBox box, LayoutContext context)
    {
        ComputedStyle style = box.Style;
        float edges = box.CollapsedBorder?.Horizontal ?? 0;
        float? fixedWidth = null;
        (float, float)? keywordWidths = null;
        float bp = 0;
        if (!box.IsAnonymous)
        {
            BoxEdges border = TableLayout.BorderOf(box);
            BoxEdges padding = TableLayout.PaddingOf(box, null);
            bp = border.Horizontal + padding.Horizontal;
            bool noMargins = box.Part is TablePart.Cell or TablePart.Row or TablePart.RowGroup;
            edges = bp + (noMargins ? 0 : (style.Margin(3, null) ?? 0) + (style.Margin(1, null) ?? 0));
            fixedWidth = Adjust(style.LengthOrNull(BoxStyles.Width, null), style.IsBorderBox(), bp);
            keywordWidths = KeywordWidths(box, BoxStyles.Width, context);
        }
        if (ListMarkers.HasMargins(box))
            edges = ListMarkers.InsideSymbolMargins(box).Horizontal;
        return new(fixedWidth, keywordWidths, bp, edges);
    }

    private static (float Min, float Max) Unclamped(LayoutBox box, in OwnWidths own, LayoutContext context)
    {
        if (box.Replaced != ReplacedKind.None)
            return ReplacedIntrinsic(box, context);
        // A table is never narrower than its min-content width.
        if (own.Fixed is { } width)
            return Same(box.Part == TablePart.Table ? Math.Max(width, ContentIntrinsic(box, context).Min) : width);
        if (!box.IsAnonymous && box.Part is TablePart.None or TablePart.Table && box.Style.Ratio() is not null)
            return RatioIntrinsic(box, own.Keyword, own.Bp, context);
        return own.Keyword ?? ContentIntrinsic(box, context);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Keep(LayoutBox box, float min, float max, in OwnWidths own, LayoutContext context)
    {
        if (!box.IsAnonymous)
            (min, max) = ClampIntrinsic(box, min, max, own.Bp, context);
        box.Intrinsic = (min + own.Edges, max + own.Edges);
        box.IntrinsicPass = context.Pass;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (float Min, float Max) ReplacedIntrinsic(LayoutBox box, LayoutContext context)
    {
        float width = ReplacedWidth(box, null, context);
        return (ReplacedLayout.IsCompressible(box) ? 0 : width, width);
    }

    // Without a natural size a ratio's width is the room it has, which a container that asks has none of; a percentage is of
    // the default size (Chrome).
    private static float ReplacedWidth(LayoutBox box, CssProperty? leftOut, LayoutContext context) =>
        ReplacedSize(
            box,
            null,
            box.HeightBasis,
            box.Style.HasPercent(BoxStyles.Width) ? ReplacedLayout.DefaultWidth : 0,
            context,
            leftOut: leftOut,
            height: box.StyledHeight
        ).Width;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (float Min, float Max) RatioIntrinsic(
        LayoutBox box,
        (float Min, float Max)? keywordWidths,
        float bpWidth,
        LayoutContext context
    )
    {
        float bpHeight = box.Style.BorderWidths().Vertical + box.Style.PaddingEdges(null).Vertical;
        if (RatioWidth(box, box.StyledHeight, box.HeightBasis, bpWidth, bpHeight, context, cbWidth: null) is { } width)
            return Same(width);
        (float min, float max) = keywordWidths ?? ContentIntrinsic(box, context);
        (float least, float most) = RatioLimits(box, box.HeightBasis, bpWidth, bpHeight);
        if (box.Part == TablePart.Table)
            least = Math.Max(least, min);
        return (Math.Max(least, Math.Min(min, most)), Math.Max(least, Math.Min(max, most)));
    }

    // Intrinsic content widths within a box's min-width and max-width.
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static (float Min, float Max) ClampIntrinsic(LayoutBox box, float min, float max, float bp, LayoutContext context)
    {
        (float Min, float Max)? Limit(CssProperty property) =>
            KeywordWidths(box, property, context)
            ?? (Adjust(box.Style.LengthOrNull(property, null), box.Style.IsBorderBox(), bp) is { } width ? Same(width) : null);
        (float minOfMax, float maxOfMax) = Limit(BoxStyles.MaxWidth) ?? Same(float.PositiveInfinity);
        (float minOfMin, float maxOfMin) = Limit(BoxStyles.MinWidth) ?? Same(0);
        // No limit makes a table narrower than its columns.
        if (box.Part == TablePart.Table && ContentIntrinsic(box, context).Min is var least)
            (minOfMin, maxOfMin) = (Math.Max(minOfMin, least), Math.Max(maxOfMin, least));
        return (Math.Max(minOfMin, Math.Min(min, minOfMax)), Math.Max(maxOfMin, Math.Min(max, maxOfMax)));
    }

    private static (float, float) Same(float width) => (width, width);

    // A fieldset is as wide as its legend at least.
    private static (float Min, float Max) WithLegend(LayoutBox box, (float Min, float Max) items, LayoutContext context)
    {
        if (box.Legend is not { } legend)
            return items;
        (float min, float max) = Intrinsic(legend, context);
        return (Math.Max(items.Min, min), Math.Max(items.Max, max));
    }

    // Those of a box that is sized by them itself, rather than what it is in.
    internal static (float Min, float Max) OwnIntrinsic(LayoutBox box, LayoutContext context) =>
        box.Table is null ? ContentIntrinsic(box, context) : TableLayout.Intrinsic(box, context, countsPercents: true);

    // The min-content and max-content widths of a box's content box.
    internal static (float Min, float Max) ContentIntrinsic(LayoutBox box, LayoutContext context) =>
        box.IsColumnFlow ? ColumnLayout.Intrinsic(box.Style, PlainIntrinsic(box, context)) : PlainIntrinsic(box, context);

    private static (float Min, float Max) PlainIntrinsic(LayoutBox box, LayoutContext context)
    {
        if (box.Crossing is { IsInside: false } crossing)
            return crossing.ContentIntrinsic(box, context);
        if (box.Replaced != ReplacedKind.None)
            return Same(ReplacedWidth(box, BoxStyles.Width, context));
        if (box.ContainsWidth())
            return box.IsGridContainer ? GridLayout.Intrinsic(box, context) : (0, 0);
        if (box.ChildrenInline)
            return InlineLayout.Intrinsic(box, context);
        if (box.IsFlexContainer)
            return WithLegend(box, FlexLayout.Intrinsic(box, context), context);
        if (box.IsGridContainer)
            return WithLegend(box, GridLayout.Intrinsic(box, context), context);
        if (box.Part == TablePart.Table && box.Table is not null)
            return TableLayout.Intrinsic(box, context);
        if (box.HoldsFloats)
            return FloatLayout.Intrinsic(box, context);
        float min = 0;
        float max = 0;
        foreach (LayoutBox child in box.Children)
        {
            if (child.IsOutOfFlow || child.HidesContent)
                continue;
            (float childMin, float childMax) = Intrinsic(child, context);
            min = Math.Max(min, childMin);
            max = Math.Max(max, childMax);
        }
        return (min, max);
    }
}
