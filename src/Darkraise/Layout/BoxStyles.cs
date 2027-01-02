using System.Runtime.CompilerServices;
using Darkraise.Css;
using Darkraise.Css.Values;

namespace Darkraise.Layout;

/// <summary>The properties layout reads, and their used values in CSS pixels.</summary>
internal static class BoxStyles
{
    internal static readonly CssProperty Display = P("display");
    internal static readonly CssProperty Position = P("position");
    internal static readonly CssProperty Float = P("float");
    internal static readonly CssProperty Clear = P("clear");
    internal static readonly CssProperty Width = P("width");
    internal static readonly CssProperty Height = P("height");
    internal static readonly CssProperty MinWidth = P("min-width");
    internal static readonly CssProperty MaxWidth = P("max-width");
    internal static readonly CssProperty MinHeight = P("min-height");
    internal static readonly CssProperty MaxHeight = P("max-height");
    internal static readonly CssProperty BoxSizing = P("box-sizing");
    internal static readonly CssProperty AspectRatio = P("aspect-ratio");
    internal static readonly CssProperty OverflowX = P("overflow-x");
    internal static readonly CssProperty OverflowY = P("overflow-y");
    internal static readonly CssProperty Content = P("content");
    internal static readonly CssProperty CounterReset = P("counter-reset");
    internal static readonly CssProperty CounterIncrement = P("counter-increment");
    internal static readonly CssProperty CounterSet = P("counter-set");
    internal static readonly CssProperty Quotes = P("quotes");
    internal static readonly CssProperty FontFamily = P("font-family");
    internal static readonly CssProperty FontWeight = P("font-weight");
    internal static readonly CssProperty FontStyle = P("font-style");
    internal static readonly CssProperty FontStretch = P("font-stretch");
    internal static readonly CssProperty LineHeight = P("line-height");
    internal static readonly CssProperty WhiteSpaceCollapse = P("white-space-collapse");
    internal static readonly CssProperty TextWrapMode = P("text-wrap-mode");
    internal static readonly CssProperty TextWrapStyle = P("text-wrap-style");
    internal static readonly CssProperty TextAlign = P("text-align");
    internal static readonly CssProperty RubyAlign = P("ruby-align");
    internal static readonly CssProperty RubyPosition = P("ruby-position");
    internal static readonly CssProperty TextIndent = P("text-indent");
    internal static readonly CssProperty TextTransform = P("text-transform");
    internal static readonly CssProperty LetterSpacing = P("letter-spacing");
    internal static readonly CssProperty WordSpacing = P("word-spacing");
    internal static readonly CssProperty TabSize = P("tab-size");
    internal static readonly CssProperty OverflowWrap = P("overflow-wrap");
    internal static readonly CssProperty WordBreak = P("word-break");
    internal static readonly CssProperty Hyphens = P("hyphens");
    internal static readonly CssProperty VerticalAlign = P("vertical-align");
    internal static readonly CssProperty TextOverflow = P("text-overflow");
    internal static readonly CssProperty LineClamp = P("-webkit-line-clamp");
    internal static readonly CssProperty BoxOrient = P("-webkit-box-orient");
    internal static readonly CssProperty TextDecorationLine = P("text-decoration-line");
    internal static readonly CssProperty ListStyleType = P("list-style-type");
    internal static readonly CssProperty ListStylePosition = P("list-style-position");
    internal static readonly CssProperty ListStyleImage = P("list-style-image");
    internal static readonly CssProperty FlexDirection = P("flex-direction");
    internal static readonly CssProperty FlexWrap = P("flex-wrap");
    internal static readonly CssProperty FlexGrow = P("flex-grow");
    internal static readonly CssProperty FlexShrink = P("flex-shrink");
    internal static readonly CssProperty FlexBasis = P("flex-basis");
    internal static readonly CssProperty Order = P("order");
    internal static readonly CssProperty JustifyContent = P("justify-content");
    internal static readonly CssProperty AlignContent = P("align-content");
    internal static readonly CssProperty AlignItems = P("align-items");
    internal static readonly CssProperty AlignSelf = P("align-self");
    internal static readonly CssProperty UnicodeBidi = P("unicode-bidi");
    internal static readonly CssProperty TextBoxTrim = P("text-box-trim");
    internal static readonly CssProperty TextBoxEdge = P("text-box-edge");
    internal static readonly CssProperty RowGap = P("row-gap");
    internal static readonly CssProperty ColumnGap = P("column-gap");
    internal static readonly CssProperty JustifyItems = P("justify-items");
    internal static readonly CssProperty JustifySelf = P("justify-self");
    internal static readonly CssProperty GridTemplateColumns = P("grid-template-columns");
    internal static readonly CssProperty GridTemplateRows = P("grid-template-rows");
    internal static readonly CssProperty GridTemplateAreas = P("grid-template-areas");
    internal static readonly CssProperty GridAutoColumns = P("grid-auto-columns");
    internal static readonly CssProperty GridAutoRows = P("grid-auto-rows");
    internal static readonly CssProperty GridAutoFlow = P("grid-auto-flow");
    internal static readonly CssProperty GridColumnStart = P("grid-column-start");
    internal static readonly CssProperty GridColumnEnd = P("grid-column-end");
    internal static readonly CssProperty GridRowStart = P("grid-row-start");
    internal static readonly CssProperty GridRowEnd = P("grid-row-end");
    internal static readonly CssProperty Appearance = P("appearance");
    internal static readonly CssProperty BorderCollapse = P("border-collapse");
    internal static readonly CssProperty BorderSpacing = P("border-spacing");
    internal static readonly CssProperty TableLayout = P("table-layout");
    internal static readonly CssProperty CaptionSide = P("caption-side");

