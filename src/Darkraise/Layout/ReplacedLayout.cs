using System.Globalization;
using Darkraise.Css;
using Darkraise.Css.Values;
using Darkraise.Layout.Painting;
using Darkraise.Text.Html.Core;

namespace Darkraise.Layout;

internal enum ReplacedKind : byte
{
    None,

    // img and input type=image: the natural size the host's image sizes give.
    Image,

    // The outer svg element: its viewBox gives a natural ratio only.
    Svg,

    // video, iframe, embed, object: no natural size, 300x150.
    Embedded,

    // audio with controls.
    Audio,

    // A one-line text field: text, search, email, password, number and the other typed inputs.
    TextField,
    TextArea,

    // A drop-down select, and one shown as a list (multiple, or size above 1).
    Select,
    ListBox,
    CheckBox,
    Radio,
    Range,
    Color,
    Progress,
    Meter,

    // A list marker's disc, circle, square or disclosure triangle: Chrome draws it rather than its character.
    MarkerSymbol,
}

/// <summary>An image's natural size in CSS pixels, after its EXIF orientation.</summary>
internal readonly record struct ImageSize(float Width, float Height);

/// <summary>
/// Replaced elements and form fields (CSS 2.1 §10.3.2, §10.4, §10.6.2; CSS Sizing 4 §4 for <c>aspect-ratio</c>): their
/// natural sizes, and the used content size CSS gives them. Field sizes follow Chrome 150's.
/// </summary>
internal static class ReplacedLayout
{
    // The size of a replaced box that has none of its own (CSS 2.1 §10.3.2).
    internal const float DefaultWidth = 300;
    private const float DefaultHeight = 150;

    // Chrome's overlay-free scrollbar, which a text area that can show one reserves in its width.
    private const float ScrollbarWidth = 15;

    // Chrome's drop-down arrow area, and the padding at an option's sides in a list box.
    internal const float SelectArrow = 20;
    private const float OptionPadding = 4;

    // What a list box insets a group's options more than its label.
    private const float GroupIndent = 18;

    // A colour input's swatch: its border's two sides, and the room Chrome leaves beside and above it, both sides.
    private const float SwatchBorder = 2;
    private const float SwatchInsetX = 4;
    private const float SwatchInsetY = 8;

    private static readonly char[] ViewBoxSeparators = [' ', ',', '\t', '\n', '\r', '\f'];

    private static readonly char[] WhiteSpace = [' ', '\t', '\n', '\r', '\f'];

    internal static ReplacedKind KindOf(HtmlElement element, bool scripting)
    {
        switch (element.LocalName)
        {
            case "img":
                return ReplacedKind.Image;
            case "svg":
                return ReplacedKind.Svg;
            case "video" or "iframe" or "embed" or "object":
                return ReplacedKind.Embedded;
            case "audio":
                return ReplacedKind.Audio;
            // With scripting off a canvas shows its fallback content, as Chrome does.
            case "canvas":
                return scripting ? ReplacedKind.Embedded : ReplacedKind.None;
            case "textarea":
                return ReplacedKind.TextArea;
            case "select":
                return element.HasAttribute("multiple") || SizeAttribute(element, "size", 0) > 1
                    ? ReplacedKind.ListBox
                    : ReplacedKind.Select;
            case "progress":
                return ReplacedKind.Progress;
            case "meter":
                return ReplacedKind.Meter;
            case "input":
                return (element.GetAttributeValue("type") ?? "").ToLowerInvariant() switch
                {
                    "checkbox" => ReplacedKind.CheckBox,
                    "radio" => ReplacedKind.Radio,
                    "range" => ReplacedKind.Range,
                    "color" => ReplacedKind.Color,
                    "image" => ReplacedKind.Image,
                    // Laid out as buttons around their label (BoxTreeBuilder).
                    "submit" or "reset" or "button" => ReplacedKind.None,
                    _ => ReplacedKind.TextField,
                };
            default:
                return ReplacedKind.None;
        }
    }

    // The label a button-like input shows: its value, or the default for its type.
    internal static string? ButtonLabel(HtmlElement element)
    {
        if (element.LocalName != "input")
            return null;
        string type = (element.GetAttributeValue("type") ?? "").ToLowerInvariant();
        if (type is not ("submit" or "reset" or "button"))
            return null;
        return element.GetAttributeValue("value")
            ?? type switch
            {
                "submit" => "Submit",
                "reset" => "Reset",
                _ => "",
            };
    }

