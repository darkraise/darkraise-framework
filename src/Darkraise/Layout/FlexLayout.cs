using System.Runtime.CompilerServices;
using Darkraise.Css;
using Darkraise.Css.Values;

namespace Darkraise.Layout;

/// <summary>
/// Flex layout (CSS Flexbox 1 §9): the items' flex base sizes, lines, flexible lengths, cross sizes and alignment on
/// both axes. Items are laid out as block formatting context roots at their used sizes; their X and Y are relative to
/// the container's border box, as a block container's children are.
/// </summary>
internal static class FlexLayout
{
    // Lays out a flex container's items in a content box `width` wide and `definiteHeight` high when definite; returns
    // the content height an auto height takes (the box's own min and max heights are applied by its caller too). A box that
    // holds its content grows past its definite height with it.
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static float Layout(
        LayoutBox box,
        float width,
        float? definiteHeight,
        float minHeight,
        float maxHeight,
        bool holdsContent,
        LayoutContext context
    ) => new Container(box, width, definiteHeight, minHeight, maxHeight, holdsContent, context).Run();

    // A flex container's min-content and max-content content widths: a row sums its items' contributions (a
    // multi-line row's min-content is its widest item's), a column takes the largest.
    internal static (float Min, float Max) Intrinsic(LayoutBox box, LayoutContext context)
    {
        ComputedStyle style = box.Style;
        StyledHeights.Restore(box, context);
        bool row = style.Keyword(BoxStyles.FlexDirection) is "row" or "row-reverse";
        bool wrap = style.Keyword(BoxStyles.FlexWrap) != "nowrap";
        float min = 0;
        float max = 0;
        int count = 0;
        foreach (LayoutBox child in box.Children)
        {
            if (child.IsOutOfFlow || ReferenceEquals(child, box.Legend))
                continue;
            (float childMin, float childMax) = BlockLayout.Intrinsic(child, context);
            if (row)
            {
                (float least, float most) = Held(child, childMin, childMax, context);
                max += most;
                min = wrap ? Math.Max(min, childMin) : min + least;
            }
            else
            {
                min = Math.Max(min, childMin);
                max = Math.Max(max, childMax);
            }
            count++;
        }
        if (!row && wrap && count > 1 && !context.MeasuresColumns)
            max = Math.Max(min, ColumnsWidth(box, max, context));
        if (row && count > 1)
        {
            float gaps = style.Gap(BoxStyles.ColumnGap, null) * (count - 1);
            max += gaps;
            if (!wrap)
                min += gaps;
        }
        return (min, max);
    }

    // What the width of a multi-line column follows from besides its items.
    internal readonly record struct ColumnsAsked(float Widest, float? Height, float Least, float Most);

    // A multi-line column's max-content width is that of all its lines, which its height breaks (as in Chrome); without a
    // definite height or max-height there is one.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static float ColumnsWidth(LayoutBox box, float widest, LayoutContext context)
    {
        ComputedStyle style = box.Style;
        bool borderBox = style.IsBorderBox();
        float bp = style.BorderWidths().Vertical + style.PaddingEdges(null).Vertical;
        float least = Adjust(style.LengthOrNull(BoxStyles.MinHeight, box.HeightBasis), borderBox, bp) ?? 0;
        float most = Adjust(style.LengthOrNull(BoxStyles.MaxHeight, box.HeightBasis), borderBox, bp) ?? float.PositiveInfinity;
        if (box.StyledHeight is null && float.IsPositiveInfinity(most))
            return widest;
        var asked = new ColumnsAsked(widest, box.StyledHeight, least, most);
        if (box.Columns is { } known && known.Pass >= context.Since && known.Asked == asked)
            return known.Width;
        // Measuring the items leaves them other than they were placed, for good or by this pass.
        bool isLaidOut = box.LaidOutPass == context.Pass;
        context.IsUnsettled |= box.IsSettled || isLaidOut;
        context.MeasuresColumns = true;
        float width = new Container(box, widest, box.StyledHeight, least, most, false, context).LinesCross();
        context.MeasuresColumns = false;
        if (isLaidOut)
            context.Overwrites++;
        box.Columns = (context.Pass, asked, width);
        return width;
    }

    // A row item's contributions to its container's widths (§9.9.1): those of its content, but its own flex basis where that is
    // a length and the item may not grow to a larger contribution, or not shrink to a smaller one.
    private static (float Min, float Max) Held(LayoutBox item, float min, float max, LayoutContext context)
    {
        ComputedStyle style = item.Style;
        if (item.IsAnonymous || style.Get(BoxStyles.FlexBasis) is not CssNumeric)
            return (min, max);
        bool borderBox = style.IsBorderBox();
        float bp = TableLayout.BorderOf(item).Horizontal + TableLayout.PaddingOf(item, null).Horizontal;
        if (Adjust(style.LengthOrNull(BoxStyles.FlexBasis, null), borderBox, bp) is not { } basis)
            return (min, max);
        basis = Math.Max(0, basis);
        float edges = bp + (style.Margin(1, null) ?? 0) + (style.Margin(3, null) ?? 0);
        bool grows = style.Number(BoxStyles.FlexGrow) != 0;
        bool shrinks = style.Number(BoxStyles.FlexShrink) != 0;
        bool Stays(float contribution) => contribution > basis + edges ? !grows : contribution < basis + edges && !shrinks;
        if (!Stays(min) && !Stays(max))
            return (min, max);
        // The automatic minimum size (§4.5). The contribution of an item without a width of its own is its content's.
        if (style.Get(BoxStyles.MinWidth) is CssKeyword { Name: "auto" } && !item.IsScrollContainer)
            basis = Math.Max(
                basis,
                Adjust(style.LengthOrNull(BoxStyles.Width, null), borderBox, bp) is { } width
                    ? Math.Min(width, BlockLayout.ContentIntrinsic(item, context).Min)
                    : min - edges
            );
        (float least, float most) = BlockLayout.ClampIntrinsic(item, basis, basis, bp, context);
        return (Stays(min) ? least + edges : min, Stays(max) ? most + edges : max);
    }

