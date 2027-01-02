using System.Globalization;
using Darkraise.Css;
using Darkraise.Css.Selectors;
using Darkraise.Css.Values;
using Darkraise.Layout.Painting;
using Darkraise.Layout.Text;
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
internal readonly record struct ImageSize(float Width, float Height)
{
    // Of a picture from an image-set(), which may have several pixels for each CSS pixel.
    internal ImageSize Of(CssUrl picture) =>
        picture.Density == 1 ? this : new(Scaled(Width, picture.Density), Scaled(Height, picture.Density));

    private static float Scaled(float side, double density) => (float)Math.Min(side / density, CssNumeric.LargestLength);
}

/// <summary>
/// Replaced elements and form fields (CSS 2.1 §10.3.2, §10.4, §10.6.2; CSS Sizing 4 §4 for <c>aspect-ratio</c>): their
/// natural sizes, and the used content size CSS gives them. Field sizes follow Chrome 150's.
/// </summary>
internal static class ReplacedLayout
{
    // The size of a replaced box that has none of its own (CSS 2.1 §10.3.2).
    internal const float DefaultWidth = 300;
    internal const float DefaultHeight = 150;

    // Chrome's overlay-free scrollbar, at the scale of the display.
    private const float ScrollbarWidth = 15;

    // The padding at an option's sides in a list box.
    private const float OptionPadding = 4;

    // What a list box insets a group's options more than its label.
    private const float GroupIndent = 18;

    // The room Chrome leaves beside and above a colour input's swatch, both sides.
    private const float SwatchInsetX = 4;
    private const float SwatchInsetY = 8;

    // The fonts, most of them of old Macs, whose average character width Chrome does not take.
    private static readonly HashSet<string> UnsureAverages = new(StringComparer.Ordinal)
    {
        "American Typewriter",
        "Arial Hebrew",
        "Chalkboard",
        "Cochin",
        "Corsiva Hebrew",
        "Courier",
        "Euphemia UCAS",
        "Geneva",
        "Gill Sans",
        "Hei",
        "Helvetica",
        "Hoefler Text",
        "InaiMathi",
        "Kai",
        "Lucida Grande",
        "Marker Felt",
        "Monaco",
        "Mshtakan",
        "New Peninim MT",
        "Osaka",
        "Raanana",
        "STHeiti",
        "Symbol",
        "Times",
        "Apple Braille",
        "Apple LiGothic",
        "Apple LiSung",
        "Apple Symbols",
        "AppleGothic",
        "AppleMyungjo",
        "#GungSeo",
        "#HeadLineA",
        "#PCMyungjo",
        "#PilGi",
    };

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
            case "video" or "iframe" or "embed":
                return ReplacedKind.Embedded;
            case "object":
                return KindOfObject(element);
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

    // The attribute that names the file of an image.
    internal static string SourceAttribute(HtmlElement image) => image.LocalName == "object" ? "data" : "src";

    // An object shows an image or a page; what is of another type, or of none, shows the object's content instead.
    private static ReplacedKind KindOfObject(HtmlElement element)
    {
        if (element.GetAttributeValue("data")?.Trim() is not { Length: > 0 } address)
            return ReplacedKind.None;
        string? type = element.GetAttributeValue("type")?.Split(';')[0].Trim().ToLowerInvariant();
        if (type is not { Length: > 0 })
            type = TypeNamed(address);
        return type switch
        {
            _ when type.StartsWith("image/", StringComparison.Ordinal) => ReplacedKind.Image,
            ""
            or "text/html"
            or "text/plain"
            or "text/xml"
            or "application/xml"
            or "application/xhtml+xml"
            or "application/pdf" => ReplacedKind.Embedded,
            _ => ReplacedKind.None,
        };
    }

