using System.Globalization;
using Darkraise.Css;
using Darkraise.Css.Values;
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
    // Chrome's overlay-free scrollbar, which a text area reserves in its width.
    private const float ScrollbarWidth = 15;

    // Chrome's drop-down arrow area and a list box's (arrow-free) option padding with its scrollbar.
    private const float SelectArrow = 20;
    private const float ListBoxExtra = 19;

    // What a list box's row adds to its font's line.
    internal const float OptionExtra = 3;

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
                return (null, null, ViewBoxRatio(element.GetAttributeValue("viewBox")));
            case ReplacedKind.Embedded:
                return (300, 150, 2);
            case ReplacedKind.Audio:
                return (300, 54, null);
            case ReplacedKind.CheckBox or ReplacedKind.Radio:
                return (13, 13, null);
            case ReplacedKind.Range:
                return (129, 16, null);
            case ReplacedKind.Color:
                return (44, 23, null);
            case ReplacedKind.Progress:
                return (BoxStyles.Snap(10 * style.FontSize), BoxStyles.Snap(style.FontSize), null);
            case ReplacedKind.Meter:
                return (BoxStyles.Snap(5 * style.FontSize), BoxStyles.Snap(style.FontSize), null);
        }
        FontInfo font = context.FontOf(style);
        float charWidth = font.Metrics.ZeroAdvance;
        switch (box.Replaced)
        {
            case ReplacedKind.TextField:
                return (MathF.Ceiling(SizeAttribute(element, "size", 20) * charWidth - 1f / 128), font.LineHeight, null);
            case ReplacedKind.TextArea:
                float columns = MathF.Ceiling(SizeAttribute(element, "cols", 20) * charWidth - 1f / 128);
                return (columns + ScrollbarWidth, SizeAttribute(element, "rows", 2) * font.LineHeight, null);
            case ReplacedKind.Select:
                return (
                    MathF.Ceiling(WidestOption(element, font, context) - 1f / 128) + SelectArrow,
                    font.NormalLineHeight + 2,
                    null
                );
            default:
                int rows = SizeAttribute(element, "size", 0) is > 1 and var n ? n : 4;
                return (
                    MathF.Ceiling(WidestOption(element, font, context) - 1f / 128) + ListBoxExtra,
                    rows * (font.LineHeight + OptionExtra),
                    null
                );
        }
    }

    // Images, media and embedded content, which the specification calls replaced elements: not form fields or markers.
    private static bool IsMedia(ReplacedKind kind) =>
        kind is ReplacedKind.Image or ReplacedKind.Svg or ReplacedKind.Embedded or ReplacedKind.Audio;

    // Whether Chrome's user agent sheet gives the box a width and a height, so that nothing stretches it.
    internal static bool HasSetSize(ReplacedKind kind) =>
        kind is ReplacedKind.Color or ReplacedKind.Progress or ReplacedKind.Meter;

    // The boxes and fields a grid area stretches under normal alignment; media keep their size unless a page asks.
    internal static bool StretchesAsBox(ReplacedKind kind) =>
        kind
            is ReplacedKind.None
                or ReplacedKind.TextField
                or ReplacedKind.TextArea
                or ReplacedKind.Select
                or ReplacedKind.ListBox
                or ReplacedKind.CheckBox
                or ReplacedKind.Radio
                or ReplacedKind.Range;

    // Whether a percentage makes the box's min-content contribution zero (CSS Sizing 3 §5.2.2). Chrome compresses media
    // by width and max-width, a form field by width alone, and a checkbox or radio button never.
    internal static bool IsCompressible(LayoutBox box) =>
        box.Style.HasPercent(BoxStyles.Width)
            ? box.Replaced is not (ReplacedKind.CheckBox or ReplacedKind.Radio)
            : IsMedia(box.Replaced) && box.Style.HasPercent(BoxStyles.MaxWidth);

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
            case ReplacedKind.TextField or ReplacedKind.Select:
                FontInfo font = context.FontOf(box.Style);
                float line = box.Replaced == ReplacedKind.Select ? font.NormalLineHeight : font.LineHeight;
                float inner = box.Replaced == ReplacedKind.Select ? line + 2 : line;
                float above = font.Ascent + BoxStyles.Snap((line - font.Ascent - font.Descent) / 2);
                float lead = box.Replaced == ReplacedKind.Select ? 1 : 0;
                // The inner editor is centred in a taller box.
                return box.ContentTop + BoxStyles.Snap((box.ContentHeight - inner) / 2) + lead + above;
            default:
                return null;
        }
    }

    // The used content width and height (CSS 2.1 §10.3.2 and §10.6.2, with §10.4's table when a ratio ties them).
    // Width and height are the specified content sizes, null for auto; min and max sizes are content sizes too.
    internal static (float Width, float Height) Size(
        LayoutBox box,
        LayoutContext context,
        float? width,
        float? height,
        float available,
        (float Min, float Max) widthLimits,
        (float Min, float Max) heightLimits
    )
    {
        (float? naturalWidth, float? naturalHeight, double? naturalRatio) = Natural(box, context);
        double? ratio = Ratio(box.Style, naturalRatio);
        (float minW, float maxW) = (widthLimits.Min, Math.Max(widthLimits.Min, widthLimits.Max));
        (float minH, float maxH) = (heightLimits.Min, Math.Max(heightLimits.Min, heightLimits.Max));
        if (width is { } w0 && height is { } h0)
            return (Clamp(w0, minW, maxW), Clamp(h0, minH, maxH));

        float w;
        float h;
        if (width is { } givenWidth)
        {
            w = givenWidth;
            h = ratio is { } r ? (float)(w / r) : naturalHeight ?? 150;
        }
        else if (height is { } givenHeight)
        {
            h = givenHeight;
            w = ratio is { } r ? (float)(h * r) : naturalWidth ?? 300;
        }
        else if (naturalWidth is { } nw && naturalHeight is { } nh && (ratio is null || naturalRatio == ratio))
            (w, h) = (nw, nh);
        else if (naturalWidth is { } nw2 && ratio is { } r2)
            (w, h) = (nw2, (float)(nw2 / r2));
        else if (naturalHeight is { } nh2 && ratio is { } r3)
            (w, h) = ((float)(nh2 * r3), nh2);
        else if (ratio is { } r4)
            (w, h) = (Math.Max(0, available), (float)(Math.Max(0, available) / r4));
        else
            (w, h) = (naturalWidth ?? 300, naturalHeight ?? 150);

        if (ratio is null || w <= 0 || h <= 0)
            return (BoxStyles.Snap(Clamp(w, minW, maxW)), BoxStyles.Snap(Clamp(h, minH, maxH)));
        (w, h) = ConstrainWithRatio(w, h, minW, maxW, minH, maxH);
        return (BoxStyles.Snap(w), BoxStyles.Snap(h));
    }

    // CSS 2.1 §10.4's table for a box whose width and height keep a ratio.
    private static (float, float) ConstrainWithRatio(float w, float h, float minW, float maxW, float minH, float maxH)
    {
        bool wideMax = w > maxW;
        bool wideMin = w < minW;
        bool tallMax = h > maxH;
        bool tallMin = h < minH;
        if (wideMax && tallMax)
            return maxW / w <= maxH / h ? (maxW, Math.Max(minH, maxW * h / w)) : (Math.Max(minW, maxH * w / h), maxH);
        if (wideMin && tallMin)
            return minW / w <= minH / h ? (Math.Min(maxW, minH * w / h), minH) : (minW, Math.Min(maxH, minW * h / w));
        if (wideMin && tallMax)
            return (minW, maxH);
        if (wideMax && tallMin)
            return (maxW, minH);
        if (wideMax)
            return (maxW, Math.Max(maxW * h / w, minH));
        if (wideMin)
            return (minW, Math.Min(minW * h / w, maxH));
        if (tallMax)
            return (Math.Max(maxH * w / h, minW), maxH);
        if (tallMin)
            return (Math.Min(minH * w / h, maxW), minH);
        return (w, h);
    }

    private static float Clamp(float value, float min, float max) => Math.Max(min, Math.Min(value, max));

    // aspect-ratio: auto keeps the natural ratio, a ratio alone replaces it, auto with a ratio is the fallback (CSS
    // Sizing 4 §4.1).
    private static double? Ratio(ComputedStyle style, double? natural) =>
        style.Get(BoxStyles.AspectRatio) switch
        {
            CssKeyword => natural,
            CssValueList { Separator: CssSeparator.Space } => natural ?? style.Ratio(),
            _ => style.Ratio() ?? natural,
        };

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

    // The widest option label, measured in the select's font, white space collapsed.
    private static float WidestOption(HtmlElement select, FontInfo font, LayoutContext context)
    {
        float widest = 0;
        foreach (HtmlElement option in Options(select))
        {
            string label =
                option.GetAttributeValue("label")
                ?? string.Join(' ', option.InnerText.Split(WhiteSpace, StringSplitOptions.RemoveEmptyEntries));
            if (label.Length > 0)
                widest = Math.Max(widest, context.AdvanceOf(font, label));
        }
        return widest;
    }

    private static IEnumerable<HtmlElement> Options(HtmlElement select)
    {
        for (HtmlElement? child = select.FirstElementChild; child is not null; child = child.NextElementSibling)
        {
            if (child.LocalName == "option")
                yield return child;
            else if (child.LocalName == "optgroup")
                for (HtmlElement? option = child.FirstElementChild; option is not null; option = option.NextElementSibling)
                    if (option.LocalName == "option")
                        yield return option;
        }
    }
}