    private static float? Adjust(float? value, bool borderBox, float bp) =>
        value is { } v ? Math.Max(0, borderBox ? v - bp : v) : null;

    private sealed class Item(LayoutBox box)
    {
        internal LayoutBox Box { get; } = box;

        internal float Grow;
        internal float Shrink;

        // Margins on the main and cross axes, start and end; null for auto until alignment resolves them.
        internal float? MainStart;
        internal float? MainEnd;
        internal float? CrossStart;
        internal float? CrossEnd;

        internal float MainBp;
        internal float CrossBp;
        internal bool BorderBox;

        // Content-box sizes on the main axis.
        internal float Base;
        internal float Min;
        internal float Max;
        internal float Hypothetical;
        internal float Target;
        internal bool Frozen;

        // The specified main size (a replaced item's natural one) and the definite flex basis, as content-box sizes;
        // whether the min main size is automatic (§4.5).
        internal float? Specified;
        internal float? Basis;
        internal bool AutoMin;

        // Whether a column item's min-height is a sizing keyword: its content's height.
        internal bool ContentMin;

        // A column item's content height at its hypothetical width, once measured, and whether measuring laid it out.
        internal float? Measured;
        internal bool LaidOut;

        internal string Align = "";

        internal Line? Line;

        // align-self stretch with an auto cross size and no auto cross margin.
        internal bool Stretch;

        // The border-box cross size, and the margin-box distance from the cross start to the baseline.
        internal float Cross;
        internal float Ascent;

        internal float OuterMain(float content) => content + MainBp + (MainStart ?? 0) + (MainEnd ?? 0);

        internal float OuterCross => Cross + (CrossStart ?? 0) + (CrossEnd ?? 0);
    }

    private sealed class Line
    {
        internal List<Item> Items { get; } = [];

        internal float Cross;
        internal float MaxAscent;
        internal float MaxDescent;
        internal float Position;
    }