    private static readonly string[] SideNames = ["top", "right", "bottom", "left"];
    private static readonly CssProperty[] Margins = Sides("margin-{0}");
    private static readonly CssProperty[] Paddings = Sides("padding-{0}");
    private static readonly CssProperty[] Borders = Sides("border-{0}-width");
    private static readonly CssProperty[] BorderStyles = Sides("border-{0}-style");
    private static readonly CssProperty[] Insets = [.. SideNames.Select(P)];

    private static CssProperty P(string name) => CssProperties.Find(name) ?? throw new InvalidOperationException(name);

    private static CssProperty[] Sides(string pattern) => [.. SideNames.Select(side => P(string.Format(null, pattern, side)))];

    internal static bool WrapsText(this ComputedStyle style) => style.Keyword(TextWrapMode) == "wrap";

    internal static bool CollapsesSpaces(this ComputedStyle style) =>
        style.Keyword(WhiteSpaceCollapse) is "collapse" or "preserve-breaks";

    internal static bool KeepsNewlines(this ComputedStyle style) => style.Keyword(WhiteSpaceCollapse) != "collapse";

    // Lengths become layout units of 1/64 device pixel, truncated and clamped to their 32-bit range, as Chrome stores them.
    internal static float Snap(this ComputedStyle style, double value) => Snap(value, style.Lengths.DevicePixelRatio);

    // A little is added for what the division by the ratio lost in the value.
    internal static float Snap(double value, double devicePixelRatio) =>
        devicePixelRatio == 1
            ? (float)(Math.Truncate(Math.Clamp(value * 64, -MaxLayoutUnit, MaxLayoutUnit)) / 64)
            : (float)(
                Math.Truncate(Math.Clamp(value * devicePixelRatio * 64 + 0.01, -MaxLayoutUnit, MaxLayoutUnit))
                / 64
                / devicePixelRatio
            );

    private const double MaxLayoutUnit = int.MaxValue;

    internal static string Keyword(this ComputedStyle style, CssProperty property) =>
        style.Get(property) is CssKeyword keyword ? keyword.Name : "";

    // Where align-content puts the content of a block container or a table cell, by its name in vertical-align: null for normal.
    // Space around the content centres it, and stretching or parting it does nothing (CSS Box Alignment 3 §5.3).
    internal static string? BlockAlignment(this ComputedStyle style)
    {
        string value = style.Keyword(AlignContent);
        return value[(value.LastIndexOf(' ') + 1)..] switch
        {
            "" or "normal" => null,
            "center" or "space-around" or "space-evenly" => "middle",
            "end" or "flex-end" => "bottom",
            "baseline" => "baseline",
            _ => "top",
        };
    }

    // The side a box of the style floats to in a container of a flow: a box's own is LayoutBox.FloatSide.
    internal static FloatSides FloatSide(this ComputedStyle style, StyleFlow container) =>
        style.Keyword(Float) switch
        {
            "left" => FloatSides.Left,
            "right" => FloatSides.Right,
            "inline-start" => container.IsRightToLeft ? FloatSides.Right : FloatSides.Left,
            "inline-end" => container.IsRightToLeft ? FloatSides.Left : FloatSides.Right,
            _ => FloatSides.None,
        };

    // The floats a box of the style goes below in a container of a flow: a box's own are LayoutBox.ClearedSides.
    internal static FloatSides ClearedSides(this ComputedStyle style, StyleFlow container) =>
        style.Keyword(Clear) switch
        {
            "left" => FloatSides.Left,
            "right" => FloatSides.Right,
            "both" => FloatSides.Both,
            "inline-start" => container.IsRightToLeft ? FloatSides.Right : FloatSides.Left,
            "inline-end" => container.IsRightToLeft ? FloatSides.Left : FloatSides.Right,
            _ => FloatSides.None,
        };