    // The natural width, height and ratio of a replaced box's content; null members are absent.
    internal static (float? Width, float? Height, double? Ratio) Natural(LayoutBox box, LayoutContext context)
    {
        ComputedStyle style = box.Style;
        if (box.Replaced == ReplacedKind.MarkerSymbol)
            return (ListMarkers.SymbolWidth(box, context.FontOf(style)), 0, null);
        HtmlElement element = box.Element!;
        switch (box.Replaced)
        {
            case ReplacedKind.Image:
                // No natural size known (no source, or none read yet): an empty box, as Chrome shows an image without
                // a source.
                if (context.ImageSizes?.Invoke(element) is not { } size)
                    return (0, 0, null);
                return (size.Width, size.Height, size.Width > 0 && size.Height > 0 ? size.Width / size.Height : null);
            case ReplacedKind.Svg:
                (float? svgWidth, float? svgHeight) = (SvgSide(element, "width", style), SvgSide(element, "height", style));
                return (
                    svgWidth,
                    svgHeight,
                    svgWidth > 0 && svgHeight > 0 ? svgWidth / svgHeight : ViewBoxRatio(element.GetAttributeValue("viewBox"))
                );
            case ReplacedKind.Embedded:
                return (DefaultWidth, DefaultHeight, 2);
            case ReplacedKind.Audio:
                return (300, 54, null);
            case ReplacedKind.CheckBox or ReplacedKind.Radio:
                return (13, 13, null);
            case ReplacedKind.Range:
                return (129, 16, null);
            case ReplacedKind.Color:
                return (SwatchInsetX + SwatchBorder, SwatchInsetY + SwatchBorder, null);
            // The user agent sheet gives a bar its size.
            case ReplacedKind.Progress or ReplacedKind.Meter:
                return (0, 0, null);
        }
        FontInfo font = context.FontOf(style);
        float charWidth = font.Metrics.ZeroAdvance;
        switch (box.Replaced)
        {
            case ReplacedKind.TextField:
                float line = FieldLine(box, font);
                if (TypedFields.Natural(element, font, line, TextSpacing.Of(style), context) is var (typedWidth, typedHeight))
                    return (typedWidth, typedHeight, null);
                return (font.WholeWidth(SizeAttribute(element, "size", 20) * charWidth), line, null);
            case ReplacedKind.TextArea:
                float columns = font.WholeWidth(SizeAttribute(element, "cols", 20) * charWidth);
                float scrollbar = box.Style.Keyword(BoxStyles.OverflowY) is "hidden" or "clip" ? 0 : ScrollbarWidth;
                return (columns + scrollbar, SizeAttribute(element, "rows", 2) * font.LineHeight, null);
            case ReplacedKind.Select:
                float widest = font.WholeWidth(WidestOption(element, style, font, context, isList: false) ?? 0);
                return DrawsArrow(box)
                    ? (widest + SelectArrow, FieldLine(box, font) + 2, null)
                    : (widest, FieldLine(box, font), null);
            default:
                int rows = Rows(element);
                return WidestOption(element, style, font, context, isList: true) is { } label
                    ? (
                        style.Snap(Math.Max(0, label + InlineLayout.Indent(style, null))) + OptionPadding,
                        rows * OptionHeight(font),
                        null
                    )
                    : (0, rows * (font.Ascent + font.Descent + 1), null);
        }
    }

    // A list box's row in Chrome: an option's line, at least 1.2em, and a pixel, whatever the select's line height.
    internal static float OptionHeight(FontInfo font) =>
        BoxStyles.Snap(Math.Max(font.NormalLineHeight, 1.2f * font.Size) + 1, font.DevicePixelRatio);

    // Whether a drop-down select shows its arrow and keeps room for it, rather than leaving both to the page.
    internal static bool DrawsArrow(LayoutBox box) =>
        box.Replaced == ReplacedKind.Select && box.Style.Keyword(BoxStyles.Appearance) != "none";

    // The line of a one-line field. A normal one leaves out the font's line gap in a drop-down select. In a text field Chrome
    // takes a normal one too where the line height is no larger than the font, or the field's own height is larger: both
    // compared with the line's whole device pixels.
    private static float FieldLine(LayoutBox box, FontInfo font)
    {
        ComputedStyle style = box.Style;
        if (box.Replaced == ReplacedKind.Select)
            return style.Get(BoxStyles.LineHeight) is CssKeyword ? font.Ascent + font.Descent : font.LineHeight;
        if (!TypedFields.IsText(box.Element!))
            return font.LineHeight;
        float line = MathF.Floor(font.LineHeight * font.DevicePixelRatio + 1f / 256) / font.DevicePixelRatio;
        bool isNormal =
            font.Size >= line
            || style.HasPercent(BoxStyles.Height)
            || style.Get(BoxStyles.Height) is CssNumeric height && height.Resolve(style.Lengths, 0) > line;
        return isNormal ? font.NormalLineHeight : font.LineHeight;
    }