    private sealed class Container(
        LayoutBox box,
        float width,
        float? definiteHeight,
        float minHeight,
        float maxHeight,
        bool holdsContent,
        LayoutContext context
    )
    {
        private readonly ComputedStyle _style = box.Style;
        private readonly LayoutUnits _units = new(box.Style);
        private readonly List<Item> _items = [];
        private readonly List<Line> _lines = [];
        private readonly bool _isRightToLeft = box.Flow.IsRightToLeft;
        private bool _row;
        private bool _reverse;
        private bool _wrap;
        private bool _wrapReverse;
        private float _mainGap;
        private float _crossGap;
        private float _innerMain;
        private float _innerCross;

        // Whether the lines are sized for the container's own width, where the items are as wide as their contributions.
        private bool _sizesContainer;

        // Each step that lays items out is a method of its own, so a level of nested flex containers holds little on
        // the stack (D6: 256 levels in 512 KiB in Debug).
        internal float Run()
        {
            Prepare();
            for (int i = 0; i < _items.Count; i++)
            {
                // From here rather than from inside Measure, whose frames would add to each level of nested columns.
                if (TakesContentHeight(_items[i]))
                    _items[i].Measured = MeasureColumn(_items[i]);
                Measure(_items[i]);
            }
            float hypotheticalMain = MainSizes();
            for (int i = 0; i < _items.Count; i++)
                HypotheticalCross(_items[i]);
            SizeLines();
            float linesCross = LinesTotal;
            AlignLines(linesCross);
            for (int i = 0; i < _items.Count; i++)
                FinalLayout(_items[i]);
            foreach (Line line in _lines)
                Place(line);
            PlaceOutOfFlow();
            SetBaseline();
            return _row ? linesCross : hypotheticalMain;
        }

        // The lines' total cross size with the gaps between them, before they are aligned.
        internal float LinesCross()
        {
            _sizesContainer = true;
            Prepare();
            foreach (Item item in _items)
            {
                if (TakesContentHeight(item))
                    item.Measured = MeasureColumn(item);
                Measure(item);
            }
            MainSizes();
            foreach (Item item in _items)
                HypotheticalCross(item);
            SizeLines();
            return LinesTotal;
        }

        private float LinesTotal => Sum(_lines, line => line.Cross) + _crossGap * Math.Max(0, _lines.Count - 1);

        private void Prepare()
        {
            string direction = _style.Keyword(BoxStyles.FlexDirection);
            _row = direction is "row" or "row-reverse";
            _reverse = direction is "row-reverse" or "column-reverse";
            string wrap = _style.Keyword(BoxStyles.FlexWrap);
            _wrap = wrap != "nowrap";
            _wrapReverse = wrap == "wrap-reverse";
            float columnGap = _style.Gap(BoxStyles.ColumnGap, width);
            float rowGap = _style.Gap(BoxStyles.RowGap, definiteHeight);
            (_mainGap, _crossGap) = _row ? (columnGap, rowGap) : (rowGap, columnGap);
            StyledHeights.Restore(box, context);
            foreach (LayoutBox child in box.Children)
            {
                if (child.IsOutOfFlow || ReferenceEquals(child, box.Legend))
                    continue;
                var item = new Item(child);
                Setup(item);
                _items.Add(item);
            }
        }

        // Gathers the lines and resolves the items' main sizes; returns the largest line's hypothetical main size.
        private float MainSizes()
        {
            float available = _row ? width : definiteHeight ?? (float.IsFinite(maxHeight) ? maxHeight : float.PositiveInfinity);
            GatherLines(available);
            float hypotheticalMain = 0;
            foreach (Line line in _lines)
                hypotheticalMain = Math.Max(
                    hypotheticalMain,
                    Sum(line.Items, item => item.OuterMain(item.Hypothetical)) + _mainGap * (line.Items.Count - 1)
                );
            _innerMain = _row ? width : InnerHeight(hypotheticalMain);
            foreach (Line line in _lines)
                ResolveFlexibleLengths(line);
            return hypotheticalMain;
        }

        private void AlignLines(float linesCross)
        {
            _innerCross = _row ? InnerHeight(linesCross) : width;
            AlignContent(linesCross);
        }

        private float InnerHeight(float content) =>
            definiteHeight is { } definite && !holdsContent
                ? definite
                : Clamp(Math.Max(content, definiteHeight ?? 0), minHeight, maxHeight);

        private static float Sum<T>(List<T> list, Func<T, float> value)
        {
            float sum = 0;
            foreach (T entry in list)
                sum += value(entry);
            return sum;
        }

        private void Setup(Item item)
        {
            LayoutBox child = item.Box;
            ComputedStyle style = child.Style;
            bool anonymous = child.IsAnonymous;
            BoxEdges border = TableLayout.BorderOf(child);
            BoxEdges padding = TableLayout.PaddingOf(child, width);
            child.Border = border;
            child.Padding = padding;
            float? top = anonymous ? 0 : style.Margin(0, width);
            float? right = anonymous ? 0 : style.Margin(1, width);
            float? bottom = anonymous ? 0 : style.Margin(2, width);
            float? left = anonymous ? 0 : style.Margin(3, width);
            if (_isRightToLeft)
                (left, right) = (right, left);
            if (_row)
            {
                (item.MainStart, item.MainEnd, item.CrossStart, item.CrossEnd) = (left, right, top, bottom);
                (item.MainBp, item.CrossBp) = (border.Horizontal + padding.Horizontal, border.Vertical + padding.Vertical);
            }
            else
            {
                (item.MainStart, item.MainEnd, item.CrossStart, item.CrossEnd) = (top, bottom, left, right);
                (item.MainBp, item.CrossBp) = (border.Vertical + padding.Vertical, border.Horizontal + padding.Horizontal);
            }
            item.BorderBox = !anonymous && style.IsBorderBox();
            item.Grow = anonymous ? 0 : style.Number(BoxStyles.FlexGrow);
            item.Shrink = anonymous ? 1 : style.Number(BoxStyles.FlexShrink);

            string align = anonymous ? "auto" : style.Keyword(BoxStyles.AlignSelf);
            if (align == "auto")
                align = _style.Keyword(BoxStyles.AlignItems);
            item.Align =
                align == "normal" ? "stretch"
                : align is "baseline" or "last baseline" && (item.CrossStart is null || item.CrossEnd is null) ? "flex-start"
                : align;
            CssProperty crossSize = _row ? BoxStyles.Height : BoxStyles.Width;
            // A percentage of an indefinite height is no auto height: it stretches nothing.
            item.Stretch =
                item.Align == "stretch"
                && (anonymous || style.IsAuto(crossSize) && !style.IsSizingKeyword(crossSize))
                && item.CrossStart is not null
                && item.CrossEnd is not null;

            CssProperty mainSize = _row ? BoxStyles.Width : BoxStyles.Height;
            CssProperty minSize = _row ? BoxStyles.MinWidth : BoxStyles.MinHeight;
            CssProperty maxSize = _row ? BoxStyles.MaxWidth : BoxStyles.MaxHeight;
            float? specified = anonymous ? null : MainSize(item, mainSize);
            if (_row && specified is { } keyword && style.IsSizingKeyword(mainSize))
                specified = RatioMain(item) ?? RatioClamp(item, keyword);
            if (child.Replaced != ReplacedKind.None && (specified is null || style.IsSizingKeyword(mainSize)))
                specified = ReplacedMain(item);
            item.Max = anonymous ? float.PositiveInfinity : MainSize(item, maxSize) ?? float.PositiveInfinity;
            item.Min = anonymous ? 0 : Math.Max(0, MainSize(item, minSize) ?? 0);

            item.Specified = specified;
            item.Basis = specified;
            if (
                !anonymous
                && (
                    style.Get(BoxStyles.FlexBasis) is CssNumeric
                    || style.IsSizingKeyword(BoxStyles.FlexBasis)
                    || style.IsStretch(BoxStyles.FlexBasis)
                )
            )
                item.Basis = MainSize(item, BoxStyles.FlexBasis) is { } b ? Math.Max(0, b) : null;
            else if (!anonymous && style.Get(BoxStyles.FlexBasis) is CssKeyword { Name: "content" })
                item.Basis = null;
            item.ContentMin = !_row && !anonymous && style.IsSizingKeyword(minSize);
            item.AutoMin =
                item.ContentMin
                || (anonymous || style.Get(minSize) is CssKeyword { Name: "auto" })
                    && !child.IsScrollContainer
                    && !KeepsHeight(item);
        }

        // Whether a column item is never lower than its flex basis, which its own height is no more than: its automatic minimum
        // size, for which its content would have to be laid out, changes nothing then.
        private bool KeepsHeight(Item item) =>
            !_row
            && item.Specified <= item.Basis
            && (item.Shrink == 0 || definiteHeight is null && float.IsPositiveInfinity(maxHeight));

        // A main size property's content size; null for auto, none, and on a column a sizing keyword, which is the content
        // height.
        private float? MainSize(Item item, CssProperty property)
        {
            if (!_row)
                return Adjust(item.Box.Style.LengthOrNull(property, definiteHeight), item.BorderBox, item.MainBp);
            float available = width - (item.MainStart ?? 0) - (item.MainEnd ?? 0) - item.MainBp;
            return BlockLayout.ContentWidth(item.Box, property, width, available, item.MainBp, item.BorderBox, context);
        }

        // The flex base size and the hypothetical main size, from the content where the basis or the automatic
        // minimum size needs it.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void Measure(Item item)
        {
            float? transferred = RatioMain(item);
            item.Base = item.Basis ?? transferred ?? RatioClamp(item, ContentMain(item, maxContent: true));
            // The automatic minimum size (§4.5): the content size, which an aspect ratio makes at least what the item's cross
            // size asks, or the specified size when smaller.
            if (item.AutoMin)
            {
                float content = ContentMain(item, maxContent: false);
                if (!_row || transferred is null)
                    content = RatioClamp(item, content);
                content = Math.Max(content, transferred ?? 0);
                item.Min = item.ContentMin
                    ? content
                    : Math.Min(Math.Min(content, item.Specified ?? float.PositiveInfinity), item.Max);
            }
            // Nothing makes a table smaller than its content.
            if (item.Box.Part == TablePart.Table)
                item.Min = Math.Max(item.Min, ContentMain(item, maxContent: false));
            item.Hypothetical = Clamp(item.Base, item.Min, item.Max);
        }

        // Whether Measure needs a column item's content height.
        private bool TakesContentHeight(Item item) =>
            !_row
            && item.Box.Replaced == ReplacedKind.None
            && (item.AutoMin || item.Box.Part == TablePart.Table || (item.Basis is null && RatioMain(item) is null));

        // The content main size an aspect ratio gives an item whose cross size is known before its content is (§9.2 step 3B):
        // a row's from a height given or stretched into a definite line, a column's from the item's width. A replaced box's
        // own sizes hold its ratio.
        private float? RatioMain(Item item)
        {
            LayoutBox child = item.Box;
            if (child.IsAnonymous || child.Replaced != ReplacedKind.None || child.Style.Ratio() is not { } ratio)
                return null;
            if (!_row)
                return child.Style.Transfer(CrossContent(item, null), 1 / ratio, item.MainBp, item.CrossBp);
            float? cross = Adjust(child.Style.LengthOrNull(BoxStyles.Height, definiteHeight), item.BorderBox, item.CrossBp);
            if (cross is null && item.Stretch && !_wrap)
                cross = definiteHeight - (item.CrossStart ?? 0) - (item.CrossEnd ?? 0) - item.CrossBp;
            return cross is { } height ? child.Style.Transfer(CrossLimit(item, height), ratio, item.MainBp, item.CrossBp) : null;
        }

        // A content main size within what an aspect ratio makes of the min and max cross sizes. A column's width holds them
        // already, so its content is held to the most of them alone.
        private float RatioClamp(Item item, float main)
        {
            LayoutBox child = item.Box;
            if (child.IsAnonymous || child.Replaced != ReplacedKind.None || child.Style.Ratio() is not { } ratio)
                return main;
            if (_row)
            {
                (float least, float most) = BlockLayout.RatioLimits(child, definiteHeight, item.MainBp, item.CrossBp);
                return Clamp(main, least, most);
            }
            float available = width - (item.CrossStart ?? 0) - (item.CrossEnd ?? 0) - item.CrossBp;
            return
                BlockLayout.ContentWidth(child, BoxStyles.MaxWidth, width, available, item.CrossBp, item.BorderBox, context)
                    is { } widest
                ? Math.Min(main, child.Style.Transfer(widest, 1 / ratio, item.MainBp, item.CrossBp))
                : main;
        }

        private static float Clamp(float value, float min, float max) => Math.Max(min, Math.Min(value, max));

        // A replaced item's main size, or that of its content, which its own main sizes are no part of: its natural size, or the
        // one its ratio gives the cross size, which a single line of a definite one stretches.
        private float ReplacedMain(Item item, bool ofContent = false)
        {
            float mainRoom = width - (item.MainStart ?? 0) - (item.MainEnd ?? 0) - item.MainBp;
            float? crossRoom = (_row ? definiteHeight : width) - (item.CrossStart ?? 0) - (item.CrossEnd ?? 0) - item.CrossBp;
            float? stretched = item.Stretch && !_wrap && crossRoom is { } room ? Math.Max(0, room) : null;
            CssProperty? leftOut =
                !ofContent ? null
                : _row ? BoxStyles.Width
                : BoxStyles.Height;
            (float w, float h) = _row
                ? BlockLayout.ReplacedSize(item.Box, width, definiteHeight, mainRoom, context, null, leftOut, stretched)
                : BlockLayout.ReplacedSize(item.Box, width, definiteHeight, crossRoom!.Value, context, stretched, leftOut);
            return _row ? w : h;
        }

        // An item's content size on the main axis: a row item's max-content or min-content width, a column item's
        // content height at its hypothetical width.
        private float ContentMain(Item item, bool maxContent)
        {
            LayoutBox child = item.Box;
            if (child.Replaced != ReplacedKind.None)
                return !maxContent && ReplacedLayout.HasNoAutomaticMinimum(child) ? 0 : ReplacedMain(item, ofContent: true);
            if (_row)
            {
                (float min, float max) = BlockLayout.ContentIntrinsic(child, context);
                return maxContent ? max : min;
            }
            if (!maxContent && child.Crossing is { IsOrthogonal: true } crossing)
                return crossing.AlongLines(child, context).Min;
            item.Measured ??= MeasureColumn(item);
            return item.Measured.Value;
        }

        // A column item's content height at its hypothetical width; past the pass's budget it is not measured and
        // takes none.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private float MeasureColumn(Item item)
        {
            LayoutBox child = item.Box;
            // A table's own height is the least of its rows' and no part of their content. Another box's is left out where its
            // content would follow it.
            float? given = child.Part == TablePart.Table ? 0 : null;
            HeightUse use =
                given is null && (child.HasItems || child.HoldsFollowingWidth || BlockLayout.HoldsPercentHeight(child))
                    ? HeightUse.None
                    : HeightUse.Definite;
            var sizes = new ItemLayout.Sizes(width, definiteHeight, CrossContent(item, null), given, use);
            if (!ItemLayout.Run(child, sizes, context, measure: true, canSkip: true))
                return 0;
            item.LaidOut = true;
            return child.ContentExtent + child.LegendSpace;
        }

        // A column item's content width: its specified width, the line's cross size when stretched, or the container
        // width when it stretches in a single-line container, else fit-content in the container width.
        private float CrossContent(Item item, float? lineCross, float? main = null)
        {
            LayoutBox child = item.Box;
            bool anonymous = child.IsAnonymous;
            if (_sizesContainer)
                return BlockLayout.MaxContribution(child, context);
            StyledHeights.Give(child, definiteHeight, HasDefiniteMain(item) ? main : null, context);
            float available = (lineCross ?? width) - (item.CrossStart ?? 0) - (item.CrossEnd ?? 0) - item.CrossBp;
            float? Specified(CssProperty property) =>
                anonymous
                    ? null
                    : BlockLayout.ContentWidth(child, property, width, available, item.CrossBp, item.BorderBox, context);
            float min = Math.Max(0, Specified(BoxStyles.MinWidth) ?? 0);
            float max = Specified(BoxStyles.MaxWidth) ?? float.PositiveInfinity;
            bool followsHeight = HasRatio(child);
            if (!(followsHeight && child.Style.IsAuto(BoxStyles.Width)) && Specified(BoxStyles.Width) is { } given)
                return child.Part == TablePart.Table
                    ? Math.Max(Clamp(given, min, max), BlockLayout.ContentIntrinsic(child, context).Min)
                    : Clamp(given, min, max);
            if (child.Replaced != ReplacedKind.None && !(item.Stretch && (lineCross is not null || !_wrap)))
                return BlockLayout.ReplacedSize(child, width, definiteHeight, available, context, height: main).Width;
            if (item.Stretch && (lineCross is not null || !_wrap))
                return Clamp(Math.Max(0, available), min, max);
            if (!anonymous && child.Style.Ratio() is { } ratio && (main ?? item.Specified) is { } height)
            {
                float transferred = child.Style.Transfer(height, ratio, item.CrossBp, item.MainBp);
                float mostOfRatio = BlockLayout.RatioLimits(child, definiteHeight, item.CrossBp, item.MainBp).Max;
                return Clamp(Math.Min(BlockLayout.AtLeastContent(child, transferred, context), mostOfRatio), min, max);
            }
            (float least, float most) = BlockLayout.OwnIntrinsic(child, context);
            float fitting =
                !anonymous && child.Style.IsSizingKeyword(BoxStyles.Width)
                    ? Specified(BoxStyles.Width)!.Value
                    : Math.Min(Math.Max(least, available), most);
            if (followsHeight)
            {
                (least, most) = BlockLayout.RatioLimits(child, definiteHeight, item.CrossBp, item.MainBp);
                fitting = Clamp(fitting, least, most);
            }
            return Clamp(fitting, min, max);
        }

        private static bool HasRatio(LayoutBox child) =>
            !child.IsAnonymous && child.Replaced == ReplacedKind.None && child.Style.Ratio() is not null;

        // §9.8: a column item's main size is definite when the container's is, or its own basis, or its width gives it one.
        private bool HasDefiniteMain(Item item) => (definiteHeight ?? item.Basis) is not null || HasRatio(item.Box);

        private float CrossLimit(Item item, float value)
        {
            if (!_row)
                return value;
            ComputedStyle style = item.Box.Style;
            if (item.Box.IsAnonymous)
                return Math.Max(0, value);
            float min = Math.Max(
                0,
                Adjust(style.LengthOrNull(BoxStyles.MinHeight, definiteHeight), item.BorderBox, item.CrossBp) ?? 0
            );
            float max =
                Adjust(style.LengthOrNull(BoxStyles.MaxHeight, definiteHeight), item.BorderBox, item.CrossBp)
                ?? float.PositiveInfinity;
            return Clamp(value, min, max);
        }

        private void GatherLines(float available)
        {
            Line? line = null;
            float used = 0;
            foreach (Item item in _items)
            {
                float outer = item.OuterMain(item.Hypothetical);
                if (line is null || (_wrap && used + _mainGap + outer > available))
                {
                    line = new Line();
                    _lines.Add(line);
                    used = outer;
                }
                else
                    used += _mainGap + outer;
                line.Items.Add(item);
                item.Line = line;
            }
        }

        // §9.7: grow or shrink the line's items toward the container's inner main size, freezing those their min or
        // max size stops.
        private void ResolveFlexibleLengths(Line line)
        {
            List<Item> items = line.Items;
            float gaps = _mainGap * Math.Max(0, items.Count - 1);
            float hypothetical = gaps;
            foreach (Item item in items)
                hypothetical += item.OuterMain(item.Hypothetical);
            bool grow = hypothetical < _innerMain;
            foreach (Item item in items)
            {
                float factor = grow ? item.Grow : item.Shrink;
                item.Target = item.Hypothetical;
                item.Frozen = factor == 0 || (grow && item.Base > item.Hypothetical) || (!grow && item.Base < item.Hypothetical);
            }
            float initial = FreeSpace(items, gaps);
            while (true)
            {
                context.Step(items.Count);
                double factors = 0;
                bool anyOpen = false;
                foreach (Item item in items)
                {
                    if (item.Frozen)
                        continue;
                    anyOpen = true;
                    factors += grow ? item.Grow : item.Shrink;
                }
                if (!anyOpen)
                    break;
                float free = FreeSpace(items, gaps);
                if (factors < 1 && _style.Snap(initial * factors) is var part && Math.Abs(part) < Math.Abs(free))
                    free = part;
                if (free != 0)
                    Share(items, free, grow);
                else
                    foreach (Item item in items)
                        if (!item.Frozen)
                            item.Target = item.Base;
                float violation = 0;
                foreach (Item item in items)
                {
                    if (item.Frozen)
                        continue;
                    float clamped = Clamp(item.Target, item.Min, item.Max);
                    violation += clamped - item.Target;
                }
                bool froze = false;
                foreach (Item item in items)
                {
                    if (item.Frozen)
                        continue;
                    float clamped = Clamp(item.Target, item.Min, item.Max);
                    if (violation == 0 || (violation > 0 && clamped > item.Target) || (violation < 0 && clamped < item.Target))
                    {
                        item.Frozen = true;
                        froze = true;
                    }
                    item.Target = clamped;
                }
                // An infinite factor makes the violation NaN, which freezes nothing: each pass must freeze an item for
                // the loop to end.
                if (!froze)
                    foreach (Item item in items)
                        item.Frozen = true;
            }
            foreach (Item item in items)
                if (!float.IsFinite(item.Target))
                    item.Target = item.Hypothetical;
        }

        // As in Chrome, the items take their shares of the free space from the last to the first, each of what is left and in
        // whole units of 1/64 device pixel, so that the shares fill it.
        private static void Share(List<Item> items, double free, bool grow)
        {
            static double Factor(Item item, bool grow) => grow ? item.Grow : (double)item.Shrink * item.Base;

            double factors = 0;
            foreach (Item item in items)
                if (!item.Frozen)
                    factors += Factor(item, grow);
            for (int i = items.Count - 1; i >= 0; i--)
            {
                Item item = items[i];
                if (item.Frozen)
                    continue;
                double unit = 64 * item.Box.Style.Lengths.DevicePixelRatio;
                double factor = Factor(item, grow);
                double share = factors > 0 ? Math.Round(free * factor / factors * unit, MidpointRounding.AwayFromZero) / unit : 0;
                item.Target = (float)(item.Base + share);
                free -= share;
                factors -= factor;
            }
        }

        private float FreeSpace(List<Item> items, float gaps)
        {
            float used = gaps;
            foreach (Item item in items)
                used += item.OuterMain(item.Frozen ? item.Target : item.Base);
            return _innerMain - used;
        }

        // A row item laid out at its used width gives its hypothetical height; a column item's width comes from its
        // alignment.
        private void HypotheticalCross(Item item)
        {
            LayoutBox child = item.Box;
            if (_row)
                ItemLayout.Run(child, new(width, definiteHeight, item.Target), context, measure: true, canSkip: false);
            TakeCross(item);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void TakeCross(Item item)
        {
            LayoutBox child = item.Box;
            // An item stretched to a height that its content could make larger is no part of that content.
            if (!_row)
                item.Cross = CrossContent(item, null, item.Target) + item.CrossBp;
            else if (holdsContent && !_wrap && item.Stretch && definiteHeight is { } height)
                item.Cross =
                    CrossLimit(item, height - item.CrossStart!.Value - item.CrossEnd!.Value - item.CrossBp) + item.CrossBp;
            else
                item.Cross = child.Height;
            // The baselines of a column's items are their left edges.
            if (Baseline(item))
                item.Ascent =
                    (item.CrossStart ?? 0)
                    + (
                        _row ? BlockLayout.FirstBaseline(child, context) ?? child.Height
                        : _isRightToLeft ? item.Cross
                        : 0
                    );
        }

        private static bool Baseline(Item item) => item.Align is "baseline" or "last baseline";

        private void SizeLines()
        {
            bool single = !_wrap;
            foreach (Line line in _lines)
            {
                float largest = 0;
                float ascent = float.NegativeInfinity;
                float descent = float.NegativeInfinity;
                foreach (Item item in line.Items)
                {
                    if (Baseline(item))
                    {
                        ascent = Math.Max(ascent, item.Ascent);
                        descent = Math.Max(descent, item.OuterCross - item.Ascent);
                    }
                    else
                        largest = Math.Max(largest, item.OuterCross);
                }
                (line.MaxAscent, line.MaxDescent) = (ascent, descent);
                line.Cross = Math.Max(largest, ascent + descent);
                if (single)
                    line.Cross = _row ? InnerHeight(line.Cross) : width;
            }
        }

        // Distributes the cross space left over between the lines of a multi-line container (§9.4 step 15).
        private void AlignContent(float linesCross)
        {
            float free = _innerCross - linesCross;
            float position = 0;
            SpaceShares between = default;
            if (_wrap && _lines.Count > 0)
            {
                string value = _style.Keyword(BoxStyles.AlignContent);
                if (value is "normal" or "stretch" && free >= 0)
                {
                    var extra = new SpaceShares(_units, free, _lines.Count);
                    for (int i = 0; i < _lines.Count; i++)
                        At(_lines, i, _wrapReverse).Cross += extra.Next();
                    free = 0;
                }
                (position, between) = Distribute(value, free, _lines.Count, _wrapReverse);
            }
            for (int i = 0; i < _lines.Count; i++)
            {
                Line line = At(_lines, i, _wrapReverse);
                line.Position = position;
                position += line.Cross + _crossGap + between.Next();
            }
        }

        // The lines and items are placed from the left or the top whichever way their axis runs, as in Chrome.
        private static T At<T>(List<T> list, int index, bool reverse) => list[reverse ? list.Count - 1 - index : index];

        // Where the first of the lines or of a line's items starts, and the space put between them. Items that do not fit
        // start at the left or the top where the space around them would centre them.
        private (float Offset, SpaceShares Between) Distribute(string keyword, float free, int count, bool reverse)
        {
            (string value, bool safe) = Split(keyword);
            bool parts = free > 0 && count > 1;
            switch (value)
            {
                case "space-between" when parts:
                    return (0, new(_units, free, count - 1));
                case "space-around":
                    return (free > 0 ? _units.Part(free, 2 * count) : 0, parts ? new(_units, free, count) : default);
                case "space-evenly":
                    return (free > 0 ? _units.Part(free, count + 1) : 0, parts ? new(_units, free, count + 1) : default);
            }
            if (safe && free <= 0)
                return (0, default);
            // start and end follow the writing mode, flex-start and flex-end the axis.
            return value switch
            {
                "center" => (_units.Part(free, 2), default),
                "start" or "left" => (0, default),
                "end" or "right" => (free, default),
                "flex-end" => (reverse ? 0 : free, default),
                _ => (reverse ? free : 0, default),
            };
        }

        private static (string Value, bool Safe) Split(string keyword) =>
            keyword.StartsWith("safe ", StringComparison.Ordinal) ? (keyword[5..], true)
            : keyword.StartsWith("unsafe ", StringComparison.Ordinal) ? (keyword[7..], false)
            : (keyword, false);

        // Stretches the items that stretch and lays every item out at its used sizes, unless its last layout already
        // was at them and no content's height depends on its height.
        private void FinalLayout(Item item)
        {
            if (FinalSizes(item) is { } sizes)
            {
                bool isLaidOut = ItemLayout.Run(item.Box, sizes, context, measure: false, canSkip: _row);
                if (!_row)
                    item.Cross = item.Box.Width;
                else if (item.Stretch)
                    TakeStretched(item, isLaidOut, sizes.ContentHeight);
            }
            if (_isRightToLeft && !_row && Baseline(item))
            {
                // A table can come out wider than it was taken for.
                item.Ascent = (item.CrossStart ?? 0) + item.Cross;
                item.Line!.MaxAscent = Math.Max(item.Line.MaxAscent, item.Ascent);
            }
        }

        // Null where the item is laid out so already.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private ItemLayout.Sizes? FinalSizes(Item item)
        {
            LayoutBox child = item.Box;
            if (_row)
            {
                if (!item.Stretch)
                    return ItemLayout.IsStale(child, context) ? new(width, definiteHeight, item.Target) : null;
                float crossContent = CrossLimit(
                    item,
                    item.Line!.Cross - (item.CrossStart ?? 0) - (item.CrossEnd ?? 0) - item.CrossBp
                );
                bool same =
                    child.Height == crossContent + item.CrossBp
                    && !child.HoldsFollowingWidth
                    && !BlockLayout.HoldsPercentHeight(child)
                    && ItemLayout.IsAsMeasured(child, context);
                if (!same)
                    return new(width, definiteHeight, item.Target, crossContent);
                TakeStretched(item, isLaidOut: false, crossContent);
                return null;
            }
            // An item that does not stretch fits its line, which may be wider than the container.
            float contentWidth =
                item.Stretch ? CrossContent(item, item.Line!.Cross)
                : _wrap ? CrossContent(item, item.Line!.Cross, item.Target)
                : item.Cross - item.CrossBp;
            bool definite = HasDefiniteMain(item);
            bool laidOut =
                item.LaidOut
                && child.Width == contentWidth + item.CrossBp
                && child.Height == item.Target + item.MainBp
                // The rows of a table share what makes it higher than they are.
                && (child.Part != TablePart.Table || child.ContentExtent == item.Target)
                && !(definite && (child.HoldsFollowingWidth || BlockLayout.HoldsPercentHeight(child)))
                && ItemLayout.IsAsMeasured(child, context);
            if (!laidOut)
                return new(
                    width,
                    definiteHeight,
                    contentWidth,
                    item.Target,
                    definite ? HeightUse.Definite : HeightUse.Indefinite
                );
            if (definite)
                child.DefiniteHeight = child.LessLegend(item.Target);
            item.Cross = child.Width;
            return null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void TakeStretched(Item item, bool isLaidOut, float? content)
        {
            if (isLaidOut)
                item.Cross = item.Box.Height;
            else
                item.Box.DefiniteHeight = item.Box.LessLegend(content);
        }

        // Main-axis alignment (auto margins, then justify-content) and cross-axis alignment within the line.
        private void Place(Line line)
        {
            List<Item> items = line.Items;
            float used = _mainGap * Math.Max(0, items.Count - 1);
            int autos = 0;
            foreach (Item item in items)
            {
                used += item.OuterMain(item.Target);
                autos += (item.MainStart is null ? 1 : 0) + (item.MainEnd is null ? 1 : 0);
            }
            float free = _innerMain - used;
            SpaceShares margins = default;
            if (autos > 0 && free > 0)
            {
                margins = new(_units, free, autos);
                free = 0;
            }
            (float position, SpaceShares between) = Distribute(Justification, free, items.Count, _reverse);
            for (int i = 0; i < items.Count; i++)
            {
                Item item = At(items, i, _reverse);
                item.MainStart ??= margins.Next();
                item.MainEnd ??= margins.Next();
                float start = position;
                position += item.OuterMain(item.Target) + _mainGap + between.Next();
                float crossStart = CrossOffset(item, line);
                LayoutBox child = item.Box;
                if (_row)
                {
                    PlaceAcross(child, start, item.MainStart!.Value, item.MainEnd!.Value);
                    child.Y = box.ContentTop + crossStart + item.CrossStart!.Value;
                    child.Margin = child.Margin with { Top = item.CrossStart.Value, Bottom = item.CrossEnd!.Value };
                }
                else
                {
                    child.Y = box.ContentTop + start + item.MainStart!.Value;
                    PlaceAcross(child, crossStart, item.CrossStart!.Value, item.CrossEnd!.Value);
                    child.Margin = child.Margin with { Top = item.MainStart!.Value, Bottom = item.MainEnd!.Value };
                }
            }
        }

        // Puts an item's margin box at a distance from the inline start of the content box: its left, or its right.
        private void PlaceAcross(LayoutBox child, float offset, float start, float end)
        {
            if (_isRightToLeft)
            {
                child.X = box.ContentLeft + (width - (offset + start) - child.Width);
                child.Margin = new BoxEdges(0, start, 0, end);
                return;
            }
            child.X = box.ContentLeft + offset + start;
            child.Margin = new BoxEdges(0, end, 0, start);
        }

        // justify-content; on a column left and right are its start.
        private string Justification =>
            _style.Keyword(BoxStyles.JustifyContent) is var value && _row ? StaticEdges.ToLogical(value, box.Flow)
            : value.EndsWith("right", StringComparison.Ordinal) ? "start"
            : value;

        // The item's margin-box start on the cross axis from the content box's left or top, auto margins resolved.
        private float CrossOffset(Item item, Line line)
        {
            float free = line.Cross - item.Cross - (item.CrossStart ?? 0) - (item.CrossEnd ?? 0);
            if (item.CrossStart is null || item.CrossEnd is null)
            {
                float room = Math.Max(0, free);
                if (item.CrossStart is null && item.CrossEnd is null)
                    item.CrossStart = item.CrossEnd = _units.Part(room, 2);
                else if (item.CrossStart is null)
                    item.CrossStart = room;
                else
                    item.CrossEnd = room;
                return line.Position;
            }
            if (Baseline(item))
                return line.Position + (_wrapReverse ? line.Cross - line.MaxDescent : line.MaxAscent) - item.Ascent;
            (string value, bool safe) = Split(item.Align);
            return line.Position
                + CrossEdge(value, item.Box) switch
                {
                    StaticEdge.Center => _units.Part(safe ? Math.Max(0, free) : free, 2),
                    StaticEdge.End => safe ? Math.Max(0, free) : free,
                    _ => 0,
                };
        }

        // The side of the line an alignment other than a baseline's puts an item at.
        private StaticEdge CrossEdge(string align, LayoutBox child) =>
            align switch
            {
                "self-start" when !_row && child.Flow != box.Flow => StaticEdge.End,
                "self-end" when !_row && child.Flow != box.Flow => StaticEdge.Start,
                "center" => StaticEdge.Center,
                "end" or "self-end" => StaticEdge.End,
                "flex-end" => _wrapReverse ? StaticEdge.Start : StaticEdge.End,
                "start" or "self-start" => StaticEdge.Start,
                _ => _wrapReverse ? StaticEdge.End : StaticEdge.Start,
            };

        // An out-of-flow child without insets stands where the only item would (§4.1).
        private void PlaceOutOfFlow()
        {
            StaticEdge main = Split(Justification).Value switch
            {
                "center" or "space-around" or "space-evenly" => StaticEdge.Center,
                "start" or "left" => StaticEdge.Start,
                "end" or "right" => StaticEdge.End,
                "flex-end" => _reverse ? StaticEdge.Start : StaticEdge.End,
                _ => _reverse ? StaticEdge.End : StaticEdge.Start,
            };
            (float width, float height) = _row ? (_innerMain, _innerCross) : (_innerCross, _innerMain);
            var content = new LayoutRect(box.ContentLeft, box.ContentTop, width, height);
            foreach (LayoutBox child in box.Children)
            {
                if (!child.IsOutOfFlow)
                    continue;
                string align = child.Style.Keyword(BoxStyles.AlignSelf);
                align = Split(align == "auto" ? _style.Keyword(BoxStyles.AlignItems) : align).Value;
                StaticEdge cross = align switch
                {
                    "baseline" => StaticEdge.Start,
                    "last baseline" => StaticEdge.End,
                    _ => CrossEdge(align, child),
                };
                (StaticEdge x, StaticEdge y) = _row ? (main, cross) : (cross, main);
                child.SetStaticPosition(content, x, y, _isRightToLeft);
            }
        }

        // The container's first baseline: that of a baseline-aligned item of the line at its start edge, else that of the item
        // which stands first there, synthesized from the item's border-box bottom when it has none.
        private void SetBaseline()
        {
            box.ContainerBaseline = null;
            if (_lines.Count == 0)
                return;
            List<Item> first = At(_lines, 0, _wrapReverse).Items;
            Item item = (_row ? first.Find(Baseline) : null) ?? At(first, 0, _reverse);
            LayoutBox child = item.Box;
            box.ContainerBaseline = child.Y + (BlockLayout.FirstBaseline(child, context) ?? child.Height);
        }
    }
}