    // Whether a style floats a box to either side, whatever its container's flow.
    internal static bool Floats(this ComputedStyle style) => style.Keyword(Float) is not ("none" or "");

    // How much of a line's free width lies before a form field's text.
    internal static float FieldAlign(this ComputedStyle style) =>
        style.Keyword(TextAlign) switch
        {
            "center" or "-webkit-center" => 0.5f,
            "right" or "-webkit-right" => 1,
            "left" or "-webkit-left" => 0,
            "end" => style.Flow.IsRightToLeft ? 0 : 1,
            _ => style.Flow.IsRightToLeft ? 1 : 0,
        };

    // A length or percentage, a percentage of the basis (0 without one); a keyword is 0.
    internal static float Length(this ComputedStyle style, CssProperty property, float? basis) =>
        style.Get(property) is CssNumeric numeric && (basis is not null || !numeric.HasPercent)
            ? style.Snap(numeric.Resolve(style.Lengths, basis ?? 0))
            : 0;

    // Null for auto, none, a keyword or a percentage without a basis. Without one stretch is auto, too.
    internal static float? LengthOrNull(this ComputedStyle style, CssProperty property, float? basis) =>
        style.Get(property) switch
        {
            CssNumeric numeric when basis is not null || !numeric.HasPercent => style.Snap(
                numeric.Resolve(style.Lengths, basis ?? 0)
            ),
            CssKeyword { Name: "stretch" } when basis is { } room => style.Stretched(property, room),
            _ => null,
        };

    // The size that makes the margin box as large as the containing block (CSS Sizing 4 §6.3), as box-sizing counts it.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static float Stretched(this ComputedStyle style, CssProperty property, float room)
    {
        bool isWidth = property == Width || property == MinWidth || property == MaxWidth || property == FlexBasis;
        float? basis = isWidth ? room : null;
        int side = isWidth ? 3 : 0;
        float size = room - (style.Margin(side, basis) ?? 0) - (style.Margin(isWidth ? 1 : 2, basis) ?? 0);
        if (!style.IsBorderBox())
        {
            BoxEdges border = style.BorderWidths();
            BoxEdges padding = style.PaddingEdges(basis);
            size -= isWidth ? border.Horizontal + padding.Horizontal : border.Vertical + padding.Vertical;
        }
        return Math.Max(0, size);
    }

    internal static bool IsStretch(this ComputedStyle style, CssProperty property) => style.Keyword(property) == "stretch";

    // A size that asks for the box's content size (CSS Sizing 3 §3.1), which LengthOrNull leaves out.
    internal static bool IsSizingKeyword(this ComputedStyle style, CssProperty property) =>
        style.Keyword(property) is "min-content" or "max-content" or "fit-content";

    internal static bool HasPercent(this ComputedStyle style, CssProperty property) =>
        style.Get(property) is CssNumeric { HasPercent: true };

    internal static bool HasPercentHeight(this ComputedStyle style) =>
        style.IsPartOfHeight(Height) || style.IsPartOfHeight(MinHeight) || style.IsPartOfHeight(MaxHeight);

    // Whether the size hangs on the containing block's.
    internal static bool IsPartOfHeight(this ComputedStyle style, CssProperty property) =>
        style.HasPercent(property) || style.IsStretch(property);

    // Whether a relative position moves the box by a percentage of its container's height.
    internal static bool HasPercentShift(this ComputedStyle style) =>
        style.PositionScheme() == "relative" && (style.HasPercent(Insets[0]) || style.HasPercent(Insets[2]));

    // subgrid, perhaps with names for the lines.
    internal static bool IsSubgrid(this ComputedStyle style, CssProperty template) =>
        style.Get(template) is CssValueList { Items: [CssKeyword { Name: "subgrid" }, ..] };

    // Whether a percentage of a grid's height sizes one of its rows.
    internal static bool HasPercentRow(this ComputedStyle style) =>
        HoldsPercent(style.Get(GridTemplateRows)) || HoldsPercent(style.Get(GridAutoRows));

    private static bool HoldsPercent(CssValue? value) =>
        value switch
        {
            CssNumeric numeric => numeric.HasPercent,
            CssValueList list => list.Items.Any(HoldsPercent),
            CssFunctionValue function => function.Arguments.Any(HoldsPercent),
            _ => false,
        };

    internal static bool IsAuto(this ComputedStyle style, CssProperty property) => style.Get(property) is CssKeyword;