    // Images, media and embedded content, which the specification calls replaced elements: not form fields or markers.
    internal static bool IsMedia(ReplacedKind kind) =>
        kind is ReplacedKind.Image or ReplacedKind.Svg or ReplacedKind.Embedded or ReplacedKind.Audio;

    // The boxes and fields a grid area stretches under normal alignment; media keep their size unless a page asks.
    internal static bool StretchesAsBox(ReplacedKind kind) => !IsMedia(kind) && kind != ReplacedKind.MarkerSymbol;

    // Whether a percentage makes the box's min-content contribution zero (CSS Sizing 3 §5.2.2). Chrome compresses media
    // by width and max-width, a form field by width alone, and a checkbox or radio button never.
    internal static bool IsCompressible(LayoutBox box) =>
        box.Style.HasPercent(BoxStyles.Width)
            ? box.Replaced is not (ReplacedKind.CheckBox or ReplacedKind.Radio)
            : IsMedia(box.Replaced) && box.Style.HasPercent(BoxStyles.MaxWidth);

    // The fields that scroll their content, whose automatic minimum size in a grid is zero as any scroll container's is.
    internal static bool Scrolls(ReplacedKind kind) => kind is ReplacedKind.TextArea or ReplacedKind.ListBox;

    // Whether a flex item's automatic minimum size is zero, as Chrome has it: a text area, a list box, a bar, audio
    // controls and an svg, which have no content size of their own there, and a field with a percentage width.
    internal static bool HasNoAutomaticMinimum(LayoutBox box) =>
        box.Replaced
            is ReplacedKind.TextArea
                or ReplacedKind.ListBox
                or ReplacedKind.Progress
                or ReplacedKind.Meter
                or ReplacedKind.Audio
                or ReplacedKind.Svg
        || (!IsMedia(box.Replaced) && IsCompressible(box));

    // A field's baseline from its border-box top, or null for its bottom margin edge.
    internal static float? Baseline(LayoutBox box, LayoutContext context)
    {
        switch (box.Replaced)
        {
            case ReplacedKind.CheckBox or ReplacedKind.Radio or ReplacedKind.Range:
                return box.Height;
            // The bottom of the swatch.
            case ReplacedKind.Color:
                return box.ContentTop + SwatchInsetY / 2 + Math.Max(SwatchBorder, box.ContentHeight - SwatchInsetY);
            case ReplacedKind.TextField when TypedFields.IsFile(box.Element!):
                return box.ContentTop + TypedFields.FileButtonEdge + context.FontOf(box.Style).Ascent;
            case ReplacedKind.TextField or ReplacedKind.Select:
                return box.ContentTop + TextBaseline(box, context.FontOf(box.Style));
            default:
                return null;
        }
    }

    // From the top of a one-line field's content box to the baseline of its text, whose line is centred in a taller box.
    internal static float TextBaseline(LayoutBox box, FontInfo font)
    {
        float line = FieldLine(box, font);
        return BoxStyles.Snap((box.ContentHeight - line) / 2, font.DevicePixelRatio) + font.HalfLeading(line) + font.Ascent;
    }

    // The first or last baseline a field has as a block or an item: its text's, which a text area and a list box have at
    // their first row alone; null without one.
    internal static float? BlockBaseline(LayoutBox box, bool first, LayoutContext context)
    {
        FontInfo Font() => context.FontOf(box.Style);
        return box.Replaced switch
        {
            ReplacedKind.CheckBox or ReplacedKind.Radio or ReplacedKind.Range => null,
            ReplacedKind.TextArea when first => box.ContentTop + ListMarkers.Above(Font()),
            ReplacedKind.ListBox when first && HasRow(box.Element!) => box.ContentTop + Font().Ascent,
            _ => Baseline(box, context),
        };
    }

    // Whether a select's list has a row to show.
    private static bool HasRow(HtmlElement select)
    {
        for (HtmlElement? child = select.FirstElementChild; child is not null; child = child.NextElementSibling)
            if (child.LocalName is "option" or "optgroup")
                return true;
        return false;
    }