    // The type an address says its file has; "" for one that says nothing about an image.
    private static string TypeNamed(string address)
    {
        if (address.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            int end = address.AsSpan().IndexOfAny(";,");
            return end < 0 ? "" : address[5..end].Trim().ToLowerInvariant();
        }
        int cut = address.AsSpan().IndexOfAny("?#");
        string path = cut < 0 ? address : address[..cut];
        return path[(path.LastIndexOf('.') + 1)..].ToLowerInvariant() switch
        {
            "png" or "apng" or "jpg" or "jpeg" or "gif" or "webp" or "avif" or "bmp" or "ico" or "svg" => "image/",
            _ => "",
        };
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

    private static bool IsSizedAuto(string? sizes) =>
        sizes is not null
        && sizes.StartsWith("auto", StringComparison.OrdinalIgnoreCase)
        && (sizes.Length == 4 || sizes[4] == ',');

    // The natural width, height and ratio of a replaced box's content; null members are absent.
    internal static (float? Width, float? Height, double? Ratio) Natural(LayoutBox box, LayoutContext context)
    {
        ComputedStyle style = box.Style;
        if (box.Replaced == ReplacedKind.MarkerSymbol)
            return (ListMarkers.SymbolWidth(box, context.FontOf(style)), 0, null);
        if (box.Picture is { } picture)
            return context.PictureSizeOf(picture, box.Origin)?.Of(picture) is { Width: > 0, Height: > 0 } natural
                ? (natural.Width, natural.Height, natural.Width / natural.Height)
                : (0, 0, null);
        HtmlElement element = box.Element!;
        switch (box.Replaced)
        {
            case ReplacedKind.Image:
                // No natural size known (no source, or none read yet): an empty box, as Chrome shows an image without
                // a source.
                ImageSize? known = context.ImageSizeOf(element);
                // HTML §15.4.3 contains the size of an image that chooses its file by its width.
                if (element.LocalName == "img" && IsSizedAuto(element.GetAttributeValue("sizes")))
                    return (DefaultWidth, DefaultHeight, null);
                if (known is not { } size)
                    return (0, 0, null);
                return (size.Width, size.Height, size.Width > 0 && size.Height > 0 ? size.Width / size.Height : null);
            case ReplacedKind.Svg:
                (float? svgWidth, float? svgHeight) = (SvgSide(element, "width", style), SvgSide(element, "height", style));
                return (
                    svgWidth,
                    svgHeight,
                    svgWidth > 0 && svgHeight > 0 ? svgWidth / svgHeight : ViewBoxRatio(element.GetAttributeValue("viewBox"))
                );
            case ReplacedKind.Embedded when element.LocalName == "canvas":
                float canvasWidth = IntegerAttribute(element, "width") ?? DefaultWidth;
                float canvasHeight = IntegerAttribute(element, "height") ?? DefaultHeight;
                return (canvasWidth, canvasHeight, canvasWidth > 0 && canvasHeight > 0 ? canvasWidth / canvasHeight : null);
            // A page has no ratio of its own: a frame that is given one side alone keeps the other of 300x150.
            case ReplacedKind.Embedded:
                return (DefaultWidth, DefaultHeight, element.LocalName == "iframe" ? null : 2);
            case ReplacedKind.Audio:
                return (300, 54, null);
            case ReplacedKind.CheckBox or ReplacedKind.Radio:
                return (13, 13, null);
            case ReplacedKind.Range:
                return (129, 16, null);
            case ReplacedKind.Color:
                float swatchBorders = SwatchBorders(style);
                return (SwatchInsetX + swatchBorders, SwatchInsetY + swatchBorders, null);
            // The user agent sheet gives a bar its size.
            case ReplacedKind.Progress or ReplacedKind.Meter:
                return (0, 0, null);
        }
        FontInfo font = context.FontOf(style);
        float ratio = font.DevicePixelRatio;
        switch (box.Replaced)
        {
            case ReplacedKind.TextField:
                float line = FieldLine(box, font);
                if (TypedFields.Natural(element, font, line, style, context) is var (typedWidth, typedHeight))
                    return (typedWidth, typedHeight, null);
                float characters = CharactersWidth(font, style, SizeAttribute(element, "size", 20), addsMaximum: true);
                return (Math.Max(0, characters), line, null);
            case ReplacedKind.TextArea:
                float columns = CharactersWidth(font, style, SizeAttribute(element, "cols", 20), addsMaximum: false);
                float scrollbar = box.Style.Keyword(BoxStyles.OverflowY) is "hidden" or "clip"
                    ? 0
                    : FontInfo.Rounded(ScrollbarWidth * DisplayScale(style), 1) / ratio;
                return (
                    Math.Max(0, columns + scrollbar),
                    style.Snap(SizeAttribute(element, "rows", 2) * (double)font.LineHeight),
                    null
                );
            case ReplacedKind.Select:
                float widest = font.WholeWidth(WidestOption(element, style, font, context, isList: false) ?? 0);
                return DrawsArrow(box)
                    ? (widest + SelectStart(style) + SelectEnd(style), FieldLine(box, font) + 2 * Floored(1, ratio), null)
                    : (widest, FieldLine(box, font), null);
            default:
                int rows = Rows(element);
                return WidestOption(element, style, font, context, isList: true) is { } label
                    ? (
                        style.Snap(Math.Max(0, label + InlineLayout.Indent(style, null))) + OptionPadding,
                        rows * OptionHeight(font),
                        null
                    )
                    : (0, rows * (font.Ascent + font.Descent + 1 / ratio), null);
        }
    }

    // A list box's row in Chrome: an option's line, at least 1.2em, and a pixel, whatever the select's line height.
    internal static float OptionHeight(FontInfo font) =>
        BoxStyles.Snap(Math.Max(font.NormalLineHeight, 1.2f * font.Size), font.DevicePixelRatio)
        + BoxStyles.Snap(1, font.DevicePixelRatio);

    // The width Chrome gives a field for a number of characters (its LayoutTextControl): an average character's is rounded up to
    // whole device pixels where it is at least half way there, and the sum always. A one-line field adds what the font's widest
    // glyph has more. Where the average is not to be trusted, as that of a font of full-width characters, a zero and its letter
    // spacing take its place, and nothing is added. A font whose average is negative can make it so.
    internal static float CharactersWidth(FontInfo font, ComputedStyle style, int count, bool addsMaximum)
    {
        FontLineMetrics metrics = font.Metrics;
        float average = metrics.AverageAdvance != 0 ? metrics.AverageAdvance : metrics.ZeroAdvance;
        float extra = 0;
        if (average > 1.7f * metrics.ZeroAdvance || HasUnsureAverage(style))
            average = metrics.ZeroAdvance + TextSpacing.Of(style).Letter;
        else
        {
            average = Math.Max(average, FontInfo.Rounded(average, font.DevicePixelRatio));
            if (addsMaximum)
                extra = Math.Max(0, FontInfo.Rounded(metrics.MaxAdvance, font.DevicePixelRatio) - average);
        }
        return style.Snap(font.WholeWidth(count * average + extra));
    }

    // By the first family a page names, whichever font it gets, and with regard to case.
    private static bool HasUnsureAverage(ComputedStyle style)
    {
        CssValue family = style.Get(BoxStyles.FontFamily);
        if (family is CssValueList { Items: [var first, ..] })
            family = first;
        return family is CssString name && UnsureAverages.Contains(name.Text);
    }

    // Whole device pixels of a length, rounded down as Chrome does the paddings of a select and the borders of a field's parts.
    internal static float Floored(float length, float devicePixelRatio) =>
        MathF.Floor(length * devicePixelRatio + 1f / 256) / devicePixelRatio;

    // The device pixels of a device-independent one, which the page's zoom does not change.
    private static float DisplayScale(ComputedStyle style) => (float)(style.Lengths.DevicePixelRatio / style.Lengths.Zoom);

    // The room a drop-down select keeps before its text.
    internal static float SelectStart(ComputedStyle style) => Floored(4, (float)style.Lengths.DevicePixelRatio);

    // The room it keeps after it, for its arrow: a pixel and at least 15, of the page's and, where those are more, the display's.
    internal static float SelectEnd(ComputedStyle style)
    {
        float ratio = (float)style.Lengths.DevicePixelRatio;
        return Floored(ratio + Math.Max(Floored(ScrollbarWidth * DisplayScale(style), 1), ScrollbarWidth * ratio), 1) / ratio;
    }

    // The two sides of the border of a colour input's swatch, a pixel each and never less than a device pixel.
    private static float SwatchBorders(ComputedStyle style)
    {
        float ratio = (float)style.Lengths.DevicePixelRatio;
        return 2 * Math.Max(1 / ratio, Floored(1, ratio));
    }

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
        float line = Floored(font.LineHeight, font.DevicePixelRatio);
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
                return box.ContentTop + SwatchInsetY / 2 + Math.Max(SwatchBorders(box.Style), box.ContentHeight - SwatchInsetY);
            case ReplacedKind.TextField when TypedFields.IsFile(box.Element!):
                return box.ContentTop + TypedFields.FileLineOf(box.Element!, box.Style, context, box.ContentWidth).Baseline;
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
        for (HtmlElement? at = SelectOptions.Next(select, null); at is not null; at = SelectOptions.Next(select, at))
            if (at.LocalName is "option" or "optgroup")
                return true;
        return false;
    }