    internal static BoxEdges BorderWidths(this ComputedStyle style) =>
        new(style.LineWidth(Borders[0]), style.LineWidth(Borders[1]), style.LineWidth(Borders[2]), style.LineWidth(Borders[3]));

    // A border's or an outline's width: whole device pixels, which layout units would cut short at a scale such as 1.25.
    internal static float LineWidth(this ComputedStyle style, CssProperty property) =>
        style.Get(property) is CssNumeric width ? (float)width.Resolve(style.Lengths, 0) : 0;

    internal static string BorderStyle(this ComputedStyle style, int side) => style.Keyword(BorderStyles[side]);

    internal static BoxEdges PaddingEdges(this ComputedStyle style, float? basis) =>
        new(
            Math.Max(0, style.Length(Paddings[0], basis)),
            Math.Max(0, style.Length(Paddings[1], basis)),
            Math.Max(0, style.Length(Paddings[2], basis)),
            Math.Max(0, style.Length(Paddings[3], basis))
        );

    // A margin's used value; null for auto.
    internal static float? Margin(this ComputedStyle style, int side, float? basis) =>
        style.Get(Margins[side]) is CssKeyword ? null : style.Length(Margins[side], basis);

    // An inset (top, right, bottom, left); null for auto or a percentage without a basis.
    internal static float? Inset(this ComputedStyle style, int side, float? basis) => style.LengthOrNull(Insets[side], basis);

    internal static string PositionScheme(this ComputedStyle style) => style.Keyword(Position);

    internal static bool IsBorderBox(this ComputedStyle style) => style.Keyword(BoxSizing) == "border-box";

    // overflow other than visible and clip makes a scroll container, which establishes a formatting context.
    internal static bool IsScrollContainer(this ComputedStyle style) =>
        style.Keyword(OverflowX) is not ("visible" or "clip") || style.Keyword(OverflowY) is not ("visible" or "clip");

    // A ratio width / height, or null for auto.
    internal static double? Ratio(this ComputedStyle style)
    {
        CssValue value = style.Get(AspectRatio);
        if (value is CssValueList { Separator: CssSeparator.Space, Items: [_, var ratio] })
            value = ratio;
        if (value is CssValueList { Separator: CssSeparator.Slash, Items: [CssNumeric w, CssNumeric h] })
        {
            double width = w.Resolve(style.Lengths, 0);
            double height = h.Resolve(style.Lengths, 0);
            // One no size can be multiplied with says as little as one of 0.
            float ratioOfSides = (float)(width / height);
            return width > 0 && height > 0 && float.IsNormal(ratioOfSides) && float.IsNormal(1 / ratioOfSides)
                ? width / height
                : null;
        }
        return null;
    }

    // The size of a content box on one axis that an aspect ratio, as that axis over the other, makes of its size on the other
    // axis: a ratio is one of border boxes under box-sizing, but with auto always of content boxes (CSS Sizing 4 §4.1).
    internal static float Transfer(this ComputedStyle style, float size, double ratio, float bp, float otherBp) =>
        Math.Max(
            0,
            style.Snap(
                RatioSlack
                    + (
                        style.IsBorderBox()
                        && style.Get(AspectRatio) is not (CssKeyword or CssValueList { Separator: CssSeparator.Space })
                            ? (size + otherBp) * ratio - bp
                            : size * ratio
                    )
            )
        );

    // What a division loses is much less than a layout unit, and must not cost one.
    private const double RatioSlack = 1.0 / 8192;

    internal static bool IsLineClamped(this ComputedStyle style, out int lines)
    {
        lines = style.Get(LineClamp) is CssNumericLiteral { Value: var n } ? (int)n : 0;
        return lines > 0
            && style.Keyword(Display) is "-webkit-box" or "-webkit-inline-box"
            && style.Keyword(BoxOrient) is "vertical" or "block-axis";
    }

    internal static bool IsFlexContainer(this ComputedStyle style) => style.Keyword(Display) is "flex" or "inline-flex";

    internal static bool IsGridContainer(this ComputedStyle style) => style.Keyword(Display) is "grid" or "inline-grid";

    internal static float Number(this ComputedStyle style, CssProperty property) =>
        style.Get(property) is CssNumericLiteral number ? (float)number.Value : 0;

    // A gap's used value: normal is 0 in flex layout, and a percentage without a basis resolves against 0.
    internal static float Gap(this ComputedStyle style, CssProperty property, float? basis) =>
        style.Get(property) is CssNumeric numeric ? style.Snap(numeric.Resolve(style.Lengths, basis ?? 0)) : 0;

    internal static bool HasTextDecoration(this ComputedStyle style) => style.Keyword(TextDecorationLine) != "none";
}