    // The used content width and height (CSS 2.1 §10.3.2, §10.4 and §10.6.2): each is held to its own limits, and one the sheet
    // does not give follows the other through the ratio. Width and height are the specified content sizes, null for auto; the
    // limits are content sizes too, and the edges the borders and padding on each axis.
    internal static (float Width, float Height) Size(
        LayoutBox box,
        LayoutContext context,
        float? width,
        float? height,
        float available,
        (float Min, float Max) widths,
        (float Min, float Max) heights,
        (float Width, float Height) edges
    )
    {
        ComputedStyle style = box.Style;
        (float? naturalWidth, float? naturalHeight, double? naturalRatio) = Natural(box, context);
        if (Ratio(style, naturalRatio) is not { } ratio)
            return (
                Clamp(width ?? naturalWidth ?? DefaultWidth, widths),
                Clamp(height ?? naturalHeight ?? DefaultHeight, heights)
            );
        float Follow(float h) => style.Transfer(h, ratio, edges.Width, edges.Height);
        float w = Clamp(
            width ?? naturalWidth ?? (naturalHeight is { } natural ? Follow(natural) : Math.Max(0, available)),
            widths
        );
        float h = Clamp(height ?? style.Transfer(w, 1 / ratio, edges.Height, edges.Width), heights);
        return (width is null ? Clamp(Follow(h), widths) : w, h);
    }

    private static float Clamp(float value, (float Min, float Max) limits) => Math.Max(limits.Min, Math.Min(value, limits.Max));

    // aspect-ratio: auto keeps the natural ratio, a ratio alone replaces it, auto with a ratio is the fallback (CSS
    // Sizing 4 §4.1).
    private static double? Ratio(ComputedStyle style, double? natural) =>
        style.Get(BoxStyles.AspectRatio) switch
        {
            CssKeyword => natural,
            CssValueList { Separator: CssSeparator.Space } => natural ?? style.Ratio(),
            _ => style.Ratio() ?? natural,
        };

    // A percentage is no natural size.
    private static float? SvgSide(HtmlElement svg, string name, ComputedStyle style) =>
        svg.GetAttributeValue(name) is { } text && !text.Contains('%')
            ? SvgReader.Length(text, 0, style.Lengths.FontSize) is >= 0 and var length
                ? length
                : null
            : null;

    private static double? ViewBoxRatio(string? viewBox)
    {
        if (viewBox is null)
            return null;
        string[] parts = viewBox.Split(ViewBoxSeparators, StringSplitOptions.RemoveEmptyEntries);
        if (
            parts.Length == 4
            && double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double w)
            && double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out double h)
            && w > 0
            && h > 0
        )
            return w / h;
        return null;
    }

    // How many rows a list box shows.
    internal static int Rows(HtmlElement select) => SizeAttribute(select, "size", 0) is > 1 and var rows ? rows : 4;

    // HTML's rules for parsing non-negative integers; the default for a missing, invalid or zero value.
    internal static int SizeAttribute(HtmlElement element, string name, int fallback)
    {
        string? value = element.GetAttributeValue(name);
        if (value is null)
            return fallback;
        ReadOnlySpan<char> text = value.AsSpan().Trim(" \t\n\f\r");
        if (text.Length > 0 && text[0] == '+')
            text = text[1..];
        int end = 0;
        while (end < text.Length && end < 9 && char.IsAsciiDigit(text[end]))
            end++;
        return end > 0 && int.TryParse(text[..end], NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n > 0
            ? n
            : fallback;
    }

    // The widest row of a select's list, in the select's font: null without one. A drop-down measures its options, those
    // of a group behind four spaces; a list box measures a group's label too.
    private static float? WidestOption(HtmlElement select, ComputedStyle style, FontInfo font, LayoutContext context, bool isList)
    {
        TextSpacing spacing = TextSpacing.Of(style);
        float? widest = null;
        void Add(HtmlElement row, string text, float indent)
        {
            if (row.GetAttributeValue("label") is { Length: > 0 } label)
                text = label;
            else
                text = string.Join(' ', text.Split(WhiteSpace, StringSplitOptions.RemoveEmptyEntries));
            // A drop-down shows its options in its own language.
            text = context.Transform(text, style, isList ? row : select, '\0', out _);
            widest = Math.Max(widest ?? 0, (text.Length > 0 ? context.SpacedWidth(font, text, spacing) : 0) + indent);
        }
        for (HtmlElement? child = select.FirstElementChild; child is not null; child = child.NextElementSibling)
        {
            if (child.LocalName == "option")
                Add(child, child.InnerText, 0);
            if (child.LocalName != "optgroup")
                continue;
            if (isList)
                Add(child, "", 0);
            for (HtmlElement? option = child.FirstElementChild; option is not null; option = option.NextElementSibling)
                if (option.LocalName == "option")
                    Add(option, option.InnerText, isList ? GroupIndent : context.SpacedWidth(font, "    ", spacing));
        }
        return widest;
    }
}