    // The used content width and height (CSS 2.1 §10.3.2, §10.4 and §10.6.2): each is held to its own limits, and one the sheet
    // does not give follows the other through the ratio. Width and height are the specified content sizes, null for auto; the
    // limits are content sizes too, and the edges the borders and padding on each axis. One with a ratio alone is as wide as the
    // room, or as high as the one down the page where its own writing mode is vertical.
    internal static (float Width, float Height) Size(
        LayoutBox box,
        LayoutContext context,
        float? width,
        float? height,
        float available,
        (float Min, float Max) widths,
        (float Min, float Max) heights,
        (float Width, float Height) edges,
        float? availableDown = null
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
        float fallback =
            naturalHeight is { } natural ? Follow(natural)
            : availableDown is { } down ? Follow(Clamp(Math.Max(0, down), heights))
            : Math.Max(0, available);
        float w = Clamp(width ?? naturalWidth ?? fallback, widths);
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

    // The default for a zero too.
    internal static int SizeAttribute(HtmlElement element, string name, int fallback) =>
        IntegerAttribute(element, name) is > 0 and var size ? size : fallback;

    // HTML's rules for parsing non-negative integers; null for a missing or invalid value and, as in Chrome, for one past an
    // int's range.
    private static int? IntegerAttribute(HtmlElement element, string name)
    {
        string? value = element.GetAttributeValue(name);
        if (value is null)
            return null;
        ReadOnlySpan<char> text = value.AsSpan().Trim(" \t\n\f\r");
        if (text.Length > 0 && text[0] == '+')
            text = text[1..];
        int end = 0;
        while (end < text.Length && char.IsAsciiDigit(text[end]))
            end++;
        return end > 0 && int.TryParse(text[..end], NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : null;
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
        for (HtmlElement? at = SelectOptions.Next(select, null); at is not null; at = SelectOptions.Next(select, at))
        {
            if (at.LocalName == "option")
                Add(
                    at,
                    at.InnerText,
                    SelectOptions.GroupOf(at) is null ? 0
                        : isList ? GroupIndent
                        : context.SpacedWidth(font, "    ", spacing)
                );
            else if (isList && at.LocalName == "optgroup")
                Add(at, "", 0);
        }
        return widest;
    }
}
