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
    // the content height an auto height takes (the box's own min and max heights are applied by its caller too).
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static float Layout(
        LayoutBox box,
        float width,
        float? definiteHeight,
        float minHeight,
        float maxHeight,
        LayoutContext context
    ) => new Container(box, width, definiteHeight, minHeight, maxHeight, context).Run();

    // A flex container's min-content and max-content content widths: a row sums its items' contributions (a
    // multi-line row's min-content is its widest item's), a column takes the largest.
    internal static (float Min, float Max) Intrinsic(LayoutBox box, LayoutContext context)
    {
        ComputedStyle style = box.Style;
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
                max += childMax;
                min = wrap ? Math.Max(min, childMin) : min + childMin;
            }
            else
            {
                min = Math.Max(min, childMin);
                max = Math.Max(max, childMax);
            }
            count++;
        }
        if (row && count > 1)
        {
            float gaps = style.Gap(BoxStyles.ColumnGap, null) * (count - 1);
            max += gaps;
            if (!wrap)
                min += gaps;
        }
        return (min, max);
    }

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
        internal float Position;
    }

    private sealed class Container(
        LayoutBox box,
        float width,
        float? definiteHeight,
        float minHeight,
        float maxHeight,
        LayoutContext context
    )
    {
        private readonly ComputedStyle _style = box.Style;
        private readonly List<Item> _items = [];
        private readonly List<Line> _lines = [];
        private bool _row;
        private bool _reverse;
        private bool _wrap;
        private bool _wrapReverse;
        private float _mainGap;
        private float _crossGap;
        private float _innerMain;
        private float _innerCross;

        private float? MainBasis => _row ? width : definiteHeight;

        // Each step that lays items out is a method of its own, so a level of nested flex containers holds little on
        // the stack (D6: 256 levels in 512 KiB in Debug).
        internal float Run()
        {
            Prepare();
            for (int i = 0; i < _items.Count; i++)
                Measure(_items[i]);
            float hypotheticalMain = MainSizes();
            for (int i = 0; i < _items.Count; i++)
                HypotheticalCross(_items[i]);
            float linesCross = CrossSizes();
            for (int i = 0; i < _items.Count; i++)
                FinalLayout(_items[i]);
            foreach (Line line in _lines)
                Place(line);
            SetBaseline();
            return _row ? linesCross : hypotheticalMain;
        }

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
            foreach (LayoutBox child in box.Children)
            {
                // An out-of-flow child's static position is the content box's start (Chrome places it as the only
                // item would be; noted in the plan's Log).
                if (child.IsOutOfFlow)
                {
                    child.StaticX = box.ContentLeft;
                    child.StaticY = box.ContentTop;
                    continue;
                }
                if (ReferenceEquals(child, box.Legend))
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
            _innerMain = _row ? width : definiteHeight ?? Math.Max(minHeight, Math.Min(hypotheticalMain, maxHeight));
            foreach (Line line in _lines)
                ResolveFlexibleLengths(line);
            return hypotheticalMain;
        }

        // Sizes the lines and places them on the cross axis; returns their total cross size with the gaps.
        private float CrossSizes()
        {
            SizeLines();
            float linesCross = Sum(_lines, line => line.Cross) + _crossGap * Math.Max(0, _lines.Count - 1);
            _innerCross = _row ? definiteHeight ?? Math.Max(minHeight, Math.Min(linesCross, maxHeight)) : width;
            AlignContent(linesCross);
            return linesCross;
        }

        private static float Sum<T>(List<T> list, Func<T, float> value)
        {
            float sum = 0;
            foreach (T entry in list)
                sum += value(entry);
            return sum;
        }

        private static float? Adjust(float? value, bool borderBox, float bp) =>
            value is { } v && borderBox ? Math.Max(0, v - bp) : value;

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
            if (!anonymous && (style.Get(BoxStyles.FlexBasis) is CssNumeric || style.IsSizingKeyword(BoxStyles.FlexBasis)))
                item.Basis = MainSize(item, BoxStyles.FlexBasis) is { } b ? Math.Max(0, b) : null;
            else if (!anonymous && style.Get(BoxStyles.FlexBasis) is CssKeyword { Name: "content" })
                item.Basis = null;
            item.AutoMin = (anonymous || style.Get(minSize) is CssKeyword { Name: "auto" }) && !child.IsScrollContainer;
        }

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
            // The automatic minimum size (§4.5): the content size, or the specified size when smaller. An aspect ratio makes a
            // column item's content as high as its width asks.
            if (item.AutoMin)
            {
                float content = ContentMain(item, maxContent: false);
                if (!_row || transferred is null)
                    content = RatioClamp(item, Math.Max(content, transferred ?? 0));
                item.Min = Math.Min(Math.Min(content, item.Specified ?? float.PositiveInfinity), item.Max);
            }
            item.Hypothetical = Clamp(item.Base, item.Min, item.Max);
        }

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

        // A replaced item's main size, or with its own main size left out what its automatic minimum size takes: its
        // natural size, or the one its ratio gives the cross size, which a single-line column stretches.
        private float ReplacedMain(Item item, CssProperty? leftOut = null)
        {
            float available = width - (item.CrossStart ?? 0) - (item.CrossEnd ?? 0) - item.CrossBp;
            float? stretched = !_row && !_wrap && item.Stretch ? Math.Max(0, available) : null;
            (float w, float h) = BlockLayout.ReplacedSize(
                item.Box,
                width,
                definiteHeight,
                available,
                context,
                stretched,
                leftOut
            );
            return _row ? w : h;
        }

        // An item's content size on the main axis: a row item's max-content or min-content width, a column item's
        // content height at its hypothetical width.
        private float ContentMain(Item item, bool maxContent)
        {
            LayoutBox child = item.Box;
            if (child.Replaced != ReplacedKind.None && maxContent)
                return ReplacedMain(item);
            if (child.Replaced != ReplacedKind.None)
                return ReplacedLayout.HasNoAutomaticMinimum(child)
                    ? 0
                    : ReplacedMain(item, _row ? BoxStyles.Width : BoxStyles.Height);
            if (_row)
            {
                (float min, float max) = BlockLayout.ContentIntrinsic(child, context);
                return maxContent ? max : min;
            }
            item.Measured ??= MeasureColumn(item);
            return item.Measured.Value;
        }

        // A column item's content height at its hypothetical width; past the pass's budget it is not measured and
        // takes none.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private float MeasureColumn(Item item)
        {
            var sizes = new ItemLayout.Sizes(width, definiteHeight, CrossContent(item, null));
            if (!ItemLayout.Run(item.Box, sizes, context, measure: true, canSkip: true))
                return 0;
            item.LaidOut = true;
            return item.Box.ContentExtent + item.Box.LegendSpace;
        }

        // A column item's content width: its specified width, the line's cross size when stretched, or the container
        // width when it stretches in a single-line container, else fit-content in the container width.
        private float CrossContent(Item item, float? lineCross, float? main = null)
        {
            LayoutBox child = item.Box;
            bool anonymous = child.IsAnonymous;
            float available = (lineCross ?? width) - (item.CrossStart ?? 0) - (item.CrossEnd ?? 0) - item.CrossBp;
            float? Specified(CssProperty property) =>
                anonymous
                    ? null
                    : BlockLayout.ContentWidth(child, property, width, available, item.CrossBp, item.BorderBox, context);
            float min = Math.Max(0, Specified(BoxStyles.MinWidth) ?? 0);
            float max = Specified(BoxStyles.MaxWidth) ?? float.PositiveInfinity;
            bool followsHeight = !anonymous && child.Replaced == ReplacedKind.None && child.Style.Ratio() is not null;
            if (!(followsHeight && child.Style.IsAuto(BoxStyles.Width)) && Specified(BoxStyles.Width) is { } given)
                return Clamp(given, min, max);
            if (child.Replaced != ReplacedKind.None && !(item.Stretch && (lineCross is not null || !_wrap)))
                return BlockLayout.ReplacedSize(child, width, definiteHeight, available, context).Width;
            if (item.Stretch && (lineCross is not null || !_wrap))
                return Clamp(Math.Max(0, available), min, max);
            if (!anonymous && child.Style.Ratio() is { } ratio && (main ?? item.Specified) is { } height)
            {
                float transferred = child.Style.Transfer(height, ratio, item.CrossBp, item.MainBp);
                return Clamp(BlockLayout.AtLeastContent(child, transferred, context), min, max);
            }
            (float least, float most) = BlockLayout.ContentIntrinsic(child, context);
            return Clamp(Math.Min(Math.Max(least, available), most), min, max);
        }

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
                float factors = 0;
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
                if (factors < 1 && Math.Abs(initial * factors) < Math.Abs(free))
                    free = initial * factors;
                if (free != 0)
                {
                    float scaled = 0;
                    foreach (Item item in items)
                        if (!item.Frozen)
                            scaled += item.Shrink * item.Base;
                    foreach (Item item in items)
                    {
                        if (item.Frozen)
                            continue;
                        if (grow)
                            item.Target = item.Base + free * item.Grow / factors;
                        else if (scaled > 0)
                            item.Target = item.Base + free * item.Shrink * item.Base / scaled;
                        else
                            item.Target = item.Base;
                    }
                }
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
                item.Target = BoxStyles.Snap(float.IsFinite(item.Target) ? item.Target : item.Hypothetical);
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
            {
                ItemLayout.Run(child, new(width, definiteHeight, item.Target), context, measure: true, canSkip: false);
                item.Cross = child.Height;
            }
            else
                item.Cross = CrossContent(item, null, item.Target) + item.CrossBp;
            if (_row && item.Align is "baseline" or "last baseline")
                item.Ascent = (item.CrossStart ?? 0) + (BlockLayout.FirstBaseline(child, context) ?? child.Height);
        }

        private bool Baseline(Item item) => _row && item.Align is "baseline" or "last baseline";

        private void SizeLines()
        {
            bool single = !_wrap;
            float? definiteCross = _row ? definiteHeight : width;
            foreach (Line line in _lines)
            {
                float largest = 0;
                float ascent = 0;
                float descent = 0;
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
                line.MaxAscent = ascent;
                line.Cross = Math.Max(largest, ascent + descent);
                if (single)
                    line.Cross = definiteCross ?? (_row ? Clamp(line.Cross, minHeight, maxHeight) : line.Cross);
            }
        }

        // Distributes the cross space left over between the lines of a multi-line container (§9.4 step 15).
        private void AlignContent(float linesCross)
        {
            float free = _innerCross - linesCross;
            float offset = 0;
            float between = 0;
            int count = _lines.Count;
            if (_wrap)
            {
                (string value, bool safe) = Split(_style.Keyword(BoxStyles.AlignContent));
                if (safe && free < 0)
                    value = "flex-start";
                value = value switch
                {
                    "start" => _wrapReverse ? "flex-end" : "flex-start",
                    "end" => _wrapReverse ? "flex-start" : "flex-end",
                    "normal" => "stretch",
                    "baseline" or "last baseline" => "flex-start",
                    _ => value,
                };
                switch (value)
                {
                    case "stretch" when free > 0:
                        foreach (Line line in _lines)
                            line.Cross += free / count;
                        break;
                    case "flex-end":
                        offset = free;
                        break;
                    case "center":
                        offset = free / 2;
                        break;
                    case "space-between" when free > 0 && count > 1:
                        between = free / (count - 1);
                        break;
                    case "space-around":
                        (offset, between) = free > 0 ? (free / count / 2, free / count) : (free / 2, 0);
                        break;
                    case "space-evenly":
                        (offset, between) = free > 0 ? (free / (count + 1), free / (count + 1)) : (free / 2, 0);
                        break;
                }
            }
            float position = offset;
            foreach (Line line in _lines)
            {
                line.Position = _wrapReverse ? _innerCross - position - line.Cross : position;
                position += line.Cross + _crossGap + between;
            }
        }

        private static (string Value, bool Safe) Split(string keyword) =>
            keyword.StartsWith("safe ", StringComparison.Ordinal) ? (keyword[5..], true)
            : keyword.StartsWith("unsafe ", StringComparison.Ordinal) ? (keyword[7..], false)
            : (keyword, false);

        // Stretches the items that stretch and lays every item out at its used sizes, unless its last layout already
        // was at them and no content's height depends on its height.
        private void FinalLayout(Item item)
        {
            LayoutBox child = item.Box;
            if (_row)
            {
                if (!item.Stretch)
                {
                    if (child.IsStale)
                        ItemLayout.Run(child, new(width, definiteHeight, item.Target), context, measure: false, canSkip: true);
                    return;
                }
                float crossContent = CrossLimit(
                    item,
                    item.Line!.Cross - (item.CrossStart ?? 0) - (item.CrossEnd ?? 0) - item.CrossBp
                );
                bool same =
                    !child.IsStale && child.Height == crossContent + item.CrossBp && !BlockLayout.HoldsPercentHeight(child);
                var sizes = new ItemLayout.Sizes(width, definiteHeight, item.Target, crossContent);
                if (!same && ItemLayout.Run(child, sizes, context, measure: false, canSkip: true))
                    item.Cross = child.Height;
                else
                    child.DefiniteHeight = child.LessLegend(crossContent);
                return;
            }
            float contentWidth = item.Stretch ? CrossContent(item, item.Line!.Cross) : item.Cross - item.CrossBp;
            // §9.8: a column item's main size is definite when the container's is, or its own basis.
            bool definite = (definiteHeight ?? item.Basis ?? item.Specified) is not null;
            bool laidOut =
                item.LaidOut
                && !child.IsStale
                && child.Width == contentWidth + item.CrossBp
                && child.Height == item.Target + item.MainBp
                && !(definite && BlockLayout.HoldsPercentHeight(child));
            if (!laidOut)
                ItemLayout.Run(
                    child,
                    new(width, definiteHeight, contentWidth, item.Target, IndefiniteHeight: !definite),
                    context,
                    measure: false,
                    canSkip: false
                );
            else if (definite)
                child.DefiniteHeight = child.LessLegend(item.Target);
            item.Cross = child.Width;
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
            float share = autos > 0 && free > 0 ? free / autos : 0;
            if (autos > 0 && free > 0)
                free = 0;
            foreach (Item item in items)
            {
                item.MainStart ??= share;
                item.MainEnd ??= share;
            }
            (float offset, float between) = Justify(free, items.Count);
            float position = offset;
            foreach (Item item in items)
            {
                float outer = item.OuterMain(item.Target);
                float start = _reverse ? _innerMain - position - outer : position;
                position += outer + _mainGap + between;
                float crossStart = CrossOffset(item, line);
                LayoutBox child = item.Box;
                if (_row)
                {
                    child.X = box.ContentLeft + start + item.MainStart!.Value;
                    child.Y = box.ContentTop + crossStart + item.CrossStart!.Value;
                    child.Margin = new BoxEdges(
                        item.CrossStart.Value,
                        item.MainEnd!.Value,
                        item.CrossEnd!.Value,
                        item.MainStart!.Value
                    );
                }
                else
                {
                    child.Y = box.ContentTop + start + item.MainStart!.Value;
                    child.X = box.ContentLeft + crossStart + item.CrossStart!.Value;
                    child.Margin = new BoxEdges(
                        item.MainStart!.Value,
                        item.CrossEnd!.Value,
                        item.MainEnd!.Value,
                        item.CrossStart.Value
                    );
                }
            }
        }

        // Where the first item's margin box starts from the main start, and the space added between items.
        private (float Offset, float Between) Justify(float free, int count)
        {
            (string value, bool safe) = Split(_style.Keyword(BoxStyles.JustifyContent));
            if (safe && free < 0)
                value = "flex-start";
            // start and end follow the writing mode, flex-start and flex-end the main axis; left and right are
            // physical on a row and behave as start on a column.
            value = value switch
            {
                "normal" or "stretch" => "flex-start",
                "start" => _reverse ? "flex-end" : "flex-start",
                "end" => _reverse ? "flex-start" : "flex-end",
                "left" => _reverse ? "flex-end" : "flex-start",
                "right" => _row != _reverse ? "flex-end" : "flex-start",
                _ => value,
            };
            return value switch
            {
                "flex-end" => (free, 0),
                "center" => (free / 2, 0),
                "space-between" => free > 0 && count > 1 ? (0, free / (count - 1)) : (0, 0),
                "space-around" => free > 0 ? (free / count / 2, free / count) : (free / 2, 0),
                "space-evenly" => free > 0 ? (free / (count + 1), free / (count + 1)) : (free / 2, 0),
                _ => (0, 0),
            };
        }

        // The item's margin-box start on the cross axis from the content box's cross start, auto margins resolved.
        private float CrossOffset(Item item, Line line)
        {
            float free = line.Cross - item.Cross - (item.CrossStart ?? 0) - (item.CrossEnd ?? 0);
            float offset;
            if (item.CrossStart is null || item.CrossEnd is null)
            {
                float room = Math.Max(0, free);
                if (item.CrossStart is null && item.CrossEnd is null)
                    (item.CrossStart, item.CrossEnd) = (room / 2, room / 2);
                else if (item.CrossStart is null)
                    item.CrossStart = room;
                else
                    item.CrossEnd = room;
                offset = 0;
            }
            else
            {
                (string value, bool safe) = Split(item.Align);
                if (safe && free < 0)
                    value = "flex-start";
                offset = value switch
                {
                    "flex-end" => free,
                    "center" => free / 2,
                    "baseline" or "last baseline" when _row => line.MaxAscent - item.Ascent,
                    "start" or "self-start" => _wrapReverse ? free : 0,
                    "end" or "self-end" => _wrapReverse ? 0 : free,
                    _ => 0,
                };
            }
            float outer = item.OuterCross;
            return _wrapReverse ? line.Position + line.Cross - offset - outer : line.Position + offset;
        }

        // The container's first baseline: the first line's first baseline-aligned item's, else its first item's,
        // synthesized from the item's border-box bottom when it has none.
        private void SetBaseline()
        {
            box.ContainerBaseline = null;
            if (_lines.Count == 0)
                return;
            List<Item> first = _lines[0].Items;
            Item item = first.Find(Baseline) ?? first[0];
            LayoutBox child = item.Box;
            box.ContainerBaseline = child.Y + (BlockLayout.FirstBaseline(child, context) ?? child.Height);
        }
    }
}
